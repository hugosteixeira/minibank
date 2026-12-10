using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Data;
using MiniBank.Domain;

namespace MiniBank.Api.Auth;

public sealed record RegisterRequest(string? Email, string? Name, string? Password);
public sealed record LoginRequest(string? Email, string? Password);
public sealed record LoginResponse(string AccessToken, DateTimeOffset ExpiresAt);

public static class AuthEndpoints
{
    public const int MinPasswordLength = 8;
    public const string RateLimitPolicy = "auth";

    private static readonly User DummyUser = User.Create("dummy@minibank.invalid", "dummy", "unset", DateTimeOffset.UnixEpoch);
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(DummyUser, Guid.NewGuid().ToString());

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        // Rate limited per client IP: slows password guessing and caps the cost of hashing.
        var auth = app.MapGroup("/auth").WithTags("Auth").RequireRateLimiting(RateLimitPolicy);

        auth.MapPost("/register", async (
            RegisterRequest req, MiniBankDbContext db, IPasswordHasher<User> hasher, TimeProvider clock, CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.Email) || req.Email.Trim().Length > 254 || !MailAddress.TryCreate(req.Email.Trim(), out _))
                errors["email"] = ["A valid email of up to 254 characters is required."];
            if (string.IsNullOrWhiteSpace(req.Name) || req.Name.Trim().Length > 100)
                errors["name"] = ["Name is required (up to 100 characters)."];
            if (req.Password is null || req.Password.Length < MinPasswordLength)
                errors["password"] = [$"Password must have at least {MinPasswordLength} characters."];
            if (errors.Count > 0) return Results.ValidationProblem(errors);

            var email = req.Email!.Trim().ToLowerInvariant();
            if (await db.Users.AnyAsync(u => u.Email == email, ct))
                return EmailTaken();

            // The hasher takes the user instance, so the hash is set right after creation.
            var user = User.Create(email, req.Name!, "unset", clock.GetUtcNow());
            user.SetPasswordHash(hasher.HashPassword(user, req.Password!));
            db.Users.Add(user);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException e) when (e.IsUniqueViolation())
            {
                return EmailTaken(); // lost a race with a concurrent registration
            }
            return Results.Created($"/users/{user.Id}", new { userId = user.Id });
        });

        auth.MapPost("/login", async (
            LoginRequest req, MiniBankDbContext db, IPasswordHasher<User> hasher, JwtOptions jwt, TimeProvider clock, CancellationToken ct) =>
        {
            var email = req.Email?.Trim().ToLowerInvariant() ?? "";
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Email == email, ct);
            // Always run the (slow) hash check, even for an unknown email, so timing does not reveal accounts.
            var verified = hasher.VerifyHashedPassword(user ?? DummyUser, user?.PasswordHash ?? DummyHash, req.Password ?? "")
                != PasswordVerificationResult.Failed;
            if (user is null || !verified)
            {
                // Same answer for unknown email and wrong password, so emails cannot be enumerated.
                return Results.Problem("Invalid email or password.", statusCode: StatusCodes.Status401Unauthorized);
            }

            var (token, expiresAt) = jwt.Issue(user.Id, user.Name, clock.GetUtcNow());
            return Results.Ok(new LoginResponse(token, expiresAt));
        });
    }

    private static IResult EmailTaken() =>
        Results.Problem("This email is already registered.", statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "email_taken" });
}
