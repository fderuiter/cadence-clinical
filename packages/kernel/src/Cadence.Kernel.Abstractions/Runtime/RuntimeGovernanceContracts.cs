using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Runtime;

/// <summary>
/// Logical operation family evaluated independently for readiness and request admission (<c>CORE-FEAT-749</c>, <c>CORE-FEAT-750</c>).
/// </summary>
public enum OperationFamily
{
    /// <summary>Anonymous liveness/readiness probes and operational status inspection.</summary>
    HealthProbe = 0,

    /// <summary>Read-only clinical, protocol, and governance queries.</summary>
    ClinicalRead = 1,

    /// <summary>State-mutating clinical commands, eCRF submissions, and governed writes.</summary>
    ClinicalWrite = 2,

    /// <summary>Mandatory clinical validation, rule evaluation, and terminology resolution.</summary>
    ValidationAndTerminology = 3,

    /// <summary>Configuration activation, legal-hold, and operational governance changes.</summary>
    GovernanceAndConfiguration = 4,

    /// <summary>Release promotion, schema migration, and version-overlap control.</summary>
    ReleaseAndMigration = 5,
}

/// <summary>Current readiness state for a single <see cref="OperationFamily"/>.</summary>
public enum OperationFamilyStatus
{
    /// <summary>All mandatory dependencies passed fresh evaluation and admission is permitted.</summary>
    Ready = 0,

    /// <summary>One or more mandatory dependencies failed evaluation; admission is rejected.</summary>
    Unready = 1,

    /// <summary>
    /// Dependencies may have recovered after a failure, but write admission remains blocked until
    /// an explicit fresh requalification check passes (<c>CORE-FEAT-750</c>).
    /// </summary>
    Requalifying = 2,
}

/// <summary>Result of a fresh runtime dependency probe.</summary>
/// <param name="Name">Stable identifier of the probed dependency (e.g., <c>postgres-connectivity</c>).</param>
/// <param name="IsHealthy">Whether the fresh dependency probe succeeded.</param>
/// <param name="Reason">Human-readable operational summary free of secrets or PHI.</param>
/// <param name="CheckedAtUtc">UTC timestamp when the fresh probe completed.</param>
/// <param name="Detail">Optional non-sensitive diagnostic detail (e.g., applied migration version).</param>
public sealed record DependencyProbeResult(
    string Name,
    bool IsHealthy,
    string Reason,
    DateTimeOffset CheckedAtUtc,
    string? Detail = null);

/// <summary>Readiness snapshot for a single <see cref="OperationFamily"/>.</summary>
/// <param name="Family">The evaluated operation family.</param>
/// <param name="Status">Current readiness and admission state.</param>
/// <param name="RequiresRequalification">
/// True when the family previously degraded and must pass an explicit fresh requalification pass before writes resume.
/// </param>
/// <param name="Reason">Summary explaining the current readiness status.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp of the evaluation.</param>
/// <param name="Dependencies">Fresh dependency probe results contributing to this family's status.</param>
public sealed record OperationFamilyReadiness(
    OperationFamily Family,
    OperationFamilyStatus Status,
    bool RequiresRequalification,
    string Reason,
    DateTimeOffset EvaluatedAtUtc,
    IReadOnlyList<DependencyProbeResult> Dependencies)
{
    /// <summary>True only when the family is <see cref="OperationFamilyStatus.Ready"/> and does not require requalification.</summary>
    public bool IsAdmissible => Status == OperationFamilyStatus.Ready && !RequiresRequalification;
}

/// <summary>Host-wide readiness snapshot across all evaluated operation families.</summary>
/// <param name="HostName">Logical name of the reporting host (e.g., <c>Cadence.Platform.Host</c>).</param>
/// <param name="ActiveReleaseDigest">Optional digest-pinned release identity active on this host.</param>
/// <param name="ActiveConfigRevisionId">Optional active configuration revision identifier.</param>
/// <param name="EvaluatedAtUtc">UTC timestamp when this snapshot was evaluated.</param>
/// <param name="Families">Per-operation-family readiness results.</param>
public sealed record CapabilityReadinessSnapshot(
    string HostName,
    string? ActiveReleaseDigest,
    string? ActiveConfigRevisionId,
    DateTimeOffset EvaluatedAtUtc,
    IReadOnlyList<OperationFamilyReadiness> Families)
{
    /// <summary>Returns true when every evaluated operation family is admissible.</summary>
    public bool IsOverallReady => Families.All(static f => f.IsAdmissible);

    /// <summary>Returns true when <paramref name="family"/> is present and admissible.</summary>
    public bool IsFamilyAdmissible(OperationFamily family) =>
        Families.FirstOrDefault(f => f.Family == family) is { IsAdmissible: true };
}

/// <summary>
/// Composable runtime dependency probe contributing fresh evidence to one or more <see cref="OperationFamily"/> values.
/// </summary>
public interface IOperationFamilyReadinessDependency
{
    /// <summary>Stable identifier of the dependency.</summary>
    string Name { get; }

    /// <summary>The operation families that depend on this probe being healthy.</summary>
    IReadOnlySet<OperationFamily> AffectedFamilies { get; }

    /// <summary>Executes a fresh dependency check.</summary>
    Task<DependencyProbeResult> ProbeAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Evaluates per-operation-family readiness against fresh connectivity, migration, and validation/terminology evidence,
/// and enforces fail-closed admission with explicit requalification after recovery (<c>CORE-FEAT-750</c>).
/// </summary>
public interface IOperationFamilyReadinessEvaluator
{
    /// <summary>Evaluates all operation families against fresh dependency evidence.</summary>
    Task<CapabilityReadinessSnapshot> EvaluateAsync(CancellationToken cancellationToken = default);

    /// <summary>Evaluates a single operation family against its fresh dependencies.</summary>
    Task<OperationFamilyReadiness> GetFamilyStatusAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Determines whether a request targeting <paramref name="family"/> may be admitted.
    /// If a write family fails a fresh probe, requalification is latched so writes remain blocked even after the
    /// dependency silently responds again until <see cref="RequalifyAsync"/> succeeds.
    /// </summary>
    Task<OperationFamilyReadiness> EvaluateAdmissionAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs an explicit fresh requalification check for <paramref name="family"/>, clearing the requalification latch
    /// only when every mandatory dependency for the family passes.
    /// </summary>
    Task<OperationFamilyReadiness> RequalifyAsync(
        OperationFamily family,
        CancellationToken cancellationToken = default);
}
