using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Etmf;

public sealed partial class EtmfStorageAndEndpointsTests
{
    [Fact]
    public async Task IngestAndStageQc_EnforceRegulatoryMimeAllowlist_VerifyPdfMagicBytes_AndRejectHtmlOrSvgUploads()
    {
        var ct = TestContext.Current.CancellationToken;
        var crcClient = CreateClient(["crc"], [StudyId], [SiteId], "crc.security");

        // 1. Reject HTML upload disguised with .pdf filename on POST /api/v1/etmf/ingest -> 400/415
        var htmlIngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "protocol-canary.pdf",
                Content: "<!doctype html><html><body><script>alert(1)</script></body></html>",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "TEXT/HTML",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason),
            ct);
        ((int)htmlIngestResp.StatusCode).Should().BeOneOf(400, 415);

        // 2. Reject SVG upload on POST /api/v1/etmf/intelligence/stage-qc -> 400/415
        var svgStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "<svg onload=\"alert(1)\"><rect width=\"10\" height=\"10\"/></svg>",
                Filename: "site-form-canary.svg",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "image/svg+xml",
                ReasonForChange: Reason),
            ct);
        ((int)svgStageResp.StatusCode).Should().BeOneOf(400, 415);

        // 3. Reject spoofed application/pdf uploads containing HTML/SVG markup or missing %PDF- magic bytes
        var spoofedHtmlPdfResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "protocol-canary.pdf",
                Content: "<!doctype html><html><body>spoofed</body></html>",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason),
            ct);
        spoofedHtmlPdfResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var nonPdfBinary = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var nonMagicIngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "spoofed-binary.pdf",
                Content: null,
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: nonPdfBinary),
            ct);
        nonMagicIngestResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var nonMagicStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: null,
                Filename: "spoofed-stage.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                ReasonForChange: Reason,
                ContentBase64: nonPdfBinary),
            ct);
        nonMagicStageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            (await db.TmfDocuments.CountAsync(ct)).Should().Be(0);
        }

        // 4. Canonicalize allowlisted text/plain and DOCX uploads and emit hardened download headers
        var textIngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "monitoring_visit_notes.txt",
                Content: "Site monitoring visit follow-up summary.",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "TEXT/PLAIN; charset=utf-8",
                Zone: 5,
                Section: "05.02",
                ArtifactCode: "05.02.04",
                ArtifactType: "Delegation of Authority Log",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason),
            ct);
        textIngestResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var textDoc = await textIngestResp.Content.ReadFromJsonAsync<EtmfDocView>(ct);
        textDoc!.MimeType.Should().Be("text/plain");

        var docxBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x06, 0x00 };
        var docxStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "Protocol synopsis draft",
                Filename: "protocol_synopsis.docx",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(docxBytes)),
            ct);
        docxStageResp.StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task TextOnlyPdfSubmissions_AreRejectedBeforeStorage_OnStageQcAndIngest_WhileValidPdfHeaderSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var crcClient = CreateClient(["crc"], [StudyId], [SiteId], "crc.pdf.guard");
        _webhookRecorder.Calls.Clear();

        // 1. Stage-QC text-only upload explicitly declared as application/pdf -> 400 Bad Request
        var explicitPdfStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 text-only payload without PDF magic header",
                Filename: "FDA_Form_1572_TextOnly.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                ReasonForChange: Reason),
            ct);
        explicitPdfStageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 2. Stage-QC text-only upload with omitted MimeType inferred from .pdf filename -> 400 Bad Request
        var inferredPdfStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "IRB approval notification text-only payload without PDF magic header",
                Filename: "IRB_Approval_TextOnly.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: null,
                ReasonForChange: Reason),
            ct);
        inferredPdfStageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Stage-QC .pdf filename paired with conflicting text/plain MIME -> 400 Bad Request
        var conflictingMimeStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "Plain text body disguised under a .pdf filename",
                Filename: "Disguised_Notes.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "text/plain",
                ReasonForChange: Reason),
            ct);
        conflictingMimeStageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. Stage-QC non-PDF extension/MIME conflict (.docx filename paired with text/plain) -> 400 Bad Request
        var conflictingDocxStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "Plain text body disguised under a .docx filename",
                Filename: "Disguised_Synopsis.docx",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "text/plain",
                ReasonForChange: Reason),
            ct);
        conflictingDocxStageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Ingest text-only upload declared as application/pdf -> 400 Bad Request
        var textOnlyIngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Protocol_TextOnly.pdf",
                Content: "Clinical Trial Protocol text-only payload without PDF magic header",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason),
            ct);
        textOnlyIngestResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 6. Base64-encoded text-only .pdf submissions on both /intelligence/stage-qc and /ingest -> 400 Bad Request
        var textOnlyBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes("Plain text encoded as Base64 without PDF header"));
        var base64StageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: null,
                Filename: "Base64_TextOnly_Stage.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                ReasonForChange: Reason,
                ContentBase64: textOnlyBase64),
            ct);
        base64StageResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var base64IngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Base64_TextOnly_Ingest.pdf",
                Content: null,
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: null,
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: textOnlyBase64),
            ct);
        base64IngestResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Verify zero persistence in both EtmfDbContext and filesystem object storage before validation passed.
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            (await db.TmfDocuments.CountAsync(ct)).Should().Be(0);
            (await db.TmfDocumentRevisions.CountAsync(ct)).Should().Be(0);
            (await db.TmfAuditLogs.CountAsync(ct)).Should().Be(0);

            var config = scope.ServiceProvider.GetRequiredService<IConfiguration>();
            string? storageRoot = config["Storage:RootPath"];
            storageRoot.Should().NotBeNullOrWhiteSpace();
            if (Directory.Exists(storageRoot))
            {
                Directory.EnumerateFiles(storageRoot, "*", SearchOption.AllDirectories).Should().BeEmpty();
            }
        }
        _webhookRecorder.Calls.Should().BeEmpty();

        // 6. Valid %PDF- magic-byte QC staging upload and .txt plain-text QC staging upload both succeed cleanly.
        var validPdfStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "%PDF-1.7\nFDA Form 1572 signed by Principal Investigator",
                Filename: "FDA_Form_1572_Valid.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: null,
                ReasonForChange: Reason),
            ct);
        validPdfStageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var staged = await validPdfStageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        staged.Should().NotBeNull();

        var detailResp = await crcClient.GetAsync($"/api/v1/etmf/documents/{staged!.DocumentId}", ct);
        detailResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var persisted = await detailResp.Content.ReadFromJsonAsync<EtmfDocView>(ct);
        persisted!.MimeType.Should().Be("application/pdf");
        persisted.ObjectKey.Should().NotBeNullOrWhiteSpace();

        var validTxtStageResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "Site startup readiness notes for clinical QC review",
                Filename: "Site_Startup_Notes.txt",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: null,
                ReasonForChange: Reason),
            ct);
        validTxtStageResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var stagedTxt = await validTxtStageResp.Content.ReadFromJsonAsync<CraqcStagingItem>(ct);
        var txtDetailResp = await crcClient.GetAsync($"/api/v1/etmf/documents/{stagedTxt!.DocumentId}", ct);
        var persistedTxt = await txtDetailResp.Content.ReadFromJsonAsync<EtmfDocView>(ct);
        persistedTxt!.MimeType.Should().Be("text/plain");
    }

    [Fact]
    public async Task DownloadDocumentContent_CoercesLegacyUnapprovedOrNonPdfRowsToOctetStream_WhilePreservingAuditChecksum()
    {
        var ct = TestContext.Current.CancellationToken;
        var craClient = CreateClient(["cra"], [StudyId], [SiteId], "cra.auditor");

        const string legacyHtmlId = "doc-legacy-html";
        const string legacyHtmlBody = "<!doctype html><html><body>Legacy imported markup</body></html>";
        string legacyHtmlSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(legacyHtmlBody)));

        const string legacyTextPdfId = "doc-legacy-textpdf";
        const string legacyTextPdfBody = "Legacy imported text fixture without PDF header";
        string legacyTextPdfSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(legacyTextPdfBody)));

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            db.TmfDocuments.AddRange(
                new TmfDocument(legacyHtmlId)
                {
                    StudyId = StudyId,
                    SiteId = SiteId,
                    Zone = 1,
                    Section = "01.01",
                    ArtifactCode = "01.01.01",
                    ArtifactType = "Clinical Trial Protocol",
                    Filename = "../legacy/canary-report.html",
                    Content = legacyHtmlBody,
                    MimeType = "TEXT/HTML",
                    TaxonomyVersion = "v3.2.0-complete",
                    CreatedAt = _clock.UtcNow.UtcDateTime,
                    CreatedBy = "legacy.migrator",
                    ReasonForChange = Reason,
                    ContentChecksum = legacyHtmlSha,
                },
                TmfDocument.CreateDraft(
                    id: legacyTextPdfId,
                    studyId: StudyId,
                    filename: "legacy_fixture_notes.pdf",
                    createdBy: "legacy.migrator",
                    createdAt: _clock.UtcNow.UtcDateTime,
                    reasonForChange: Reason,
                    siteId: SiteId,
                    zone: 1,
                    section: "01.01",
                    artifactCode: "01.01.01",
                    artifactType: "Clinical Trial Protocol",
                    content: legacyTextPdfBody,
                    mimeType: "application/pdf",
                    taxonomyVersion: "v3.2.0-complete",
                    objectKey: null,
                    contentChecksum: legacyTextPdfSha));
            await db.SaveChangesAsync(ct);
        }

        var htmlResp = await craClient.GetAsync($"/api/v1/etmf/documents/{legacyHtmlId}/content", ct);
        htmlResp.StatusCode.Should().Be(HttpStatusCode.OK);
        htmlResp.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        htmlResp.Content.Headers.ContentDisposition.Should().NotBeNull();
        htmlResp.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        htmlResp.Content.Headers.ContentDisposition.FileName.Should().NotContain("/");
        htmlResp.Content.Headers.ContentDisposition.FileName.Should().NotContain("..");
        htmlResp.Headers.GetValues("X-Content-Type-Options").Single().Should().Be("nosniff");
        htmlResp.Headers.GetValues("Content-Security-Policy").Single().Should().Be("sandbox");
        htmlResp.Headers.GetValues("X-Content-SHA256").Single().Should().Be(legacyHtmlSha);

        var textPdfResp = await craClient.GetAsync($"/api/v1/etmf/documents/{legacyTextPdfId}/content", ct);
        textPdfResp.StatusCode.Should().Be(HttpStatusCode.OK);
        textPdfResp.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        textPdfResp.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        textPdfResp.Headers.GetValues("X-Content-Type-Options").Single().Should().Be("nosniff");
        textPdfResp.Headers.GetValues("Content-Security-Policy").Single().Should().Be("sandbox");
        textPdfResp.Headers.GetValues("X-Content-SHA256").Single().Should().Be(legacyTextPdfSha);
    }
}
