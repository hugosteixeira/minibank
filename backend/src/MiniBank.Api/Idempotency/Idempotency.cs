using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using MiniBank.Api.Auth;
using MiniBank.Api.Data;

namespace MiniBank.Api.Idempotency;

/// <summary>Marks a request body that takes part in the idempotency hash.</summary>
public interface IIdempotentRequest;

/// <summary>A stored response for (user, key). Written in the same transaction as the money change (spec 02).</summary>
public sealed class IdempotencyRecord
{
    public Guid UserId { get; init; }
    public string Key { get; init; } = "";
    public string RequestHash { get; init; } = "";
    public int StatusCode { get; init; }
    public string ResponseBody { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>
/// Per-request idempotency state, filled by <see cref="IdempotencyFilter"/> and used by money handlers
/// inside every retry attempt: check for a stored response first, stage the new one with the money change.
/// </summary>
public sealed class IdempotencyContext(IOptions<JsonOptions> json, TimeProvider clock)
{
    public const string ReplayedHeader = "Idempotent-Replayed";
    public const string PrimaryKeyName = "pk_idempotency_records";

    private Guid _userId;
    private string? _key;
    private string _hash = "";

    public void Begin(Guid userId, string key, string hash) => (_userId, _key, _hash) = (userId, key, hash);

    /// <summary>The stored response for this key, or 422 if the key was used for another request, or null.</summary>
    public async Task<IResult?> TryReplayAsync(MiniBankDbContext db, CancellationToken ct)
    {
        if (_key is null) return null;
        var record = await db.IdempotencyRecords.AsNoTracking()
            .SingleOrDefaultAsync(r => r.UserId == _userId && r.Key == _key, ct);
        if (record is null) return null;
        return record.RequestHash == _hash
            ? new ReplayResult(record)
            : Results.Problem("This Idempotency-Key was already used for a different request.",
                statusCode: StatusCodes.Status422UnprocessableEntity,
                extensions: new Dictionary<string, object?> { ["code"] = "idempotency_key_reused" });
    }

    /// <summary>Serializes the response and, when a key is present, adds its record to <paramref name="db"/>.</summary>
    public IResult Stage(MiniBankDbContext db, int statusCode, object payload)
    {
        var body = JsonSerializer.Serialize(payload, payload.GetType(), json.Value.SerializerOptions);
        if (_key is not null)
        {
            db.IdempotencyRecords.Add(new IdempotencyRecord
            {
                UserId = _userId, Key = _key, RequestHash = _hash,
                StatusCode = statusCode, ResponseBody = body, CreatedAt = clock.GetUtcNow(),
            });
        }
        return Results.Text(body, "application/json", Encoding.UTF8, statusCode);
    }

    /// <summary>
    /// Saves money change and record together. If a concurrent duplicate committed the same key first,
    /// this attempt is discarded and the winner's response is replayed.
    /// </summary>
    public async Task<IResult> SaveAsync(MiniBankDbContext db, IResult response, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return response;
        }
        catch (DbUpdateException e) when (_key is not null && e.IsUniqueViolation(PrimaryKeyName))
        {
            db.ChangeTracker.Clear();
            return await TryReplayAsync(db, ct) ?? throw new InvalidOperationException("Idempotency record vanished.", e);
        }
    }

    private sealed class ReplayResult(IdempotencyRecord record) : IResult
    {
        public Task ExecuteAsync(HttpContext http)
        {
            http.Response.StatusCode = record.StatusCode;
            http.Response.Headers[ReplayedHeader] = "true";
            http.Response.ContentType = "application/json; charset=utf-8";
            return http.Response.WriteAsync(record.ResponseBody);
        }
    }
}

/// <summary>Validates the Idempotency-Key header and hashes the request for <see cref="IdempotencyContext"/>.</summary>
public sealed class IdempotencyFilter(IdempotencyContext idempotency, IOptions<JsonOptions> json) : IEndpointFilter
{
    public const string Header = "Idempotency-Key";
    public const int MaxKeyLength = 100;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (!http.Request.Headers.TryGetValue(Header, out var values)) return await next(context);

        var key = values.ToString();
        if (values.Count != 1 || key.Length is 0 or > MaxKeyLength || key.Any(c => c is < '!' or > '~'))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                [Header] = [$"{Header} must be 1 to {MaxKeyLength} visible ASCII characters."],
            });

        var body = context.Arguments.OfType<IIdempotentRequest>().SingleOrDefault();
        var canonical = body is null ? "" : JsonSerializer.Serialize(body, body.GetType(), json.Value.SerializerOptions);
        // Route pattern, not the raw path: "/accounts/me/Deposits/" is the same request as "/accounts/me/deposits".
        var route = (http.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? http.Request.Path.Value;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{http.Request.Method} {route}\n{canonical}")));

        idempotency.Begin(http.User.UserId(), key, hash);
        return await next(context);
    }
}

public static class IdempotencyExtensions
{
    public static RouteHandlerBuilder WithIdempotency(this RouteHandlerBuilder builder) =>
        builder.AddEndpointFilter<IdempotencyFilter>();
}
