using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;

namespace Cadence.Kernel.Protocol;

/// <summary>
/// The effective conformance evaluation context (CORE-FEAT-713, CORE-AMB-707, ADR-KERNEL-20261209-context-bound-fail-closed-protocol-conformance-gate):
/// binds a conformance verdict to the exact model release, rule release, vocabulary release, and implementation guide profile.
/// Changing any component changes <see cref="Digest"/> and invalidates prior verdict reuse.
/// </summary>
/// <param name="ModelRelease">Active protocol model release (for example <c>USDM-4.0</c>).</param>
/// <param name="RuleRelease">Active conformance rule pack release (for example <c>cadence-core-rules@1.0</c>).</param>
/// <param name="VocabularyRelease">Active terminology/vocabulary release (for example <c>cdisc-ct-2026-09</c>).</param>
/// <param name="ImplementationGuideProfile">Applicable implementation guide profile (for example <c>usdm-ddf-core-v1</c>).</param>
public sealed record ConformanceContext(
    string ModelRelease,
    string RuleRelease,
    string VocabularyRelease,
    string ImplementationGuideProfile)
{
    /// <summary>Default baseline kernel conformance context when no study-specific override is configured.</summary>
    public static ConformanceContext Default { get; } = new(
        ModelRelease: "USDM-4.0",
        RuleRelease: "cadence-core-rules@1.0",
        VocabularyRelease: "cdisc-ct@default",
        ImplementationGuideProfile: "cadence-core-protocol-v1");

    /// <summary>Deterministic SHA-256 hex digest of all four context components.</summary>
    public string Digest => ComputeDigest(ModelRelease, RuleRelease, VocabularyRelease, ImplementationGuideProfile);

    /// <summary>Computes the canonical SHA-256 digest of the four context components.</summary>
    public static string ComputeDigest(
        string modelRelease,
        string ruleRelease,
        string vocabularyRelease,
        string implementationGuideProfile)
    {
        var canonical = $"{modelRelease?.Trim() ?? string.Empty}\n{ruleRelease?.Trim() ?? string.Empty}\n{vocabularyRelease?.Trim() ?? string.Empty}\n{implementationGuideProfile?.Trim() ?? string.Empty}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexStringLower(bytes);
    }
}

/// <summary>Outcome classification of a mandatory protocol conformance evaluation (CORE-AMB-707).</summary>
public enum ConformanceVerdictStatus
{
    /// <summary>Zero blocking findings for the exact candidate and active context; write is permitted.</summary>
    Acceptable,

    /// <summary>One or more blocking conformance findings; write is refused with zero durable changes.</summary>
    Rejected,

    /// <summary>Validator service was unavailable; gate fails closed with zero durable changes.</summary>
    IndeterminateUnavailable,

    /// <summary>Validator timed out before completing; gate fails closed with zero durable changes.</summary>
    IndeterminateTimeout,

    /// <summary>Validator returned a null, malformed, or context-mismatched report; gate fails closed.</summary>
    IndeterminateUnusableReport,
}

/// <summary>One structured diagnostic finding emitted by conformance validation.</summary>
/// <param name="RuleId">Stable conformance rule identifier.</param>
/// <param name="Severity">Finding severity (<c>Error</c>, <c>Fatal</c>, <c>Warning</c>, <c>Info</c>).</param>
/// <param name="Message">Human-readable description of the finding.</param>
/// <param name="Path">Optional JSON pointer or element path in the candidate protocol.</param>
public sealed record ConformanceFinding(
    string RuleId,
    string Severity,
    string Message,
    string? Path = null);

/// <summary>
/// A context-bound conformance verdict for a specific candidate protocol content hash and effective
/// <see cref="ConformanceContext"/> (CORE-FEAT-713).
/// </summary>
/// <param name="CandidateDigest">Exact canonical SHA-256 content hash of the evaluated protocol candidate.</param>
/// <param name="Context">Effective model, rule, vocabulary, and implementation guide profile context.</param>
/// <param name="Status">Verdict classification.</param>
/// <param name="EvaluatedAt">Instant when validation completed, recorded via <see cref="Time.IClock"/>.</param>
/// <param name="ExpiresAt">Optional freshness expiry instant; null means valid while context matches.</param>
/// <param name="Findings">Structured findings produced during validation.</param>
/// <param name="DiagnosticSummary">Optional diagnostic summary for indeterminate or rejected outcomes.</param>
public sealed record ConformanceVerdict(
    string CandidateDigest,
    ConformanceContext Context,
    ConformanceVerdictStatus Status,
    DateTimeOffset EvaluatedAt,
    DateTimeOffset? ExpiresAt,
    IReadOnlyList<ConformanceFinding> Findings,
    string? DiagnosticSummary = null)
{
    /// <summary>
    /// True only when this verdict is <see cref="ConformanceVerdictStatus.Acceptable"/>, bound to the exact
    /// <paramref name="candidateDigest"/> and <paramref name="expectedContext"/>, and not expired at <paramref name="now"/>.
    /// </summary>
    public bool IsAcceptableFor(string candidateDigest, ConformanceContext expectedContext, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(expectedContext);
        if (Status != ConformanceVerdictStatus.Acceptable)
        {
            return false;
        }

        if (!string.Equals(CandidateDigest, candidateDigest, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(Context.Digest, expectedContext.Digest, StringComparison.Ordinal))
        {
            return false;
        }

        if (ExpiresAt is { } expiresAt && now >= expiresAt)
        {
            return false;
        }

        return true;
    }
}

/// <summary>Resolves the active <see cref="ConformanceContext"/> for a tenant and study.</summary>
public interface IProtocolConformanceContextProvider
{
    /// <summary>Returns the currently effective conformance context for <paramref name="studyId"/> in <paramref name="tenantId"/>.</summary>
    Task<ConformanceContext> GetEffectiveContextAsync(
        TenantId tenantId,
        StudyId studyId,
        CancellationToken cancellationToken);
}

/// <summary>Evaluates a candidate protocol document against a specific <see cref="ConformanceContext"/>.</summary>
public interface IProtocolConformanceEvaluator
{
    /// <summary>
    /// Evaluates <paramref name="candidateContent"/> (with canonical hash <paramref name="candidateDigest"/>) under
    /// <paramref name="context"/> and returns a context-bound <see cref="ConformanceVerdict"/>.
    /// </summary>
    Task<ConformanceVerdict> EvaluateAsync(
        TenantId tenantId,
        StudyId studyId,
        string candidateContent,
        string candidateDigest,
        ConformanceContext context,
        CancellationToken cancellationToken);
}

/// <summary>
/// Kernel-wide mandatory fail-closed conformance gate enforced at every study protocol write entry point
/// (CORE-FEAT-713).
/// </summary>
public interface IProtocolConformanceGate
{
    /// <summary>
    /// Enforces mandatory conformance gating for <paramref name="candidateContent"/> in <paramref name="studyId"/>.
    /// Returns <c>null</c> only when an acceptable verdict bound to the exact candidate digest and active context is
    /// verified; otherwise returns a refusal or fail-closed indeterminate <see cref="KernelError"/>.
    /// </summary>
    Task<KernelError?> EnforceAsync(
        TenantId tenantId,
        StudyId studyId,
        string candidateContent,
        ConformanceVerdict? suppliedVerdict,
        CancellationToken cancellationToken);
}
