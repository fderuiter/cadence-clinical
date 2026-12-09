using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Security;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel.Abstractions.Documents;
using Cadence.Products.Assure.Contracts;
using Cadence.Products.Assure.Persistence;
using Cadence.Products.Assure.Quality;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Assure;

public sealed class AssureInspectionBinderAndMerkleTests
{
    private sealed class StubWriteLock : IGxPClinicalWriteLock
    {
        public Task<bool> IsWritableAsync(
            string studyCode,
            string? siteCode,
            string? subjectCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private static GxPCallerContext QualityLeadCaller(ClinicalTenantId tenantKey, string actorId = "qa-lead-auditor") =>
        new(
            actorId,
            tenantKey,
            new HashSet<string>(["qa_lead", "auditor"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(["*"], StringComparer.OrdinalIgnoreCase),
            IsParticipant: false,
            ParticipantSubject: null);

    [Fact]
    [KernelRule("K-PROV-1")]
    public void Rfc6962MerkleTree_GeneratesVerifiableInclusionProofs_AndDetectsSingleByteTamper()
    {
        string[] leaves =
        [
            "audit-block-01",
            "audit-block-02",
            "audit-block-03",
            "audit-block-04",
            "audit-block-05",
        ];

        string root = Rfc6962MerkleTree.ComputeRoot(leaves);
        root.Should().HaveLength(64);
        root.Should().Be(Rfc6962MerkleTree.ComputeRoot(leaves), "root computation must be deterministic");

        for (int i = 0; i < leaves.Length; i++)
        {
            Rfc6962InclusionProof proof = Rfc6962MerkleTree.GenerateInclusionProof(leaves, i);
            proof.RootHash.Should().Be(root);
            Rfc6962MerkleTree.VerifyInclusionProof(proof).Should().BeTrue($"proof for leaf {i} must verify");

            string tamperedLeaf = (proof.LeafHash[0] == 'a' ? 'b' : 'a') + proof.LeafHash[1..];
            Rfc6962InclusionProof tamperedProof = proof with { LeafHash = tamperedLeaf };
            Rfc6962MerkleTree.VerifyInclusionProof(tamperedProof).Should().BeFalse("1-byte tamper must fail inclusion verification");
        }
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    public void PdfA2BDocumentBuilder_EmitsDeterministicIso19005_2CompliantPdf()
    {
        var createdAt = new DateTimeOffset(2026, 12, 9, 14, 0, 0, TimeSpan.Zero);
        var metadata = new PdfA2BDocumentMetadata(
            Title: "Inspection Evidence Binder ASSU-BND-0001",
            Subject: "21 CFR Part 11 / ICH E6(R3) Inspection Binder",
            Author: "Dr. Elena Vance",
            Creator: "Cadence Clinical Assure",
            Producer: "Cadence Clinical Assure PDF/A-2b Engine",
            CreatedAtUtc: createdAt,
            FooterTemplate: "Page {page} of {total} | ASSU-BND-0001");

        PdfA2BStyledLine[] lines =
        [
            new(PdfA2BFontRole.Heading, 15, "CADENCE CLINICAL - REGULATORY INSPECTION BINDER"),
            new(PdfA2BFontRole.Body, 10, "Study: ONCO-304 | Format: PDF/A-2b"),
            new(PdfA2BFontRole.Mono, 8, "Merkle Root: 8f3a19bc74e2d1a0000000000000000000000000000000000000000000000000"),
        ];

        byte[] first = PdfA2BDocumentBuilder.Build(metadata, lines);
        byte[] second = PdfA2BDocumentBuilder.Build(metadata, lines);

        first.Should().Equal(second, "PDF/A-2b output must be byte-for-byte deterministic for archival SHA-256 verification");

        string text = Encoding.Latin1.GetString(first);
        text.Should().StartWith("%PDF-1.7\n%");
        text.Should().Contain("pdfaid:part>2<");
        text.Should().Contain("pdfaid:conformance>B<");
        text.Should().Contain("/GTS_PDFA1");
        text.Should().Contain("/OutputIntents");
        text.Should().Contain("/FontDescriptor");
        text.Should().Contain("/ToUnicode");
        text.Should().Contain("/ID [");
        text.Should().Contain("%%EOF");
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task PostgresGxPMerkleAuditService_PersistsAcrossDbContextRestarts_RejectsEmptyChain_AndDetectsTamper()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);

        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
            .UseSqlite(connection)
            .Options;

        await using (var initDb = new AssureDbContext(options))
        {
            await initDb.Database.EnsureCreatedAsync(ct);
        }

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 14, 15, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddScoped(_ => new AssureDbContext(options));
        services.AddCadenceCoreGxP();
        services.AddSingleton<IGxPMerkleAuditService, PostgresGxPMerkleAuditService<AssureDbContext>>();
        await using ServiceProvider sp = services.BuildServiceProvider();

        var tenantKey = ClinicalTenantId.New();
        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        IGxPDurableAuditVerifier verifier = sp.GetRequiredService<IGxPDurableAuditVerifier>();

        // 1. Empty chain must NEVER report Verified = true.
        GxPDurableAuditVerificationResult emptyCheck = await verifier.VerifyAsync(tenantKey, cancellationToken: ct);
        emptyCheck.Verified.Should().BeFalse("empty chain must not return verified: true");
        emptyCheck.Status.Should().Be(GxPAuditVerificationStatus.UninitializedEmpty);

        // 2. Append entries and verify across a brand new ServiceProvider (simulating host restart).
        GxPAuditChainEntry e1 = audit.Append(new GxPAuditEntryInput(
            tenantKey, "qa-lead-1", "CREATE", "AssureCtqFactor", "CTQ-001", "Register CtQ", "{\"code\":\"CTQ-001\"}", clock.UtcNow));
        GxPAuditChainEntry e2 = audit.Append(new GxPAuditEntryInput(
            tenantKey, "qa-lead-1", "UPDATE", "AssureCtqFactor", "CTQ-001", "Tighten tolerance", "{\"limit\":\"<= 2%\"}", clock.UtcNow.AddMinutes(1)));

        e2.PredecessorHash.Should().Be(e1.BlockHash);

        var restartedServices = new ServiceCollection();
        restartedServices.AddSingleton<IGxPClock>(clock);
        restartedServices.AddScoped(_ => new AssureDbContext(options));
        restartedServices.AddCadenceCoreGxP();
        restartedServices.AddSingleton<IGxPMerkleAuditService, PostgresGxPMerkleAuditService<AssureDbContext>>();
        await using ServiceProvider restartedSp = restartedServices.BuildServiceProvider();

        IGxPDurableAuditVerifier restartedVerifier = restartedSp.GetRequiredService<IGxPDurableAuditVerifier>();
        GxPDurableAuditVerificationResult intactCheck = await restartedVerifier.VerifyAsync(tenantKey, cancellationToken: ct);
        intactCheck.Verified.Should().BeTrue();
        intactCheck.Status.Should().Be(GxPAuditVerificationStatus.Verified);
        intactCheck.VerifiedCount.Should().Be(2);
        intactCheck.MerkleRootSha256.Should().HaveLength(64);

        // 3. Simulate a 1-byte direct DB tamper in assure.audit_log_entries.
        await using (var tamperDb = new AssureDbContext(options))
        {
            await tamperDb.AuditLogEntries
                .Where(row => row.Id == e2.EntryId)
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(r => r.ChangesJson, "{\"limit\":\"<= 99%\"}"),
                    ct);
        }

        GxPDurableAuditVerificationResult tamperedCheck = await restartedVerifier.VerifyAsync(tenantKey, cancellationToken: ct);
        tamperedCheck.Verified.Should().BeFalse();
        tamperedCheck.Status.Should().Be(GxPAuditVerificationStatus.Tampered);
        tamperedCheck.FailureReason.Should().Contain("hash mismatch");
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AssureInspectionBinderService_AssemblesDownloadsVerifies_AndDetectsSingleBytePdfAndMerkleTamper()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);

        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AssureDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 14, 30, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        await using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService audit = sp.GetRequiredService<IGxPMerkleAuditService>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var writeLock = new StubWriteLock();

        var ctqCapa = new AssureCtqCapaService(db, clock, audit, writeLock);
        var binderService = new AssureInspectionBinderService(db, audit, signatures, writeLock, clock);

        var tenantKey = ClinicalTenantId.New();
        var studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QualityLeadCaller(tenantKey);

        await ctqCapa.RegisterCtqFactorAsync(
            caller,
            new CtqFactorRegistration(
                tenantKey,
                studyKey,
                "CTQ-ONCO-01",
                "Primary Endpoint RECIST 1.1 Adjudication",
                "High",
                "<= 1% missing assessments",
                "Baseline QMP registration"),
            ct);

        // Assemble and persist PDF/A-2b binder.
        InspectionBinderSummary summary = await binderService.AssemblePersistedBinderAsync(
            caller,
            tenantKey,
            studyKey,
            studyCode: "ONCO-304",
            signerDisplayName: "Dr. Elena Vance",
            reasonForChange: "FDA BIMO pre-inspection evidence package",
            signatureTokenId: "sig-tok-001",
            cancellationToken: ct);

        summary.BinderCode.Should().StartWith("ASSU-BND-");
        summary.StudyCode.Should().Be("ONCO-304");
        summary.Format.Should().Be("PDF/A-2b");
        summary.CtqFactorCount.Should().Be(1);
        summary.MerkleChainValid.Should().BeTrue();
        summary.MerkleRootSha256.Should().HaveLength(64);
        summary.BinderDigestSha256.Should().HaveLength(64);

        // List & Get detail.
        InspectionBinderListPage page = await binderService.ListInspectionBindersAsync(tenantKey, studyKey, cancellationToken: ct);
        page.TotalCount.Should().Be(1);
        page.Items.Single().BinderId.Should().Be(summary.BinderId);

        InspectionBinderDetail? detail = await binderService.GetInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        detail.Should().NotBeNull();
        detail!.MerkleProofs.Should().NotBeEmpty();

        // Download & check SHA-256 matches PDF bytes.
        InspectionBinderDownload? download = await binderService.DownloadInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        download.Should().NotBeNull();
        Convert.ToHexStringLower(SHA256.HashData(download!.PdfBytes)).Should().Be(summary.BinderDigestSha256);
        Encoding.Latin1.GetString(download.PdfBytes).Should().Contain("pdfaid:conformance>B<");

        // Verify intact binder.
        InspectionBinderVerificationResult? intact = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        intact.Should().NotBeNull();
        intact!.Verified.Should().BeTrue();
        intact.PdfSha256Valid.Should().BeTrue();
        intact.MerkleProofsValid.Should().BeTrue();
        intact.SignatureReceiptValid.Should().BeTrue();
        intact.CsaManifestValid.Should().BeTrue();
        intact.FailureReason.Should().BeNull();

        // 1-byte tamper of persisted PDF binary -> must fail verification.
        byte[] tamperedBytes = download.PdfBytes.ToArray();
        tamperedBytes[^1] ^= 0x01;
        await db.InspectionBinders
            .Where(row => row.Id == summary.BinderId)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(r => r.PdfContentBytes, tamperedBytes),
                ct);

        InspectionBinderVerificationResult? pdfTampered = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        pdfTampered.Should().NotBeNull();
        pdfTampered!.Verified.Should().BeFalse();
        pdfTampered.PdfSha256Valid.Should().BeFalse();
        pdfTampered.FailureReason.Should().Contain("1-byte tamper detected");

        // Restore PDF bytes, then tamper Merkle proof JSON -> must fail Merkle verification.
        await db.InspectionBinders
            .Where(row => row.Id == summary.BinderId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(r => r.PdfContentBytes, download.PdfBytes)
                    .SetProperty(r => r.MerkleProofsJson, "[]"),
                ct);

        InspectionBinderVerificationResult? merkleTampered = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        merkleTampered.Should().NotBeNull();
        merkleTampered!.Verified.Should().BeFalse();
        merkleTampered.PdfSha256Valid.Should().BeTrue();
        merkleTampered.MerkleProofsValid.Should().BeFalse();
        merkleTampered.FailureReason.Should().Contain("Merkle inclusion proof");
    }
}
