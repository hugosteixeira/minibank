using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Auth;
using MiniBank.Api.Data;
using MiniBank.Api.Outbox;
using MiniBank.Domain;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace MiniBank.Api.Notifications;

public sealed class Notification
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    /// <summary>The outbox/RabbitMQ message id. Unique: a redelivery cannot create a second row.</summary>
    public Guid MessageId { get; init; }
    public string Type { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public long AmountCents { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? ReadAt { get; set; }
}

public enum NotificationOutcome { Stored, Duplicate, Malformed }

/// <summary>Turns one delivered event into a notification. Safe to call twice with the same message id.</summary>
public sealed class NotificationHandler(MiniBankDbContext db, TimeProvider clock)
{
    public const string UniqueIndex = "ix_notifications_message_id";

    public async Task<NotificationOutcome> HandleAsync(Guid messageId, string type, string payload, CancellationToken ct)
    {
        if (type != EventTypes.TransferCompleted || messageId == Guid.Empty) return NotificationOutcome.Malformed;
        TransferCompleted? e;
        try { e = JsonSerializer.Deserialize<TransferCompleted>(payload, JsonSerializerOptions.Web); }
        catch (JsonException) { return NotificationOutcome.Malformed; }
        // Missing JSON fields deserialize to defaults, so every required field is checked explicitly.
        if (e is null || e.TransferId == Guid.Empty || e.FromAccountId == Guid.Empty || e.ToAccountId == Guid.Empty
            || e.ToUserId == Guid.Empty || e.AmountCents is <= 0 or > Money.MaxAmountCents
            || string.IsNullOrEmpty(e.FromAccountNumber) || e.OccurredAt == default)
            return NotificationOutcome.Malformed;

        var suffix = string.IsNullOrEmpty(e.Description) ? "" : $": {e.Description}";
        db.Notifications.Add(new Notification
        {
            Id = Guid.NewGuid(),
            UserId = e.ToUserId,
            MessageId = messageId,
            Type = type,
            Title = "Money received",
            Body = $"You received {Money.FormatBrl(e.AmountCents)} from account {e.FromAccountNumber}{suffix}",
            AmountCents = e.AmountCents,
            CreatedAt = clock.GetUtcNow(),
        });
        try
        {
            await db.SaveChangesAsync(ct);
            return NotificationOutcome.Stored;
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(UniqueIndex))
        {
            db.ChangeTracker.Clear();
            return NotificationOutcome.Duplicate;
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23503" } or Npgsql.PostgresException { SqlState: ['2', '2', ..] })
        {
            // Unknown user (FK) or bad data: retrying can never succeed, so it is a poison message, not a requeue.
            db.ChangeTracker.Clear();
            return NotificationOutcome.Malformed;
        }
    }
}

/// <summary>
/// Consumes TransferCompleted from the durable queue and acks only after the notification is
/// committed. Malformed messages are logged and acked (dropped); database errors are requeued.
/// </summary>
public sealed class NotificationConsumer(RabbitMqConnection rabbit, IServiceScopeFactory scopes, ILogger<NotificationConsumer> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await rabbit.GetAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 10, false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += (_, delivery) => HandleAsync(channel, delivery, stoppingToken);
                await channel.BasicConsumeAsync(RabbitMqConnection.NotificationsQueue, autoAck: false, consumer, stoppingToken);
                delay = TimeSpan.FromSeconds(1);

                // Stay here while the channel lives; when it closes, loop and reconnect.
                while (channel.IsOpen && !stoppingToken.IsCancellationRequested)
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (Exception e) when (!stoppingToken.IsCancellationRequested)
            {
                log.LogWarning(e, "RabbitMQ consumer unavailable, retrying in {Delay}", delay);
                await Task.Delay(delay, stoppingToken);
                delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
            }
        }
    }

    private async Task HandleAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var handler = scope.ServiceProvider.GetRequiredService<NotificationHandler>();
            var outcome = await handler.HandleAsync(
                Guid.TryParse(delivery.BasicProperties.MessageId, out var id) ? id : Guid.Empty,
                delivery.BasicProperties.Type ?? delivery.RoutingKey,
                Encoding.UTF8.GetString(delivery.Body.Span), ct);
            if (outcome == NotificationOutcome.Malformed)
                log.LogError("Dropping malformed message {MessageId}", delivery.BasicProperties.MessageId);
            await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            log.LogError(e, "Handling message {MessageId} failed, requeueing", delivery.BasicProperties.MessageId);
            // Pause before requeueing: during a database outage this bounds redeliveries instead of spinning.
            await Task.Delay(TimeSpan.FromSeconds(1), ct);
            await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, ct);
        }
    }
}

public sealed record NotificationResponse(Guid Id, string Type, string Title, string Body, long AmountCents, DateTimeOffset CreatedAt, DateTimeOffset? ReadAt);
public sealed record NotificationPage(IReadOnlyList<NotificationResponse> Items, int Page, int PageSize, int TotalCount);

public static class NotificationEndpoints
{
    public static void MapNotificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();

        group.MapGet("/", async (ClaimsPrincipal user, MiniBankDbContext db, CancellationToken ct, bool unreadOnly = false, int page = 1, int pageSize = 20) =>
        {
            if (page < 1 || pageSize is < 1 or > Accounts.AccountEndpoints.MaxPageSize)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["paging"] = [$"page must be >= 1 and pageSize between 1 and {Accounts.AccountEndpoints.MaxPageSize}."],
                });

            var userId = user.UserId();
            var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId && (!unreadOnly || n.ReadAt == null));
            var total = await query.CountAsync(ct);
            var offset = (long)(page - 1) * pageSize;
            var items = offset >= total ? [] : await query
                .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
                .Skip((int)offset).Take(pageSize)
                .Select(n => new NotificationResponse(n.Id, n.Type, n.Title, n.Body, n.AmountCents, n.CreatedAt, n.ReadAt))
                .ToListAsync(ct);
            return Results.Ok(new NotificationPage(items, page, pageSize, total));
        });

        group.MapPost("/{id:guid}/read", async (Guid id, ClaimsPrincipal user, MiniBankDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var userId = user.UserId();
            var mine = db.Notifications.Where(n => n.Id == id && n.UserId == userId);
            // One conditional UPDATE: two concurrent calls cannot both overwrite the first read_at.
            var now = clock.GetUtcNow();
            if (await mine.Where(n => n.ReadAt == null).ExecuteUpdateAsync(s => s.SetProperty(n => n.ReadAt, now), ct) == 1
                || await mine.AnyAsync(ct))
                return Results.NoContent();
            return Results.Problem("Notification not found.", statusCode: StatusCodes.Status404NotFound,
                extensions: new Dictionary<string, object?> { ["code"] = "notification_not_found" });
        });
    }
}
