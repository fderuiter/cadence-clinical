using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;

namespace Cadence.Core.GxP.Security;

/// <summary>
/// HTTP-backed <see cref="IGxPIdentityResidencyPort"/> for split-host deployments where <c>KERNEL_SERVICE_URL</c>
/// is configured without co-located Kernel persistence (<c>K-XS-2</c>, <c>CORE-NFR-714</c>).
/// Queries <c>GET /api/v1/kernel/identity-vault/residency</c> with the signed caller headers and fails closed on
/// transport, status, deserialization, or tenant-mismatch errors.
/// </summary>
public sealed class HttpKernelIdentityResidencyPort(HttpClient client) : IGxPIdentityResidencyPort
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly HttpClient _client = client ?? throw new ArgumentNullException(nameof(client));

    /// <inheritdoc />
    public async Task<GxPResidencyCheckResult> EnsureResidencyAsync(
        ClinicalTenantId tenantId,
        CancellationToken cancellationToken)
    {
        if (tenantId.Value == Guid.Empty)
        {
            return GxPResidencyCheckResult.Denied(
                "Tenant identifier is empty; residency cannot be verified.");
        }

        try
        {
            using HttpResponseMessage response = await _client
                .GetAsync("/api/v1/kernel/identity-vault/residency", cancellationToken)
                .ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return GxPResidencyCheckResult.Denied(
                    $"Kernel residency verification returned HTTP {(int)response.StatusCode}; PII processing is blocked fail-closed.");
            }

            RemoteResidencyDto? dto = await response.Content
                .ReadFromJsonAsync<RemoteResidencyDto>(WireJson, cancellationToken)
                .ConfigureAwait(false);
            if (dto is null || dto.TenantId != tenantId.Value)
            {
                return GxPResidencyCheckResult.Denied(
                    "Kernel residency response did not match the requested tenant; PII processing is blocked fail-closed.");
            }

            return dto.IsAllowed
                ? GxPResidencyCheckResult.Allowed(dto.TenantResidency, dto.VaultRegion)
                : GxPResidencyCheckResult.Denied(
                    dto.Reason ?? "Tenant data residency does not match the active deployment region.",
                    dto.TenantResidency,
                    dto.VaultRegion);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return GxPResidencyCheckResult.Denied(
                "Kernel residency verification service is unreachable; PII processing is blocked fail-closed.");
        }
    }

    private sealed record RemoteResidencyDto(
        Guid TenantId,
        string? TenantResidency,
        string? VaultRegion,
        bool IsAllowed,
        string? Reason);
}
