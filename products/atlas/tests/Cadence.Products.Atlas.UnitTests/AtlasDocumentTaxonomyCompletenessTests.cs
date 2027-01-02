using System;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database.Tenancy;
using Cadence.Products.Atlas.Contracts;
using Cadence.Products.Atlas.Endpoints;
using Cadence.Security.Authentication;
using Cadence.Testing.Security;
using Cadence.TestSupport.Hosting;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Atlas.UnitTests;

/// <summary>
/// Verifies canonical DIA TMF v3.3.1 enforcement, persisted filing completeness reporting,
/// and immutable version &amp; 21 CFR Part 11 signature evidence in Cadence Atlas.
/// </summary>
public sealed class AtlasDocumentTaxonomyCompletenessTests : IAsyncLifetime
{
    private const string Reason = "Atlas DIA TMF filing completeness and signature evidence verification";

    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-doc-tax-{Guid.NewGuid():N}",
            writeLock: new AtlasTestHostHelper.AlwaysWritableClinicalLock());

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "ctm-atlas-doc", "atlas.documents.read");
        store.Grant(tenantId, "ctm-atlas-doc", "atlas.documents.write");
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task AtlasDocumentEndpoints_RejectInvalidDiaTmfCode_EvaluateCompleteness_AndExposeSignatureEvidence()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();

        var identity = new GatewayIdentity(
            UserId: "ctm-atlas-doc",
            Roles: ["CTM"],
            SiteIds: [siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyId.Value.ToString("D")]);

        using HttpClient client = _host.CreateSignedClient(identity);

        // 1. Invalid DIA TMF code -> 400 Bad Request.
        HttpResponseMessage invalidResp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "99.99.99",
                "Invalid Artifact",
                "bad.pdf",
                "application/pdf",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.7 invalid")),
                Reason),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. File signed APPROVED FDA Form 1572 (05.02.01) and DRAFT Financial Disclosure (05.02.02).
        DateTimeOffset signedAt = new(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);
        HttpResponseMessage file1572Resp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.01",
                "Signed FDA Form 1572",
                "fda-1572.pdf",
                "application/pdf",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.7 FDA 1572")),
                Reason,
                Status: "APPROVED",
                Signer: "Dr. Elena Vance, MD",
                SignedAtUtc: signedAt,
                SignatureReceiptId: "sig-rcpt-1572",
                SignatureManifestation: "Signed by Dr. Elena Vance, MD for Site Activation"),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        file1572Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        EssentialDocumentDescriptor? filed1572 = await file1572Resp.Content.ReadFromJsonAsync<EssentialDocumentDescriptor>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        filed1572.Should().NotBeNull();
        filed1572!.TmfZone.Should().Be(5);
        filed1572.TmfSection.Should().Be("05.02");
        filed1572.ArtifactName.Should().Be("FDA Form 1572");
        filed1572.Signer.Should().Be("Dr. Elena Vance, MD");

        HttpResponseMessage fileDraftResp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.02",
                "Draft Financial Disclosure",
                "fin-disc-draft.pdf",
                "application/pdf",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.7 draft")),
                Reason,
                Status: "DRAFT"),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        fileDraftResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // 3. Completeness endpoint counts only APPROVED 05.02.01, not DRAFT 05.02.02.
        HttpResponseMessage compResp = await client.GetAsync(
            $"/api/v1/atlas/documents/studies/{studyId.Value:D}/completeness?siteKey={siteId.Value:D}&expectedArtifactCodes=05.02.01,05.02.02",
            ct);
        compResp.StatusCode.Should().Be(HttpStatusCode.OK);
        AtlasFilingCompletenessReport? report = await compResp.Content.ReadFromJsonAsync<AtlasFilingCompletenessReport>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        report.Should().NotBeNull();
        report!.TaxonomyEdition.Should().Be("v3.3.1");
        report.IsComplete.Should().BeFalse();
        report.ExpectedCount.Should().Be(2);
        report.PresentCount.Should().Be(1);
        report.CompletenessPercentage.Should().Be(50.0);
        report.PresentArtifacts.Should().Equal("FDA Form 1572");
        report.MissingArtifacts.Should().Equal("Financial Disclosure");

        // 4. Signature evidence endpoint returns immutable version + Part 11 signature details.
        HttpResponseMessage sigResp = await client.GetAsync(
            $"/api/v1/atlas/documents/{filed1572.DocumentId:D}/signature-evidence",
            ct);
        sigResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EssentialDocumentSignatureEvidence? evidence = await sigResp.Content.ReadFromJsonAsync<EssentialDocumentSignatureEvidence>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        evidence.Should().NotBeNull();
        evidence!.DocumentId.Should().Be(filed1572.DocumentId);
        evidence.TmfZoneCode.Should().Be("05.02.01");
        evidence.ArtifactName.Should().Be("FDA Form 1572");
        evidence.IsSigned.Should().BeTrue();
        evidence.Signer.Should().Be("Dr. Elena Vance, MD");
        evidence.SignatureReceiptId.Should().Be("sig-rcpt-1572");
        evidence.SignatureManifestation.Should().Contain("Site Activation");
        evidence.Sha256Digest.Should().Be(filed1572.Sha256Digest);
        evidence.AuditBlockHash.Should().Be(filed1572.AuditBlockHash);

        // 5. Invalid expected code in completeness query -> 400 Bad Request.
        HttpResponseMessage badCompResp = await client.GetAsync(
            $"/api/v1/atlas/documents/studies/{studyId.Value:D}/completeness?expectedArtifactCodes=99.99.99",
            ct);
        badCompResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }
}
