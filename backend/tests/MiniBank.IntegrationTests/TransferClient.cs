using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;

namespace MiniBank.IntegrationTests;

internal sealed record TransferResponse(Guid TransferId, long BalanceCents, EntryResponse Entry);

internal static class TransferClient
{
    public static Task<HttpResponseMessage> Transfer(
        HttpClient client, string toAccountNumber, long amountCents, string? description = null, string? key = null) =>
        PostAsync(client, "transfers", new { toAccountNumber, amountCents, description }, key);

    public static Task<HttpResponseMessage> Deposit(HttpClient client, long amountCents, string key) =>
        PostAsync(client, "deposits", new { amountCents }, key);

    public static Task<HttpResponseMessage> Withdraw(HttpClient client, long amountCents, string key) =>
        PostAsync(client, "withdrawals", new { amountCents }, key);

    public static async Task AssertAccountAsync(
        MiniBankFactory factory, AccountResponse account, long expectedBalance, int expectedEntryCount)
    {
        var (balance, entryCount) = await factory.WithDbAsync(async db => (
            (await db.Accounts.SingleAsync(a => a.Id == account.Id)).BalanceCents,
            await db.LedgerEntries.CountAsync(e => e.AccountId == account.Id)));

        Assert.Equal(expectedBalance, balance);
        Assert.Equal(expectedEntryCount, entryCount);
        await ApiClient.AssertLedgerConsistentAsync(factory, account.Id);
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string operation, object body, string? key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/accounts/me/{operation}")
        {
            Content = JsonContent.Create(body)
        };
        if (key is not null)
            Assert.True(request.Headers.TryAddWithoutValidation("Idempotency-Key", key));
        return await client.SendAsync(request);
    }
}
