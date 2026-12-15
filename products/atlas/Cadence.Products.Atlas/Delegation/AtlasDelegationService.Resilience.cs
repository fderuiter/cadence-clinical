using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Products.Atlas.Contracts;

using Microsoft.Extensions.Logging;

namespace Cadence.Products.Atlas.Delegation;

public sealed partial class AtlasDelegationService
{
    private static readonly IReadOnlySet<string> EmptyScopeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    private static string ComputeDeterministicGrantIdempotencyKey(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        ClinicalSiteId siteKey,
        string assignee,
        string capability,
        string? scopeKey,
        int revocationGeneration)
    {
        string canonical = $"{tenantKey.Value:D}|{studyKey.Value:D}|{siteKey.Value:D}|{assignee.Trim().ToLowerInvariant()}|{capability.Trim().ToLowerInvariant()}|{(scopeKey ?? string.Empty).Trim().ToLowerInvariant()}|{revocationGeneration}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return $"atlas-doa-grant:{Convert.ToHexStringLower(hash)}";
    }

    private static Guid DeriveDeterministicGuid(string idempotencyKey)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(idempotencyKey));
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);
        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }

    private async Task<(bool EffectiveImmediately, double PropagationLatencyMs)> RevokeLegacyAuthorityAsync(
        ClinicalTenantId tenantKey,
        string assignee,
        string capability,
        string? scopeKey,
        CancellationToken cancellationToken)
    {
        if (_legacyAuthorityStore is null)
        {
            throw new InvalidOperationException(
                $"Pre-upgrade Delegation of Authority record for actor '{assignee}' and capability '{capability}' has no KernelGrantId and no legacy IGxPAuthorityStore is configured.");
        }

        Stopwatch stopwatch = Stopwatch.StartNew();
        _legacyAuthorityStore.Revoke(tenantKey, assignee, capability, scopeKey);

        bool stillAuthorized = false;
        if (_authorityEvaluator is not null)
        {
            var probe = new GxPCallerContext(
                assignee,
                tenantKey,
                new HashSet<string>(["site_coordinator"], StringComparer.OrdinalIgnoreCase),
                EmptyScopeSet,
                EmptyScopeSet,
                IsParticipant: false,
                ParticipantSubject: null);
            stillAuthorized = await _authorityEvaluator
                .IsAuthorizedAsync(probe, capability, scopeKey, cancellationToken)
                .ConfigureAwait(false);
        }

        stopwatch.Stop();
        return (!stillAuthorized, stopwatch.Elapsed.TotalMilliseconds);
    }

    private async Task TryCompensateFailedGrantAsync(
        DoaAssignmentRequest request,
        string callerActorId,
        string assignee,
        string capability,
        string? scopeKey,
        Guid kernelGrantId,
        string failureTrigger)
    {
        if (kernelGrantId == Guid.Empty)
        {
            return;
        }

        try
        {
            await _authorityMutationPort
                .RevokeAsync(
                    new GxPAuthorityRevokeRequest(
                        request.TenantKey,
                        callerActorId,
                        assignee,
                        capability,
                        kernelGrantId,
                        scopeKey,
                        ReasonForChange: $"Compensating revocation after {failureTrigger}",
                        IdempotencyKey: $"atlas-doa-compensate-revoke:{kernelGrantId:D}"),
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch (KeyNotFoundException notFoundEx)
        {
            _logger.LogDebug(
                notFoundEx,
                "Compensating revocation skipped because kernel grant {KernelGrantId} was not committed (trigger={FailureTrigger}).",
                kernelGrantId,
                failureTrigger);
        }
        catch (Exception compEx)
        {
            _logger.LogError(
                compEx,
                "Compensating revocation failed for orphan kernel grant {KernelGrantId} (tenant={TenantId}, assignee={Assignee}, capability={Capability}, trigger={FailureTrigger}).",
                kernelGrantId,
                request.TenantKey.Value,
                assignee,
                capability,
                failureTrigger);

            await TryAuditCompensationFailureAsync(
                request,
                callerActorId,
                assignee,
                capability,
                scopeKey,
                kernelGrantId,
                failureTrigger,
                compEx).ConfigureAwait(false);
        }
    }

    private async Task TryAuditCompensationFailureAsync(
        DoaAssignmentRequest request,
        string callerActorId,
        string assignee,
        string capability,
        string? scopeKey,
        Guid kernelGrantId,
        string failureTrigger,
        Exception compensationException)
    {
        try
        {
            string payloadJson = JsonSerializer.Serialize(new
            {
                kernel_grant_id = kernelGrantId,
                study_key = request.StudyKey.Value,
                site_key = request.SiteKey.Value,
                assignee_actor_id = assignee,
                capability,
                scope_key = scopeKey,
                failure_trigger = failureTrigger,
                compensation_error_type = compensationException.GetType().Name,
                compensation_error_message = compensationException.Message,
            });

            await _auditService.AppendAsync(
                new GxPAuditEntryInput(
                    request.TenantKey,
                    callerActorId,
                    "GRANT_DOA_COMPENSATION_FAILED",
                    "AtlasDoaAssignmentRecord",
                    kernelGrantId.ToString("D"),
                    $"Orphan kernel grant compensation failed after {failureTrigger}",
                    payloadJson,
                    _clock.UtcNow),
                CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception auditEx)
        {
            _logger.LogError(
                auditEx,
                "Failed to append GRANT_DOA_COMPENSATION_FAILED audit record for orphan kernel grant {KernelGrantId}.",
                kernelGrantId);
        }
    }
}
