using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MiniBank.Api.Data;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace MiniBank.IntegrationTests;

/// <summary>
/// Runs the real API against a throwaway PostgreSQL container. Migrations are applied at startup,
/// so a broken migration fails every test. The outbox publisher and notification consumer are off:
/// tests that need them use <see cref="MessagingFactory"/>.
/// </summary>
public class MiniBankFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SigningKey = "integration-tests-only-signing-key-0123456789abcdef";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public virtual async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("RateLimit:AuthPerMinute", "100000"); // every test client shares one "IP"
        builder.UseSetting("Outbox:Enabled", "false");
        builder.UseSetting("Notifications:Enabled", "false");
    }

    /// <summary>Runs <paramref name="action"/> with a fresh DbContext, to assert on database state.</summary>
    public async Task<T> WithDbAsync<T>(Func<MiniBankDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<MiniBankDbContext>());
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await base.DisposeAsync();
        await DisposeContainersAsync();
    }

    protected virtual async Task DisposeContainersAsync() => await _postgres.DisposeAsync();
}

/// <summary>
/// <see cref="MiniBankFactory"/> plus a RabbitMQ container, with the outbox publisher and the
/// notification consumer running (fast poll), for end-to-end messaging tests.
/// </summary>
public sealed class MessagingFactory : MiniBankFactory
{
    private readonly RabbitMqContainer _rabbit = new RabbitMqBuilder("rabbitmq:4-alpine").Build();

    public string RabbitMqConnectionString => _rabbit.GetConnectionString();

    public override async Task InitializeAsync()
    {
        await Task.WhenAll(base.InitializeAsync(), _rabbit.StartAsync());
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:RabbitMq", _rabbit.GetConnectionString());
        builder.UseSetting("Outbox:Enabled", "true");
        builder.UseSetting("Outbox:PollInterval", "00:00:00.200");
        builder.UseSetting("Notifications:Enabled", "true");
    }

    protected override async Task DisposeContainersAsync()
    {
        await base.DisposeContainersAsync();
        await _rabbit.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class MiniBankCollection : ICollectionFixture<MiniBankFactory>
{
    public const string Name = "MiniBank";
}

[CollectionDefinition(Name)]
public sealed class MessagingCollection : ICollectionFixture<MessagingFactory>
{
    public const string Name = "Messaging";
}
