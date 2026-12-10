using MiniBank.Domain;

namespace MiniBank.UnitTests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(Money.MaxAmountCents + 1)]
    public void Amount_validation_rejects_values_outside_the_allowed_range(long amountCents)
    {
        var error = Assert.Throws<DomainException>(() => Money.EnsureValidAmount(amountCents));

        Assert.Equal("invalid_amount", error.Code);
    }

    [Fact]
    public void Amount_validation_accepts_the_maximum_amount()
    {
        Money.EnsureValidAmount(Money.MaxAmountCents);
    }
}
