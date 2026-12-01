using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Etmf.Domain;
using Cadence.Apps.Etmf.Endpoints;
using Cadence.Apps.Etmf.Infrastructure.Persistence;
using Cadence.Apps.Etmf.Services;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Storage;
using Cadence.Testing.Hosting;
using Cadence.Testing.Security;
using Cadence.Testing.Time;
using Cadence.UnitTests.TestSupport;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Etmf;

public sealed class EtmfStorageAndEndpointsTests : IDisposable
{
    private const string StudyId = "CADENCE-101";
    private const string SiteId = "SITE-101";
    private const string Reason = "21 CFR Part 11 regulated eTMF verification reason";

    private readonly FakeClock _clock = new(new DateTimeOffset(2026, 11, 22, 12, 0, 0, TimeSpan.Zero));
    private readonly RecordingCompletenessPublisher _webhookRecorder = new();
    private readonly WebApplicationFactory<Cadence.Apps.Etmf.Program> _factory;

    public EtmfStorageAndEndpointsTests()
    {
        var dbName = $"etmf-storage-{Guid.NewGuid():N}";
        _factory = new WebApplicationFactory<Cadence.Apps.Etmf.Program>().WithWebHostBuilder(host =>
        {
            host.UseTestGatewaySecret()
                .UseTestPostgresConnectionString()
                .UseTestStorage();

            host.ConfigureTestServices(services =>
            {
                services.RemoveBackgroundHostedServices(typeof(Cadence.Apps.Etmf.Workers.EtmfExportWorker));

                services.RemoveAll<DbContextOptions<EtmfDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<EtmfDbContext>>();
                services.AddDbContext<EtmfDbContext>(options =>
                {
                    options.UseInMemoryDatabase(dbName);
                    options.UseInternalServiceProvider(TestEfServiceProviders.InMemory);
                });

                services.RemoveAll<IClock>();
                services.AddSingleton<IClock>(_clock);

                services.RemoveAll<IEtmfCompletenessWebhookPublisher>();
                services.AddSingleton<IEtmfCompletenessWebhookPublisher>(_webhookRecorder);

                services.AddLogging(logging =>
                {
                    logging.AddFilter("Microsoft.EntityFrameworkCore", LogLevel.None);
                });
            });
        });
    }

    public void Dispose()
    {
        _factory.Dispose();
    }

    [Fact]
    public async Task MultiMegabyteBinaryUpload_PreservesExactBytesAndSha256_SupportsSubmitQcTaxonomyUpdateAndTamperDetection()
    {
        var ct = TestContext.Current.CancellationToken;
        var crcClient = CreateClient(["crc"], [StudyId], [SiteId], "crc.uploader");
        var piClient = CreateClient(["investigator"], [StudyId], [SiteId], "pi.viewer");
        var craClient = CreateClient(["cra"], [StudyId], [SiteId], "cra.reviewer");

        // Build a 2.4 MB binary PDF payload containing NUL (0x00) and high (0xFF) bytes.
        var pdfBytes = BuildMultiMegabytePdf(2_400_000);
        var expectedSha256 = Convert.ToHexString(SHA256.HashData(pdfBytes)).ToLowerInvariant();

        var ingestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Protocol_v2_FullBinary.pdf",
                Content: "Document content index for: Protocol_v2_FullBinary.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(pdfBytes)),
            ct);
        ingestResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var createdDoc = await ingestResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdDoc.Should().NotBeNull();
        createdDoc!.ContentChecksum.Should().Be(expectedSha256);
        createdDoc.ObjectKey.Should().NotBeNullOrWhiteSpace();
        createdDoc.Status.Should().Be("DRAFT");
        createdDoc.SiteId.Should().Be(SiteId);

        // Stream back stored bytes via GET /api/v1/etmf/documents/{id}/content and verify byte-for-byte fidelity and security headers.
        var streamResp = await crcClient.GetAsync($"/api/v1/etmf/documents/{createdDoc.Id}/content", ct);
        streamResp.StatusCode.Should().Be(HttpStatusCode.OK);
        streamResp.Headers.TryGetValues("X-Content-SHA256", out var digestHeader).Should().BeTrue();
        digestHeader!.Single().Should().Be(expectedSha256);
        streamResp.Headers.TryGetValues("X-Content-Type-Options", out var noSniffHeader).Should().BeTrue();
        noSniffHeader!.Single().Should().Be("nosniff");
        streamResp.Headers.TryGetValues("Content-Security-Policy", out var cspHeader).Should().BeTrue();
        cspHeader!.Single().Should().Be("sandbox");
        streamResp.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        streamResp.Content.Headers.ContentDisposition.Should().NotBeNull();
        streamResp.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        streamResp.Content.Headers.ContentDisposition.FileName.Should().Contain("Protocol_v2_FullBinary.pdf");

        var streamedBytes = await streamResp.Content.ReadAsByteArrayAsync(ct);
        streamedBytes.Length.Should().Be(pdfBytes.Length);
        streamedBytes.Should().Equal(pdfBytes);

        // Submit DRAFT -> TECHNICAL_QC as CRC and verify completeness webhook fires.
        _webhookRecorder.Calls.Clear();
        var submitQcResp = await crcClient.PostAsJsonAsync(
            $"/api/v1/etmf/documents/{createdDoc.Id}/submit-qc",
            new SubmitDocumentForQcRequest(ReasonForChange: Reason),
            ct);
        submitQcResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var submittedDoc = await submitQcResp.Content.ReadFromJsonAsync<DocView>(ct);
        submittedDoc!.Status.Should().Be("TECHNICAL_QC");
        _webhookRecorder.Calls.Should().ContainSingle(c => c.StudyId == StudyId && c.SiteId == SiteId);

        // Verify QC queue filters by study_id and site_id.
        var qcQueueResp = await craClient.GetAsync(
            $"/api/v1/etmf/intelligence/qc-queue?study_id={StudyId}&site_id={SiteId}",
            ct);
        qcQueueResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var qcQueue = await qcQueueResp.Content.ReadFromJsonAsync<List<CraqcStagingItem>>(ct);
        qcQueue.Should().ContainSingle(i => i.DocumentId == createdDoc.Id);

        // Investigator lacks etmf_document:tag -> PATCH taxonomy returns 403.
        var piPatchResp = await piClient.PatchAsJsonAsync(
            $"/api/v1/etmf/documents/{createdDoc.Id}/taxonomy",
            new UpdateDocumentTaxonomyRequest(Zone: 5, Section: "05.02", ArtifactCode: "05.02.01", ReasonForChange: Reason),
            ct);
        piPatchResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // CRA updates taxonomy via PATCH -> persists taxonomy, audit log, and fires completeness webhook.
        _webhookRecorder.Calls.Clear();
        var craPatchResp = await craClient.PatchAsJsonAsync(
            $"/api/v1/etmf/documents/{createdDoc.Id}/taxonomy",
            new UpdateDocumentTaxonomyRequest(Zone: 5, Section: "05.02", ArtifactCode: "05.02.01", ReasonForChange: Reason),
            ct);
        craPatchResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var patchedDoc = await craPatchResp.Content.ReadFromJsonAsync<DocView>(ct);
        patchedDoc!.Zone.Should().Be(5);
        patchedDoc.Section.Should().Be("05.02");
        patchedDoc.ArtifactCode.Should().Be("05.02.01");
        patchedDoc.ArtifactType.Should().Be("FDA Form 1572");
        _webhookRecorder.Calls.Should().ContainSingle(c => c.StudyId == StudyId && c.SiteId == SiteId);

        // Tamper with stored bytes in IStoragePort<byte[]> -> GET /content detects SHA-256 mismatch with 409 Conflict.
        var storage = _factory.Services.GetRequiredService<IStoragePort<byte[]>>();
        var tamperedBytes = (byte[])pdfBytes.Clone();
        tamperedBytes[1024] ^= 0xFF;
        await storage.PutObjectAsync(createdDoc.ObjectKey!, tamperedBytes, "application/pdf", ct: ct);

        var tamperedResp = await craClient.GetAsync($"/api/v1/etmf/documents/{createdDoc.Id}/content", ct);
        tamperedResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task SyncAndAsyncBinderExports_PackageRealStoredBytesWithManifests_AndEnforce24hExpiry()
    {
        var ct = TestContext.Current.CancellationToken;
        var craClient = CreateClient(["CRA"], [StudyId], [SiteId], "cra.exporter");

        // Ingest 16 documents (>15 triggers background async export job processed by EtmfExportWorker).
        var firstDocBytes = BuildMultiMegabytePdf(65_536);
        for (var i = 1; i <= 16; i++)
        {
            var payload = i == 1 ? firstDocBytes : Encoding.UTF8.GetBytes($"%PDF-1.7 Artifact #{i} payload");
            var resp = await craClient.PostAsJsonAsync(
                "/api/v1/etmf/ingest",
                new IngestDocumentRequest(
                    Filename: $"Artifact_{i:D2}.pdf",
                    Content: $"Artifact {i} index",
                    StudyId: StudyId,
                    SiteId: SiteId,
                    MimeType: "application/pdf",
                    Zone: 1,
                    Section: "01.01",
                    ArtifactCode: "01.01.01",
                    ArtifactType: "Clinical Trial Protocol",
                    TaxonomyVersion: "v3.2.0-complete",
                    ReasonForChange: Reason,
                    ContentBase64: Convert.ToBase64String(payload)),
                ct);
            resp.StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // 1. Synchronous export of <= 50 documents (1 document ID).
        var listResp = await craClient.GetAsync($"/api/v1/etmf/documents?study_id={StudyId}&site_id={SiteId}", ct);
        var docs = await listResp.Content.ReadFromJsonAsync<List<DocView>>(ct);
        docs.Should().HaveCount(16);
        var firstDoc = docs!.First(d => d.Filename == "Artifact_01.pdf");

        var syncExportResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/documents/export",
            new ExportDocumentsRequest(StudyId: StudyId, DocumentIds: [firstDoc.Id]),
            ct);
        syncExportResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var syncZipBytes = await syncExportResp.Content.ReadAsByteArrayAsync(ct);
        AssertValidBinderZip(syncZipBytes, "Artifact_01.pdf", firstDocBytes);

        // 2. Asynchronous full-binder export (> 15 documents) -> 202 Accepted -> EtmfExportWorker -> COMPLETED -> download ZIP.
        var asyncExportResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/documents/export",
            new ExportDocumentsRequest(StudyId: StudyId, IsFullBinder: true),
            ct);
        asyncExportResp.StatusCode.Should().Be(HttpStatusCode.Accepted);
        using var jobJson = JsonDocument.Parse(await asyncExportResp.Content.ReadAsStringAsync(ct));
        var jobId = jobJson.RootElement.GetProperty("job_id").GetString()!;

        string status = "QUEUED";
        for (var attempt = 0; attempt < 40 && status != "COMPLETED"; attempt++)
        {
            await Task.Delay(50, ct);
            var pollResp = await craClient.GetAsync($"/api/v1/etmf/export-jobs/{jobId}", ct);
            pollResp.StatusCode.Should().Be(HttpStatusCode.OK);
            using var pollDoc = JsonDocument.Parse(await pollResp.Content.ReadAsStringAsync(ct));
            status = pollDoc.RootElement.GetProperty("status").GetString()!;
        }
        status.Should().Be("COMPLETED");

        var downloadResp = await craClient.GetAsync($"/api/v1/etmf/export-jobs/{jobId}/download", ct);
        downloadResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var asyncZipBytes = await downloadResp.Content.ReadAsByteArrayAsync(ct);
        AssertValidBinderZip(asyncZipBytes, "Artifact_01.pdf", firstDocBytes);

        // Advance clock past 24-hour expiration -> 410 Gone.
        _clock.Advance(TimeSpan.FromHours(25));
        var expiredResp = await craClient.GetAsync($"/api/v1/etmf/export-jobs/{jobId}/download", ct);
        expiredResp.StatusCode.Should().Be(HttpStatusCode.Gone);
    }

    [Fact]
    public async Task UnassignedStudyOrSite_Returns403ProblemDetailsWithForbiddenScopeCode()
    {
        var ct = TestContext.Current.CancellationToken;
        var scopedCra = CreateClient(["CRA"], [StudyId], [SiteId], "cra.scoped");

        var unassignedStudyResp = await scopedCra.GetAsync("/api/v1/etmf/documents?study_id=UNASSIGNED-STUDY-999", ct);
        unassignedStudyResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var studyProblem = JsonDocument.Parse(await unassignedStudyResp.Content.ReadAsStringAsync(ct));
        studyProblem.RootElement.GetProperty("code").GetString().Should().Be("FORBIDDEN_SCOPE");

        var unassignedSiteResp = await scopedCra.GetAsync(
            $"/api/v1/etmf/documents?study_id={StudyId}&site_id=SITE-999",
            ct);
        unassignedSiteResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var siteProblem = JsonDocument.Parse(await unassignedSiteResp.Content.ReadAsStringAsync(ct));
        siteProblem.RootElement.GetProperty("code").GetString().Should().Be("FORBIDDEN_SCOPE");

        var unassignedQcResp = await scopedCra.GetAsync(
            "/api/v1/etmf/intelligence/qc-queue?study_id=UNASSIGNED-STUDY-999",
            ct);
        unassignedQcResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task IngestAndStageQc_RejectHtmlSvgAndNonPdfSpoofs_AllowCanonicalApprovedMimes_AndCoerceLegacyDownloads()
    {
        var ct = TestContext.Current.CancellationToken;
        var crcClient = CreateClient(["crc"], [StudyId], [SiteId], "crc.uploader");
        var craClient = CreateClient(["cra"], [StudyId], [SiteId], "cra.reviewer");

        // 1. Reject uppercase TEXT/HTML upload disguised with a .pdf filename on /api/v1/etmf/ingest.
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
        htmlIngestResp.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType);

        // 2. Reject SVG upload on /api/v1/etmf/intelligence/stage-qc.
        var svgStageResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"></svg>",
                Filename: "site-form-canary.svg",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "image/svg+xml",
                ReasonForChange: Reason),
            ct);
        svgStageResp.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType);

        // 3. Reject binary PDF spoof lacking %PDF- magic bytes even when declaring application/pdf and .pdf filename.
        var spoofedBinaryBytes = Encoding.UTF8.GetBytes("<!doctype html><html><script>alert(1)</script></html>");
        var spoofPdfIngestResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "spoofed-protocol.pdf",
                Content: "Protocol index",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(spoofedBinaryBytes)),
            ct);
        spoofPdfIngestResp.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType);

        var spoofPdfStageResp = await craClient.PostAsJsonAsync(
            "/api/v1/etmf/intelligence/stage-qc",
            new StageDocumentQCRequest(
                Content: "FDA Form 1572 excerpt",
                Filename: "spoofed-1572.pdf",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "application/pdf",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(Encoding.UTF8.GetBytes("NOT_A_PDF_HEADER_PAYLOAD"))),
            ct);
        spoofPdfStageResp.StatusCode.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.UnsupportedMediaType);

        // Confirm zero canary/spoofed documents were persisted.
        var listAfterRejects = await craClient.GetFromJsonAsync<List<DocView>>(
            $"/api/v1/etmf/documents?study_id={StudyId}&site_id={SiteId}",
            ct);
        listAfterRejects.Should().BeEmpty();

        // Benign text-only .pdf fixture (no ContentBase64, no %PDF- header, no active markup) canonicalizes to text/plain instead of persisting unverified application/pdf.
        var textOnlyFixtureResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "text-only-fixture.pdf",
                Content: "Plain text site startup note without PDF magic bytes",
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
        textOnlyFixtureResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdTextFixture = await textOnlyFixtureResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdTextFixture!.MimeType.Should().Be("text/plain");

        // 4. Allow approved regulatory MIME types (mixed-case PDF with %PDF-, text/plain, application/msword, and DOCX) and canonicalize stored MIME.
        var validPdfBytes = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\n%%EOF");
        var mixedCasePdfResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Approved_Protocol.pdf",
                Content: "Protocol v1",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "  APPLICATION/PDF; charset=binary ",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(validPdfBytes)),
            ct);
        mixedCasePdfResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdPdf = await mixedCasePdfResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdPdf!.MimeType.Should().Be("application/pdf");

        var docxMime = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
        var docxBytes = new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00, 0x00, 0x00 };
        var docxResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Monitoring_Plan.docx",
                Content: "Monitoring plan summary",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: docxMime.ToUpperInvariant(),
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(docxBytes)),
            ct);
        docxResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdDocx = await docxResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdDocx!.MimeType.Should().Be(docxMime);

        var txtResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Monitoring_Notes.txt",
                Content: "Plain text site monitoring visit log",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "TEXT/PLAIN; charset=utf-8",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason),
            ct);
        txtResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdTxt = await txtResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdTxt!.MimeType.Should().Be("text/plain");

        var docResp = await crcClient.PostAsJsonAsync(
            "/api/v1/etmf/ingest",
            new IngestDocumentRequest(
                Filename: "Legacy_Charter.doc",
                Content: "Steering committee charter",
                StudyId: StudyId,
                SiteId: SiteId,
                MimeType: "APPLICATION/MSWORD",
                Zone: 1,
                Section: "01.01",
                ArtifactCode: "01.01.01",
                ArtifactType: "Clinical Trial Protocol",
                TaxonomyVersion: "v3.2.0-complete",
                ReasonForChange: Reason,
                ContentBase64: Convert.ToBase64String(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 })),
            ct);
        docResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdDocWord = await docResp.Content.ReadFromJsonAsync<DocView>(ct);
        createdDocWord!.MimeType.Should().Be("application/msword");

        // 5. Legacy database rows with unapproved MIME or non-%PDF- bytes coerce to application/octet-stream attachment without breaking SHA-256 checks.
        const string legacyText = "Legacy migrated clinical record without PDF magic header";
        var legacySha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(legacyText)));
        const string legacyHtmlId = "DOC-LEGACY-HTML";
        const string legacyNonPdfId = "DOC-LEGACY-NONPDF";
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<EtmfDbContext>();
            var legacyHtmlDoc = TmfDocument.CreateDraft(
                id: legacyHtmlId,
                studyId: StudyId,
                filename: "unsafe-legacy.html",
                createdBy: "legacy.migrator",
                createdAt: _clock.UtcNow.UtcDateTime,
                reasonForChange: Reason,
                siteId: SiteId,
                zone: 1,
                section: "01.01",
                artifactCode: "01.01.01",
                artifactType: "Clinical Trial Protocol",
                content: legacyText,
                mimeType: "text/html",
                contentChecksum: legacySha);
            var legacyNonPdfDoc = TmfDocument.CreateDraft(
                id: legacyNonPdfId,
                studyId: StudyId,
                filename: "legacy_1572_fixture.pdf",
                createdBy: "legacy.migrator",
                createdAt: _clock.UtcNow.UtcDateTime,
                reasonForChange: Reason,
                siteId: SiteId,
                zone: 5,
                section: "05.02",
                artifactCode: "05.02.01",
                artifactType: "FDA Form 1572",
                content: legacyText,
                mimeType: "application/pdf",
                contentChecksum: legacySha);
            db.TmfDocuments.AddRange(legacyHtmlDoc, legacyNonPdfDoc);
            db.Entry(legacyHtmlDoc).Property(x => x.Filename).CurrentValue = "../unsafe-legacy.html";
            await db.SaveChangesAsync(ct);
        }

        var legacyHtmlDownload = await craClient.GetAsync($"/api/v1/etmf/documents/{legacyHtmlId}/content", ct);
        legacyHtmlDownload.StatusCode.Should().Be(HttpStatusCode.OK);
        legacyHtmlDownload.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        legacyHtmlDownload.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        legacyHtmlDownload.Content.Headers.ContentDisposition.FileName.Should().Contain("__unsafe-legacy.html");
        legacyHtmlDownload.Content.Headers.ContentDisposition.FileName.Should().NotContain("..");
        legacyHtmlDownload.Headers.GetValues("X-Content-Type-Options").Single().Should().Be("nosniff");
        legacyHtmlDownload.Headers.GetValues("Content-Security-Policy").Single().Should().Be("sandbox");
        legacyHtmlDownload.Headers.GetValues("X-Content-SHA256").Single().Should().Be(legacySha);

        var legacyNonPdfDownload = await craClient.GetAsync($"/api/v1/etmf/documents/{legacyNonPdfId}/content", ct);
        legacyNonPdfDownload.StatusCode.Should().Be(HttpStatusCode.OK);
        legacyNonPdfDownload.Content.Headers.ContentType!.MediaType.Should().Be("application/octet-stream");
        legacyNonPdfDownload.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        legacyNonPdfDownload.Content.Headers.ContentDisposition.FileName.Should().Contain("legacy_1572_fixture.pdf");
        legacyNonPdfDownload.Headers.GetValues("X-Content-SHA256").Single().Should().Be(legacySha);
    }

    private HttpClient CreateClient(string[] roles, string[] studyIds, string[] siteIds, string userId)
    {
        var identity = new GatewayIdentity(
            UserId: userId,
            Roles: roles,
            SiteIds: siteIds,
            TenantId: TestSecurityContext.TenantCode,
            ChangeReason: Reason,
            StudyIds: studyIds);
        return _factory.CreateSignedClient(identity);
    }

    private static byte[] BuildMultiMegabytePdf(int byteLength)
    {
        var buffer = new byte[byteLength];
        var header = Encoding.ASCII.GetBytes("%PDF-1.7\n%\xE2\xE3\xCF\xD3\n1 0 obj\n<< /Type /Catalog >>\nstream\n");
        Buffer.BlockCopy(header, 0, buffer, 0, header.Length);
        for (var i = header.Length; i < byteLength - 16; i++)
        {
            buffer[i] = (byte)(i % 256);
        }
        var trailer = Encoding.ASCII.GetBytes("\nendstream\n%%EOF");
        Buffer.BlockCopy(trailer, 0, buffer, byteLength - trailer.Length, trailer.Length);
        return buffer;
    }

    private static void AssertValidBinderZip(byte[] zipBytes, string expectedFileSuffix, byte[] expectedPayload)
    {
        using var ms = new MemoryStream(zipBytes);
        using var archive = new ZipArchive(ms, ZipArchiveMode.Read);
        archive.GetEntry("manifest.json").Should().NotBeNull();
        archive.GetEntry("manifest.csv").Should().NotBeNull();

        var docEntry = archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(expectedFileSuffix, StringComparison.Ordinal));
        docEntry.Should().NotBeNull();
        using var entryStream = docEntry!.Open();
        using var copy = new MemoryStream();
        entryStream.CopyTo(copy);
        copy.ToArray().Should().Equal(expectedPayload);
    }

    private sealed class RecordingCompletenessPublisher : IEtmfCompletenessWebhookPublisher
    {
        public ConcurrentQueue<(string StudyId, string SiteId, string Reason)> Calls { get; } = new();

        public Task PublishSiteActivationCompletenessAsync(
            EtmfDbContext dbContext,
            string studyId,
            string? siteId,
            string? tenantId,
            string reasonForChange,
            CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(siteId))
            {
                Calls.Enqueue((studyId, siteId, reasonForChange));
            }
            return Task.CompletedTask;
        }
    }
}

sealed file record DocView(
    string Id,
    string Filename,
    string MimeType,
    string Status,
    string? SiteId,
    int Zone,
    string Section,
    string ArtifactCode,
    string ArtifactType,
    string? ContentChecksum,
    string? ObjectKey);
