using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace MiniBank.IntegrationTests;

public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record AccountResponse(Guid Id, string Number, long BalanceCents, string OwnerName);

public sealed record EntryResponse(
    Guid Id, string Type, long AmountCents, long BalanceAfterCents, string Description, DateTimeOffset CreatedAt);

public sealed record MoneyResponse(long BalanceCents, EntryResponse Entry);

public sealed record StatementResponse(IReadOnlyList<EntryResponse> Items, int Page, int PageSize, int TotalCount);

public static class ApiClient
{
    public const string Password = "correct-horse-battery";

    public static string NewEmail() => $"{Guid.NewGuid():N}@test.dev";

    public static Task<HttpResponseMessage> RegisterAsync(HttpClient c, string email, string name = "Test User", string password = Password) =>
        c.PostAsJsonAsync("/auth/register", new { email, name, password });

    public static Task<HttpResponseMessage> LoginAsync(HttpClient c, string email, string password = Password) =>
        c.PostAsJsonAsync("/auth/login", new { email, password });

    public static async Task<HttpClient> RegisterAndLoginAsync(MiniBankFactory f, string? name = null)
    {
        var client = f.CreateClient();
        var email = NewEmail();
        (await RegisterAsync(client, email, name ?? "Test User")).EnsureSuccessStatusCode();
        var login = await (await LoginAsync(client, email)).Content.ReadFromJsonAsync<LoginResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.AccessToken);
        return client;
    }

    public static async Task<HttpClient> NewCustomerWithAccountAsync(MiniBankFactory f, long initialDepositCents = 0)
    {
        var client = await RegisterAndLoginAsync(f);
        (await client.PostAsync("/accounts", null)).EnsureSuccessStatusCode();
        if (initialDepositCents > 0)
            (await Deposit(client, initialDepositCents)).EnsureSuccessStatusCode();
        return client;
    }

    public static Task<HttpResponseMessage> Deposit(HttpClient c, long amountCents) =>
        c.PostAsJsonAsync("/accounts/me/deposits", new { amountCents });

    public static Task<HttpResponseMessage> Withdraw(HttpClient c, long amountCents) =>
        c.PostAsJsonAsync("/accounts/me/withdrawals", new { amountCents });

    public static async Task<AccountResponse> GetAccountAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<AccountResponse>("/accounts/me"))!;

    /// <summary>The <c>code</c> extension of a problem-details body, or null.</summary>
    public static async Task<string?> ReadCodeAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return doc.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;
    }

    public static async Task AssertLedgerConsistentAsync(MiniBankFactory f, Guid accountId)
    {
        var (balance, sum) = await f.WithDbAsync(async db => (
            (await db.Accounts.SingleAsync(a => a.Id == accountId)).BalanceCents,
            await db.LedgerEntries.Where(e => e.AccountId == accountId).SumAsync(e => e.AmountCents)));
        Assert.Equal(sum, balance);
    }
}
