using MiniBank.Domain;

namespace MiniBank.UnitTests;

public sealed class MoneyFormatTests
{
    [Theory]
    [InlineData(0L, "R$ 0,00")]
    [InlineData(5L, "R$ 0,05")]
    [InlineData(100L, "R$ 1,00")]
    [InlineData(123456L, "R$ 1.234,56")]
    [InlineData(100000000L, "R$ 1.000.000,00")]
    [InlineData(-123456L, "-R$ 1.234,56")]
    [InlineData(long.MinValue, "-R$ 92.233.720.368.547.758,08")]
    [InlineData(long.MaxValue, "R$ 92.233.720.368.547.758,07")]
    public void Formats_cents_in_Brazilian_currency_style(long cents, string expected)
    {
        Assert.Equal(expected, Money.FormatBrl(cents));
    }
}
