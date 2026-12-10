using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace MiniBank.Api.Auth;

public sealed class JwtOptions
{
    public const string Issuer = "minibank";
    public const string Audience = "minibank";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(60);

    public required SymmetricSecurityKey Key { get; init; }

    /// <summary>Reads <c>Jwt:SigningKey</c>; fails at startup instead of on the first login.</summary>
    public static JwtOptions FromConfiguration(IConfiguration config)
    {
        var secret = config["Jwt:SigningKey"];
        if (string.IsNullOrEmpty(secret) || secret.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be set and at least 32 characters long.");
        return new JwtOptions { Key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)) };
    }

    public TokenValidationParameters ValidationParameters() => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Audience,
        IssuerSigningKey = Key,
        ClockSkew = TimeSpan.FromSeconds(30),
    };

    public (string Token, DateTimeOffset ExpiresAt) Issue(Guid userId, string name, DateTimeOffset now)
    {
        var expiresAt = now + Lifetime;
        var token = new JwtSecurityToken(
            Issuer,
            Audience,
            [new Claim(JwtRegisteredClaimNames.Sub, userId.ToString()), new Claim(JwtRegisteredClaimNames.Name, name)],
            notBefore: now.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(Key, SecurityAlgorithms.HmacSha256));
        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }
}

public static class ClaimsPrincipalExtensions
{
    public static Guid UserId(this ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(JwtRegisteredClaimNames.Sub)
            ?? throw new InvalidOperationException("Authenticated user has no 'sub' claim."));
}
