using System;
using System.Collections.Generic;
using System.Linq;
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
/// Verifies canonical DIA TMF v3.3.1 enforcement, client signature/approval assertion rejection,
/// original-byte content download, single-use Part 11 sign-off, persisted filing completeness reporting,
/// and immutable version &amp; 21 CFR Part 11 signature evidence in Cadence Atlas.
/// </summary>
public sealed class AtlasDocumentTaxonomyCompletenessTests : IAsyncLifetime
{
    private const string Reason = "Atlas DIA TMF filing completeness and signature evidence verification";

    private SingleProductTestHost _host = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AtlasTestHostHelper.StartAtlasHostAsync($"atlas-doc-tax-{Guid.NewGuid():N}");

        IGxPAuthorityStore store = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "ctm-atlas-doc", "atlas.documents.read");
        store.Grant(tenantId, "ctm-atlas-doc", "atlas.documents.write");
        store.Grant(tenantId, "qc-atlas-approver", "atlas.documents.read");
        store.Grant(tenantId, "qc-atlas-approver", "atlas.documents.sign_off");
    }

    public ValueTask DisposeAsync() => _host.DisposeAsync();

    [Fact]
    public async Task AtlasDocumentEndpoints_EnforceDraftDefault_RejectClientSignatures_DownloadContent_AndRequirePart11SignOff()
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

        // 1b. Client-asserted APPROVED status or signature fields -> 400 ATLAS.CLIENT_SIGNATURE_ASSERTION_FORBIDDEN.
        HttpResponseMessage forgedApprovalResp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.01",
                "Forged Approved FDA 1572",
                "fda-1572.pdf",
                "application/pdf",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.7 forged")),
                Reason,
                Status: "APPROVED"),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        forgedApprovalResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await forgedApprovalResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLIENT_SIGNATURE_ASSERTION_FORBIDDEN");

        HttpResponseMessage forgedSigResp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.01",
                "Forged Signed FDA 1572",
                "fda-1572.pdf",
                "application/pdf",
                Convert.ToBase64String(Encoding.UTF8.GetBytes("%PDF-1.7 forged sig")),
                Reason,
                Signer: "Dr. Spoofed PI",
                SignedAtUtc: new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero),
                SignatureReceiptId: "sig-spoofed"),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        forgedSigResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await forgedSigResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CLIENT_SIGNATURE_ASSERTION_FORBIDDEN");

        // 2. Upload FDA Form 1572 (05.02.01) -> defaults to DRAFT with null signature fields.
        byte[] fda1572Bytes = Encoding.UTF8.GetBytes("%PDF-1.7 FDA 1572 original binary bytes");
        HttpResponseMessage file1572Resp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.01",
                "FDA Form 1572",
                "../fda-1572.pdf",
                "application/pdf",
                Convert.ToBase64String(fda1572Bytes),
                Reason),
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        file1572Resp.StatusCode.Should().Be(HttpStatusCode.Created);
        EssentialDocumentDescriptor? filed1572 = await file1572Resp.Content.ReadFromJsonAsync<EssentialDocumentDescriptor>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        filed1572.Should().NotBeNull();
        filed1572!.Status.Should().Be("DRAFT");
        filed1572.TmfZone.Should().Be(5);
        filed1572.TmfSection.Should().Be("05.02");
        filed1572.ArtifactName.Should().Be("FDA Form 1572");
        filed1572.Signer.Should().BeNull();
        filed1572.SignedAtUtc.Should().BeNull();
        filed1572.SignatureReceiptId.Should().BeNull();

        // 2b. Download original bytes via GET /content with verified X-Content-Sha256 and sanitized filename.
        HttpResponseMessage downloadResp = await client.GetAsync(
            $"/api/v1/atlas/documents/{filed1572.DocumentId:D}/content",
            ct);
        downloadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        downloadResp.Content.Headers.ContentType?.MediaType.Should().Be("application/pdf");
        downloadResp.Content.Headers.ContentDisposition?.FileName.Should().Be("fda-1572.pdf");
        downloadResp.Headers.GetValues("X-Content-Sha256").Single().Should().Be(filed1572.Sha256Digest);
        byte[] downloadedBytes = await downloadResp.Content.ReadAsByteArrayAsync(ct);
        downloadedBytes.Should().Equal(fda1572Bytes);

        // 2c. Upload DRAFT Financial Disclosure (05.02.02).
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
        EssentialDocumentDescriptor? draftFinDisc = await fileDraftResp.Content.ReadFromJsonAsync<EssentialDocumentDescriptor>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        draftFinDisc.Should().NotBeNull();

        // 3. Sign-off endpoint enforces distinct atlas.documents.sign_off capability (403), separation of duties (409),
        //    closed Part 11 signing intents (400 leaving DRAFT), X-Sig-Token (401), X-Change-Reason (400), and optimistic concurrency (409).
        string signOffPath = $"/api/v1/atlas/documents/{filed1572.DocumentId:D}/sign-off";

        // 3a. Uploader with only atlas.documents.write (no atlas.documents.sign_off) -> 403 Forbidden.
        string uploaderNoCapSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["CTM"]);
        using (HttpClient noCapClient = _host.CreateSignedClient(identity with { SigToken = uploaderNoCapSigToken }))
        {
            HttpResponseMessage forbiddenResp = await noCapClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            forbiddenResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // 3b. Even if the uploader is granted atlas.documents.sign_off, self-approval is rejected with 409 Conflict.
        IGxPAuthorityStore authorityStore = _host.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        authorityStore.Grant(tenantId, identity.UserId, "atlas.documents.sign_off");

        string selfApproveSigToken = TestSecurityContext.CreateSigToken(
            userId: identity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["CTM"]);
        using (HttpClient selfApproveClient = _host.CreateSignedClient(identity with { SigToken = selfApproveSigToken }))
        {
            HttpResponseMessage selfApproveResp = await selfApproveClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            selfApproveResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await selfApproveResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.DOCUMENT_SELF_APPROVAL_FORBIDDEN");
        }

        var approverIdentity = new GatewayIdentity(
            UserId: "qc-atlas-approver",
            Roles: ["QA"],
            SiteIds: [siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyId.Value.ToString("D")]);

        using (HttpClient unsignedApproverClient = _host.CreateSignedClient(approverIdentity))
        {
            HttpResponseMessage unsignedSignOffResp = await unsignedApproverClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            unsignedSignOffResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        string noReasonSigToken = TestSecurityContext.CreateSigToken(
            userId: approverIdentity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["QA"]);
        using (HttpClient noReasonClient = _host.CreateSignedClient(approverIdentity with { ChangeReason = null, SigToken = noReasonSigToken }))
        {
            HttpResponseMessage noReasonResp = await noReasonClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            noReasonResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await noReasonResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.CHANGE_REASON_REQUIRED");
        }

        // 3c. Unknown signing intent (e.g. REJECT) -> 400 Bad Request and leaves the row in DRAFT.
        string unknownIntentSigToken = TestSecurityContext.CreateSigToken(
            userId: approverIdentity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["QA"]);
        using (HttpClient unknownIntentClient = _host.CreateSignedClient(approverIdentity with { SigToken = unknownIntentSigToken }))
        {
            HttpResponseMessage unknownIntentResp = await unknownIntentClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("REJECT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            unknownIntentResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await unknownIntentResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.INVALID_SIGN_OFF_REQUEST");
        }

        EssentialDocumentDescriptor? stillDraft = await client.GetFromJsonAsync<EssentialDocumentDescriptor>(
            $"/api/v1/atlas/documents/{filed1572.DocumentId:D}",
            SingleProductTestHost.PlatformJsonOptions,
            ct);
        stillDraft.Should().NotBeNull();
        stillDraft!.Status.Should().Be("DRAFT");
        stillDraft.VersionIndex.Should().Be(1);

        string staleVersionSigToken = TestSecurityContext.CreateSigToken(
            userId: approverIdentity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["QA"]);
        using (HttpClient staleVersionClient = _host.CreateSignedClient(approverIdentity with { SigToken = staleVersionSigToken }))
        {
            HttpResponseMessage staleResp = await staleVersionClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 99),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            staleResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await staleResp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.DOCUMENT_VERSION_CONFLICT");
        }

        // 3d. Valid single-use Part 11 sign-off by a second actor transitions DRAFT -> APPROVED and binds version + digest.
        string validSigToken = TestSecurityContext.CreateSigToken(
            userId: approverIdentity.UserId,
            action: signOffPath,
            semanticAction: "atlas.documents.sign_off",
            roles: ["QA"]);
        EssentialDocumentDescriptor? signed1572;
        using (HttpClient signedClient = _host.CreateSignedClient(approverIdentity with { SigToken = validSigToken }))
        {
            HttpResponseMessage signOffResp = await signedClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 1),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            signOffResp.StatusCode.Should().Be(HttpStatusCode.OK);
            signed1572 = await signOffResp.Content.ReadFromJsonAsync<EssentialDocumentDescriptor>(
                SingleProductTestHost.PlatformJsonOptions, ct);
            signed1572.Should().NotBeNull();
            signed1572!.Status.Should().Be("APPROVED");
            signed1572.VersionIndex.Should().Be(2);
            signed1572.Signer.Should().Be(approverIdentity.UserId);
            signed1572.SignedAtUtc.Should().NotBeNull();
            signed1572.SignatureReceiptId.Should().NotBeNullOrWhiteSpace();
            signed1572.SignatureManifestation.Should().Contain($"doc={filed1572.DocumentId:D}");
            signed1572.SignatureManifestation.Should().Contain("v=2");
            signed1572.SignatureManifestation.Should().Contain($"sha256={filed1572.Sha256Digest}");

            // Replaying the same X-Sig-Token must fail closed (401).
            HttpResponseMessage replayResp = await signedClient.PostAsJsonAsync(
                signOffPath,
                new SignOffEssentialDocumentRequest("APPROVE_ESSENTIAL_DOCUMENT", ExpectedVersionIndex: 2),
                SingleProductTestHost.PlatformJsonOptions,
                ct);
            replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // 4. Completeness endpoint counts only APPROVED 05.02.01, not DRAFT 05.02.02.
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

        // 5. Signature evidence reports IsSigned=true for signed 05.02.01 and IsSigned=false for unsigned DRAFT 05.02.02.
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
        evidence.VersionIndex.Should().Be(2);
        evidence.Status.Should().Be("APPROVED");
        evidence.IsSigned.Should().BeTrue();
        evidence.Signer.Should().Be(approverIdentity.UserId);
        evidence.SignatureReceiptId.Should().Be(signed1572!.SignatureReceiptId);
        evidence.SignatureManifestation.Should().Contain("APPROVE_ESSENTIAL_DOCUMENT");
        evidence.Sha256Digest.Should().Be(filed1572.Sha256Digest);

        HttpResponseMessage draftSigResp = await client.GetAsync(
            $"/api/v1/atlas/documents/{draftFinDisc!.DocumentId:D}/signature-evidence",
            ct);
        draftSigResp.StatusCode.Should().Be(HttpStatusCode.OK);
        EssentialDocumentSignatureEvidence? draftEvidence = await draftSigResp.Content.ReadFromJsonAsync<EssentialDocumentSignatureEvidence>(
            SingleProductTestHost.PlatformJsonOptions, ct);
        draftEvidence.Should().NotBeNull();
        draftEvidence!.IsSigned.Should().BeFalse();
        draftEvidence.Status.Should().Be("DRAFT");
        draftEvidence.Signer.Should().BeNull();

        // 6. Invalid expected code in completeness query -> 400 Bad Request.
        HttpResponseMessage badCompResp = await client.GetAsync(
            $"/api/v1/atlas/documents/studies/{studyId.Value:D}/completeness?expectedArtifactCodes=99.99.99",
            ct);
        badCompResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task AtlasDocumentEndpoints_RejectOversizedPayload_WithHttp413PayloadTooLarge()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using SingleProductTestHost limitedHost = await AtlasTestHostHelper.StartAtlasHostAsync(
            $"atlas-doc-limit-{Guid.NewGuid():N}",
            cancellationToken: ct,
            configureBuilder: builder => builder.UseSetting("Atlas:Documents:MaxPayloadBytes", "32"));

        IGxPAuthorityStore store = limitedHost.Services.GetRequiredService<IGxPAuthorityStore>();
        var tenantId = new ClinicalTenantId(StandaloneTenantModelExtensions.ParseOrEmpty(TestSecurityContext.TenantCode));
        store.Grant(tenantId, "ctm-atlas-limit", "atlas.documents.write");

        var studyId = ClinicalStudyId.New();
        var siteId = ClinicalSiteId.New();
        var identity = new GatewayIdentity(
            UserId: "ctm-atlas-limit",
            Roles: ["CTM"],
            SiteIds: [siteId.Value.ToString("D")],
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: [studyId.Value.ToString("D")]);
        using HttpClient client = limitedHost.CreateSignedClient(identity);

        HttpResponseMessage resp = await client.PostAsJsonAsync(
            "/api/v1/atlas/documents",
            new AtlasEndpoints.FileEssentialDocumentBody(
                studyId.Value,
                siteId.Value,
                "05.02.01",
                "Oversized FDA Form 1572",
                "oversized-1572.pdf",
                "application/pdf",
                Convert.ToBase64String(new byte[64]),
                Reason),
            SingleProductTestHost.PlatformJsonOptions,
            ct);

        resp.StatusCode.Should().Be(HttpStatusCode.RequestEntityTooLarge);
        (await resp.Content.ReadAsStringAsync(ct)).Should().Contain("ATLAS.DOCUMENT_PAYLOAD_TOO_LARGE");
    }
}
