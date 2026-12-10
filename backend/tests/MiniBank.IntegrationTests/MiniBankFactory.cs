using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using MiniBank.Api.Data;
using Testcontainers.PostgreSql;

namespace MiniBank.IntegrationTests;

/// <summary>
/// Runs the real API against a throwaway PostgreSQL container. Migrations are applied at startup,
/// so a broken migration fails every test.
/// </summary>
public sealed class MiniBankFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string SigningKey = "integration-tests-only-signing-key-0123456789abcdef";

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async Task InitializeAsync() => await _postgres.StartAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Postgres", _postgres.GetConnectionString());
        builder.UseSetting("Database:MigrateOnStartup", "true");
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("RateLimit:AuthPerMinute", "100000"); // every test client shares one "IP"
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
        await _postgres.DisposeAsync();
    }
}

[CollectionDefinition(Name)]
public sealed class MiniBankCollection : ICollectionFixture<MiniBankFactory>
{
    public const string Name = "MiniBank";
}
