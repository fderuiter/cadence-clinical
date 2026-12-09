using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Knowledge.Infrastructure;

public interface IEtmfTrainingIngestClient
{
    Task<string> IngestTrainingCertificateAsync(
        string? tenantCode,
        string studyCode,
        string siteCode,
        string assignmentId,
        byte[] signedPdfBytes,
        string reasonForChange,
        CancellationToken ct);
}

public sealed class HttpEtmfTrainingIngestClient(
    HttpClient httpClient,
    IOptionsMonitor<GatewayAuthenticationOptions> gatewayOptions,
    IClock clock) : IEtmfTrainingIngestClient
{
    private static readonly string[] DefaultProductFamilies =
    [
        nameof(ProductFamily.Blueprint),
        nameof(ProductFamily.Capture),
        nameof(ProductFamily.Orbit),
        nameof(ProductFamily.Assure),
    ];

    public async Task<string> IngestTrainingCertificateAsync(
        string? tenantCode,
        string studyCode,
        string siteCode,
        string assignmentId,
        byte[] signedPdfBytes,
        string reasonForChange,
        CancellationToken ct)
    {
        string normalizedReason = reasonForChange.Trim().Length >= 10
            ? reasonForChange.Trim()
            : $"21 CFR Part 11 training certificate filing: {reasonForChange.Trim()}";

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/etmf/ingest")
        {
            Content = JsonContent.Create(new
            {
                filename = $"Training_Certificate_{assignmentId}.pdf",
                content = (string?)null,
                studyId = studyCode,
                siteId = siteCode,
                mimeType = "application/pdf",
                zone = 5,
                section = "05.02",
                artifactCode = "05.02.04",
                artifactType = "Site Staff Qualification and Training Record",
                taxonomyVersion = "v3.2.0-complete",
                reasonForChange = normalizedReason,
                contentBase64 = Convert.ToBase64String(signedPdfBytes),
            }),
        };

        string? secret = gatewayOptions.CurrentValue.GatewaySecret;
        if (!string.IsNullOrWhiteSpace(secret))
        {
            var identity = new GatewayIdentity(
                UserId: TrustOperators.KnowledgeTrainingOperator.Id,
                Roles: [RoleNormalization.ROLE_SYSADMIN],
                SiteIds: [siteCode],
                TenantId: tenantCode ?? string.Empty,
                ChangeReason: normalizedReason,
                StudyIds: [studyCode],
                TenantReadOnly: false,
                ProductFamilies: DefaultProductFamilies);

            foreach (var header in identity.ToSignedHeaders(clock.UtcNow, GatewayIdentity.EncodeSecret(secret)))
            {
                request.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
        }
        else
        {
            request.Headers.TryAddWithoutValidation(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(normalizedReason));
        }

        using var response = await httpClient.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var doc = await response.Content.ReadFromJsonAsync<WireEtmfDocument>(cancellationToken: ct).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(doc?.Id)
            ? doc.Id!
            : $"DOC-050204-{assignmentId}";
    }

    private sealed record WireEtmfDocument(string? Id);
}

public static class KnowledgeTrainingServiceCollectionExtensions
{
    public static IServiceCollection AddKnowledgeTrainingClients(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        string? kernelUrl = configuration["KERNEL_SERVICE_URL"] ?? configuration["Services:KernelUrl"];
        if (!string.IsNullOrWhiteSpace(kernelUrl))
        {
            services.AddHttpClient<IKnowledgeKernelTrustClient, HttpKnowledgeKernelTrustClient>(client =>
            {
                client.BaseAddress = new Uri(kernelUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(15);
            });
        }
        else
        {
            services.AddSingleton<InMemoryKnowledgeKernelTrustClient>();
            services.AddSingleton<IKnowledgeKernelTrustClient>(sp => sp.GetRequiredService<InMemoryKnowledgeKernelTrustClient>());
        }

        string? etmfUrl = configuration["ETMF_SERVICE_URL"] ?? configuration["Services:EtmfUrl"];
        if (!string.IsNullOrWhiteSpace(etmfUrl))
        {
            services.AddHttpClient<IEtmfTrainingIngestClient, HttpEtmfTrainingIngestClient>(client =>
            {
                client.BaseAddress = new Uri(etmfUrl, UriKind.Absolute);
                client.Timeout = TimeSpan.FromSeconds(15);
            });
        }
        else
        {
            services.AddSingleton<InMemoryEtmfTrainingIngestClient>();
            services.AddSingleton<IEtmfTrainingIngestClient>(sp => sp.GetRequiredService<InMemoryEtmfTrainingIngestClient>());
        }

        return services;
    }
}
