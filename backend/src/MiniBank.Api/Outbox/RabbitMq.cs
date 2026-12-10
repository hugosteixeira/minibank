using System.Text;
using RabbitMQ.Client;

namespace MiniBank.Api.Outbox;

/// <summary>
/// One shared connection to RabbitMQ, opened on first use and reopened after it drops, so the API
/// starts and moves money while the broker is down (spec 03, rule 9).
/// </summary>
public sealed class RabbitMqConnection(IConfiguration config, ILogger<RabbitMqConnection> log) : IAsyncDisposable
{
    public const string Exchange = "minibank.events";
    public const string NotificationsQueue = "minibank.notifications";

    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public async Task<IConnection> GetAsync(CancellationToken ct)
    {
        if (_connection is { IsOpen: true } open) return open;
        await _lock.WaitAsync(ct);
        try
        {
            if (_connection is { IsOpen: true } again) return again;
            if (_connection is not null) await _connection.DisposeAsync();
            _connection = null;

            var factory = new ConnectionFactory
            {
                Uri = new Uri(config.GetConnectionString("RabbitMq") ?? "amqp://guest:guest@localhost:5672"),
                ClientProvidedName = "minibank-api",
            };
            var connection = await factory.CreateConnectionAsync(ct);
            // The whole topology is declared here, before anything is published: a confirmed publish to an
            // exchange with no bound queue is silently dropped, and its outbox row would be marked processed.
            await using (var channel = await connection.CreateChannelAsync(cancellationToken: ct))
            {
                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: ct);
                await channel.QueueDeclareAsync(NotificationsQueue, durable: true, exclusive: false, autoDelete: false, cancellationToken: ct);
                await channel.QueueBindAsync(NotificationsQueue, Exchange, EventTypes.TransferCompleted, cancellationToken: ct);
            }
            log.LogInformation("Connected to RabbitMQ");
            return _connection = connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null) await _connection.DisposeAsync();
        _lock.Dispose();
    }
}

/// <summary>Publishes with publisher confirms: PublishAsync throws if the broker nacks or is unreachable.</summary>
public sealed class RabbitMqEventPublisher(RabbitMqConnection rabbit) : IEventPublisher, IAsyncDisposable
{
    private IChannel? _channel;

    public async Task PublishAsync(OutboxMessage message, CancellationToken ct)
    {
        if (_channel is not { IsOpen: true })
        {
            var connection = await rabbit.GetAsync(ct);
            _channel = await connection.CreateChannelAsync(
                new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        }

        var props = new BasicProperties
        {
            MessageId = message.Id.ToString(),
            Type = message.Type,
            ContentType = "application/json",
            Persistent = true,
            Timestamp = new AmqpTimestamp(message.OccurredAt.ToUnixTimeSeconds()),
        };
        // With confirmation tracking on, this completes only after the broker's ack and throws on a nack.
        // mandatory: an unroutable message (queue deleted) is returned and throws too, so the row stays pending.
        await _channel.BasicPublishAsync(RabbitMqConnection.Exchange, message.Type, mandatory: true, props,
            Encoding.UTF8.GetBytes(message.Payload), ct);
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.DisposeAsync();
    }
}
