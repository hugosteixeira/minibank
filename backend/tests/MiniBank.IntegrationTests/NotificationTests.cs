using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniBank.Api.Data;
using MiniBank.Api.Notifications;
using MiniBank.Api.Outbox;
using MiniBank.Domain;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;
using static MiniBank.IntegrationTests.ApiClient;
using static MiniBank.IntegrationTests.TransferClient;

namespace MiniBank.IntegrationTests;

[Collection(MessagingCollection.Name)]
public sealed class NotificationTests(MessagingFactory factory)
{
    private const string Exchange = "minibank.events";
    private const string Queue = "minibank.notifications";
    private const string TransferCompletedType = "TransferCompleted";

    [Fact]
    public async Task Transfer_notifies_only_the_receiver_and_marks_the_outbox_processed()
    {
        const long amount = 123456;
        using var sender = await NewCustomerWithAccountAsync(factory, amount + 100);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        await using var connection = await ConnectAsync();
        await WaitForConsumerAsync(connection);
        await using var channel = await connection.CreateChannelAsync();
        var observer = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await channel.QueueBindAsync(observer.QueueName, Exchange, TransferCompletedType);

        using var response = await TransferClient.Transfer(sender, to.Number, amount, "Rent");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var transfer = Assert.IsType<TransferResponse>(await response.Content.ReadFromJsonAsync<TransferResponse>());
        NotificationPage? page = null;
        await EventuallyAsync(async ct => (page = await ListAsync(receiver, ct: ct)).Items.Count > 0);
        var item = Assert.Single(page!.Items);
        Assert.Equal(TransferCompletedType, item.Type);
        Assert.Equal("Money received", item.Title);
        Assert.Equal($"You received {Money.FormatBrl(amount)} from account {from.Number}: Rent", item.Body);
        Assert.Equal(amount, item.AmountCents);
        Assert.Null(item.ReadAt);
        Assert.Empty((await ListAsync(sender)).Items);
        var transferId = transfer.TransferId.ToString();
        var outbox = await factory.WithDbAsync(db => db.OutboxMessages.SingleAsync(m => m.Payload.Contains(transferId)));
        await EventuallyAsync(ct => factory.WithDbAsync(db =>
            db.OutboxMessages.AnyAsync(m => m.Id == outbox.Id && m.ProcessedAt != null, ct)));
        Assert.Equal(outbox.Id, await factory.WithDbAsync(db =>
            db.Notifications.Where(n => n.Id == item.Id).Select(n => n.MessageId).SingleAsync()));
        BasicGetResult? published = null;
        await EventuallyAsync(async ct =>
            (published = await channel.BasicGetAsync(observer.QueueName, autoAck: true, cancellationToken: ct)) is not null);
        Assert.Equal(TransferCompletedType, published!.RoutingKey);
        Assert.Equal(outbox.Id.ToString(), published.BasicProperties.MessageId);
        Assert.True(published.BasicProperties.Persistent);
        Assert.Equal("application/json", published.BasicProperties.ContentType);
        // Delete it now (synchronous RPC). Left to auto-delete on close, it is removed asynchronously, and a
        // publish routed to it meanwhile is nacked, which failed the next test on CI.
        await channel.QueueDeleteAsync(observer.QueueName);
        await AssertAccountAsync(factory, from, 100, 2);
        await AssertAccountAsync(factory, to, amount, 1);
    }

    [Fact]
    public async Task Duplicate_broker_deliveries_store_one_notification()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var payload = PayloadFor(await UserIdAsync(receiver));
        var id = Guid.NewGuid();
        await using var connection = await ConnectAsync();
        await WaitForConsumerAsync(connection);
        await using var channel = await OpenPublishChannelAsync(connection);

        var marker = Guid.NewGuid();
        await PublishAsync(channel, id, payload);
        await PublishAsync(channel, id, payload);
        await PublishAsync(channel, marker, PayloadFor(await UserIdAsync(receiver)));

        // One queue, one consumer, in order: once the marker is stored, both duplicates were handled.
        await EventuallyAsync(async ct => await CountNotificationsAsync(marker, ct) == 1);
        Assert.Equal(1, await CountNotificationsAsync(id));
    }

    [Fact]
    public async Task Malformed_deliveries_do_not_store_notifications_or_block_valid_delivery()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var payload = PayloadFor(await UserIdAsync(receiver));
        var malformedId = Guid.NewGuid();
        var validId = Guid.NewGuid();
        await using var connection = await ConnectAsync();
        await WaitForConsumerAsync(connection);
        await using var channel = await OpenPublishChannelAsync(connection);

        // Fill the consumer's prefetch window so leaving poison deliveries unacked blocks the valid message.
        for (var i = 0; i < 10; i++)
            await PublishAsync(channel, malformedId, "{");
        await PublishAsync(channel, validId, payload);

        await EventuallyAsync(async ct => await CountNotificationsAsync(validId, ct) == 1);
        Assert.Equal(0, await CountNotificationsAsync(malformedId));
    }

    [Fact]
    public async Task Handler_returns_stored_then_duplicate_for_the_same_message_id()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var payload = PayloadFor(await UserIdAsync(receiver));
        var id = Guid.NewGuid();
        using var scope = factory.Services.CreateScope();
        var handler = scope.ServiceProvider.GetRequiredService<NotificationHandler>();

        var first = await handler.HandleAsync(id, TransferCompletedType, payload, CancellationToken.None);
        var second = await handler.HandleAsync(id, TransferCompletedType, payload, CancellationToken.None);

        Assert.Equal(NotificationOutcome.Stored, first);
        Assert.Equal(NotificationOutcome.Duplicate, second);
        Assert.Equal(1, await CountNotificationsAsync(id));
    }

    [Fact]
    public async Task Lists_newest_first_with_id_as_tiebreaker_and_paginates()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var userId = await UserIdAsync(receiver);
        var oldest = NewNotification(userId, DateTimeOffset.UnixEpoch);
        var newer = NewNotification(userId, oldest.CreatedAt.AddSeconds(1));
        var tied = NewNotification(userId, newer.CreatedAt);
        await SeedAsync(oldest, newer, tied);

        var first = await ListAsync(receiver, "?page=1&pageSize=2");
        var second = await ListAsync(receiver, "?page=2&pageSize=2");
        var beyond = await ListAsync(receiver, "?page=3&pageSize=2");

        Assert.Equal(new[] { newer.Id, tied.Id }.OrderDescending(), first.Items.Select(n => n.Id));
        Assert.Equal(oldest.Id, Assert.Single(second.Items).Id);
        Assert.Empty(beyond.Items);
        Assert.Equal(1, first.Page);
        Assert.Equal(2, second.Page);
        Assert.Equal(2, first.PageSize);
        Assert.All(new[] { first, second, beyond }, page => Assert.Equal(3, page.TotalCount));
    }

    [Fact]
    public async Task Unread_filter_excludes_read_items_from_the_list_and_count()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var userId = await UserIdAsync(receiver);
        var unread = NewNotification(userId, DateTimeOffset.UnixEpoch);
        var read = NewNotification(userId, unread.CreatedAt.AddSeconds(1), unread.CreatedAt.AddSeconds(2));
        await SeedAsync(unread, read);

        var full = await ListAsync(receiver);
        var filtered = await ListAsync(receiver, "?unreadOnly=true");

        Assert.Equal(2, full.TotalCount);
        Assert.Equal(new[] { read.Id, unread.Id }, full.Items.Select(n => n.Id));
        Assert.Equal(1, filtered.TotalCount);
        Assert.Equal(unread.Id, Assert.Single(filtered.Items).Id);
    }

    [Theory]
    [InlineData("?page=0")]
    [InlineData("?pageSize=0")]
    [InlineData("?pageSize=101")]
    public async Task Invalid_paging_returns_a_validation_problem(string query)
    {
        using var receiver = await RegisterAndLoginAsync(factory);

        using var response = await receiver.GetAsync("/notifications" + query);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.NotEmpty(body.RootElement.GetProperty("errors").GetProperty("paging").EnumerateArray());
    }

    [Fact]
    public async Task Marking_read_twice_preserves_the_first_read_timestamp()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var notification = NewNotification(await UserIdAsync(receiver), DateTimeOffset.UnixEpoch);
        await SeedAsync(notification);
        var path = $"/notifications/{notification.Id}/read";

        using var first = await receiver.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        var readAt = Assert.Single((await ListAsync(receiver)).Items).ReadAt;
        Assert.NotNull(readAt);

        using var second = await receiver.PostAsync(path, null);

        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(readAt, Assert.Single((await ListAsync(receiver)).Items).ReadAt);
        Assert.Equal(readAt, await StoredReadAtAsync(notification.Id));
    }

    [Fact]
    public async Task Other_users_cannot_see_or_mark_a_notification_read()
    {
        using var owner = await NewCustomerWithAccountAsync(factory);
        using var other = await RegisterAndLoginAsync(factory);
        var notification = NewNotification(await UserIdAsync(owner), DateTimeOffset.UnixEpoch);
        await SeedAsync(notification);

        using var response = await other.PostAsync($"/notifications/{notification.Id}/read", null);
        var list = await ListAsync(other);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("notification_not_found", await ReadCodeAsync(response));
        Assert.Empty(list.Items);
        Assert.Equal(0, list.TotalCount);
        Assert.Null(await StoredReadAtAsync(notification.Id));
    }

    private static async Task<NotificationPage> ListAsync(
        HttpClient client, string query = "", CancellationToken ct = default)
    {
        using var response = await client.GetAsync("/notifications" + query, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return Assert.IsType<NotificationPage>(await response.Content.ReadFromJsonAsync<NotificationPage>(ct));
    }

    private async Task<Guid> UserIdAsync(HttpClient client)
    {
        var account = await GetAccountAsync(client);
        return await factory.WithDbAsync(db => db.Accounts.Where(a => a.Id == account.Id).Select(a => a.UserId).SingleAsync());
    }

    private Task<int> CountNotificationsAsync(Guid messageId, CancellationToken ct = default) =>
        factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.MessageId == messageId, ct));

    private Task<DateTimeOffset?> StoredReadAtAsync(Guid id) =>
        factory.WithDbAsync(db => db.Notifications.Where(n => n.Id == id).Select(n => n.ReadAt).SingleAsync());

    private Task<int> SeedAsync(params Notification[] notifications) =>
        factory.WithDbAsync(db =>
        {
            db.Notifications.AddRange(notifications);
            return db.SaveChangesAsync();
        });

    private static Notification NewNotification(Guid userId, DateTimeOffset createdAt, DateTimeOffset? readAt = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            MessageId = Guid.NewGuid(),
            Type = TransferCompletedType,
            Title = "Money received",
            Body = "You received R$ 1,00 from account 12345678",
            AmountCents = 100,
            CreatedAt = createdAt,
            ReadAt = readAt,
        };

    private static string PayloadFor(Guid userId) =>
        JsonSerializer.Serialize(new TransferCompleted(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
            userId, "12345678", 100, null, DateTimeOffset.UtcNow), JsonSerializerOptions.Web);

    private Task<IConnection> ConnectAsync() =>
        new ConnectionFactory { Uri = new Uri(factory.RabbitMqConnectionString) }.CreateConnectionAsync();

    private static Task<IChannel> OpenPublishChannelAsync(IConnection connection) =>
        connection.CreateChannelAsync(new CreateChannelOptions(
            publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));

    private static ValueTask PublishAsync(IChannel channel, Guid id, string payload) =>
        channel.BasicPublishAsync(Exchange, TransferCompletedType, mandatory: true, new BasicProperties
        {
            MessageId = id.ToString(),
            Type = TransferCompletedType,
            Persistent = true,
            ContentType = "application/json",
        }, Encoding.UTF8.GetBytes(payload));

    private static Task WaitForConsumerAsync(IConnection connection) => EventuallyAsync(async ct =>
    {
        await using var channel = await connection.CreateChannelAsync(cancellationToken: ct);
        try
        {
            return (await channel.QueueDeclarePassiveAsync(Queue, ct)).ConsumerCount > 0;
        }
        catch (OperationInterruptedException ex) when (ex.ShutdownReason?.ReplyCode == 404)
        {
            return false;
        }
    });

    private static async Task EventuallyAsync(Func<CancellationToken, Task<bool>> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            while (!await condition(timeout.Token))
                await Task.Delay(TimeSpan.FromMilliseconds(100), timeout.Token);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Expected messaging state was not observed within 15 seconds.");
        }
    }
}
