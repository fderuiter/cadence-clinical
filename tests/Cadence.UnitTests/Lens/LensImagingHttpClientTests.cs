using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Lens.Contracts;
using Cadence.Products.Lens.Imaging;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Lens;

public sealed class LensImagingHttpClientTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [KernelRule("K-PROV-1")]
    public async Task EvidenceRequiresVerifiedCertificateAndAnAssessmentForTheSameEnvelope(
        bool validSignature, bool bindsEnvelope, bool returnsEvidence)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ClinicalTenantId tenant = ClinicalTenantId.New();
        var request = new LensImagingReviewRequest(
            ClinicalStudyId.New(), ClinicalSiteId.New(), ClinicalParticipantId.New(),
            Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Document source review");
        var first = new LensImagingReader("reader-1", 30m, "PR", false);
        var second = new LensImagingReader("reader-2", 31m, "PR", false);
        string digest = new('A', 64);

        using var transport = new ImagingTransport(uri =>
        {
            if (uri.AbsolutePath == $"/api/v1/imaging/certificates/{request.DeidentificationCertificateId:D}")
            {
                return JsonContent.Create(new
                {
                    IsSignatureValid = validSignature,
                    Certificate = new
                    {
                        Id = request.DeidentificationCertificateId,
                        StudyEnvelopeId = request.ArtifactRevisionId,
                        StudyId = request.StudyKey.ToString(),
                        SiteId = request.SiteKey.ToString(),
                        SubjectId = request.ParticipantKey.ToString(),
                        TargetSha256 = digest,
                    },
                });
            }

            uri.AbsolutePath.Should().Be($"/api/v1/imaging/adjudications/{request.AdjudicationSessionId:D}");
            return JsonContent.Create(new
            {
                Id = request.AdjudicationSessionId,
                StudyEnvelopeId = bindsEnvelope ? request.ArtifactRevisionId : Guid.NewGuid(),
                TenantId = tenant.ToString(),
                StudyId = request.StudyKey.ToString(),
                SiteId = request.SiteKey.ToString(),
                SubjectId = request.ParticipantKey.ToString(),
                Reader1Status = "COMPLETED",
                Reader2Status = "COMPLETED",
                Reader1Id = first.ReaderId,
                Reader2Id = second.ReaderId,
                Reader1AssessmentJson = JsonSerializer.Serialize(first),
                Reader2AssessmentJson = JsonSerializer.Serialize(second),
            });
        });
        using var http = new HttpClient(transport, disposeHandler: false)
        {
            BaseAddress = new Uri("https://private-imaging.example"),
        };
        var client = new LensImagingHttpClient(http);
        LensImagingEvidence? evidence = await client.FindEvidenceAsync(tenant, request, ct);

        evidence.Should().Be(returnsEvidence ? new LensImagingEvidence(digest, first, second) : null);
    }

    private sealed class ImagingTransport(Func<Uri, JsonContent> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            request.Method.Should().Be(HttpMethod.Get);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = respond(request.RequestUri!) });
        }
    }
}
