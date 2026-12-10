using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MiniBank.Domain;
using static MiniBank.IntegrationTests.ApiClient;

namespace MiniBank.IntegrationTests;

[Collection(MiniBankCollection.Name)]
public class AccountsTests(MiniBankFactory factory)
{
    private static long Max => Money.MaxAmountCents;

    // ---- open account ----

    [Fact]
    public async Task Get_account_gives_404_before_opening_one()
    {
        var client = await RegisterAndLoginAsync(factory);

        var response = await client.GetAsync("/accounts/me");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Open_account_gives_201_with_an_8_digit_number_and_zero_balance()
    {
        var client = await RegisterAndLoginAsync(factory, "Maria Silva");

        var response = await client.PostAsync("/accounts", null);
        var body = await response.Content.ReadFromJsonAsync<AccountResponse>();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Matches(new Regex(@"^\d{8}$"), body!.Number);
        Assert.Equal(0, body.BalanceCents);
        Assert.Equal("Maria Silva", body.OwnerName);
        Assert.Equal(body, await GetAccountAsync(client));
    }

    [Fact]
    public async Task Open_account_twice_gives_409_on_the_second()
    {
        var client = await RegisterAndLoginAsync(factory);
        await client.PostAsync("/accounts", null);

        var second = await client.PostAsync("/accounts", null);

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Open_account_at_once_lets_exactly_one_win()
    {
        var client = await RegisterAndLoginAsync(factory);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => client.PostAsync("/accounts", null)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task Account_numbers_are_unique_across_customers()
    {
        var clients = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => NewCustomerWithAccountAsync(factory)));

        var numbers = await Task.WhenAll(clients.Select(async c => (await GetAccountAsync(c)).Number));

        Assert.Equal(10, numbers.Distinct().Count());
    }

    // ---- deposit / withdraw ----

    [Fact]
    public async Task Deposit_then_withdraw_updates_the_balance_and_matches_the_ledger()
    {
        var client = await NewCustomerWithAccountAsync(factory);

        var deposit = await Deposit(client, 1_000);
        var withdraw = await Withdraw(client, 400);
        var depositBody = await deposit.Content.ReadFromJsonAsync<MoneyResponse>();
        var withdrawBody = await withdraw.Content.ReadFromJsonAsync<MoneyResponse>();
        var account = await GetAccountAsync(client);

        Assert.Equal(HttpStatusCode.OK, deposit.StatusCode);
        Assert.Equal(HttpStatusCode.OK, withdraw.StatusCode);
        Assert.Equal(1_000, depositBody!.BalanceCents);
        Assert.Equal("Deposit", depositBody.Entry.Type);
        Assert.Equal(1_000, depositBody.Entry.AmountCents);
        Assert.Equal(1_000, depositBody.Entry.BalanceAfterCents);
        Assert.Equal(600, withdrawBody!.BalanceCents);
        Assert.Equal("Withdrawal", withdrawBody.Entry.Type);
        Assert.Equal(-400, withdrawBody.Entry.AmountCents);
        Assert.Equal(600, withdrawBody.Entry.BalanceAfterCents);
        Assert.Equal(600, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Deposit_and_withdraw_give_404_when_the_caller_has_no_account()
    {
        var client = await RegisterAndLoginAsync(factory);

        var deposit = await Deposit(client, 100);
        var withdraw = await Withdraw(client, 100);

        Assert.Equal(HttpStatusCode.NotFound, deposit.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, withdraw.StatusCode);
    }

    [Fact]
    public async Task Deposit_accepts_an_idempotency_key_header()
    {
        var client = await NewCustomerWithAccountAsync(factory);
        var request = new HttpRequestMessage(HttpMethod.Post, "/accounts/me/deposits")
        {
            Content = JsonContent.Create(new { amountCents = 100 }),
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Withdraw_above_the_balance_gives_422_insufficient_funds_and_writes_no_entry()
    {
        var client = await NewCustomerWithAccountAsync(factory, 500);

        var response = await Withdraw(client, 501);
        var account = await GetAccountAsync(client);
        var entries = await factory.WithDbAsync(db => db.LedgerEntries.CountAsync(e => e.AccountId == account.Id));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("insufficient_funds", await ReadCodeAsync(response));
        Assert.Equal(500, account.BalanceCents);
        Assert.Equal(1, entries);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Withdraw_exactly_the_balance_leaves_zero()
    {
        var client = await NewCustomerWithAccountAsync(factory, 750);

        var response = await Withdraw(client, 750);
        var account = await GetAccountAsync(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(0, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-100)]
    [InlineData(100_000_001)] // Money.MaxAmountCents + 1
    public async Task Deposit_and_withdraw_give_422_invalid_amount_outside_the_range(long amount)
    {
        var client = await NewCustomerWithAccountAsync(factory, 1_000);

        var deposit = await Deposit(client, amount);
        var withdraw = await Withdraw(client, amount);
        var account = await GetAccountAsync(client);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, deposit.StatusCode);
        Assert.Equal("invalid_amount", await ReadCodeAsync(deposit));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, withdraw.StatusCode);
        Assert.Equal("invalid_amount", await ReadCodeAsync(withdraw));
        Assert.Equal(1_000, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Deposit_accepts_1_and_the_maximum_amount()
    {
        var client = await NewCustomerWithAccountAsync(factory);

        var one = await Deposit(client, 1);
        var max = await Deposit(client, Max);
        var account = await GetAccountAsync(client);

        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Equal(HttpStatusCode.OK, max.StatusCode);
        Assert.Equal(Max + 1, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Withdraw_accepts_1_and_the_maximum_amount()
    {
        var client = await NewCustomerWithAccountAsync(factory);
        await Deposit(client, Max);
        await Deposit(client, Max);

        var one = await Withdraw(client, 1);
        var max = await Withdraw(client, Max);
        var account = await GetAccountAsync(client);

        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Equal(HttpStatusCode.OK, max.StatusCode);
        Assert.Equal(Max - 1, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    // ---- concurrency ----

    [Fact]
    public async Task Twenty_parallel_deposits_of_100_leave_exactly_2000()
    {
        var client = await NewCustomerWithAccountAsync(factory);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Deposit(client, 100)));
        var account = await GetAccountAsync(client);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Equal(2_000, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Parallel_withdrawals_never_leave_a_negative_balance()
    {
        var client = await NewCustomerWithAccountAsync(factory, 1_000);

        var responses = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Withdraw(client, 100)));
        var account = await GetAccountAsync(client);

        Assert.All(responses, r => Assert.Contains(r.StatusCode,
            new[] { HttpStatusCode.OK, HttpStatusCode.UnprocessableEntity, HttpStatusCode.Conflict }));
        foreach (var r in responses.Where(r => r.StatusCode != HttpStatusCode.OK))
            Assert.Contains(await ReadCodeAsync(r), new[] { "insufficient_funds", "concurrency_conflict" });
        var succeeded = responses.Count(r => r.StatusCode == HttpStatusCode.OK);
        Assert.InRange(succeeded, 1, 10);
        Assert.True(account.BalanceCents >= 0);
        Assert.Equal(1_000 - succeeded * 100L, account.BalanceCents);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    [Fact]
    public async Task Parallel_deposits_and_withdrawals_keep_balance_equal_to_the_ledger()
    {
        var client = await NewCustomerWithAccountAsync(factory, 5_000);

        var responses = await Task.WhenAll(Enumerable.Range(0, 40)
            .Select(i => i % 2 == 0 ? Deposit(client, 50) : Withdraw(client, 30)));
        var account = await GetAccountAsync(client);

        Assert.All(responses, r => Assert.Contains(r.StatusCode,
            new[] { HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.True(account.BalanceCents >= 0);
        await AssertLedgerConsistentAsync(factory, account.Id);
    }

    // ---- statement ----

    [Fact]
    public async Task Statement_of_an_account_without_entries_is_empty()
    {
        var client = await NewCustomerWithAccountAsync(factory);

        var response = await client.GetAsync("/accounts/me/statement");
        var body = await response.Content.ReadFromJsonAsync<StatementResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(body!.Items);
        Assert.Equal(0, body.TotalCount);
        Assert.Equal(1, body.Page);
        Assert.Equal(20, body.PageSize);
    }

    [Fact]
    public async Task Statement_lists_entries_newest_first_with_balance_after()
    {
        var client = await NewCustomerWithAccountAsync(factory);
        await Deposit(client, 100);
        await Deposit(client, 200);
        await Withdraw(client, 50);

        var body = await client.GetFromJsonAsync<StatementResponse>("/accounts/me/statement");

        Assert.Equal(3, body!.TotalCount);
        Assert.Equal(["Withdrawal", "Deposit", "Deposit"], body.Items.Select(i => i.Type));
        Assert.Equal([-50L, 200, 100], body.Items.Select(i => i.AmountCents));
        Assert.Equal([250L, 300, 100], body.Items.Select(i => i.BalanceAfterCents));
        Assert.True(body.Items.Zip(body.Items.Skip(1), (a, b) => a.CreatedAt >= b.CreatedAt).All(x => x));
    }

    [Fact]
    public async Task Statement_paginates_without_overlap_and_covers_every_entry()
    {
        var client = await NewCustomerWithAccountAsync(factory);
        for (var i = 1; i <= 5; i++) await Deposit(client, i * 10);

        var p1 = await client.GetFromJsonAsync<StatementResponse>("/accounts/me/statement?page=1&pageSize=2");
        var p2 = await client.GetFromJsonAsync<StatementResponse>("/accounts/me/statement?page=2&pageSize=2");
        var p3 = await client.GetFromJsonAsync<StatementResponse>("/accounts/me/statement?page=3&pageSize=2");

        Assert.Equal([2, 2, 1], new[] { p1!.Items.Count, p2!.Items.Count, p3!.Items.Count });
        Assert.All(new[] { p1, p2, p3 }, p => Assert.Equal(5, p.TotalCount));
        Assert.Equal(2, p2.Page);
        Assert.Equal(2, p2.PageSize);
        var amounts = p1.Items.Concat(p2.Items).Concat(p3.Items).Select(i => i.AmountCents).ToList();
        Assert.Equal([50L, 40, 30, 20, 10], amounts);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(int.MaxValue)] // (page - 1) * pageSize would overflow an int
    public async Task Statement_page_past_the_end_returns_empty_items(int page)
    {
        var client = await NewCustomerWithAccountAsync(factory, 100);

        var response = await client.GetAsync($"/accounts/me/statement?page={page}&pageSize=100");
        var body = await response.Content.ReadFromJsonAsync<StatementResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(body!.Items);
        Assert.Equal(1, body.TotalCount);
    }

    [Fact]
    public async Task Statement_accepts_page_size_100()
    {
        var client = await NewCustomerWithAccountAsync(factory, 100);

        var response = await client.GetAsync("/accounts/me/statement?pageSize=100");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("page=0")]
    [InlineData("page=-1")]
    [InlineData("pageSize=0")]
    [InlineData("pageSize=-5")]
    [InlineData("pageSize=101")]
    public async Task Statement_gives_400_for_an_invalid_page_or_page_size(string query)
    {
        var client = await NewCustomerWithAccountAsync(factory);

        var response = await client.GetAsync($"/accounts/me/statement?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Statement_gives_404_when_the_caller_has_no_account()
    {
        var client = await RegisterAndLoginAsync(factory);

        var response = await client.GetAsync("/accounts/me/statement");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- isolation ----

    [Fact]
    public async Task Each_user_only_sees_their_own_balance_and_entries()
    {
        var a = await NewCustomerWithAccountAsync(factory, 1_000);
        var b = await NewCustomerWithAccountAsync(factory, 250);
        await Withdraw(b, 50);

        var accountA = await GetAccountAsync(a);
        var accountB = await GetAccountAsync(b);
        var statementA = await a.GetFromJsonAsync<StatementResponse>("/accounts/me/statement");
        var statementB = await b.GetFromJsonAsync<StatementResponse>("/accounts/me/statement");

        Assert.NotEqual(accountA.Id, accountB.Id);
        Assert.Equal(1_000, accountA.BalanceCents);
        Assert.Equal(200, accountB.BalanceCents);
        Assert.Equal([1_000L], statementA!.Items.Select(i => i.AmountCents));
        Assert.Equal([-50L, 250], statementB!.Items.Select(i => i.AmountCents));
    }

    [Fact]
    public async Task A_deposit_by_one_user_never_changes_another_users_balance()
    {
        var a = await NewCustomerWithAccountAsync(factory, 100);
        var b = await NewCustomerWithAccountAsync(factory, 100);

        await Deposit(a, 900);

        Assert.Equal(1_000, (await GetAccountAsync(a)).BalanceCents);
        Assert.Equal(100, (await GetAccountAsync(b)).BalanceCents);
    }
}
