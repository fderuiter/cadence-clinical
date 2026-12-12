using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Recovery;

using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Database;

/// <summary>
/// Ambient scope allowing tests or non-DI callers to attach an <see cref="IKernelWriteAuthorityGuard"/> to
/// <see cref="GxPProductWriteTransaction.PersistAuditedChangesAsync{TResult}"/> without modifying DbContext DI setup.
/// </summary>
public static class WriteAuthorityGuardAmbient
{
    private static readonly AsyncLocal<IKernelWriteAuthorityGuard?> CurrentGuard = new();

    /// <summary>Gets the ambient <see cref="IKernelWriteAuthorityGuard"/> for the current async flow, if any.</summary>
    public static IKernelWriteAuthorityGuard? Current => CurrentGuard.Value;

    /// <summary>Pushes <paramref name="guard"/> onto the current async flow until the returned lease is disposed.</summary>
    public static IDisposable Push(IKernelWriteAuthorityGuard? guard)
    {
        IKernelWriteAuthorityGuard? previous = CurrentGuard.Value;
        CurrentGuard.Value = guard;
        return new Lease(previous);
    }

    private sealed class Lease(IKernelWriteAuthorityGuard? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            CurrentGuard.Value = previous;
        }
    }
}

/// <summary>
/// EF Core options extension carrying the host's <see cref="IKernelWriteAuthorityGuard"/> so
/// <see cref="GxPProductWriteTransaction"/> can enforce monotonic recovery-epoch fencing inside every product write
/// transaction without introducing a service-locator dependency on the application container.
/// </summary>
internal sealed class WriteAuthorityGuardOptionsExtension(IKernelWriteAuthorityGuard? guard) : IDbContextOptionsExtension
{
    private DbContextOptionsExtensionInfo? _info;

    public IKernelWriteAuthorityGuard? Guard { get; } = guard;

    public DbContextOptionsExtensionInfo Info => _info ??= new ExtensionInfo(this);

    public void ApplyServices(IServiceCollection services)
    {
    }

    public void Validate(IDbContextOptions options)
    {
    }

    private sealed class ExtensionInfo(IDbContextOptionsExtension extension) : DbContextOptionsExtensionInfo(extension)
    {
        public override bool IsDatabaseProvider => false;

        public override string LogFragment => "CadenceWriteAuthorityGuard";

        public override int GetServiceProviderHashCode() => 0;

        public override bool ShouldUseSameServiceProvider(DbContextOptionsExtensionInfo other) =>
            other is ExtensionInfo;

        public override void PopulateDebugInfo(IDictionary<string, string> debugInfo) =>
            debugInfo["Cadence:WriteAuthorityGuard"] = "1";
    }
}

/// <summary>Helpers to attach and resolve <see cref="IKernelWriteAuthorityGuard"/> on EF Core <see cref="DbContext"/> instances.</summary>
public static class WriteAuthorityGuardDbContextExtensions
{
    /// <summary>Attaches an optional <see cref="IKernelWriteAuthorityGuard"/> to <paramref name="optionsBuilder"/>.</summary>
    public static DbContextOptionsBuilder UseCadenceWriteAuthorityGuard(
        this DbContextOptionsBuilder optionsBuilder,
        IKernelWriteAuthorityGuard? guard)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        ((IDbContextOptionsBuilderInfrastructure)optionsBuilder)
            .AddOrUpdateExtension(new WriteAuthorityGuardOptionsExtension(guard));
        return optionsBuilder;
    }

    /// <summary>Resolves the <see cref="IKernelWriteAuthorityGuard"/> attached to <paramref name="db"/>, if any.</summary>
    internal static IKernelWriteAuthorityGuard? TryGetWriteAuthorityGuard(this DbContext db)
    {
        ArgumentNullException.ThrowIfNull(db);
        IDbContextOptions? options = db.GetInfrastructure().GetService<IDbContextOptions>();
        return options?.FindExtension<WriteAuthorityGuardOptionsExtension>()?.Guard;
    }
}

/// <summary>
/// Maps <see cref="WriteAuthorityFencedException"/> into a deterministic RFC 9457 HTTP 409 Conflict
/// <see cref="ProblemDetails"/> response carrying <c>code: K.Recovery.WriteAuthorityFenced</c> without leaking
/// internal PostgreSQL schema, table, or trigger details.
/// </summary>
public sealed class WriteAuthorityFencedExceptionHandler(IProblemDetailsService? problemDetailsService = null) : IExceptionHandler
{
    /// <inheritdoc />
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is not WriteAuthorityFencedException
            && exception.InnerException is not WriteAuthorityFencedException)
        {
            return false;
        }

        var problemDetails = new ProblemDetails
        {
            Status = StatusCodes.Status409Conflict,
            Title = "Write authority fenced",
            Detail = KernelErrors.WriteAuthorityFenced.Message,
            Extensions = { ["code"] = KernelErrors.WriteAuthorityFenced.Code },
        };

        httpContext.Response.StatusCode = StatusCodes.Status409Conflict;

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
