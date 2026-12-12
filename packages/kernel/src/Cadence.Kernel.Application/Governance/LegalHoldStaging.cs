using System;

using Cadence.Kernel.Governance;
using Cadence.Kernel.Modules;

namespace Cadence.Kernel.Application.Governance;

/// <summary>
/// A write to <c>kernel.legal_holds</c> staged through <see cref="LegalHoldStaging.StageLegalHoldWrite"/> so that
/// legal-hold lifecycle events commit or roll back atomically inside the command pipeline's PostgreSQL transaction
/// alongside aggregate mutations, provenance, and audit entries (<c>PLAT-FEAT-703</c> Req 8).
/// </summary>
public interface ILegalHoldWrite;

/// <summary>An insert-only event row staged for <c>kernel.legal_holds</c>.</summary>
public sealed record StageLegalHoldEvent(
    Guid EventId,
    Guid HoldId,
    TenantId TenantId,
    LegalHoldScope Scope,
    string ScopeKey,
    LegalHoldStatus Status,
    string Reason,
    string ActorId,
    DateTimeOffset RecordedAtUtc) : ILegalHoldWrite;

/// <summary>
/// The kernel unit of work's legal-hold staging port (mirroring <c>IIdentityVaultStaging</c>). Implemented by
/// <c>KernelCommandTransaction</c> so staged <c>kernel.legal_holds</c> rows share the command transaction.
/// </summary>
public interface ILegalHoldStaging
{
    /// <summary>Stages an insert-only legal-hold write to execute inside the command's PostgreSQL transaction.</summary>
    void StageLegalHoldWrite(ILegalHoldWrite write);
}

/// <summary>Extension helpers for staging <c>kernel.legal_holds</c> writes through <see cref="IKernelUnitOfWork"/>.</summary>
public static class LegalHoldStaging
{
    /// <summary>Stages <paramref name="write"/> on the kernel unit of work.</summary>
    public static void StageLegalHoldWrite(this IKernelUnitOfWork work, ILegalHoldWrite write)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(write);
        if (work is not ILegalHoldStaging staging)
        {
            throw new InvalidOperationException("Only the kernel's unit of work stages transactional legal-hold writes.");
        }

        staging.StageLegalHoldWrite(write);
    }

    /// <summary>
    /// Stages <paramref name="write"/> when <paramref name="work"/> supports transactional legal-hold staging
    /// (always true for <c>KernelCommandTransaction</c>; returns false only for minimal test stubs).
    /// </summary>
    public static bool TryStageLegalHoldWrite(this IKernelUnitOfWork work, ILegalHoldWrite write)
    {
        ArgumentNullException.ThrowIfNull(work);
        ArgumentNullException.ThrowIfNull(write);
        if (work is ILegalHoldStaging staging)
        {
            staging.StageLegalHoldWrite(write);
            return true;
        }

        return false;
    }
}
