using MiniBank.Domain;

namespace MiniBank.UnitTests;

public sealed class AccountTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public void Deposit_increases_the_balance_and_returns_a_deposit_entry()
    {
        var account = NewAccount();

        var entry = account.Deposit(300, Now);

        Assert.Equal(300L, account.BalanceCents);
        Assert.Equal(300L, entry.AmountCents);
        Assert.Equal(300L, entry.BalanceAfterCents);
        Assert.Equal(LedgerEntryType.Deposit, entry.Type);
        Assert.Equal(account.Id, entry.AccountId);
        AssertLedgerConsistent(account, entry);
    }

    [Fact]
    public void Withdraw_decreases_the_balance_and_returns_a_negative_entry()
    {
        var account = NewAccount();
        var deposit = account.Deposit(300, Now);

        var entry = account.Withdraw(100, Now);

        Assert.Equal(200L, account.BalanceCents);
        Assert.Equal(-100L, entry.AmountCents);
        Assert.Equal(200L, entry.BalanceAfterCents);
        Assert.Equal(LedgerEntryType.Withdrawal, entry.Type);
        Assert.Equal(account.Id, entry.AccountId);
        AssertLedgerConsistent(account, deposit, entry);
    }

    [Fact]
    public void Debit_rejects_an_amount_above_the_balance_without_changing_it()
    {
        var account = NewAccount();
        var deposit = account.Deposit(300, Now);

        var error = Assert.Throws<DomainException>(() =>
            account.Debit(301, LedgerEntryType.TransferOut, "Transfer", Now));

        Assert.Equal("insufficient_funds", error.Code);
        Assert.Equal(300L, account.BalanceCents);
        AssertLedgerConsistent(account, deposit);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(Money.MaxAmountCents + 1)]
    public void Credit_rejects_an_invalid_amount_without_changing_the_balance(long amountCents)
    {
        var account = NewAccount();

        var error = Assert.Throws<DomainException>(() =>
            account.Credit(amountCents, LedgerEntryType.TransferIn, "Transfer", Now));

        Assert.Equal("invalid_amount", error.Code);
        Assert.Equal(0L, account.BalanceCents);
        AssertLedgerConsistent(account);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(Money.MaxAmountCents + 1)]
    public void Debit_rejects_an_invalid_amount_without_changing_the_balance(long amountCents)
    {
        var account = NewAccount();
        var deposit = account.Deposit(Money.MaxAmountCents, Now);
        var extra = account.Deposit(1, Now);

        var error = Assert.Throws<DomainException>(() =>
            account.Debit(amountCents, LedgerEntryType.TransferOut, "Transfer", Now));

        Assert.Equal("invalid_amount", error.Code);
        Assert.Equal(Money.MaxAmountCents + 1, account.BalanceCents);
        AssertLedgerConsistent(account, deposit, extra);
    }

    [Fact]
    public void Balance_matches_the_ledger_after_a_sequence_of_credits_and_debits()
    {
        var account = NewAccount();

        var first = account.Credit(500, LedgerEntryType.TransferIn, "Transfer", Now);
        var second = account.Debit(200, LedgerEntryType.TransferOut, "Transfer", Now);
        var third = account.Credit(75, LedgerEntryType.TransferIn, "Transfer", Now);
        var fourth = account.Debit(50, LedgerEntryType.TransferOut, "Transfer", Now);

        Assert.Equal(325L, account.BalanceCents);
        AssertLedgerConsistent(account, first, second, third, fourth);
    }

    private static Account NewAccount() => Account.Open(Guid.NewGuid(), "12345", Now);

    internal static void AssertLedgerConsistent(Account account, params LedgerEntry[] entries) =>
        Assert.Equal(entries.Sum(entry => entry.AmountCents), account.BalanceCents);
}
