namespace MiniBank.Domain;

/// <summary>
/// A checking account. The balance only changes through <see cref="Credit"/> and <see cref="Debit"/>,
/// which return the ledger entry that must be saved in the same transaction (ADR 0001).
/// </summary>
public sealed class Account
{
    private Account() { } // EF Core

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public string Number { get; private set; } = "";
    public long BalanceCents { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Account Open(Guid userId, string number, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(number);
        return new Account { Id = Guid.NewGuid(), UserId = userId, Number = number, CreatedAt = now };
    }

    public LedgerEntry Credit(long amountCents, LedgerEntryType type, string description, DateTimeOffset now, Guid? transferId = null)
    {
        Money.EnsureValidAmount(amountCents);
        BalanceCents = checked(BalanceCents + amountCents);
        return LedgerEntry.Create(this, amountCents, type, description, now, transferId);
    }

    public LedgerEntry Debit(long amountCents, LedgerEntryType type, string description, DateTimeOffset now, Guid? transferId = null)
    {
        Money.EnsureValidAmount(amountCents);
        if (amountCents > BalanceCents)
            throw new DomainException(DomainErrors.InsufficientFunds, "Insufficient funds for this operation.");

        BalanceCents -= amountCents;
        return LedgerEntry.Create(this, -amountCents, type, description, now, transferId);
    }

    public LedgerEntry Deposit(long amountCents, DateTimeOffset now) =>
        Credit(amountCents, LedgerEntryType.Deposit, "Deposit", now);

    public LedgerEntry Withdraw(long amountCents, DateTimeOffset now) =>
        Debit(amountCents, LedgerEntryType.Withdrawal, "Withdrawal", now);
}
