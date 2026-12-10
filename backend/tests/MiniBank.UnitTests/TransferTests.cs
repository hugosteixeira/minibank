using MiniBank.Domain;
using static MiniBank.UnitTests.AccountTests;

namespace MiniBank.UnitTests;

public sealed class TransferTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Transfer_moves_the_whole_balance_with_paired_signed_entries_and_conserves_money()
    {
        var (from, to) = OpenAccounts();
        var deposit = from.Deposit(300, Now);
        var existing = to.Deposit(80, Now);
        var totalBefore = from.BalanceCents + to.BalanceCents;

        var (transfer, outgoing, incoming) = Transfer.Execute(from, to, 300, null, Now);

        Assert.Equal(0L, from.BalanceCents);
        Assert.Equal(380L, to.BalanceCents);
        Assert.Equal(totalBefore, from.BalanceCents + to.BalanceCents);
        Assert.NotEqual(Guid.Empty, transfer.Id);
        Assert.Equal(transfer.Id, outgoing.TransferId);
        Assert.Equal(transfer.Id, incoming.TransferId);
        Assert.Equal(from.Id, outgoing.AccountId);
        Assert.Equal(to.Id, incoming.AccountId);
        Assert.Equal(LedgerEntryType.TransferOut, outgoing.Type);
        Assert.Equal(LedgerEntryType.TransferIn, incoming.Type);
        Assert.Equal(-300L, outgoing.AmountCents);
        Assert.Equal(300L, incoming.AmountCents);
        Assert.Equal(0L, outgoing.BalanceAfterCents);
        Assert.Equal(380L, incoming.BalanceAfterCents);
        AssertLedgerConsistent(from, deposit, outgoing);
        AssertLedgerConsistent(to, existing, incoming);
    }

    [Theory]
    [InlineData(null, null, "")]
    [InlineData("", null, "")]
    [InlineData(" \t ", null, "")]
    [InlineData("Rent", "Rent", ": Rent")]
    [InlineData("  Rent \t", "Rent", ": Rent")]
    public void Transfer_descriptions_name_the_counterpart_and_append_the_trimmed_note(
        string? description, string? storedDescription, string suffix)
    {
        var (from, to) = OpenAccounts();
        var deposit = from.Deposit(300, Now);

        var (transfer, outgoing, incoming) = Transfer.Execute(from, to, 100, description, Now);

        Assert.Equal(storedDescription, transfer.Description);
        Assert.Equal($"Transfer to {to.Number}{suffix}", outgoing.Description);
        Assert.Equal($"Transfer from {from.Number}{suffix}", incoming.Description);
        AssertLedgerConsistent(from, deposit, outgoing);
        AssertLedgerConsistent(to, incoming);
    }

    [Fact]
    public void Transfer_to_the_same_account_leaves_both_balances_unchanged()
    {
        var (account, _) = OpenAccounts();
        var deposit = account.Deposit(300, Now);
        var destination = account;

        var error = Assert.Throws<DomainException>(() => Transfer.Execute(account, destination, 100, null, Now));

        Assert.Equal("same_account", error.Code);
        Assert.Equal(300L, account.BalanceCents);
        Assert.Equal(300L, destination.BalanceCents);
        AssertLedgerConsistent(account, deposit);
    }

    [Theory]
    [InlineData(301L, "insufficient_funds")]
    [InlineData(0L, "invalid_amount")]
    [InlineData(-1L, "invalid_amount")]
    [InlineData(Money.MaxAmountCents + 1, "invalid_amount")]
    public void Rejected_transfer_leaves_both_balances_unchanged(long amountCents, string code)
    {
        var (from, to) = OpenAccounts();
        var deposit = from.Deposit(300, Now);
        var existing = to.Deposit(80, Now);

        var error = Assert.Throws<DomainException>(() => Transfer.Execute(from, to, amountCents, null, Now));

        Assert.Equal(code, error.Code);
        Assert.Equal(300L, from.BalanceCents);
        Assert.Equal(80L, to.BalanceCents);
        AssertLedgerConsistent(from, deposit);
        AssertLedgerConsistent(to, existing);
    }

    private static (Account From, Account To) OpenAccounts() =>
        (Account.Open(Guid.NewGuid(), "87654321", Now), Account.Open(Guid.NewGuid(), "12345678", Now));
}
