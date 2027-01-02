using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;

namespace Cadence.Products.Atlas.Contracts;

/// <summary>Domain study code identifier for Atlas site compliance workflows.</summary>
[JsonConverter(typeof(AtlasStudyCodeJsonConverter))]
public readonly record struct AtlasStudyCode
{
    /// <summary>Raw study code string.</summary>
    public string Value { get; }

    /// <summary>Initializes a validated <see cref="AtlasStudyCode"/>.</summary>
    public AtlasStudyCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Study code cannot be empty or whitespace.", nameof(value));
        }

        if (value.Length > 255)
        {
            throw new ArgumentException("Study code cannot exceed 255 characters.", nameof(value));
        }

        Value = value;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>Domain site code identifier for Atlas site compliance workflows.</summary>
[JsonConverter(typeof(AtlasSiteCodeJsonConverter))]
public readonly record struct AtlasSiteCode
{
    /// <summary>Raw site code string.</summary>
    public string Value { get; }

    /// <summary>Initializes a validated <see cref="AtlasSiteCode"/>.</summary>
    public AtlasSiteCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Site code cannot be empty or whitespace when provided.", nameof(value));
        }

        if (value.Length > 255)
        {
            throw new ArgumentException("Site code cannot exceed 255 characters.", nameof(value));
        }

        Value = value;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}

/// <summary>JSON converter for <see cref="AtlasStudyCode"/>.</summary>
public sealed class AtlasStudyCodeJsonConverter : JsonConverter<AtlasStudyCode>
{
    /// <inheritdoc />
    public override AtlasStudyCode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? value = reader.GetString();
        try
        {
            return new AtlasStudyCode(value ?? string.Empty);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AtlasStudyCode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

/// <summary>JSON converter for <see cref="AtlasSiteCode"/>.</summary>
public sealed class AtlasSiteCodeJsonConverter : JsonConverter<AtlasSiteCode>
{
    /// <inheritdoc />
    public override AtlasSiteCode Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? value = reader.GetString();
        try
        {
            return new AtlasSiteCode(value ?? string.Empty);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, AtlasSiteCode value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.Value);
}

/// <summary>Standard envelope returned by Atlas compliance webhook and activation routes.</summary>
public sealed record AtlasOperationEnvelopeResponse(string Status, string Message);

/// <summary>Wire shape for <c>GET /api/v1/atlas/sites/{siteId}/compliance-status</c>.</summary>
public sealed record ComplianceStatusResponse(
    AtlasStudyCode StudyKey,
    AtlasSiteCode? SiteKey,
    string Milestone,
    bool IsComplete,
    IReadOnlyList<string> MissingDocuments,
    bool IsActivated = false,
    DateTimeOffset? ActivatedAt = null,
    string? ActivatedBy = null);

/// <summary>Request body for <c>POST /api/v1/atlas/sites/{siteId}/activate</c>.</summary>
[JsonConverter(typeof(SiteActivationRequestJsonConverter))]
public sealed record SiteActivationRequest(string StudyKey);

/// <summary>eTMF completeness webhook payload posted to <c>POST /api/v1/atlas/webhooks/etmf</c>.</summary>
[JsonConverter(typeof(EtmfCompletenessWebhookPayloadJsonConverter))]
public sealed record EtmfCompletenessWebhookPayload(
    string StudyKey,
    string? SiteKey,
    string Milestone,
    bool IsComplete,
    IReadOnlyList<string>? MissingArtifacts);

/// <summary>Per-site completeness snapshot entry inside <see cref="EtmfCompletenessBatchWebhookPayload"/>.</summary>
[JsonConverter(typeof(EtmfSiteCompletenessItemJsonConverter))]
public sealed record EtmfSiteCompletenessItem(
    AtlasSiteCode SiteKey,
    bool IsComplete,
    IReadOnlyList<string>? MissingArtifacts);

/// <summary>Study-wide batch eTMF completeness webhook payload posted to <c>POST /api/v1/atlas/webhooks/etmf/batch</c>.</summary>
[JsonConverter(typeof(EtmfCompletenessBatchWebhookPayloadJsonConverter))]
public sealed record EtmfCompletenessBatchWebhookPayload(
    AtlasStudyCode StudyKey,
    string Milestone,
    IReadOnlyList<EtmfSiteCompletenessItem> Sites);

/// <summary>Result of verifying Atlas eTMF completeness and certified 6-facet Part 11 greenlight readiness.</summary>
public sealed record SiteActivationReadinessResponse(
    bool IsEligible,
    bool EtmfComplete,
    bool GreenlightCertified,
    IReadOnlyList<string> UnfulfilledFacets,
    string? Reason = null);

/// <summary>Application service contract for eTMF completeness cache, site activation, and bitemporal compliance reads.</summary>
public interface IAtlasSiteComplianceService
{
    /// <summary>Processes a single eTMF completeness webhook update.</summary>
    Task<Result<bool>> ApplyEtmfWebhookAsync(
        GxPCallerContext caller,
        EtmfCompletenessWebhookPayload payload,
        string reasonForChange,
        CancellationToken cancellationToken);

    /// <summary>Processes a study-wide batch eTMF completeness webhook update.</summary>
    Task<Result<bool>> ApplyEtmfWebhookBatchAsync(
        GxPCallerContext caller,
        EtmfCompletenessBatchWebhookPayload payload,
        string reasonForChange,
        CancellationToken cancellationToken);

    /// <summary>Activates a site after verifying eTMF completeness.</summary>
    Task<Result<bool>> ActivateSiteAsync(
        GxPCallerContext caller,
        string siteKey,
        SiteActivationRequest request,
        string reasonForChange,
        CancellationToken cancellationToken);

    /// <summary>Returns current compliance and activation status for a site.</summary>
    Task<ComplianceStatusResponse> GetComplianceStatusAsync(
        ClinicalTenantId tenantKey,
        string siteKey,
        string studyKey,
        string milestone,
        CancellationToken cancellationToken);

    /// <summary>Returns bitemporal point-in-time compliance and activation status.</summary>
    Task<ComplianceStatusResponse> GetComplianceStatusAsOfAsync(
        ClinicalTenantId tenantKey,
        string siteKey,
        string studyKey,
        string milestone,
        DateTimeOffset validAt,
        DateTimeOffset knownAt,
        CancellationToken cancellationToken);

    /// <summary>Verifies Atlas eTMF completeness and certified 6-facet Part 11 greenlight readiness for Core Kernel activation gating.</summary>
    Task<SiteActivationReadinessResponse> VerifyActivationReadinessAsync(
        ClinicalTenantId tenantKey,
        string studyKey,
        string siteKey,
        string? studyCode,
        string? siteCode,
        CancellationToken cancellationToken) =>
        Task.FromResult(new SiteActivationReadinessResponse(
            IsEligible: false,
            EtmfComplete: false,
            GreenlightCertified: false,
            UnfulfilledFacets: ["GreenlightVerification: Readiness verification is not configured."],
            Reason: "Atlas site activation readiness verification is not configured."));
}
