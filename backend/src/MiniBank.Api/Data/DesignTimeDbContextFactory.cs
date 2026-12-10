using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace MiniBank.Api.Data;

/// <summary>
/// Used by `dotnet ef` so migrations do not need to boot the whole API (which requires a JWT key).
/// The connection string is only used by commands that touch a database, such as `database update`.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<MiniBankDbContext>
{
    public MiniBankDbContext CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<MiniBankDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
            ?? "Host=localhost;Port=5433;Database=minibank;Username=minibank;Password=minibank")
        .UseSnakeCaseNamingConvention()
        .Options);
}
