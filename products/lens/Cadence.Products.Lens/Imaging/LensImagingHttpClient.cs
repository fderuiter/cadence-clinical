using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;

using Microsoft.Extensions.DependencyInjection;

namespace Cadence.Products.Lens.Imaging;

/// <summary>Registers the verified server-to-server Lens imaging evidence reader.</summary>
public static class LensImagingHttpClientRegistration
{
    /// <summary>
    /// Adds the Imaging client at its configured private address. The host supplies request authentication
    /// by attaching its gateway identity handler to the returned client builder.
    /// </summary>
    public static IHttpClientBuilder AddLensImagingEvidenceClient(this IServiceCollection services, Uri baseAddress)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(baseAddress);
        if (!baseAddress.IsAbsoluteUri
            || (baseAddress.Scheme != Uri.UriSchemeHttps && baseAddress.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrEmpty(baseAddress.UserInfo)
            || !string.IsNullOrEmpty(baseAddress.Query)
            || !string.IsNullOrEmpty(baseAddress.Fragment))
        {
            throw new ArgumentException("An absolute HTTP or HTTPS Imaging service address is required.", nameof(baseAddress));
        }

        return services.AddHttpClient<ILensImagingEvidenceSource, LensImagingHttpClient>(client =>
        {
            client.BaseAddress = baseAddress;
            client.Timeout = TimeSpan.FromSeconds(10);
        }).ConfigurePrimaryHttpMessageHandler(static () => new HttpClientHandler { AllowAutoRedirect = false });
    }
}

internal sealed class LensImagingHttpClient(HttpClient client) : ILensImagingEvidenceSource
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    public async Task<LensImagingEvidence?> FindEvidenceAsync(
        ClinicalTenantId tenantKey,
        LensImagingReviewRequest request,
        CancellationToken cancellationToken)
    {
        JsonElement? certificateResponse = await GetAsync(
            $"/api/v1/imaging/certificates/{request.DeidentificationCertificateId:D}", cancellationToken).ConfigureAwait(false);
        if (certificateResponse is not { } envelope
            || !Flag(envelope, "isSignatureValid")
            || !Member(envelope, "certificate", out JsonElement certificate)
            || !IsId(Text(certificate, "id"), request.DeidentificationCertificateId)
            || !IsId(Text(certificate, "studyEnvelopeId"), request.ArtifactRevisionId)
            || !IsInScope(certificate, request)
            || Text(certificate, "targetSha256") is not { } targetSha256)
        {
            return null;
        }

        JsonElement? sessionResponse = await GetAsync(
            $"/api/v1/imaging/adjudications/{request.AdjudicationSessionId:D}", cancellationToken).ConfigureAwait(false);
        if (sessionResponse is not { } session
            || !IsId(Text(session, "id"), request.AdjudicationSessionId)
            || !IsId(Text(session, "tenantId"), tenantKey.Value)
            || !IsId(Text(session, "studyEnvelopeId"), request.ArtifactRevisionId)
            || !IsInScope(session, request)
            || Text(session, "reader1Status") != "COMPLETED"
            || Text(session, "reader2Status") != "COMPLETED"
            || Text(session, "reader1AssessmentJson") is not { Length: > 0 } readerOneJson
            || Text(session, "reader2AssessmentJson") is not { Length: > 0 } readerTwoJson)
        {
            return null;
        }

        LensImagingReader? readerOne = JsonSerializer.Deserialize<LensImagingReader>(readerOneJson, WireJson);
        LensImagingReader? readerTwo = JsonSerializer.Deserialize<LensImagingReader>(readerTwoJson, WireJson);
        return readerOne is not null && readerTwo is not null
            && string.Equals(readerOne.ReaderId, Text(session, "reader1Id"), StringComparison.Ordinal)
            && string.Equals(readerTwo.ReaderId, Text(session, "reader2Id"), StringComparison.Ordinal)
            ? new LensImagingEvidence(targetSha256, readerOne, readerTwo)
            : null;
    }

    private async Task<JsonElement?> GetAsync(string path, CancellationToken cancellationToken)
    {
        using HttpResponseMessage response = await client.GetAsync(path, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        JsonElement body = await response.Content.ReadFromJsonAsync<JsonElement>(WireJson, cancellationToken).ConfigureAwait(false);
        return body.ValueKind == JsonValueKind.Object ? body : null;
    }

    // Imaging's wire scope fields are read by name so Lens never re-declares string kernel identifiers (K-XS-1).
    private static bool IsInScope(JsonElement evidence, LensImagingReviewRequest request) =>
        IsId(Text(evidence, "studyId"), request.StudyKey.Value)
        && IsId(Text(evidence, "siteId"), request.SiteKey.Value)
        && IsId(Text(evidence, "subjectId"), request.ParticipantKey.Value);

    private static bool Member(JsonElement element, string name, out JsonElement value)
    {
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return value.ValueKind != JsonValueKind.Null;
            }
        }

        value = default;
        return false;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && Member(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool Flag(JsonElement element, string name) =>
        Member(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static bool IsId(string? actual, Guid expected) => Guid.TryParse(actual, out Guid parsed) && parsed == expected;
}
