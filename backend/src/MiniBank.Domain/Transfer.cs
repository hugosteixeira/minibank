namespace MiniBank.Domain;

/// <summary>Money moved from one account to another. Both ledger entries share <see cref="Id"/> as TransferId.</summary>
public sealed class Transfer
{
    public const int MaxDescriptionLength = 100;

    private Transfer() { } // EF Core

    public Guid Id { get; private set; }
    public Guid FromAccountId { get; private set; }
    public Guid ToAccountId { get; private set; }
    public long AmountCents { get; private set; }
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>
    /// Debits <paramref name="from"/> and credits <paramref name="to"/>. Nothing changes if a rule fails.
    /// The caller saves the transfer and both entries in the same transaction.
    /// </summary>
    public static (Transfer Transfer, LedgerEntry Out, LedgerEntry In) Execute(
        Account from, Account to, long amountCents, string? description, DateTimeOffset now)
    {
        if (from.Id == to.Id)
            throw new DomainException(DomainErrors.SameAccount, "You cannot transfer to your own account.");

        description = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (description?.Length > MaxDescriptionLength)
            throw new ArgumentException($"Description is limited to {MaxDescriptionLength} characters.", nameof(description));

        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            FromAccountId = from.Id,
            ToAccountId = to.Id,
            AmountCents = amountCents,
            Description = description,
            CreatedAt = now,
        };
        var suffix = description is null ? "" : $": {description}";

        // Debit first: it validates the amount and the funds before anything is credited.
        var outEntry = from.Debit(amountCents, LedgerEntryType.TransferOut, $"Transfer to {to.Number}{suffix}", now, transfer.Id);
        var inEntry = to.Credit(amountCents, LedgerEntryType.TransferIn, $"Transfer from {from.Number}{suffix}", now, transfer.Id);
        return (transfer, outEntry, inEntry);
    }
}
