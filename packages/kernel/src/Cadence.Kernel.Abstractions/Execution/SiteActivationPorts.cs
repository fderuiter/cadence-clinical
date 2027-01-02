using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Cadence.Kernel.Execution;

/// <summary>
/// Read-only verification request checking whether a clinical study site holds complete Atlas eTMF
/// essential documents and a valid Part 11 certified 6-facet greenlight (<c>K-XS-2</c>).
/// </summary>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyId">Canonical Kernel study identifier.</param>
/// <param name="SiteId">Canonical Kernel physical site identifier.</param>
/// <param name="StudySiteId">Canonical Kernel study-site association identifier.</param>
/// <param name="StudyCode">Optional human-facing study code for Atlas lookup.</param>
/// <param name="SiteCode">Optional human-facing site code for Atlas lookup.</param>
public sealed record SiteGreenlightVerificationRequest(
    TenantId TenantId,
    StudyId StudyId,
    SiteId SiteId,
    StudySiteId StudySiteId,
    string? StudyCode = null,
    string? SiteCode = null);

/// <summary>
/// Result of verifying Atlas eTMF completeness and certified 6-facet Part 11 greenlight eligibility.
/// </summary>
/// <param name="IsEligible">True only when both eTMF completeness and certified 6-facet greenlight are valid.</param>
/// <param name="EtmfComplete">True when required SITE_ACTIVATION eTMF essential documents are complete.</param>
/// <param name="GreenlightCertified">True when a valid, unexpired Part 11 6-facet greenlight token is on file.</param>
/// <param name="UnfulfilledFacets">Diagnostic list of missing eTMF or unfulfilled greenlight facets.</param>
/// <param name="Reason">Human-readable refusal reason when <paramref name="IsEligible"/> is <c>false</c>.</param>
public sealed record SiteGreenlightVerificationResult(
    bool IsEligible,
    bool EtmfComplete,
    bool GreenlightCertified,
    IReadOnlyList<string> UnfulfilledFacets,
    string? Reason = null)
{
    /// <summary>Creates an eligible verification result.</summary>
    public static SiteGreenlightVerificationResult Eligible() =>
        new(IsEligible: true, EtmfComplete: true, GreenlightCertified: true, UnfulfilledFacets: []);

    /// <summary>Creates a denied verification result with structured diagnostics.</summary>
    public static SiteGreenlightVerificationResult Denied(
        bool etmfComplete,
        bool greenlightCertified,
        IReadOnlyList<string> unfulfilledFacets,
        string reason) =>
        new(IsEligible: false, EtmfComplete: etmfComplete, GreenlightCertified: greenlightCertified, UnfulfilledFacets: unfulfilledFacets, Reason: reason);
}

/// <summary>
/// Read-only cross-boundary port allowing Core Kernel <c>ActivateStudySiteHandler</c> to verify Atlas
/// eTMF completeness and certified 6-facet Part 11 greenlight without referencing <c>Cadence.Products.Atlas</c> (<c>K-XS-2</c>).
/// </summary>
public interface ISiteGreenlightVerifier
{
    /// <summary>Verifies whether the target study site satisfies Atlas eTMF completeness and certified 6-facet greenlight.</summary>
    Task<SiteGreenlightVerificationResult> VerifyAsync(
        SiteGreenlightVerificationRequest request,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Authoritative site-activation readiness state returned by <see cref="ISiteActivationGate"/>.
/// </summary>
/// <param name="IsActivated">True only when the study site is active and authorized for screening, enrollment, and capture.</param>
/// <param name="EtmfComplete">True when eTMF completeness is satisfied for the site.</param>
/// <param name="Reason">Human-readable explanation when <paramref name="IsActivated"/> is <c>false</c>.</param>
/// <param name="ActivatedAt">UTC timestamp when the site was activated, when available.</param>
public sealed record SiteActivationStatus(
    bool IsActivated,
    bool EtmfComplete,
    string? Reason = null,
    DateTimeOffset? ActivatedAt = null)
{
    /// <summary>Creates an activated readiness status.</summary>
    public static SiteActivationStatus Activated(DateTimeOffset? activatedAt = null) =>
        new(IsActivated: true, EtmfComplete: true, Reason: null, ActivatedAt: activatedAt);

    /// <summary>Creates a refused readiness status.</summary>
    public static SiteActivationStatus NotActivated(string reason, bool etmfComplete = false) =>
        new(IsActivated: false, EtmfComplete: etmfComplete, Reason: reason, ActivatedAt: null);
}

/// <summary>
/// Read-only cross-boundary port enforcing authoritative site activation across <c>Core.GxP</c>,
/// <c>Folio</c>, and <c>Beacon</c> without direct product-to-product references (<c>K-XS-2</c>).
/// </summary>
public interface ISiteActivationGate
{
    /// <summary>Checks whether <paramref name="siteKey"/> in <paramref name="studyKey"/> is activated for clinical execution.</summary>
    Task<SiteActivationStatus> IsSiteActivatedAsync(
        TenantId tenantId,
        string studyKey,
        string siteKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Request to propagate a certified Atlas site activation into Core Kernel <c>StudySite</c>.
/// </summary>
/// <param name="TenantId">Owning tenant identifier.</param>
/// <param name="StudyKey">Study code or GUID identifier.</param>
/// <param name="SiteKey">Site code or GUID identifier.</param>
/// <param name="ActorId">Authenticated non-system actor identifier.</param>
/// <param name="IdempotencyKey">Deterministic idempotency key for safe retries.</param>
/// <param name="ReasonForChange">Mandatory 21 CFR Part 11 reason for change.</param>
public sealed record SiteActivationPropagationRequest(
    TenantId TenantId,
    string StudyKey,
    string SiteKey,
    string ActorId,
    string IdempotencyKey,
    string ReasonForChange);

/// <summary>
/// Outcome of propagating Atlas site activation into Core Kernel <c>StudySite</c>.
/// </summary>
/// <param name="Succeeded">True when Core Kernel <c>StudySite</c> is now active (or was already active).</param>
/// <param name="AlreadyActive">True when the site was already active in Core Kernel.</param>
/// <param name="ErrorCode">Kernel error code when <paramref name="Succeeded"/> is <c>false</c>.</param>
/// <param name="ErrorMessage">Human-readable refusal detail when <paramref name="Succeeded"/> is <c>false</c>.</param>
/// <param name="StatusCode">HTTP status code associated with the Kernel refusal.</param>
public sealed record SiteActivationPropagationResult(
    bool Succeeded,
    bool AlreadyActive = false,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    int? StatusCode = null)
{
    /// <summary>Creates a successful propagation result.</summary>
    public static SiteActivationPropagationResult Success(bool alreadyActive = false) =>
        new(Succeeded: true, AlreadyActive: alreadyActive);

    /// <summary>Creates a failed propagation result.</summary>
    public static SiteActivationPropagationResult Failure(string errorCode, string errorMessage, int statusCode = 409) =>
        new(Succeeded: false, AlreadyActive: false, ErrorCode: errorCode, ErrorMessage: errorMessage, StatusCode: statusCode);
}

/// <summary>
/// Cross-boundary port allowing <c>Cadence.Products.Atlas</c> to propagate certified site activation
/// synchronously into Core Kernel <c>StudySite</c> without referencing Kernel application or persistence (<c>K-XS-2</c>).
/// </summary>
public interface ISiteActivationPropagator
{
    /// <summary>Propagates Atlas site activation to Core Kernel <c>StudySite</c> idempotently.</summary>
    Task<SiteActivationPropagationResult> PropagateActivationAsync(
        SiteActivationPropagationRequest request,
        CancellationToken cancellationToken = default);
}
