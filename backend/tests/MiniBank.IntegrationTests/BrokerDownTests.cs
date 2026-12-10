using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using static MiniBank.IntegrationTests.ApiClient;

namespace MiniBank.IntegrationTests;

/// <summary>Workers on, RabbitMQ unreachable (a closed port): spec 03, rule 9.</summary>
public sealed class BrokerDownFactory : MiniBankFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:RabbitMq", "amqp://guest:guest@127.0.0.1:1");
        builder.UseSetting("Outbox:Enabled", "true");
        builder.UseSetting("Outbox:PollInterval", "00:00:00.200");
        builder.UseSetting("Notifications:Enabled", "true");
    }
}

[CollectionDefinition(Name)]
public sealed class BrokerDownCollection : ICollectionFixture<BrokerDownFactory>
{
    public const string Name = "BrokerDown";
}

[Collection(BrokerDownCollection.Name)]
public sealed class BrokerDownTests(BrokerDownFactory factory)
{
    [Fact]
    public async Task With_the_broker_down_the_api_serves_money_and_keeps_the_event_pending()
    {
        var health = await factory.CreateClient().GetAsync("/health");
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var to = await GetAccountAsync(receiver);

        using var transfer = await TransferClient.Transfer(sender, to.Number, 100);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.Created, transfer.StatusCode);
        var deadline = DateTime.UtcNow.AddSeconds(15);
        var row = await factory.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Payload.Contains(to.Id.ToString())));
        while (row.Attempts == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(100);
            row = await factory.WithDbAsync(db => db.OutboxMessages.AsNoTracking().SingleAsync(m => m.Id == row.Id));
        }
        Assert.True(row.Attempts > 0, "the publisher never tried");
        Assert.Null(row.ProcessedAt);
        Assert.NotNull(row.LastError);
    }
}
