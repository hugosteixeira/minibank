namespace MiniBank.Domain;

public static class Money
{
    /// <summary>Largest amount accepted in a single operation: R$ 1.000.000,00.</summary>
    public const long MaxAmountCents = 100_000_000;

    public static void EnsureValidAmount(long amountCents)
    {
        if (amountCents is <= 0 or > MaxAmountCents)
            throw new DomainException(DomainErrors.InvalidAmount,
                $"Amount must be between 1 and {MaxAmountCents} cents.");
    }
}

public static class DomainErrors
{
    public const string InvalidAmount = "invalid_amount";
    public const string InsufficientFunds = "insufficient_funds";
    public const string SameAccount = "same_account";
}

/// <summary>A business rule was violated. The API maps it to 422 with <see cref="Code"/>.</summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
