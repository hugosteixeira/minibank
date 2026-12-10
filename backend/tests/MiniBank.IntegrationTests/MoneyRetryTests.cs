using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniBank.Api.Data;
using MiniBank.Domain;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public class MoneyRetryTests(MiniBankFactory factory)
{
    [Fact]
    public async Task Gives_up_with_a_concurrency_exception_when_every_attempt_conflicts_and_writes_nothing()
    {
        var accountId = await factory.WithDbAsync(async db =>
        {
            var user = User.Create($"{Guid.NewGuid():N}@test.dev", "Test", "hash", DateTimeOffset.UtcNow);
            var account = Account.Open(user.Id, Random.Shared.Next(10_000_000, 99_999_999).ToString(), DateTimeOffset.UtcNow);
            db.AddRange(user, account);
            await db.SaveChangesAsync();
            return account.Id;
        });

        var attempts = 0;
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MiniBankDbContext>();

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => MoneyRetry.ExecuteAsync(db, async ct =>
        {
            attempts++;
            var account = await db.Accounts.SingleAsync(a => a.Id == accountId, ct);
            // A competing request bumps xmin after we read, so this attempt always loses.
            await factory.WithDbAsync(other => other.Accounts.Where(a => a.Id == accountId)
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.BalanceCents, a => a.BalanceCents), ct));
            db.LedgerEntries.Add(account.Deposit(100, DateTimeOffset.UtcNow));
            return await db.SaveChangesAsync(ct);
        }, CancellationToken.None));

        Assert.Equal(MoneyRetry.MaxAttempts, attempts);
        var (balance, entries) = await factory.WithDbAsync(async check => (
            (await check.Accounts.SingleAsync(a => a.Id == accountId)).BalanceCents,
            await check.LedgerEntries.CountAsync(e => e.AccountId == accountId)));
        Assert.Equal(0, balance);
        Assert.Equal(0, entries);
    }
}
