using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Auth;
using MiniBank.Api.Data;
using MiniBank.Domain;

namespace MiniBank.Api.Accounts;

public sealed record AccountResponse(Guid Id, string Number, long BalanceCents, string OwnerName);
public sealed record MoneyRequest(long AmountCents);
public sealed record EntryResponse(Guid Id, LedgerEntryType Type, long AmountCents, long BalanceAfterCents, string Description, DateTimeOffset CreatedAt)
{
    public static EntryResponse From(LedgerEntry e) => new(e.Id, e.Type, e.AmountCents, e.BalanceAfterCents, e.Description, e.CreatedAt);
}
public sealed record MoneyResponse(long BalanceCents, EntryResponse Entry);
public sealed record StatementResponse(IReadOnlyList<EntryResponse> Items, int Page, int PageSize, int TotalCount);

public static class AccountEndpoints
{
    public const int MaxPageSize = 100;
    private const int NumberAttempts = 5;

    public static void MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        // Every route acts on the caller's own account ("me"): no account id comes from the client.
        var accounts = app.MapGroup("/accounts").WithTags("Accounts").RequireAuthorization();

        accounts.MapPost("/", async (ClaimsPrincipal user, MiniBankDbContext db, TimeProvider clock, CancellationToken ct) =>
        {
            var userId = user.UserId();
            if (await db.Accounts.AnyAsync(a => a.UserId == userId, ct)) return AccountExists();
            var owner = await db.Users.Where(u => u.Id == userId).Select(u => u.Name).SingleAsync(ct);

            for (var i = 0; i < NumberAttempts; i++)
            {
                var account = Account.Open(userId, Random.Shared.Next(10_000_000, 100_000_000).ToString(), clock.GetUtcNow());
                db.Accounts.Add(account);
                try
                {
                    await db.SaveChangesAsync(ct);
                    return Results.Created("/accounts/me", ToResponse(account, owner));
                }
                catch (DbUpdateException e) when (e.IsUniqueViolation("ix_accounts_number"))
                {
                    db.ChangeTracker.Clear(); // number collision: draw another one
                }
                catch (DbUpdateException e) when (e.IsUniqueViolation("ix_accounts_user_id"))
                {
                    return AccountExists(); // a concurrent request opened it first
                }
            }
            throw new InvalidOperationException("Could not generate a unique account number.");
        });

        accounts.MapGet("/me", async (ClaimsPrincipal user, MiniBankDbContext db, CancellationToken ct) =>
        {
            var userId = user.UserId();
            var found = await db.Accounts.AsNoTracking()
                .Where(a => a.UserId == userId)
                .Join(db.Users, a => a.UserId, u => u.Id, (a, u) => new AccountResponse(a.Id, a.Number, a.BalanceCents, u.Name))
                .SingleOrDefaultAsync(ct);
            return found is null ? NoAccount() : Results.Ok(found);
        });

        accounts.MapPost("/me/deposits", (MoneyRequest req, ClaimsPrincipal user, MiniBankDbContext db, TimeProvider clock, CancellationToken ct) =>
            MoveMoney(db, user.UserId(), ct, account => account.Deposit(req.AmountCents, clock.GetUtcNow())));

        accounts.MapPost("/me/withdrawals", (MoneyRequest req, ClaimsPrincipal user, MiniBankDbContext db, TimeProvider clock, CancellationToken ct) =>
            MoveMoney(db, user.UserId(), ct, account => account.Withdraw(req.AmountCents, clock.GetUtcNow())));

        accounts.MapGet("/me/statement", async (ClaimsPrincipal user, MiniBankDbContext db, CancellationToken ct, int page = 1, int pageSize = 20) =>
        {
            if (page < 1 || pageSize is < 1 or > MaxPageSize)
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["page"] = [$"page must be >= 1 and pageSize between 1 and {MaxPageSize}."],
                });

            var userId = user.UserId();
            var accountId = await db.Accounts.Where(a => a.UserId == userId).Select(a => (Guid?)a.Id).SingleOrDefaultAsync(ct);
            if (accountId is null) return NoAccount();

            var entries = db.LedgerEntries.AsNoTracking().Where(e => e.AccountId == accountId);
            var total = await entries.CountAsync(ct);
            var offset = (long)(page - 1) * pageSize; // long: a huge page must not overflow into an earlier page
            var items = offset >= total ? [] : await entries
                .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
                .Skip((int)offset).Take(pageSize)
                .ToListAsync(ct);
            return Results.Ok(new StatementResponse(items.Select(EntryResponse.From).ToList(), page, pageSize, total));
        });
    }

    /// <summary>Loads the caller's account, applies <paramref name="change"/>, and saves balance and ledger together.</summary>
    private static Task<IResult> MoveMoney(MiniBankDbContext db, Guid userId, CancellationToken ct, Func<Account, LedgerEntry> change) =>
        MoneyRetry.ExecuteAsync<IResult>(db, async ct =>
        {
            var account = await db.Accounts.SingleOrDefaultAsync(a => a.UserId == userId, ct);
            if (account is null) return NoAccount();

            var entry = change(account);
            db.LedgerEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            return Results.Ok(new MoneyResponse(account.BalanceCents, EntryResponse.From(entry)));
        }, ct);

    private static AccountResponse ToResponse(Account a, string owner) => new(a.Id, a.Number, a.BalanceCents, owner);

    private static IResult NoAccount() =>
        Results.Problem("You have no account yet. Open one with POST /accounts.", statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = "account_not_found" });

    private static IResult AccountExists() =>
        Results.Problem("You already have an account.", statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "account_exists" });
}
