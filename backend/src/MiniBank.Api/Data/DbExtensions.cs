using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace MiniBank.Api.Data;

public static class DbExtensions
{
    public static bool IsUniqueViolation(this DbUpdateException e, string? constraint = null) =>
        e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
        && (constraint is null || pg.ConstraintName == constraint);
}

/// <summary>
/// Runs a money operation with optimistic concurrency (ADR 0002): on a version conflict the
/// tracked state is discarded and the whole attempt runs again with fresh data. When every
/// attempt conflicts, the exception escapes and is answered with 409.
/// </summary>
public static class MoneyRetry
{
    public const int MaxAttempts = 10;

    public static async Task<T> ExecuteAsync<T>(MiniBankDbContext db, Func<CancellationToken, Task<T>> attempt, CancellationToken ct)
    {
        for (var i = 1; ; i++)
        {
            try
            {
                return await attempt(ct);
            }
            catch (DbUpdateConcurrencyException) when (i < MaxAttempts)
            {
                db.ChangeTracker.Clear();
                // Exponential backoff with full jitter, capped, so colliding requests spread out.
                var ceilingMs = Math.Min(200, 5 << i);
                await Task.Delay(Random.Shared.Next(1, ceilingMs), ct);
            }
        }
    }
}
