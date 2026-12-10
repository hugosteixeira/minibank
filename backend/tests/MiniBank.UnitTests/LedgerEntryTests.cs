using MiniBank.Domain;

namespace MiniBank.UnitTests;

public sealed class LedgerEntryTests
{
    [Theory]
    [InlineData(LedgerEntryType.TransferIn, 100L, 400L)]
    [InlineData(LedgerEntryType.TransferOut, -100L, 200L)]
    public void Transfer_entry_records_the_signed_amount_and_operation_details(
        LedgerEntryType type, long signedAmountCents, long balanceAfterCents)
    {
        var now = DateTimeOffset.UnixEpoch;
        var account = Account.Open(Guid.NewGuid(), "12345", now);
        var deposit = account.Deposit(300, now);
        var transferId = Guid.NewGuid();
        var transferTime = now.AddMinutes(1);
        const string description = "Account transfer";

        var entry = type == LedgerEntryType.TransferIn
            ? account.Credit(signedAmountCents, type, description, transferTime, transferId)
            : account.Debit(-signedAmountCents, type, description, transferTime, transferId);

        Assert.NotEqual(Guid.Empty, entry.Id);
        Assert.Equal(account.Id, entry.AccountId);
        Assert.Equal(type, entry.Type);
        Assert.Equal(signedAmountCents, entry.AmountCents);
        Assert.Equal(balanceAfterCents, entry.BalanceAfterCents);
        Assert.Equal(balanceAfterCents, account.BalanceCents);
        Assert.Equal(description, entry.Description);
        Assert.Equal(transferId, entry.TransferId);
        Assert.Equal(transferTime, entry.CreatedAt);
        AccountTests.AssertLedgerConsistent(account, deposit, entry);
    }
}
