using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Security.Authentication;

namespace Cadence.Platform.Host;

/// <summary>
/// Typed HTTP client adapter connecting product modules to Cadence Core's authoritative
/// <c>GET /api/v1/kernel/studies/{studyRef}/locks/readiness</c> and <c>POST /api/v1/kernel/locks</c> endpoints.
/// </summary>
public sealed class KernelLockClient(HttpClient client) : IGxPKernelLockClient
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    public async Task<GxPKernelLockReadiness> GetLockReadinessAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        string studyRef = $"study:{studyKey.Value:D}";
        string path = $"/api/v1/kernel/studies/{Uri.EscapeDataString(studyRef)}/locks/readiness?milestone=FinalDatabaseLock";

        try
        {
            using HttpResponseMessage response = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Unavailable($"Core lock-readiness returned HTTP {(int)response.StatusCode}.");
            }

            KernelReadinessWire? payload = await response.Content
                .ReadFromJsonAsync<KernelReadinessWire>(WireJson, cancellationToken)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return Unavailable("Core lock-readiness returned an empty payload.");
            }

            return new GxPKernelLockReadiness(
                IsAvailable: true,
                ReadyForLock: payload.ReadyForLock,
                OpenQueryCount: payload.OpenQueryCount,
                UnsignedFormCount: payload.UnsignedFormCount,
                UnverifiedValueCount: payload.UnverifiedValueCount,
                UnopenedVisitCount: payload.UnopenedVisitCount,
                MissingRequiredItemCount: payload.MissingRequiredItemCount,
                OpenErrorFindingCount: payload.OpenErrorFindingCount,
                ScreeningEnrollmentCount: payload.ScreeningEnrollmentCount,
                PendingScheduledVisitCount: payload.PendingScheduledVisitCount,
                UnreviewedValueCount: payload.UnreviewedValueCount);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return Unavailable($"Core lock-readiness request failed: {ex.Message}");
        }
    }

    public async Task<GxPKernelApplyLockResult> ApplyStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string reasonForChange,
        string idempotencyKey,
        string? sigToken,
        CancellationToken cancellationToken = default)
    {
        string studyRef = $"study:{studyKey.Value:D}";
        var body = new KernelApplyLockWire(
            StudyRef: studyRef,
            ScopeRef: studyRef,
            Kind: "Locked",
            Meaning: "Approved",
            Milestone: "FinalDatabaseLock");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/kernel/locks")
        {
            Content = JsonContent.Create(body, options: WireJson),
        };
        request.Headers.TryAddWithoutValidation("Idempotency-Key", idempotencyKey);
        request.Headers.TryAddWithoutValidation("X-Change-Reason", reasonForChange);
        if (!string.IsNullOrWhiteSpace(sigToken))
        {
            request.Headers.TryAddWithoutValidation(GatewayHeaders.SigToken, sigToken);
        }

        try
        {
            using HttpResponseMessage response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                KernelLockWire? wire = await response.Content
                    .ReadFromJsonAsync<KernelLockWire>(WireJson, cancellationToken)
                    .ConfigureAwait(false);
                return new GxPKernelApplyLockResult(
                    Succeeded: true,
                    AlreadyLocked: false,
                    LockRef: wire?.Ref,
                    AttestationRef: wire?.AttestationRef,
                    CertificateId: wire?.Certificate?.CertificateId,
                    LockedAtUtc: wire?.LockedAt,
                    ErrorCode: null,
                    Message: "Study database lock enforced in Cadence Core.");
            }

            KernelProblemWire? problem = await TryReadProblemAsync(response, cancellationToken).ConfigureAwait(false);
            bool alreadyLocked = response.StatusCode == HttpStatusCode.Conflict
                && (string.Equals(problem?.Code, "LOCK_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(problem?.Title, "LOCK_ACTIVE", StringComparison.OrdinalIgnoreCase)
                    || (problem?.Detail?.Contains("already locked", StringComparison.OrdinalIgnoreCase) ?? false));

            return new GxPKernelApplyLockResult(
                Succeeded: false,
                AlreadyLocked: alreadyLocked,
                LockRef: null,
                AttestationRef: null,
                CertificateId: null,
                LockedAtUtc: null,
                ErrorCode: alreadyLocked ? "LOCK_ACTIVE" : (problem?.Code ?? problem?.Title ?? "LOCK_BLOCKERS_PRESENT"),
                Message: problem?.Detail ?? $"Core lock enforcement refused with HTTP {(int)response.StatusCode}.");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new GxPKernelApplyLockResult(
                Succeeded: false,
                AlreadyLocked: false,
                LockRef: null,
                AttestationRef: null,
                CertificateId: null,
                LockedAtUtc: null,
                ErrorCode: "KERNEL_LOCK_UNAVAILABLE",
                Message: $"Core lock enforcement request failed: {ex.Message}");
        }
    }

    public async Task<GxPKernelActiveStudyLock> GetActiveStudyLockAsync(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        CancellationToken cancellationToken = default)
    {
        string studyRef = $"study:{studyKey.Value:D}";
        string path = $"/api/v1/kernel/studies/{Uri.EscapeDataString(studyRef)}/locks?active_only=true";

        try
        {
            using HttpResponseMessage response = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return UnavailableActiveLock($"Core study lock lookup returned HTTP {(int)response.StatusCode}.");
            }

            KernelStudyLocksWire? payload = await response.Content
                .ReadFromJsonAsync<KernelStudyLocksWire>(WireJson, cancellationToken)
                .ConfigureAwait(false);
            if (payload is null)
            {
                return UnavailableActiveLock("Core study lock lookup returned an empty payload.");
            }

            KernelLockWire? activeStudyLock = null;
            if (payload.Locks is not null)
            {
                foreach (KernelLockWire entry in payload.Locks)
                {
                    if (!entry.Released
                        && string.Equals(entry.Kind, "Locked", StringComparison.OrdinalIgnoreCase)
                        && string.Equals(entry.ScopeRef, studyRef, StringComparison.OrdinalIgnoreCase)
                        && (activeStudyLock is null || entry.LockedAt > activeStudyLock.LockedAt))
                    {
                        activeStudyLock = entry;
                    }
                }
            }

            if (activeStudyLock is null)
            {
                return new GxPKernelActiveStudyLock(
                    IsAvailable: true,
                    IsLocked: false,
                    LockRef: null,
                    CertificateId: null,
                    CertificateSha256: null, // deid-ignore
                    LockedAtUtc: null);
            }

            string? certSha = !string.IsNullOrWhiteSpace(activeStudyLock.Certificate?.FingerprintSha256)
                ? activeStudyLock.Certificate.FingerprintSha256
                : activeStudyLock.Certificate?.PayloadSha256;

            return new GxPKernelActiveStudyLock(
                IsAvailable: true,
                IsLocked: true,
                LockRef: activeStudyLock.Ref,
                CertificateId: activeStudyLock.Certificate?.CertificateId,
                CertificateSha256: certSha, // deid-ignore
                LockedAtUtc: activeStudyLock.LockedAt);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return UnavailableActiveLock($"Core study lock lookup failed: {ex.Message}");
        }
    }

    private static GxPKernelActiveStudyLock UnavailableActiveLock(string reason) =>
        new(
            IsAvailable: false,
            IsLocked: false,
            LockRef: null,
            CertificateId: null,
            CertificateSha256: null, // deid-ignore
            LockedAtUtc: null,
            FailureReason: reason);

    private static GxPKernelLockReadiness Unavailable(string reason) =>
        new(
            IsAvailable: false,
            ReadyForLock: false,
            OpenQueryCount: 0,
            UnsignedFormCount: 0,
            UnverifiedValueCount: 0,
            UnopenedVisitCount: 0,
            MissingRequiredItemCount: 0,
            OpenErrorFindingCount: 0,
            ScreeningEnrollmentCount: 0,
            FailureReason: reason);

    private static async Task<KernelProblemWire?> TryReadProblemAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content
                .ReadFromJsonAsync<KernelProblemWire>(WireJson, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record KernelReadinessWire(
        bool ReadyForLock,
        int OpenQueryCount,
        int MissingRequiredItemCount,
        int OpenErrorFindingCount,
        int UnverifiedValueCount,
        int UnsignedFormCount,
        int UnopenedVisitCount,
        int ScreeningEnrollmentCount,
        int PendingScheduledVisitCount,
        int UnreviewedValueCount);

    private sealed record KernelApplyLockWire(
        string StudyRef,
        string ScopeRef,
        string Kind,
        string Meaning,
        string Milestone);

    private sealed record KernelCertificateWire(
        string? CertificateId,
        string? FingerprintSha256 = null,
        string? PayloadSha256 = null);

    private sealed record KernelLockWire(
        string? Ref,
        string? AttestationRef,
        DateTimeOffset? LockedAt,
        KernelCertificateWire? Certificate,
        string? Kind = null,
        string? ScopeRef = null,
        bool Released = false);

    private sealed record KernelStudyLocksWire(IReadOnlyList<KernelLockWire>? Locks);

    private sealed record KernelProblemWire(string? Title, string? Detail, string? Code);
}
