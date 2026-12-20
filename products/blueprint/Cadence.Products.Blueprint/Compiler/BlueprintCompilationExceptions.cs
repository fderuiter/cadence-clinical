using System;
using System.Collections.Generic;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Structured compilation failure thrown when USDM v4 JSON / ODM v1.3.2 XML import or
/// OpenRosa XForms accessibility validation rejects a protocol payload.
/// </summary>
public sealed class BlueprintCompilationException : Exception
{
    public BlueprintCompilationException(
        string errorCode,
        string message,
        IReadOnlyList<string> problems,
        IReadOnlyList<string>? notes = null,
        int statusCode = StatusCodes.Status400BadRequest,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        Problems = problems;
        Notes = notes ?? [];
        StatusCode = statusCode;
    }

    public string ErrorCode { get; }

    public int StatusCode { get; }

    public IReadOnlyList<string> Problems { get; }

    public IReadOnlyList<string> Notes { get; }
}

/// <summary>
/// Structured simulation failure thrown when Kernel amendment simulation or
/// <c>SaveSimulationReport</c> rejects a request (for example masked findings under <c>K-SIM-5</c>).
/// </summary>
public sealed class BlueprintSimulationException : Exception
{
    public BlueprintSimulationException(
        string errorCode,
        int statusCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }

    public string ErrorCode { get; }

    public int StatusCode { get; }
}

/// <summary>
/// Structured promotion failure thrown when artifact integrity checks, idempotency conflict guards,
/// or Core Kernel <c>ImportProtocolDraft</c>/<c>CreateProtocolDraft</c> dispatch rejects a promotion request.
/// </summary>
public sealed class BlueprintPromotionException : Exception
{
    public BlueprintPromotionException(
        string errorCode,
        int statusCode,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ErrorCode = errorCode;
        StatusCode = statusCode;
    }

    public string ErrorCode { get; }

    public int StatusCode { get; }
}
