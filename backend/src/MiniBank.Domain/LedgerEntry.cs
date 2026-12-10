namespace MiniBank.Domain;

public enum LedgerEntryType
{
    Deposit,
    Withdrawal,
    TransferIn,
    TransferOut,
}

/// <summary>Append-only record of one balance change. <see cref="AmountCents"/> is signed.</summary>
public sealed class LedgerEntry
{
    private LedgerEntry() { } // EF Core

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public LedgerEntryType Type { get; private set; }
    public long AmountCents { get; private set; }
    public long BalanceAfterCents { get; private set; }
    public string Description { get; private set; } = "";
    public Guid? TransferId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    internal static LedgerEntry Create(
        Account account, long signedAmountCents, LedgerEntryType type, string description, DateTimeOffset now, Guid? transferId) =>
        new()
        {
            Id = Guid.NewGuid(),
            AccountId = account.Id,
            Type = type,
            AmountCents = signedAmountCents,
            BalanceAfterCents = account.BalanceCents,
            Description = description,
            TransferId = transferId,
            CreatedAt = now,
        };
}
