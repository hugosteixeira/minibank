using System.Net;
using Microsoft.EntityFrameworkCore;
using MiniBank.Domain;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public class FoundationTests(MiniBankFactory factory)
{
    [Fact]
    public async Task Health_reports_healthy_when_the_database_is_reachable()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Migrations_leave_no_pending_changes()
    {
        var pending = await factory.WithDbAsync(db => db.Database.GetPendingMigrationsAsync());

        Assert.Empty(pending);
    }

    [Fact]
    public async Task Database_rejects_a_negative_balance_even_if_code_tries()
    {
        var accountId = await factory.WithDbAsync(async db =>
        {
            var user = User.Create($"{Guid.NewGuid():N}@test.dev", "Test", "hash", DateTimeOffset.UtcNow);
            var account = Account.Open(user.Id, Random.Shared.Next(10_000_000, 99_999_999).ToString(), DateTimeOffset.UtcNow);
            db.AddRange(user, account);
            await db.SaveChangesAsync();
            return account.Id;
        });

        var update = factory.WithDbAsync(db =>
            db.Accounts.Where(a => a.Id == accountId).ExecuteUpdateAsync(s => s.SetProperty(a => a.BalanceCents, -1)));

        var error = await Assert.ThrowsAnyAsync<Exception>(() => update);
        Assert.Contains("ck_accounts_balance_non_negative", error.ToString());
    }

    [Fact]
    public async Task Stale_account_update_is_rejected_by_optimistic_concurrency()
    {
        var accountId = await factory.WithDbAsync(async db =>
        {
            var user = User.Create($"{Guid.NewGuid():N}@test.dev", "Test", "hash", DateTimeOffset.UtcNow);
            var account = Account.Open(user.Id, Random.Shared.Next(10_000_000, 99_999_999).ToString(), DateTimeOffset.UtcNow);
            db.AddRange(user, account);
            await db.SaveChangesAsync();
            return account.Id;
        });

        await factory.WithDbAsync(async first =>
        {
            var stale = await first.Accounts.SingleAsync(a => a.Id == accountId);

            // Another request changes the same row in between.
            await factory.WithDbAsync(async second =>
            {
                var fresh = await second.Accounts.SingleAsync(a => a.Id == accountId);
                second.Add(fresh.Deposit(100, DateTimeOffset.UtcNow));
                return await second.SaveChangesAsync();
            });

            first.Add(stale.Deposit(50, DateTimeOffset.UtcNow));
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => first.SaveChangesAsync());
            return 0;
        });

        // Only the winning deposit persisted: no balance change and no ledger row from the loser.
        var (balance, ledger) = await factory.WithDbAsync(async db => (
            (await db.Accounts.SingleAsync(a => a.Id == accountId)).BalanceCents,
            await db.LedgerEntries.Where(e => e.AccountId == accountId).Select(e => e.AmountCents).ToListAsync()));
        Assert.Equal(100, balance);
        Assert.Equal([100L], ledger);
    }
}
