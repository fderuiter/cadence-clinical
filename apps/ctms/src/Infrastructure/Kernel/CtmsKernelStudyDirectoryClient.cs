using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;

using Microsoft.Extensions.Options;

namespace Cadence.Apps.Ctms.Infrastructure.Kernel;

/// <summary>Projected canonical <c>StudySite</c> directory entry read from <c>Cadence.Kernel</c>.</summary>
public sealed record CtmsKernelStudySiteRecord(
    Guid StudySiteUuid,
    string StudyCode,
    string SiteCode,
    string SiteName,
    string CountryCode,
    string Status,
    bool IsActive);

/// <summary>
/// Port through which CTMS startup readiness reads linked <c>StudySite</c> directory records from
/// <c>Cadence.Kernel</c> (<c>GET /api/v1/kernel/studies/{studyRef}/sites</c>).
/// </summary>
public interface ICtmsKernelStudyDirectoryClient
{
    Task<IReadOnlyList<CtmsKernelStudySiteRecord>> ListStudySitesAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        string actorSubject,
        IReadOnlyList<string> actorRoles,
        CancellationToken ct);
}

/// <summary>
/// HTTP adapter invoking <c>apps/kernel-api</c> (<c>GET /api/v1/kernel/studies/{studyRef}/sites</c>)
/// with gateway-signed caller identity headers so Kernel node visibility (<c>K-READ-1</c>) is enforced.
/// </summary>
public sealed class HttpCtmsKernelStudyDirectoryClient(
    HttpClient httpClient,
    IOptionsMonitor<GatewayAuthenticationOptions> gatewayOptions,
    IClock clock) : ICtmsKernelStudyDirectoryClient
{
    private static readonly JsonSerializerOptions SnakeJson = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly string[] DefaultProductFamilies =
    [
        nameof(ProductFamily.Blueprint),
        nameof(ProductFamily.Capture),
        nameof(ProductFamily.Orbit),
        nameof(ProductFamily.Assure),
    ];

    public async Task<IReadOnlyList<CtmsKernelStudySiteRecord>> ListStudySitesAsync(
        TenantId tenantId,
        string? tenantCode,
        string studyCode,
        string actorSubject,
        IReadOnlyList<string> actorRoles,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(studyCode))
        {
            return [];
        }

        string effectiveTenant = ResolveTenantHeader(tenantId, tenantCode);
        if (string.IsNullOrWhiteSpace(effectiveTenant))
        {
            return [];
        }

        string trimmedStudy = studyCode.Trim();
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/api/v1/kernel/studies/{Uri.EscapeDataString(trimmedStudy)}/sites");
        AttachCallerHeaders(request, effectiveTenant, trimmedStudy, actorSubject, actorRoles);

        using var response = await httpClient.SendAsync(request, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            return [];
        }

        response.EnsureSuccessStatusCode();
        var wire = await response.Content.ReadFromJsonAsync<List<WireStudySiteSummaryResponse>>(SnakeJson, ct).ConfigureAwait(false) ?? [];
        return wire
            .Where(s => !string.IsNullOrWhiteSpace(s.SiteCode))
            .Select(s => new CtmsKernelStudySiteRecord(
                StudySiteUuid: s.StudySiteId,
                StudyCode: string.IsNullOrWhiteSpace(s.StudyCode) ? trimmedStudy : s.StudyCode!.Trim(),
                SiteCode: s.SiteCode!.Trim(),
                SiteName: string.IsNullOrWhiteSpace(s.SiteName) ? $"Site {s.SiteCode!.Trim()}" : s.SiteName!.Trim(),
                CountryCode: NormalizeCountryCode(s.Country),
                Status: string.IsNullOrWhiteSpace(s.Status) ? "Selected" : s.Status!.Trim(),
                IsActive: s.IsActive))
            .ToList();
    }

    private static string ResolveTenantHeader(TenantId tenantId, string? tenantCode)
    {
        if (!string.IsNullOrWhiteSpace(tenantCode))
        {
            return tenantCode.Trim();
        }

        return !tenantId.IsEmpty ? tenantId.ToString() : string.Empty;
    }

    private static string NormalizeCountryCode(string? country) =>
        string.IsNullOrWhiteSpace(country) ? "US" : country.Trim().ToUpperInvariant();

    private void AttachCallerHeaders(
        HttpRequestMessage request,
        string effectiveTenant,
        string studyCode,
        string actorSubject,
        IReadOnlyList<string> actorRoles)
    {
        string? secret = gatewayOptions.CurrentValue.GatewaySecret;
        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        bool useServiceFallback = string.IsNullOrWhiteSpace(actorSubject);
        var identity = new GatewayIdentity(
            UserId: useServiceFallback ? TrustOperators.CtmsDelegationReader.Id : actorSubject.Trim(),
            Roles: ResolveEffectiveRoles(useServiceFallback, actorRoles),
            SiteIds: [],
            TenantId: effectiveTenant,
            StudyIds: [studyCode],
            TenantReadOnly: false,
            ProductFamilies: DefaultProductFamilies);

        foreach (var header in identity.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(secret)))
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
    }

    private static IReadOnlyList<string> ResolveEffectiveRoles(
        bool useServiceFallback,
        IReadOnlyList<string> actorRoles)
    {
        if (useServiceFallback)
        {
            return ["service"];
        }

        return actorRoles.Count > 0 ? actorRoles : ["sponsor_dm"];
    }

    private sealed record WireStudySiteSummaryResponse(
        Guid StudySiteId,
        string? SiteCode,
        string? SiteName,
        string? Country,
        string? Status,
        string? StudyCode,
        bool IsActive);
}
