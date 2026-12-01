using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Explanations;
using Cadence.Security.Rbac;

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.Metadata;

namespace Cadence.Security.Authentication;

/// <summary>
/// Enforces contracted <see cref="TenantScopingCaps"/> across all 20 backend HTTP surfaces when the gateway-signed
/// <see cref="GatewayHeaders.TenantScoping"/> posture is present, and translates standalone persistence posture
/// refusals into RFC 9457 <c>403</c> <c>application/problem+json</c> responses.
/// </summary>
public sealed class SubscriptionScopingGuardMiddleware : IMiddleware
{
    /// <summary>
    /// Fallback maximum inspectable JSON request body size (30 MB, matching Kestrel's default request body limit)
    /// when neither <see cref="IRequestSizeLimitMetadata"/> nor <see cref="IHttpMaxRequestBodySizeFeature"/> specifies an explicit cap.
    /// </summary>
    public const long DefaultMaxInspectedJsonBytes = 30_000_000;

    private const long MaxUnboundedJsonBytes = 64L * 1024 * 1024;
    private const int ReadChunkBytes = 16 * 1024;
    private const int MaxJsonDepth = 64;
    private const int MaxEmbeddedJsonDepth = 8;

    private static readonly JsonDocumentOptions InspectionJsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
        MaxDepth = MaxJsonDepth,
    };

    private static readonly string RegulatedExportPolicy =
        PermissionPolicyProvider.PolicyName("etmf_document:export");

    public async Task InvokeAsync(HttpContext context, RequestDelegate next)
    {
        if (IsExemptRequest(context))
        {
            await InvokeTranslatingPersistenceRefusalsAsync(context, next);
            return;
        }

        if (context.Items[GatewayAuthenticationHandler.PrincipalItemKey] is Principal
            {
                TenantId: { Length: > 0 },
                TenantScoping: { } scoping,
            } principal)
        {
            string? violation = CheckPrincipalScopeCaps(principal, scoping)
                ?? await CheckJsonPayloadScopingAsync(context, scoping);
            if (violation is not null)
            {
                await WriteProblemAsync(
                    context,
                    CommercialErrors.ScopingCapExceeded.Code,
                    "Workspace subscription scoping cap exceeded",
                    violation);
                return;
            }
        }

        await InvokeTranslatingPersistenceRefusalsAsync(context, next);
    }

    private static async Task InvokeTranslatingPersistenceRefusalsAsync(HttpContext context, RequestDelegate next)
    {
        try
        {
            await next(context);
        }
        catch (InvalidOperationException ex) when (!context.Response.HasStarted && TryMapPersistenceRefusal(ex.Message, out string? code, out string? title))
        {
            await WriteProblemAsync(context, code!, title!, ex.Message);
        }
    }

    private static bool TryMapPersistenceRefusal(string message, out string? code, out string? title)
    {
        if (message.StartsWith(CommercialErrors.ScopingCapExceeded.Code + ":", StringComparison.Ordinal))
        {
            code = CommercialErrors.ScopingCapExceeded.Code;
            title = "Workspace subscription scoping cap exceeded";
            return true;
        }

        if (message.StartsWith(CommercialErrors.ProductFamilyNotEntitled.Code + ":", StringComparison.Ordinal))
        {
            code = CommercialErrors.ProductFamilyNotEntitled.Code;
            title = "Workspace product family not entitled";
            return true;
        }

        if (message.StartsWith(KernelErrors.SubscriptionExpired.Code + ":", StringComparison.Ordinal))
        {
            code = KernelErrors.SubscriptionExpired.Code;
            title = "Trial subscription expired";
            return true;
        }

        code = null;
        title = null;
        return false;
    }

    private static bool IsExemptRequest(HttpContext context)
    {
        string method = context.Request.Method;
        if (HttpMethods.IsGet(method)
            || HttpMethods.IsHead(method)
            || HttpMethods.IsOptions(method)
            || HttpMethods.IsTrace(method))
        {
            return true;
        }

        Endpoint? endpoint = context.GetEndpoint();
        if (endpoint is not null)
        {
            if (endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetMetadata<AllowBaselineProductFamilyMetadata>() is not null
                || endpoint.Metadata.GetMetadata<AllowExpiredTenantWriteMetadata>() is not null)
            {
                return true;
            }

            if (endpoint.Metadata
                .GetOrderedMetadata<IAuthorizeData>()
                .Any(authorize => string.Equals(authorize.Policy, RegulatedExportPolicy, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        string path = context.Request.Path.Value ?? string.Empty;
        return path.StartsWith("/api/v1/kernel/entitlements", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/kernel/locks", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/v1/signatures", StringComparison.OrdinalIgnoreCase);
    }

    private static string? CheckPrincipalScopeCaps(Principal principal, TenantScopingCaps scoping)
    {
        int explicitStudies = principal.AssignedStudies
            .Where(static s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, StudyAccessEvaluator.AllStudies, StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (explicitStudies > scoping.ActiveStudyCount)
        {
            return $"Assigned study scope count ({explicitStudies}) exceeds the workspace subscription's contracted active study cap ({scoping.ActiveStudyCount}).";
        }

        int explicitSites = principal.AssignedSites
            .Where(static s => !string.IsNullOrWhiteSpace(s) && !string.Equals(s, "*", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        if (explicitSites > scoping.SiteCount)
        {
            return $"Assigned site scope count ({explicitSites}) exceeds the workspace subscription's contracted site cap ({scoping.SiteCount}).";
        }

        return null;
    }

    private static async Task<string?> CheckJsonPayloadScopingAsync(HttpContext context, TenantScopingCaps scoping)
    {
        if (!IsJsonContentType(context.Request.ContentType))
        {
            return null;
        }

        long maxBytes = ResolveMaxInspectedJsonBytes(context);
        if (context.Request.ContentLength is < 0)
        {
            return "JSON request payload carries an invalid Content-Length and cannot be verified against workspace subscription scoping caps.";
        }

        if (context.Request.ContentLength is { } declaredLength && declaredLength > maxBytes)
        {
            return $"JSON request payload ({declaredLength} bytes) exceeds the maximum inspectable request size ({maxBytes} bytes) for a scoped workspace subscription.";
        }

        try
        {
            context.Request.EnableBuffering();
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ObjectDisposedException)
        {
            return "JSON request payload could not be buffered for workspace subscription scoping inspection.";
        }

        if (!context.Request.Body.CanSeek)
        {
            return "JSON request payload stream is non-seekable and cannot be verified against workspace subscription scoping caps.";
        }

        int initialCapacity = context.Request.ContentLength is > 0 and <= 65_536
            ? (int)context.Request.ContentLength.Value
            : 0;
        using var ms = initialCapacity > 0 ? new MemoryStream(initialCapacity) : new MemoryStream();
        byte[] scratch = ArrayPool<byte>.Shared.Rent(ReadChunkBytes);
        bool exceededLimit = false;
        try
        {
            context.Request.Body.Position = 0;
            long totalRead = 0;
            while (true)
            {
                int read = await context.Request.Body.ReadAsync(
                    scratch.AsMemory(0, ReadChunkBytes),
                    context.RequestAborted).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxBytes)
                {
                    exceededLimit = true;
                    break;
                }

                await ms.WriteAsync(scratch.AsMemory(0, read), context.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (BadHttpRequestException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ObjectDisposedException)
        {
            return "JSON request payload could not be read for workspace subscription scoping inspection.";
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
            if (context.Request.Body.CanSeek)
            {
                try
                {
                    context.Request.Body.Position = 0;
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or InvalidOperationException or ObjectDisposedException)
                {
                    exceededLimit = true;
                }
            }
        }

        if (exceededLimit)
        {
            return $"JSON request payload exceeds the maximum inspectable request size ({maxBytes} bytes) for a scoped workspace subscription.";
        }

        if (!ms.TryGetBuffer(out ArraySegment<byte> segment))
        {
            return null;
        }

        ReadOnlyMemory<byte> payload = segment.AsMemory();
        if (payload.Span.StartsWith("\uFEFF"u8))
        {
            payload = payload[3..];
        }

        if (IsAsciiWhitespaceOnly(payload.Span))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(payload, InspectionJsonOptions);
            return InspectJsonElement(doc.RootElement, scoping, parentPropertyName: null, embeddedDepth: 0);
        }
        catch (JsonException)
        {
            return "JSON request payload is malformed or exceeds maximum nesting depth and cannot be verified against workspace subscription scoping caps.";
        }
    }

    private static bool IsJsonContentType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        ReadOnlySpan<char> mediaType = contentType.AsSpan();
        int semicolonIndex = mediaType.IndexOf(';');
        if (semicolonIndex >= 0)
        {
            mediaType = mediaType[..semicolonIndex];
        }

        mediaType = mediaType.Trim();
        return mediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase)
            || mediaType.Equals("text/json", StringComparison.OrdinalIgnoreCase)
            || mediaType.EndsWith("+json", StringComparison.OrdinalIgnoreCase);
    }

    private static long ResolveMaxInspectedJsonBytes(HttpContext context)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<IRequestSizeLimitMetadata>() is { } endpointLimit)
        {
            return endpointLimit.MaxRequestBodySize is { } explicitEndpointMax
                ? Math.Clamp(explicitEndpointMax, 0L, MaxUnboundedJsonBytes)
                : MaxUnboundedJsonBytes;
        }

        if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { MaxRequestBodySize: { } featureMax })
        {
            return Math.Clamp(featureMax, 0L, MaxUnboundedJsonBytes);
        }

        return DefaultMaxInspectedJsonBytes;
    }

    private static bool IsAsciiWhitespaceOnly(ReadOnlySpan<byte> utf8)
    {
        for (int i = 0; i < utf8.Length; i++)
        {
            byte b = utf8[i];
            if (b is not ((byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n'))
            {
                return false;
            }
        }

        return true;
    }

    private static string? InspectJsonElement(
        JsonElement element,
        TenantScopingCaps scoping,
        string? parentPropertyName,
        int embeddedDepth)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                {
                    string? violation = InspectJsonObjectProperties(element, scoping);
                    if (violation is not null)
                    {
                        return violation;
                    }

                    foreach (JsonProperty prop in element.EnumerateObject())
                    {
                        violation = InspectJsonElement(prop.Value, scoping, prop.Name, embeddedDepth);
                        if (violation is not null)
                        {
                            return violation;
                        }
                    }

                    return null;
                }

            case JsonValueKind.Array:
                {
                    foreach (JsonElement item in element.EnumerateArray())
                    {
                        string? violation = InspectJsonElement(item, scoping, parentPropertyName: null, embeddedDepth);
                        if (violation is not null)
                        {
                            return violation;
                        }
                    }

                    return null;
                }

            case JsonValueKind.String:
                return InspectEmbeddedJsonString(element, scoping, parentPropertyName, embeddedDepth);

            default:
                return null;
        }
    }

    private static string? InspectEmbeddedJsonString(
        JsonElement element,
        TenantScopingCaps scoping,
        string? parentPropertyName,
        int embeddedDepth)
    {
        if (element.GetString() is not { } raw || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        bool isExplicitJsonCarrier = IsExplicitJsonCarrierProperty(parentPropertyName);
        ReadOnlySpan<char> trimmed = raw.AsSpan().Trim();
        bool looksLikeJsonPayload = trimmed.Length >= 2
            && ((trimmed[0] == '{' && trimmed[^1] == '}')
                || (trimmed[0] == '[' && trimmed[^1] == ']')
                || (trimmed[0] == '"' && trimmed[^1] == '"' && (trimmed.Contains('{') || trimmed.Contains('['))));

        if (!isExplicitJsonCarrier && !looksLikeJsonPayload)
        {
            return null;
        }

        try
        {
            using var embeddedDoc = JsonDocument.Parse(raw, InspectionJsonOptions);
            if (embeddedDoc.RootElement.ValueKind is JsonValueKind.Object or JsonValueKind.Array or JsonValueKind.String)
            {
                if (embeddedDepth >= MaxEmbeddedJsonDepth)
                {
                    return "Embedded JSON payload exceeds maximum nesting depth for workspace subscription scoping inspection.";
                }

                return InspectJsonElement(embeddedDoc.RootElement, scoping, parentPropertyName: null, embeddedDepth + 1);
            }

            return null;
        }
        catch (JsonException ex)
        {
            if (isExplicitJsonCarrier || ex.Message.Contains("depth", StringComparison.OrdinalIgnoreCase))
            {
                return "Embedded JSON payload is malformed or exceeds maximum nesting depth and cannot be verified against workspace subscription scoping caps.";
            }

            return null;
        }
    }

    private static bool IsExplicitJsonCarrierProperty(string? propertyName) =>
        propertyName is not null
        && (string.Equals(propertyName, "usdmJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "usdm_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "rawUsdmJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "raw_usdm_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "protocolJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "protocol_json", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "designJson", StringComparison.OrdinalIgnoreCase)
            || string.Equals(propertyName, "design_json", StringComparison.OrdinalIgnoreCase));

    private static string? InspectJsonObjectProperties(JsonElement obj, TenantScopingCaps scoping)
    {
        if (scoping.Countries.Count > 0)
        {
            string? countryViolation = InspectCountryProperties(obj, scoping.Countries);
            if (countryViolation is not null)
            {
                return countryViolation;
            }
        }

        if (!string.IsNullOrWhiteSpace(scoping.StudyPhase))
        {
            string? phaseViolation = InspectStudyPhaseProperties(obj, scoping.StudyPhase);
            if (phaseViolation is not null)
            {
                return phaseViolation;
            }
        }

        if ((TryGetPositiveInt(obj, "study_duration_months", out int duration)
                || TryGetPositiveInt(obj, "studyDurationMonths", out duration)
                || TryGetPositiveInt(obj, "planned_duration_months", out duration)
                || TryGetPositiveInt(obj, "plannedDurationMonths", out duration))
            && duration > scoping.StudyDurationMonths)
        {
            return $"Study duration ({duration} months) exceeds the workspace subscription's contracted cap ({scoping.StudyDurationMonths} months).";
        }

        if ((TryGetPositiveInt(obj, "planned_sites", out int sites)
                || TryGetPositiveInt(obj, "plannedSites", out sites)
                || TryGetPositiveInt(obj, "target_site_count", out sites)
                || TryGetPositiveInt(obj, "targetSiteCount", out sites)
                || TryGetPositiveInt(obj, "site_count", out sites)
                || TryGetPositiveInt(obj, "siteCount", out sites))
            && sites > scoping.SiteCount)
        {
            return $"Planned site count ({sites}) exceeds the workspace subscription's contracted cap ({scoping.SiteCount}).";
        }

        if ((TryGetPositiveInt(obj, "planned_enrollment", out int participants)
                || TryGetPositiveInt(obj, "plannedEnrollment", out participants)
                || TryGetPositiveInt(obj, "target_enrollment", out participants)
                || TryGetPositiveInt(obj, "targetEnrollment", out participants)
                || TryGetPositiveInt(obj, "participant_count", out participants)
                || TryGetPositiveInt(obj, "participantCount", out participants))
            && participants > scoping.ParticipantCount)
        {
            return $"Planned participant count ({participants}) exceeds the workspace subscription's contracted cap ({scoping.ParticipantCount}).";
        }

        if ((TryGetPositiveInt(obj, "active_study_count", out int activeStudies)
                || TryGetPositiveInt(obj, "activeStudyCount", out activeStudies))
            && activeStudies > scoping.ActiveStudyCount)
        {
            return $"Active study count ({activeStudies}) exceeds the workspace subscription's contracted cap ({scoping.ActiveStudyCount}).";
        }

        return null;
    }

    private static string? InspectCountryProperties(JsonElement obj, IReadOnlyList<string> allowedCountries)
    {
        ReadOnlySpan<string> countryKeys = ["country", "country_code", "countryCode", "iso_country_code", "isoCountryCode"];
        foreach (string key in countryKeys)
        {
            if (!obj.TryGetProperty(key, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String
                && prop.GetString() is { } rawCountry
                && !string.IsNullOrWhiteSpace(rawCountry))
            {
                string trimmed = rawCountry.Trim();
                if (!IsContractedCountry(trimmed, allowedCountries))
                {
                    return FormatCountryViolation(trimmed, allowedCountries);
                }
            }
            else if (prop.ValueKind == JsonValueKind.Object
                && TryExtractUsdmCodeCandidates(prop, out List<string> candidates)
                && !candidates.Any(c => IsContractedCountry(c, allowedCountries)))
            {
                return FormatCountryViolation(candidates[0], allowedCountries);
            }
        }

        if (obj.TryGetProperty("countries", out JsonElement countriesEl) && countriesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in countriesEl.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String
                    && item.GetString() is { } entry
                    && !string.IsNullOrWhiteSpace(entry)
                    && !IsContractedCountry(entry.Trim(), allowedCountries))
                {
                    return FormatCountryViolation(entry.Trim(), allowedCountries);
                }

                if (item.ValueKind == JsonValueKind.Object
                    && TryExtractUsdmCodeCandidates(item, out List<string> candidates)
                    && !candidates.Any(c => IsContractedCountry(c, allowedCountries)))
                {
                    return FormatCountryViolation(candidates[0], allowedCountries);
                }
            }
        }

        return null;
    }

    private static string? InspectStudyPhaseProperties(JsonElement obj, string contractedPhase)
    {
        ReadOnlySpan<string> phaseKeys = ["study_phase", "studyPhase", "phase"];
        foreach (string key in phaseKeys)
        {
            if (!obj.TryGetProperty(key, out JsonElement prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String
                && prop.GetString() is { } rawPhase
                && !string.IsNullOrWhiteSpace(rawPhase))
            {
                string trimmed = rawPhase.Trim();
                if (!string.Equals(trimmed, contractedPhase, StringComparison.OrdinalIgnoreCase))
                {
                    return $"Study phase '{trimmed}' does not match the workspace subscription's contracted phase ('{contractedPhase}').";
                }
            }
            else if (prop.ValueKind == JsonValueKind.Object
                && !string.Equals(key, "phase", StringComparison.Ordinal)
                && TryExtractUsdmCodeCandidates(prop, out List<string> candidates)
                && !candidates.Any(c => string.Equals(c, contractedPhase, StringComparison.OrdinalIgnoreCase)))
            {
                return $"Study phase '{candidates[0]}' does not match the workspace subscription's contracted phase ('{contractedPhase}').";
            }
        }

        return null;
    }

    private static bool TryExtractUsdmCodeCandidates(JsonElement codeOrAliasObj, out List<string> candidates)
    {
        candidates = [];
        if (codeOrAliasObj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (codeOrAliasObj.TryGetProperty("standardCode", out JsonElement stdCode) && stdCode.ValueKind == JsonValueKind.Object)
        {
            AppendCodeAndDecode(stdCode, candidates);
        }

        AppendCodeAndDecode(codeOrAliasObj, candidates);
        return candidates.Count > 0;
    }

    private static void AppendCodeAndDecode(JsonElement codeObj, List<string> candidates)
    {
        if (TryGetNonBlankString(codeObj, "decode", out string? decode) && !candidates.Contains(decode!, StringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(decode!);
        }

        if (TryGetNonBlankString(codeObj, "code", out string? code) && !candidates.Contains(code!, StringComparer.OrdinalIgnoreCase))
        {
            candidates.Add(code!);
        }
    }

    private static string FormatCountryViolation(string candidate, IReadOnlyList<string> allowedCountries) =>
        $"Country '{candidate}' is outside the workspace subscription's contracted countries ({string.Join(", ", allowedCountries)}).";

    private static bool IsContractedCountry(string candidate, IReadOnlyList<string> allowed) =>
        allowed.Any(c => string.Equals(c, candidate, StringComparison.OrdinalIgnoreCase));

    private static bool TryGetNonBlankString(JsonElement obj, string propertyName, out string? value)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement prop)
            && prop.ValueKind == JsonValueKind.String
            && prop.GetString() is { } raw
            && !string.IsNullOrWhiteSpace(raw))
        {
            value = raw.Trim();
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryGetPositiveInt(JsonElement obj, string propertyName, out int value)
    {
        if (obj.TryGetProperty(propertyName, out JsonElement prop)
            && prop.ValueKind == JsonValueKind.Number
            && prop.TryGetInt32(out int parsed)
            && parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }

    private static Task WriteProblemAsync(HttpContext context, string code, string title, string detail)
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/problem+json";
        var explanation = RbacExplanationBuilder.ForSubscriptionDenial(
            detail,
            "Stay within the workspace subscription's contracted study, site, country, and participant scoping caps.",
            "Ask a workspace administrator to amend the workspace subscription scoping caps.",
            "subscription.amend");
        return JsonSerializer.SerializeAsync(
            context.Response.Body,
            new
            {
                type = $"https://cadence.clinical/errors/{code}",
                title,
                status = StatusCodes.Status403Forbidden,
                detail,
                code,
                explanation = ProblemExplanation.From(explanation),
            },
            cancellationToken: context.RequestAborted);
    }
}
