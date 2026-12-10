using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using MiniBank.Api.Data;
using MiniBank.Api.Outbox;
using static MiniBank.IntegrationTests.ApiClient;
using static MiniBank.IntegrationTests.TransferClient;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public sealed class OutboxTests(MiniBankFactory factory)
{
    [Fact]
    public async Task Successful_transfer_writes_one_pending_event_with_the_transfer_payload()
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);

        using var response = await TransferClient.Transfer(sender, to.Number, 120, "Lunch");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var transfer = Assert.IsType<TransferResponse>(await response.Content.ReadFromJsonAsync<TransferResponse>());
        var message = Assert.Single(await MessagesForAccountAsync(from.Id));
        Assert.Equal("TransferCompleted", message.Type);
        Assert.NotEqual(Guid.Empty, message.Id);
        Assert.Null(message.ProcessedAt);
        Assert.Equal(0, message.Attempts);
        Assert.Null(message.LastError);
        var (receiverUserId, transferTime) = await factory.WithDbAsync(async db => (
            await db.Accounts.Where(a => a.Id == to.Id).Select(a => a.UserId).SingleAsync(),
            await db.Transfers.Where(t => t.Id == transfer.TransferId).Select(t => t.CreatedAt).SingleAsync()));
        using var json = JsonDocument.Parse(message.Payload);
        var payload = json.RootElement;
        Assert.Equal(transfer.TransferId, payload.GetProperty("transferId").GetGuid());
        Assert.Equal(from.Id, payload.GetProperty("fromAccountId").GetGuid());
        Assert.Equal(to.Id, payload.GetProperty("toAccountId").GetGuid());
        Assert.Equal(receiverUserId, payload.GetProperty("toUserId").GetGuid());
        Assert.Equal(from.Number, payload.GetProperty("fromAccountNumber").GetString());
        Assert.Equal(120L, payload.GetProperty("amountCents").GetInt64());
        Assert.Equal("Lunch", payload.GetProperty("description").GetString());
        Assert.Equal(transferTime, message.OccurredAt);
        Assert.Equal(transfer.Entry.CreatedAt, payload.GetProperty("occurredAt").GetDateTimeOffset());
        await AssertAccountAsync(factory, from, 380, 2);
        await AssertAccountAsync(factory, to, 120, 1);
    }

    [Theory]
    [InlineData(false, 422, "insufficient_funds")]
    [InlineData(true, 404, "destination_not_found")]
    public async Task Failed_transfer_writes_no_outbox_event(bool unknownDestination, int status, string code)
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var destination = unknownDestination ? $"missing-{Guid.NewGuid():N}" : to.Number;

        using var response = await TransferClient.Transfer(sender, destination, unknownDestination ? 100 : 501);

        Assert.Equal(status, (int)response.StatusCode);
        Assert.Equal(code, await ReadCodeAsync(response));
        Assert.Empty(await MessagesForAccountAsync(from.Id));
        await AssertAccountAsync(factory, from, 500, 1);
        await AssertAccountAsync(factory, to, 0, 0);
    }

    [Fact]
    public async Task Replaying_a_transfer_keeps_the_original_outbox_event()
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var key = Guid.NewGuid().ToString();
        using var original = await TransferClient.Transfer(sender, to.Number, 120, key: key);
        Assert.Equal(HttpStatusCode.Created, original.StatusCode);
        var originalMessage = Assert.Single(await MessagesForAccountAsync(from.Id));

        using var replay = await TransferClient.Transfer(sender, to.Number, 120, key: key);

        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal(await original.Content.ReadAsStringAsync(), await replay.Content.ReadAsStringAsync());
        Assert.Equal(originalMessage.Id, Assert.Single(await MessagesForAccountAsync(from.Id)).Id);
        await AssertAccountAsync(factory, from, 380, 2);
        await AssertAccountAsync(factory, to, 120, 1);
    }

    [Fact]
    public async Task Processor_stops_at_a_failed_publish_then_retries_in_occurrence_order()
    {
        var type = $"Test.{Guid.NewGuid():N}";
        var first = OutboxMessage.Create(type, new { }, DateTimeOffset.UnixEpoch);
        var second = OutboxMessage.Create(type, new { }, first.OccurredAt.AddSeconds(1));
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MiniBankDbContext>();
        db.OutboxMessages.AddRange(second, first);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var fake = new RecordingPublisher(type) { FailingId = first.Id };
        var processor = new OutboxProcessor(db, fake, TimeProvider.System, NullLogger<OutboxProcessor>.Instance);

        await processor.ProcessBatchAsync(CancellationToken.None);

        Assert.Equal(new[] { first.Id }, fake.Attempted);
        var failed = await ReadBatchAsync(type);
        Assert.Collection(failed,
            row =>
            {
                Assert.Equal(first.Id, row.Id);
                Assert.Null(row.ProcessedAt);
                Assert.Equal(1, row.Attempts);
                Assert.Equal(RecordingPublisher.Error, row.LastError);
            },
            row =>
            {
                Assert.Equal(second.Id, row.Id);
                Assert.Null(row.ProcessedAt);
                Assert.Equal(0, row.Attempts);
            });

        fake.FailingId = null;
        fake.Attempted.Clear();
        await processor.ProcessBatchAsync(CancellationToken.None);

        Assert.Equal(new[] { first.Id, second.Id }, fake.Attempted);
        var retried = await ReadBatchAsync(type);
        Assert.Equal(2, retried.Count);
        Assert.All(retried, row => Assert.NotNull(row.ProcessedAt));
    }

    private Task<List<OutboxMessage>> MessagesForAccountAsync(Guid accountId) =>
        factory.WithDbAsync(db => db.OutboxMessages.Where(m => m.Payload.Contains(accountId.ToString())).ToListAsync());

    private Task<List<OutboxMessage>> ReadBatchAsync(string type) =>
        factory.WithDbAsync(db => db.OutboxMessages.Where(m => m.Type == type).OrderBy(m => m.OccurredAt).ToListAsync());

    private sealed class RecordingPublisher(string type) : IEventPublisher
    {
        public const string Error = "Broker unavailable";
        public Guid? FailingId { get; set; }
        public List<Guid> Attempted { get; } = [];

        public Task PublishAsync(OutboxMessage message, CancellationToken ct)
        {
            if (message.Type == type)
                Attempted.Add(message.Id);
            return message.Id == FailingId ? Task.FromException(new InvalidOperationException(Error)) : Task.CompletedTask;
        }
    }
}
