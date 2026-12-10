using MiniBank.Domain;

namespace MiniBank.UnitTests;

public sealed class UserTests
{
    [Fact]
    public void Create_trims_the_name_and_normalises_the_email()
    {
        var user = User.Create("  ADA@Example.COM  ", "  Ada Lovelace  ", "hash", DateTimeOffset.UnixEpoch);

        Assert.Equal("ada@example.com", user.Email);
        Assert.Equal("Ada Lovelace", user.Name);
    }

    [Theory]
    [InlineData("", "Ada", "hash", "email")]
    [InlineData(" \t", "Ada", "hash", "email")]
    [InlineData("ada@example.com", "", "hash", "name")]
    [InlineData("ada@example.com", " \t", "hash", "name")]
    [InlineData("ada@example.com", "Ada", "", "passwordHash")]
    [InlineData("ada@example.com", "Ada", " \t", "passwordHash")]
    public void Create_rejects_blank_arguments(string email, string name, string passwordHash, string parameterName)
    {
        Assert.Throws<ArgumentException>(parameterName, () =>
            User.Create(email, name, passwordHash, DateTimeOffset.UnixEpoch));
    }
}
