using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using MiniBank.Domain;

namespace MiniBank.Api;

/// <summary>Maps business and concurrency failures to problem-details responses.</summary>
public sealed class ErrorHandling(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext http, Exception exception, CancellationToken ct)
    {
        var (status, title, code) = exception switch
        {
            DomainException e => (StatusCodes.Status422UnprocessableEntity, e.Message, e.Code),
            DbUpdateConcurrencyException => (StatusCodes.Status409Conflict,
                "The account was changed by another request. Retry with the same Idempotency-Key.", "concurrency_conflict"),
            _ => (0, "", ""),
        };
        if (status == 0) return false;

        http.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            Exception = exception,
            ProblemDetails = { Status = status, Title = title, Extensions = { ["code"] = code } },
        });
    }
}
