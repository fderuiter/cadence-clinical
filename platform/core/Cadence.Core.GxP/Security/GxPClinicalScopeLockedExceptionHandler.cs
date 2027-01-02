using System;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// Maps <see cref="GxPClinicalScopeLockedException"/> into a deterministic RFC 7807 / RFC 9457 HTTP
/// <c>423 Locked</c> <see cref="ProblemDetails"/> response carrying <c>title: LOCK_ACTIVE</c> and
/// <c>code: LOCK_ACTIVE</c>.
/// </summary>
public sealed class GxPClinicalScopeLockedExceptionHandler(IProblemDetailsService? problemDetailsService = null) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        GxPClinicalScopeLockedException? locked = exception as GxPClinicalScopeLockedException
            ?? exception.InnerException as GxPClinicalScopeLockedException;
        if (locked is null)
        {
            return false;
        }

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status423Locked,
            Title = GxPClinicalScopeLockedException.LockActiveCode,
            Detail = locked.Message,
            Extensions = { ["code"] = locked.ErrorCode },
        };

        httpContext.Response.StatusCode = StatusCodes.Status423Locked;

        if (problemDetailsService is not null
            && await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                Exception = exception,
                ProblemDetails = problemDetails,
            }).ConfigureAwait(false))
        {
            return true;
        }

        httpContext.Response.ContentType = "application/problem+json";
        await httpContext.Response.WriteAsJsonAsync(problemDetails, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
