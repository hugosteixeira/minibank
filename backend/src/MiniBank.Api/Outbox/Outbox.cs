using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Data;

namespace MiniBank.Api.Outbox;

/// <summary>An event written in the same transaction as the change it describes (ADR 0003).</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; }
    public string Type { get; init; } = "";
    public string Payload { get; init; } = "";
    public DateTimeOffset OccurredAt { get; init; }
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public static OutboxMessage Create<T>(string type, T payload, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Type = type,
        Payload = JsonSerializer.Serialize(payload, JsonSerializerOptions.Web),
        OccurredAt = now,
    };
}

public static class EventTypes
{
    public const string TransferCompleted = "TransferCompleted";
}

public sealed record TransferCompleted(
    Guid TransferId, Guid FromAccountId, Guid ToAccountId, Guid ToUserId,
    string FromAccountNumber, long AmountCents, string? Description, DateTimeOffset OccurredAt);

/// <summary>Publishes one outbox message and returns only after the broker confirmed it.</summary>
public interface IEventPublisher
{
    Task PublishAsync(OutboxMessage message, CancellationToken ct);
}

/// <summary>
/// One publishing pass: locks a batch of unprocessed rows (SKIP LOCKED, so several instances never
/// publish the same row at once), publishes them in order and marks them processed in one commit.
/// </summary>
public sealed class OutboxProcessor(MiniBankDbContext db, IEventPublisher publisher, TimeProvider clock, ILogger<OutboxProcessor> log)
{
    public const int BatchSize = 100;
    public const int AlertAfterAttempts = 10;

    /// <summary>True when the last pass stopped on a failed publish (the publisher then backs off).</summary>
    public bool LastPassFailed { get; private set; }

    /// <returns>How many messages were published.</returns>
    public async Task<int> ProcessBatchAsync(CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var batch = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM outbox_messages
                WHERE processed_at IS NULL
                ORDER BY occurred_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED
                """)
            .ToListAsync(ct);

        var published = 0;
        LastPassFailed = false;
        foreach (var message in batch)
        {
            try
            {
                await publisher.PublishAsync(message, ct);
                message.ProcessedAt = clock.GetUtcNow();
                published++;
            }
            catch (Exception e) when (!ct.IsCancellationRequested) // a client timeout is a failure, not a shutdown
            {
                // The broker is most likely down: stop here, keep the order, try again next poll.
                message.Attempts++;
                message.LastError = e.Message;
                LastPassFailed = true;
                if (message.Attempts >= AlertAfterAttempts) // no dead-letter yet (out of scope): this row blocks the ones after it
                    log.LogError(e, "Outbox message {MessageId} still unpublished after {Attempts} attempts", message.Id, message.Attempts);
                else
                    log.LogWarning("Publishing outbox message {MessageId} failed (attempt {Attempts}): {Error}", message.Id, message.Attempts, e.Message);
                break;
            }
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return published;
    }
}

/// <summary>Runs <see cref="OutboxProcessor"/> every Outbox:PollInterval, draining the backlog first.</summary>
public sealed class OutboxPublisher(IServiceScopeFactory scopes, IConfiguration config, ILogger<OutboxPublisher> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = config.GetValue("Outbox:PollInterval", TimeSpan.FromSeconds(1));
        var backoff = interval;
        while (!stoppingToken.IsCancellationRequested)
        {
            var published = 0;
            var failed = true;
            try
            {
                using var scope = scopes.CreateScope();
                var processor = scope.ServiceProvider.GetRequiredService<OutboxProcessor>();
                published = await processor.ProcessBatchAsync(stoppingToken);
                failed = processor.LastPassFailed;
            }
            // Filter on our own token: any other cancellation (a client timeout) must not stop the host.
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogError(e, "Outbox pass failed");
            }

            // Broker or database down: back off (doubling, max 30 s) instead of retrying every poll.
            backoff = failed ? TimeSpan.FromSeconds(Math.Min(30, Math.Max(backoff.TotalSeconds * 2, 1))) : interval;
            if (failed || published < OutboxProcessor.BatchSize)
                await Task.Delay(failed ? backoff : interval, stoppingToken);
        }
    }
}
