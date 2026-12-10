using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MiniBank.Api.Data;
using MiniBank.Api.Idempotency;
using static MiniBank.IntegrationTests.ApiClient;
using static MiniBank.IntegrationTests.TransferClient;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public sealed class IdempotencyTests(MiniBankFactory factory)
{
    private const string ReplayHeader = "Idempotent-Replayed";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Concurrent_requests_with_the_same_key_commit_once_and_replay_identical_responses(bool transfer)
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var key = Guid.NewGuid().ToString("N");

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => transfer
            ? TransferClient.Transfer(sender, to.Number, 100, key: key)
            : TransferClient.Deposit(sender, 100, key)));

        try
        {
            var original = Assert.Single(responses, response => !response.Headers.Contains(ReplayHeader));
            Assert.Equal(transfer ? HttpStatusCode.Created : HttpStatusCode.OK, original.StatusCode);
            var originalBody = await ReadBodyAsync(original);
            foreach (var response in responses.Where(response => response != original))
                await AssertReplayAsync(response, original.StatusCode, originalBody);

            await AssertAccountAsync(factory, from, transfer ? 400 : 600, 2);
            await AssertAccountAsync(factory, to, transfer ? 100 : 0, transfer ? 1 : 0);
            Assert.Equal(transfer ? 500L : 600L, (await GetAccountAsync(sender)).BalanceCents
                + (await GetAccountAsync(receiver)).BalanceCents);
            var transferCount = await factory.WithDbAsync(db => db.Transfers.CountAsync(t => t.FromAccountId == from.Id));
            Assert.Equal(transfer ? 1 : 0, transferCount);
            Assert.Equal(transfer ? 1 : 0, await factory.WithDbAsync(db => db.OutboxMessages.CountAsync(m => m.Payload.Contains(from.Id.ToString()))));
            await AssertStoredResponseAsync(key, original.StatusCode, originalBody);
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }
    }

    [Fact]
    public async Task Replay_returns_the_original_withdrawal_response_after_the_balance_changes()
    {
        using var client = await NewCustomerWithAccountAsync(factory, 500);
        var account = await GetAccountAsync(client);
        var key = Guid.NewGuid().ToString("N");
        using var original = await TransferClient.Withdraw(client, 100, key);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);
        var originalBody = await ReadBodyAsync(original);
        using var interveningDeposit = await ApiClient.Deposit(client, 50);
        Assert.Equal(HttpStatusCode.OK, interveningDeposit.StatusCode);

        using var replay = await TransferClient.Withdraw(client, 100, key);

        Assert.Equal(400L, originalBody.GetProperty("balanceCents").GetInt64());
        await AssertReplayAsync(replay, original.StatusCode, originalBody);
        await AssertStoredResponseAsync(key, original.StatusCode, originalBody);
        await AssertAccountAsync(factory, account, 450, 3);
    }

    [Fact]
    public async Task Same_key_with_a_different_body_is_rejected_without_moving_money()
    {
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);
        var key = Guid.NewGuid().ToString("N");
        using var original = await TransferClient.Deposit(client, 100, key);
        Assert.Equal(HttpStatusCode.OK, original.StatusCode);

        using var mismatch = await TransferClient.Deposit(client, 200, key);

        Assert.Equal(422, (int)mismatch.StatusCode);
        Assert.Equal("idempotency_key_reused", await ReadCodeAsync(mismatch));
        await AssertStoredResponseAsync(key, original.StatusCode, await ReadBodyAsync(original));
        await AssertAccountAsync(factory, account, 100, 1);
    }

    [Fact]
    public async Task Two_users_can_use_the_same_key_for_independent_requests()
    {
        using var first = await NewCustomerWithAccountAsync(factory);
        using var second = await NewCustomerWithAccountAsync(factory);
        var firstAccount = await GetAccountAsync(first);
        var secondAccount = await GetAccountAsync(second);
        var key = Guid.NewGuid().ToString("N");

        using var firstResponse = await TransferClient.Deposit(first, 100, key);
        using var secondResponse = await TransferClient.Deposit(second, 200, key);

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.False(firstResponse.Headers.Contains(ReplayHeader));
        Assert.False(secondResponse.Headers.Contains(ReplayHeader));
        Assert.Equal(100L, (await ReadBodyAsync(firstResponse)).GetProperty("balanceCents").GetInt64());
        Assert.Equal(200L, (await ReadBodyAsync(secondResponse)).GetProperty("balanceCents").GetInt64());
        var ownerIds = await factory.WithDbAsync(db => db.Accounts
            .Where(a => a.Id == firstAccount.Id || a.Id == secondAccount.Id)
            .Select(a => a.UserId).OrderBy(id => id).ToListAsync());
        var recordOwnerIds = await factory.WithDbAsync(db => db.IdempotencyRecords
            .Where(r => r.Key == key).Select(r => r.UserId).OrderBy(id => id).ToListAsync());
        Assert.Equal(ownerIds, recordOwnerIds);
        await AssertAccountAsync(factory, firstAccount, 100, 1);
        await AssertAccountAsync(factory, secondAccount, 200, 1);
    }

    [Fact]
    public async Task Insufficient_funds_leaves_the_key_available_for_the_same_transfer_after_a_deposit()
    {
        using var sender = await NewCustomerWithAccountAsync(factory);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var key = Guid.NewGuid().ToString("N");

        using var failed = await TransferClient.Transfer(sender, to.Number, 100, key: key);

        Assert.Equal(422, (int)failed.StatusCode);
        Assert.Equal("insufficient_funds", await ReadCodeAsync(failed));
        Assert.Equal(0, await CountRecordsAsync(key));
        await AssertAccountAsync(factory, from, 0, 0);
        await AssertAccountAsync(factory, to, 0, 0);

        using var deposit = await ApiClient.Deposit(sender, 100);
        Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
        using var succeeded = await TransferClient.Transfer(sender, to.Number, 100, key: key);

        Assert.Equal(HttpStatusCode.Created, succeeded.StatusCode);
        Assert.False(succeeded.Headers.Contains(ReplayHeader));
        await AssertStoredResponseAsync(key, succeeded.StatusCode, await ReadBodyAsync(succeeded));
        await AssertAccountAsync(factory, from, 0, 2);
        await AssertAccountAsync(factory, to, 100, 1);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("cafÃ©")]
    // No "" case: HttpClient and TestServer both drop a header with an empty value, so it cannot be sent here.
    // The filter rejects an empty value (Length is 0) if a real client sends one.
    [InlineData(null)]
    public async Task Invalid_key_returns_400_without_writes(string? invalidKey)
    {
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);
        var key = invalidKey ?? new string('x', 101);

        using var response = await TransferClient.Deposit(client, 100, key);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, await CountRecordsAsync(key));
        await AssertAccountAsync(factory, account, 0, 0);
    }

    [Fact]
    public async Task Repeating_a_request_without_a_key_moves_money_twice()
    {
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);

        using var first = await ApiClient.Deposit(client, 100);
        using var second = await ApiClient.Deposit(client, 100);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.False(first.Headers.Contains(ReplayHeader));
        Assert.False(second.Headers.Contains(ReplayHeader));
        Assert.Equal(100L, (await ReadBodyAsync(first)).GetProperty("balanceCents").GetInt64());
        Assert.Equal(200L, (await ReadBodyAsync(second)).GetProperty("balanceCents").GetInt64());
        await AssertAccountAsync(factory, account, 200, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_failed_database_save_rolls_back_both_the_money_change_and_the_key(bool rejectLedgerEntry)
    {
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);
        var key = Guid.NewGuid().ToString("N");
        // These literals come from a database GUID and a generated hex key.
        var table = rejectLedgerEntry ? "ledger_entries" : "idempotency_records";
        var predicate = rejectLedgerEntry ? $"account_id <> '{account.Id:D}'" : $"key <> '{key}'";
        const string constraint = "ck_test_reject_idempotent_save";
        var addConstraint = $"ALTER TABLE {table} ADD CONSTRAINT {constraint} CHECK ({predicate})";
        var dropConstraint = $"ALTER TABLE {table} DROP CONSTRAINT {constraint}";
        await factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(addConstraint));

        try
        {
            using var failed = await TransferClient.Deposit(client, 100, key);

            Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
            Assert.Equal(0, await CountRecordsAsync(key));
            await AssertAccountAsync(factory, account, 0, 0);
        }
        finally
        {
            await factory.WithDbAsync(db => db.Database.ExecuteSqlRawAsync(dropConstraint));
        }

        using var succeeded = await TransferClient.Deposit(client, 100, key);

        Assert.Equal(HttpStatusCode.OK, succeeded.StatusCode);
        Assert.False(succeeded.Headers.Contains(ReplayHeader));
        await AssertStoredResponseAsync(key, succeeded.StatusCode, await ReadBodyAsync(succeeded));
        await AssertAccountAsync(factory, account, 100, 1);
    }

    [Fact]
    public async Task Duplicates_that_would_overdraw_after_the_winner_still_replay_it()
    {
        // Each duplicate alone would be valid, but after the winner the balance is 0: a duplicate that reads the
        // account after the winner committed must replay the 200, never answer 422 insufficient_funds.
        using var client = await NewCustomerWithAccountAsync(factory, 100);
        var account = await GetAccountAsync(client);
        var key = Guid.NewGuid().ToString("N");

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => TransferClient.Withdraw(client, 100, key)));
        try
        {
            var bodies = await Task.WhenAll(responses.Select(r => r.Content.ReadAsStringAsync()));
            Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
            Assert.Single(bodies.Distinct());
            await AssertAccountAsync(factory, account, 0, 2);
        }
        finally
        {
            foreach (var response in responses) response.Dispose();
        }
    }

    [Fact]
    public async Task A_key_reused_on_another_endpoint_with_the_same_body_is_rejected()
    {
        // Same body {"amountCents":100}: only the path in the hash tells these requests apart.
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);
        var key = Guid.NewGuid().ToString("N");
        using var deposit = await TransferClient.Deposit(client, 100, key);
        Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);

        using var withdrawal = await TransferClient.Withdraw(client, 100, key);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, withdrawal.StatusCode);
        Assert.Equal("idempotency_key_reused", await ReadCodeAsync(withdrawal));
        await AssertAccountAsync(factory, account, 100, 1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Losing_the_race_on_the_key_primary_key_rolls_back_and_replays_or_rejects(bool sameRequest)
    {
        // A duplicate usually loses on the account xmin first, so the unique-violation path is forced here:
        // the "winner" record is committed by another context between Stage and SaveAsync.
        using var client = await NewCustomerWithAccountAsync(factory);
        var account = await GetAccountAsync(client);
        var userId = await factory.WithDbAsync(db => db.Accounts.Where(a => a.Id == account.Id).Select(a => a.UserId).SingleAsync());
        var key = Guid.NewGuid().ToString("N");
        const string winnerBody = "{\"winner\":true}";

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MiniBankDbContext>();
        var idem = scope.ServiceProvider.GetRequiredService<IdempotencyContext>();
        idem.Begin(userId, key, "HASH");

        var tracked = await db.Accounts.SingleAsync(a => a.Id == account.Id);
        db.LedgerEntries.Add(tracked.Deposit(100, DateTimeOffset.UtcNow));
        var staged = idem.Stage(db, 200, new { loser = true });
        await factory.WithDbAsync(other =>
        {
            other.IdempotencyRecords.Add(new IdempotencyRecord
            {
                UserId = userId, Key = key, RequestHash = sameRequest ? "HASH" : "OTHER",
                StatusCode = 200, ResponseBody = winnerBody, CreatedAt = DateTimeOffset.UtcNow,
            });
            return other.SaveChangesAsync();
        });

        var result = await idem.SaveAsync(db, staged, CancellationToken.None);

        if (sameRequest)
        {
            var http = new DefaultHttpContext();
            http.Response.Body = new MemoryStream();
            await result.ExecuteAsync(http);
            http.Response.Body.Position = 0;
            Assert.Equal(200, http.Response.StatusCode);
            Assert.Equal("true", http.Response.Headers[ReplayHeader].ToString());
            Assert.Equal(winnerBody, await new StreamReader(http.Response.Body).ReadToEndAsync());
        }
        else
        {
            Assert.Equal(422, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        await AssertAccountAsync(factory, account, 0, 0); // the loser's deposit rolled back
    }

    private Task<int> CountRecordsAsync(string key) =>
        factory.WithDbAsync(db => db.IdempotencyRecords.CountAsync(r => r.Key == key));

    private async Task AssertStoredResponseAsync(string key, HttpStatusCode status, JsonElement body)
    {
        var record = await factory.WithDbAsync(db => db.IdempotencyRecords.SingleAsync(r => r.Key == key));
        Assert.Equal((int)status, record.StatusCode);
        Assert.Equal(body.GetRawText(), record.ResponseBody); // byte-identical, not just equivalent JSON
    }

    private static async Task AssertReplayAsync(HttpResponseMessage response, HttpStatusCode status, JsonElement body)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("true", Assert.Single(response.Headers.GetValues(ReplayHeader)));
        Assert.Equal(body.GetRawText(), await response.Content.ReadAsStringAsync());
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpResponseMessage response) =>
        JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
}
