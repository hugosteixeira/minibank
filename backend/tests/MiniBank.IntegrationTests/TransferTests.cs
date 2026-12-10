using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using MiniBank.Domain;
using static MiniBank.IntegrationTests.ApiClient;
using static MiniBank.IntegrationTests.TransferClient;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public sealed class TransferTests(MiniBankFactory factory)
{
    private const int RequestCount = 20;

    [Theory]
    [InlineData(4)]
    [InlineData(100)]
    public async Task Transfer_creates_a_row_and_two_matching_ledger_entries(int descriptionLength)
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory, 80);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var description = new string('x', descriptionLength);

        using var response = await TransferClient.Transfer(sender, to.Number, 120, description);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = Assert.IsType<TransferResponse>(await response.Content.ReadFromJsonAsync<TransferResponse>());
        Assert.NotEqual(Guid.Empty, body.TransferId);
        Assert.Equal(380L, body.BalanceCents);
        Assert.Equal("TransferOut", body.Entry.Type);
        Assert.Equal(-120L, body.Entry.AmountCents);
        Assert.Equal(380L, body.Entry.BalanceAfterCents);
        Assert.Equal($"Transfer to {to.Number}: {description}", body.Entry.Description);
        var (row, entries) = await factory.WithDbAsync(async db => (
            await db.Transfers.SingleAsync(t => t.FromAccountId == from.Id),
            await db.LedgerEntries.Where(e => e.TransferId == body.TransferId).ToListAsync()));
        Assert.Equal(body.TransferId, row.Id);
        Assert.Equal(to.Id, row.ToAccountId);
        Assert.Equal(120L, row.AmountCents);
        Assert.Equal(description, row.Description);
        Assert.Equal(2, entries.Count);
        var outgoing = Assert.Single(entries, e => e.AccountId == from.Id);
        var incoming = Assert.Single(entries, e => e.AccountId == to.Id);
        Assert.Equal(body.Entry.Id, outgoing.Id);
        Assert.Equal(LedgerEntryType.TransferOut, outgoing.Type);
        Assert.Equal(-120L, outgoing.AmountCents);
        Assert.Equal(380L, outgoing.BalanceAfterCents);
        Assert.Equal(body.Entry.Description, outgoing.Description);
        Assert.Equal(LedgerEntryType.TransferIn, incoming.Type);
        Assert.Equal(120L, incoming.AmountCents);
        Assert.Equal(200L, incoming.BalanceAfterCents);
        Assert.Equal($"Transfer from {from.Number}: {description}", incoming.Description);
        Assert.Equal(380L, (await GetAccountAsync(sender)).BalanceCents);
        Assert.Equal(200L, (await GetAccountAsync(receiver)).BalanceCents);
        await AssertAccountAsync(factory, from, 380, 2);
        await AssertAccountAsync(factory, to, 200, 2);
    }

    [Theory]
    [InlineData("unknown", 404, "destination_not_found")]
    [InlineData("own", 422, "same_account")]
    [InlineData("no account", 404, "account_not_found")]
    [InlineData("blank", 400, null)]
    public async Task Transfer_rejects_unusable_accounts_without_writes(string scenario, int status, string? code)
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        using var noAccount = await RegisterAndLoginAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var destination = scenario switch
        {
            "unknown" => $"missing-{Guid.NewGuid():N}",
            "own" => from.Number,
            "blank" => "  ",
            _ => to.Number
        };
        var before = await CountMoneyRowsAsync();

        using var response = await TransferClient.Transfer(scenario == "no account" ? noAccount : sender, destination, 100);

        Assert.Equal(status, (int)response.StatusCode);
        if (code is not null)
            Assert.Equal(code, await ReadCodeAsync(response));
        Assert.Equal(before, await CountMoneyRowsAsync());
        await AssertAccountAsync(factory, from, 500, 1);
        await AssertAccountAsync(factory, to, 0, 0);
    }

    [Theory]
    [InlineData(0L, 0, 422, "invalid_amount")]
    [InlineData(-1L, 0, 422, "invalid_amount")]
    [InlineData(Money.MaxAmountCents + 1, 0, 422, "invalid_amount")]
    [InlineData(501L, 0, 422, "insufficient_funds")]
    [InlineData(100L, 101, 400, null)]
    public async Task Transfer_rejects_invalid_amounts_insufficient_funds_and_overlong_descriptions_without_writes(
        long amountCents, int descriptionLength, int status, string? code)
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);
        var before = await CountMoneyRowsAsync();

        using var response = await TransferClient.Transfer(sender, to.Number, amountCents, new string('x', descriptionLength));

        Assert.Equal(status, (int)response.StatusCode);
        if (code is not null)
            Assert.Equal(code, await ReadCodeAsync(response));
        Assert.Equal(before, await CountMoneyRowsAsync());
        await AssertAccountAsync(factory, from, 500, 1);
        await AssertAccountAsync(factory, to, 0, 0);
    }

    [Fact]
    public async Task Concurrent_transfers_in_both_directions_conserve_money_and_match_the_ledger()
    {
        using var first = await NewCustomerWithAccountAsync(factory, 100);
        using var second = await NewCustomerWithAccountAsync(factory, 100);
        var from = await GetAccountAsync(first);
        var to = await GetAccountAsync(second);

        var responses = await Task.WhenAll(Enumerable.Range(0, RequestCount).Select(i => i % 2 == 0
            ? TransferClient.Transfer(first, to.Number, 40)
            : TransferClient.Transfer(second, from.Number, 40)));

        await AssertConcurrentOutcomesAsync(responses, [from.Id, to.Id]);
        await AssertConservedAsync([first, second], from.BalanceCents + to.BalanceCents);
    }

    [Fact]
    public async Task Concurrent_transfers_from_many_senders_into_one_receiver_conserve_money_and_match_the_ledger()
    {
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var destination = await GetAccountAsync(receiver);
        var senders = new List<HttpClient>();
        try
        {
            for (var i = 0; i < RequestCount; i++)
                senders.Add(await NewCustomerWithAccountAsync(factory, 100));

            var responses = await Task.WhenAll(senders.Select(sender =>
                TransferClient.Transfer(sender, destination.Number, 100)));

            await AssertConcurrentOutcomesAsync(responses, [destination.Id]);
            await AssertConservedAsync([.. senders, receiver], RequestCount * 100L);
        }
        finally
        {
            foreach (var sender in senders)
                sender.Dispose();
        }
    }

    [Fact]
    public async Task A_description_with_a_NUL_character_gives_400_and_writes_nothing()
    {
        using var sender = await NewCustomerWithAccountAsync(factory, 500);
        using var receiver = await NewCustomerWithAccountAsync(factory);
        var from = await GetAccountAsync(sender);
        var to = await GetAccountAsync(receiver);

        using var response = await TransferClient.Transfer(sender, to.Number, 100, "a\0b");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        await AssertAccountAsync(factory, from, 500, 1);
        await AssertAccountAsync(factory, to, 0, 0);
    }

    private Task<(int Accounts, int Entries, int Transfers)> CountMoneyRowsAsync() =>
        factory.WithDbAsync(async db => (
            await db.Accounts.CountAsync(), await db.LedgerEntries.CountAsync(), await db.Transfers.CountAsync()));

    /// <summary>
    /// Every 201 must be a committed transfer and every committed transfer a 201: a transfer that commits
    /// but answers 409, or answers 201 but rolls back, still conserves money, so totals alone miss it.
    /// </summary>
    private async Task AssertConcurrentOutcomesAsync(HttpResponseMessage[] responses, Guid[] accountIds)
    {
        var created = new HashSet<Guid>();
        try
        {
            Assert.Contains(responses, response => response.StatusCode == HttpStatusCode.Created);
            foreach (var response in responses)
            {
                switch ((int)response.StatusCode)
                {
                    case 201:
                        Assert.True(created.Add((await response.Content.ReadFromJsonAsync<TransferResponse>())!.TransferId));
                        break;
                    case 422:
                        Assert.Equal("insufficient_funds", await ReadCodeAsync(response));
                        break;
                    default:
                        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
                        Assert.Equal("concurrency_conflict", await ReadCodeAsync(response));
                        break;
                }
            }
        }
        finally
        {
            foreach (var response in responses)
                response.Dispose();
        }

        var committed = await factory.WithDbAsync(db => db.Transfers
            .Where(t => accountIds.Contains(t.FromAccountId) || accountIds.Contains(t.ToAccountId))
            .Select(t => t.Id).ToListAsync());
        Assert.True(created.SetEquals(committed), $"{created.Count} transfers answered 201, {committed.Count} committed.");
        var outEntries = await factory.WithDbAsync(db => db.LedgerEntries
            .CountAsync(e => e.Type == MiniBank.Domain.LedgerEntryType.TransferOut && e.TransferId != null && committed.Contains(e.TransferId.Value)));
        Assert.Equal(committed.Count, outEntries);
        // One TransferCompleted event per committed transfer: a retried attempt must not leave an extra row.
        var payloads = await factory.WithDbAsync(db => db.OutboxMessages
            .Where(m => m.Type == MiniBank.Api.Outbox.EventTypes.TransferCompleted).Select(m => m.Payload).ToListAsync());
        Assert.Equal(committed.Count, payloads.Count(p => accountIds.Any(id => p.Contains(id.ToString()))));
    }

    private async Task AssertConservedAsync(HttpClient[] clients, long expectedTotal)
    {
        var accounts = await Task.WhenAll(clients.Select(GetAccountAsync));
        Assert.Equal(expectedTotal, accounts.Sum(account => account.BalanceCents));
        foreach (var account in accounts)
        {
            Assert.True(account.BalanceCents >= 0);
            await AssertLedgerConsistentAsync(factory, account.Id);
        }
    }
}
