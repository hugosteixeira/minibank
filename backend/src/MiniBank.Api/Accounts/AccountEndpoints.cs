using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using MiniBank.Api.Auth;
using MiniBank.Api.Data;
using MiniBank.Api.Idempotency;
using MiniBank.Api.Outbox;
using MiniBank.Domain;

namespace MiniBank.Api.Accounts;

public sealed record AccountResponse(Guid Id, string Number, long BalanceCents, string OwnerName);
public sealed record MoneyRequest(long AmountCents) : IIdempotentRequest;
public sealed record TransferRequest(string? ToAccountNumber, long AmountCents, string? Description) : IIdempotentRequest;
public sealed record TransferResponse(Guid TransferId, long BalanceCents, EntryResponse Entry);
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

        accounts.MapPost("/me/deposits", (MoneyRequest req, ClaimsPrincipal user, MiniBankDbContext db, IdempotencyContext idem, TimeProvider clock, CancellationToken ct) =>
            MoveMoney(db, idem, user.UserId(), ct, account => account.Deposit(req.AmountCents, clock.GetUtcNow())))
            .WithIdempotency();

        accounts.MapPost("/me/withdrawals", (MoneyRequest req, ClaimsPrincipal user, MiniBankDbContext db, IdempotencyContext idem, TimeProvider clock, CancellationToken ct) =>
            MoveMoney(db, idem, user.UserId(), ct, account => account.Withdraw(req.AmountCents, clock.GetUtcNow())))
            .WithIdempotency();

        accounts.MapPost("/me/transfers", (TransferRequest req, ClaimsPrincipal user, MiniBankDbContext db, IdempotencyContext idem, TimeProvider clock, CancellationToken ct) =>
        {
            var errors = new Dictionary<string, string[]>();
            if (string.IsNullOrWhiteSpace(req.ToAccountNumber) || req.ToAccountNumber.Contains('\0'))
                errors["toAccountNumber"] = ["The destination account number is required."];
            if (req.Description?.Contains('\0') == true) // PostgreSQL text cannot store NUL
                errors["description"] = ["Description cannot contain NUL characters."];
            if (req.Description?.Trim().Length > Transfer.MaxDescriptionLength)
                errors["description"] = [$"Description is limited to {Transfer.MaxDescriptionLength} characters."];
            if (errors.Count > 0) return Task.FromResult(Results.ValidationProblem(errors));

            var userId = user.UserId();
            var toNumber = req.ToAccountNumber!.Trim();
            return MoneyRetry.ExecuteAsync(db, async ct =>
            {
                var from = await db.Accounts.SingleOrDefaultAsync(a => a.UserId == userId, ct);
                if (from is null) return NoAccount();
                var to = await db.Accounts.SingleOrDefaultAsync(a => a.Number == toNumber, ct);
                if (to is null)
                    return Results.Problem("No account has this number.", statusCode: StatusCodes.Status404NotFound,
                        extensions: new Dictionary<string, object?> { ["code"] = "destination_not_found" });

                // After the accounts are read, on every attempt: a winner that committed before that read is
                // visible here, so a duplicate replays it instead of failing on the balance the winner left.
                if (await idem.TryReplayAsync(db, ct) is { } replay) return replay;

                var (transfer, outEntry, inEntry) = Transfer.Execute(from, to, req.AmountCents, req.Description, clock.GetUtcNow());
                db.AddRange(transfer, outEntry, inEntry);
                // Same transaction as the money (ADR 0003): the event exists if and only if the transfer does.
                db.OutboxMessages.Add(OutboxMessage.Create(EventTypes.TransferCompleted, new TransferCompleted(
                    transfer.Id, from.Id, to.Id, to.UserId, from.Number, transfer.AmountCents, transfer.Description, transfer.CreatedAt),
                    transfer.CreatedAt));
                var response = idem.Stage(db, StatusCodes.Status201Created,
                    new TransferResponse(transfer.Id, from.BalanceCents, EntryResponse.From(outEntry)));
                return await idem.SaveAsync(db, response, ct);
            }, ct);
        }).WithIdempotency();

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
    private static Task<IResult> MoveMoney(
        MiniBankDbContext db, IdempotencyContext idem, Guid userId, CancellationToken ct, Func<Account, LedgerEntry> change) =>
        MoneyRetry.ExecuteAsync<IResult>(db, async ct =>
        {
            var account = await db.Accounts.SingleOrDefaultAsync(a => a.UserId == userId, ct);
            if (account is null) return NoAccount();
            // After the account read: see the transfer endpoint.
            if (await idem.TryReplayAsync(db, ct) is { } replay) return replay;

            var entry = change(account);
            db.LedgerEntries.Add(entry);
            var response = idem.Stage(db, StatusCodes.Status200OK, new MoneyResponse(account.BalanceCents, EntryResponse.From(entry)));
            return await idem.SaveAsync(db, response, ct);
        }, ct);

    private static AccountResponse ToResponse(Account a, string owner) => new(a.Id, a.Number, a.BalanceCents, owner);

    private static IResult NoAccount() =>
        Results.Problem("You have no account yet. Open one with POST /accounts.", statusCode: StatusCodes.Status404NotFound,
            extensions: new Dictionary<string, object?> { ["code"] = "account_not_found" });

    private static IResult AccountExists() =>
        Results.Problem("You already have an account.", statusCode: StatusCodes.Status409Conflict,
            extensions: new Dictionary<string, object?> { ["code"] = "account_exists" });
}
