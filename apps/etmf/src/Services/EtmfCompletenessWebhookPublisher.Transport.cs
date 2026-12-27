using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Etmf.Services;

public sealed partial class HttpEtmfCompletenessWebhookPublisher
{
    private static async Task<bool> OpenConnectionIfNeededAsync(
        EtmfDbContext dbContext,
        CancellationToken ct)
    {
        if (!dbContext.Database.IsRelational())
        {
            return false;
        }

        var connection = dbContext.Database.GetDbConnection();
        if (connection.State == ConnectionState.Open)
        {
            return false;
        }

        await dbContext.Database.OpenConnectionAsync(ct);
        return true;
    }

    private bool TryEnsureWebhookConfigured(string studyId, out byte[] secretBytes)
    {
        byte[]? resolved = ResolveGatewaySecretBytes();
        if (resolved is null || resolved.Length == 0)
        {
            logger.LogWarning(
                "Skipping eTMF completeness webhook for study {StudyId}: GATEWAY_SECRET is not configured.",
                studyId);
            secretBytes = [];
            return false;
        }

        if (httpClient.BaseAddress is null)
        {
            logger.LogWarning(
                "Skipping eTMF completeness webhook for study {StudyId}: PLATFORM_HOST_SERVICE_URL is not configured.",
                studyId);
            secretBytes = [];
            return false;
        }

        secretBytes = resolved;
        return true;
    }

    private GatewayIdentity BuildServiceIdentity(
        string studyId,
        IReadOnlyList<string> siteIds,
        string? tenantId,
        string reasonForChange)
    {
        Principal? ambientPrincipal = httpContextAccessor?.HttpContext?.Items[GatewayAuthenticationHandler.PrincipalItemKey] as Principal;
        IReadOnlyList<string>? productFamilies;
        if (ambientPrincipal?.TenantId is not null)
        {
            productFamilies = ambientPrincipal.ProductFamilies;
        }
        else
        {
            productFamilies = string.IsNullOrWhiteSpace(tenantId) ? null : DefaultOrbitFamilies;
        }

        return new GatewayIdentity(
            UserId: ServiceUserId,
            Roles: [PermissionMatrix.EtmfServiceRole],
            SiteIds: siteIds,
            UnblindedAccess: false,
            TenantId: tenantId,
            ChangeReason: string.IsNullOrWhiteSpace(reasonForChange)
                ? "eTMF completeness evaluation sync"
                : reasonForChange,
            StudyIds: [studyId],
            TenantReadOnly: ambientPrincipal?.TenantReadOnly ?? false,
            ProductFamilies: productFamilies,
            TenantScoping: ambientPrincipal?.TenantScoping);
    }

    private async Task<WebhookDeliveryResult> PostWebhookAsync(
        string studyId,
        string siteId,
        string? tenantId,
        string reasonForChange,
        bool isComplete,
        IReadOnlyList<string> missingArtifacts,
        byte[] secretBytes,
        CancellationToken ct)
    {
        var identity = BuildServiceIdentity(studyId, [siteId], tenantId, reasonForChange);
        var signedHeaders = identity.ToSignedHeaders(clock.UtcNow, secretBytes);
        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["study_id"] = studyId,
            ["site_id"] = siteId,
            ["milestone"] = SiteActivationMilestone,
            ["is_complete"] = isComplete,
            ["missing_artifacts"] = missingArtifacts,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, WebhookPath)
        {
            Content = JsonContent.Create(payload, options: WebhookJsonOptions),
        };

        foreach (var (headerName, headerValue) in signedHeaders)
        {
            request.Headers.TryAddWithoutValidation(headerName, headerValue);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                int statusCode = (int)response.StatusCode;
                logger.LogWarning(
                    "Atlas completeness webhook returned HTTP {StatusCode} for study {StudyId} site {SiteId}.",
                    statusCode,
                    studyId,
                    siteId);
                return ClassifyHttpFailure(statusCode);
            }

            return WebhookDeliveryResult.Delivered();
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(
                ex,
                "Failed to deliver eTMF completeness webhook to Atlas for study {StudyId} site {SiteId}.",
                studyId,
                siteId);
            return WebhookDeliveryResult.Transient($"HttpRequestException: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(
                ex,
                "Timed out delivering eTMF completeness webhook to Atlas for study {StudyId} site {SiteId}.",
                studyId,
                siteId);
            return WebhookDeliveryResult.Transient($"Timeout: {ex.Message}");
        }
    }

    private async Task<WebhookDeliveryResult> PostBatchWebhookAsync(
        string studyId,
        string? tenantId,
        string reasonForChange,
        IReadOnlyList<string> targetSites,
        IReadOnlyList<BatchSiteSnapshot> sites,
        byte[] secretBytes,
        CancellationToken ct)
    {
        var identity = BuildServiceIdentity(studyId, targetSites, tenantId, reasonForChange);
        var signedHeaders = identity.ToSignedHeaders(clock.UtcNow, secretBytes);
        var wireSites = new List<Dictionary<string, object?>>(sites.Count);
        foreach (var site in sites)
        {
            wireSites.Add(new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["site_id"] = site.SiteCode,
                ["is_complete"] = site.IsComplete,
                ["missing_artifacts"] = site.MissingArtifacts,
            });
        }

        var payload = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["study_id"] = studyId,
            ["milestone"] = SiteActivationMilestone,
            ["sites"] = wireSites,
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, BatchWebhookPath)
        {
            Content = JsonContent.Create(payload, options: WebhookJsonOptions),
        };

        foreach (var (headerName, headerValue) in signedHeaders)
        {
            request.Headers.TryAddWithoutValidation(headerName, headerValue);
        }

        try
        {
            using var response = await httpClient.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                int statusCode = (int)response.StatusCode;
                logger.LogWarning(
                    "Atlas batch completeness webhook returned HTTP {StatusCode} for study {StudyId} ({SiteCount} sites).",
                    statusCode,
                    studyId,
                    sites.Count);
                return ClassifyHttpFailure(statusCode);
            }

            return WebhookDeliveryResult.Delivered();
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(
                ex,
                "Failed to deliver eTMF batch completeness webhook to Atlas for study {StudyId} ({SiteCount} sites).",
                studyId,
                sites.Count);
            return WebhookDeliveryResult.Transient($"HttpRequestException: {ex.Message}");
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(
                ex,
                "Timed out delivering eTMF batch completeness webhook to Atlas for study {StudyId} ({SiteCount} sites).",
                studyId,
                sites.Count);
            return WebhookDeliveryResult.Transient($"Timeout: {ex.Message}");
        }
    }

    private static WebhookDeliveryResult ClassifyHttpFailure(int statusCode)
    {
        // 409 is Atlas losing a concurrent update or a study lock being active; both can clear on their own.
        if (statusCode is >= 500 or 408 or 409 or 429)
        {
            return WebhookDeliveryResult.Transient($"HTTP {statusCode}");
        }

        return WebhookDeliveryResult.Terminal($"HTTP {statusCode}");
    }

    private byte[]? ResolveGatewaySecretBytes()
    {
        var configuredBytes = gatewayOptions.CurrentValue.GatewaySecretBytes;
        if (configuredBytes.Length > 0)
        {
            return configuredBytes.ToArray();
        }

        string? secret = configuration["GATEWAY_SECRET"];
        return string.IsNullOrEmpty(secret) ? null : GatewayIdentity.EncodeSecret(secret);
    }

    private static bool AnyApprovedMatching(IReadOnlyList<ProjectedDoc> docs, string expectedArtifact)
    {
        for (int i = 0; i < docs.Count; i++)
        {
            var doc = docs[i];
            if (IsApprovedOrFiled(doc.Status) && MatchesExpectedArtifact(doc, expectedArtifact))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsApprovedOrFiled(string? status) =>
        string.Equals(status, TmfDocumentLifecycleState.Approved, StringComparison.OrdinalIgnoreCase)
        || string.Equals(status, TmfDocumentLifecycleState.Filed, StringComparison.OrdinalIgnoreCase);

    private static string ArtifactLabel(ProjectedDoc doc)
    {
        if (!string.IsNullOrWhiteSpace(doc.ArtifactType))
        {
            return doc.ArtifactType;
        }

        if (!string.IsNullOrWhiteSpace(doc.ArtifactCode))
        {
            return doc.ArtifactCode;
        }

        return doc.Filename;
    }

    private static bool MatchesTaxonomy(EtmfArtifactTaxonomy taxonomy, string expectedArtifact) =>
        (!string.IsNullOrWhiteSpace(taxonomy.ArtifactType)
            && string.Equals(taxonomy.ArtifactType, expectedArtifact, StringComparison.OrdinalIgnoreCase))
        || (!string.IsNullOrWhiteSpace(taxonomy.ArtifactCode)
            && string.Equals(taxonomy.ArtifactCode, expectedArtifact, StringComparison.OrdinalIgnoreCase));

    private static bool MatchesExpectedArtifact(ProjectedDoc doc, string expectedArtifact) =>
        string.Equals(doc.ArtifactType, expectedArtifact, StringComparison.OrdinalIgnoreCase)
        || string.Equals(doc.ArtifactCode, expectedArtifact, StringComparison.OrdinalIgnoreCase);

    private static bool MatchesArtifactLabel(ProjectedDoc doc, string label) =>
        string.Equals(ArtifactLabel(doc), label, StringComparison.OrdinalIgnoreCase)
        || (!string.IsNullOrWhiteSpace(doc.ArtifactCode)
            && string.Equals(doc.ArtifactCode, label, StringComparison.OrdinalIgnoreCase));

    private sealed record ProjectedExpectedDoc(
        string? SiteCode,
        string ArtifactType);

    private sealed record ProjectedDoc(
        string? SiteCode,
        string Status,
        string? ArtifactType,
        string? ArtifactCode,
        string Filename);

    private sealed record BatchSiteSnapshot(
        string SiteCode,
        bool IsComplete,
        IReadOnlyList<string> MissingArtifacts);
}
