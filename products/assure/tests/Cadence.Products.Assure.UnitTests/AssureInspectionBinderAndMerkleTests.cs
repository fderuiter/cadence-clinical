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

namespace Cadence.Products.Assure.UnitTests;

/// <summary>
/// Unit tests for RFC 6962 Merkle inclusion proofs, PDF/A-2b inspection binder generation,
/// and cryptographic binder verification in Cadence Assure.
/// </summary>
[Trait("Category", "Unit")]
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
        services.AddSingleton<IGxPMerkleAuditService<AssureDbContext>, PostgresGxPMerkleAuditService<AssureDbContext>>();
        services.AddSingleton(new GxPProductAuditSchema<AssureDbContext>(AssureDbContext.AssureSchemaName));
        services.AddSingleton<IGxPProductAuditVerifier, PostgresGxPProductAuditVerifier<AssureDbContext>>();
        await using ServiceProvider sp = services.BuildServiceProvider();

        var tenantKey = ClinicalTenantId.New();
        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPDurableAuditVerifier verifier = sp.GetRequiredService<IGxPDurableAuditVerifier>();

        // 1. Empty chain must NEVER report Verified = true.
        GxPDurableAuditVerificationResult emptyCheck = await verifier.VerifyAsync(tenantKey, cancellationToken: ct);
        emptyCheck.Verified.Should().BeFalse("empty chain must not return verified: true");
        emptyCheck.Status.Should().Be(GxPAuditVerificationStatus.UninitializedEmpty);

        // 2. Append entries and verify across a brand new ServiceProvider (simulating host restart).
        GxPAuditChainEntry e1 = await audit.AppendAsync(new GxPAuditEntryInput(
            tenantKey, "qa-lead-1", "CREATE", "AssureCtqFactor", "CTQ-001", "Register CtQ", "{\"code\":\"CTQ-001\"}", clock.UtcNow), ct);
        GxPAuditChainEntry e2 = await audit.AppendAsync(new GxPAuditEntryInput(
            tenantKey, "qa-lead-1", "UPDATE", "AssureCtqFactor", "CTQ-001", "Tighten tolerance", "{\"limit\":\"<= 2%\"}", clock.UtcNow.AddMinutes(1)), ct);

        e2.PredecessorHash.Should().Be(e1.BlockHash);

        var restartedServices = new ServiceCollection();
        restartedServices.AddSingleton<IGxPClock>(clock);
        restartedServices.AddScoped(_ => new AssureDbContext(options));
        restartedServices.AddCadenceCoreGxP();
        restartedServices.AddSingleton<IGxPMerkleAuditService<AssureDbContext>, PostgresGxPMerkleAuditService<AssureDbContext>>();
        restartedServices.AddSingleton(new GxPProductAuditSchema<AssureDbContext>(AssureDbContext.AssureSchemaName));
        restartedServices.AddSingleton<IGxPProductAuditVerifier, PostgresGxPProductAuditVerifier<AssureDbContext>>();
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

        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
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

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AssureInspectionBinderVerifier_RejectsForgedSignature_UnknownReceipt_ManifestTamper_PairedPdfSwap_AndTokenTamper()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);

        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AssureDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 15, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        await using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var writeLock = new StubWriteLock();
        var binderService = new AssureInspectionBinderService(db, audit, signatures, writeLock, clock);

        var tenantKey = ClinicalTenantId.New();
        var studyKey = ClinicalStudyId.New();
        GxPCallerContext caller = QualityLeadCaller(tenantKey);

        InspectionBinderSummary summary = await binderService.AssemblePersistedBinderAsync(
            caller,
            tenantKey,
            studyKey,
            studyCode: "ONCO-401",
            signerDisplayName: "Dr. Elena Vance",
            reasonForChange: "Pre-inspection Part 11 cryptographic verification",
            signatureTokenId: "jti-assure-binder-9001",
            cancellationToken: ct);

        AssureInspectionBinder original = await db.InspectionBinders.AsNoTracking()
            .SingleAsync(r => r.Id == summary.BinderId, ct);
        original.ManifestDigestSha256.Should().HaveLength(64);
        original.SignatureKeyId.Should().NotBeNullOrWhiteSpace();
        original.SignatureTokenId.Should().Be("jti-assure-binder-9001");

        // Baseline intact verification succeeds.
        InspectionBinderVerificationResult? baseline = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        baseline!.Verified.Should().BeTrue();
        baseline.SignatureReceiptValid.Should().BeTrue();
        baseline.CsaManifestValid.Should().BeTrue();

        // 1. Paired PdfContentBytes + BinderDigestSha256 swap -> pdfSha256Valid is true, but composite signature MUST fail.
        byte[] swappedPdf = Encoding.Latin1.GetBytes("%PDF-1.7\n%SWAPPED-FORGED-BINDER\n%%EOF\n");
        string swappedDigest = Convert.ToHexStringLower(SHA256.HashData(swappedPdf));
        await db.InspectionBinders.Where(r => r.Id == summary.BinderId).ExecuteUpdateAsync(
            s => s
                .SetProperty(r => r.PdfContentBytes, swappedPdf)
                .SetProperty(r => r.BinderDigestSha256, swappedDigest),
            ct);

        InspectionBinderVerificationResult? swappedResult = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        swappedResult!.Verified.Should().BeFalse("paired PDF + digest swap must be caught by composite Part 11 signature");
        swappedResult.PdfSha256Valid.Should().BeTrue();
        swappedResult.CsaManifestValid.Should().BeTrue();
        swappedResult.SignatureReceiptValid.Should().BeFalse();
        swappedResult.FailureReason.Should().Contain("cryptographic signature receipt");

        // Restore PDF + digest, then 2. Forge SignatureHash on assure.inspection_binders -> row-level HMAC MUST fail.
        string forgedHash = new('f', 64);
        await db.InspectionBinders.Where(r => r.Id == summary.BinderId).ExecuteUpdateAsync(
            s => s
                .SetProperty(r => r.PdfContentBytes, original.PdfContentBytes)
                .SetProperty(r => r.BinderDigestSha256, original.BinderDigestSha256)
                .SetProperty(r => r.SignatureHash, forgedHash),
            ct);

        InspectionBinderVerificationResult? forgedHashResult = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        forgedHashResult!.Verified.Should().BeFalse();
        forgedHashResult.SignatureReceiptValid.Should().BeFalse();

        // 3. Forged/unknown SignatureReceiptId -> VerifyPersistedAsync MUST fail.
        await db.InspectionBinders.Where(r => r.Id == summary.BinderId).ExecuteUpdateAsync(
            s => s
                .SetProperty(r => r.SignatureHash, original.SignatureHash)
                .SetProperty(r => r.SignatureReceiptId, Guid.CreateVersion7().ToString("D")),
            ct);

        InspectionBinderVerificationResult? unknownReceiptResult = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        unknownReceiptResult!.Verified.Should().BeFalse();
        unknownReceiptResult.SignatureReceiptValid.Should().BeFalse();

        // 4. Tamper SignatureTokenId (jti) on row -> row-level HMAC MUST fail.
        await db.InspectionBinders.Where(r => r.Id == summary.BinderId).ExecuteUpdateAsync(
            s => s
                .SetProperty(r => r.SignatureReceiptId, original.SignatureReceiptId)
                .SetProperty(r => r.SignatureTokenId, "jti-forged-token"),
            ct);

        InspectionBinderVerificationResult? tamperedTokenResult = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        tamperedTokenResult!.Verified.Should().BeFalse();
        tamperedTokenResult.SignatureReceiptValid.Should().BeFalse();

        // 5. Tamper CsaManifestJson while preserving MerkleRootSha256 substring -> structured + digest check MUST fail.
        string tamperedManifest = original.CsaManifestJson.Replace("\"ctq_count\":0", "\"ctq_count\":999", StringComparison.Ordinal);
        await db.InspectionBinders.Where(r => r.Id == summary.BinderId).ExecuteUpdateAsync(
            s => s
                .SetProperty(r => r.SignatureTokenId, original.SignatureTokenId)
                .SetProperty(r => r.CsaManifestJson, tamperedManifest),
            ct);

        InspectionBinderVerificationResult? tamperedManifestResult = await binderService.VerifyInspectionBinderAsync(tenantKey, summary.BinderId, ct);
        tamperedManifestResult!.Verified.Should().BeFalse();
        tamperedManifestResult.CsaManifestValid.Should().BeFalse();
        tamperedManifestResult.SignatureReceiptValid.Should().BeFalse();
        tamperedManifestResult.FailureReason.Should().Contain("manifest digest mismatch");
    }

    [Fact]
    [KernelRule("K-PROV-1")]
    [KernelRule("K-TRUTH-1")]
    public async Task AssureInspectionBinderVerifier_CryptographicallyVerifiesLegacyPreMigrationBinders()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync(ct);

        DbContextOptions<AssureDbContext> options = new DbContextOptionsBuilder<AssureDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AssureDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);

        var clock = new FakeGxPClock(new DateTimeOffset(2026, 12, 9, 15, 30, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();
        await using ServiceProvider sp = services.BuildServiceProvider();

        IGxPMerkleAuditService<AssureDbContext> audit = sp.GetRequiredService<IGxPMerkleAuditService<AssureDbContext>>();
        IGxPESignatureService signatures = sp.GetRequiredService<IGxPESignatureService>();
        var writeLock = new StubWriteLock();
        var binderService = new AssureInspectionBinderService(db, audit, signatures, writeLock, clock);

        var tenantKey = ClinicalTenantId.New();
        var studyKey = ClinicalStudyId.New();
        Guid legacyBinderId = Guid.CreateVersion7();
        string binderCode = "ASSU-BND-LEGACY";
        string studyCode = "ONCO-LEGACY";
        string[] leaves = [$"BINDER-GENESIS:{tenantKey.Value:D}"];
        string merkleRoot = Rfc6962MerkleTree.ComputeRoot(leaves);
        Rfc6962InclusionProof inclusionProof = Rfc6962MerkleTree.GenerateInclusionProof(leaves, 0);
        string proofsJson = System.Text.Json.JsonSerializer.Serialize(new[]
        {
            new InspectionBinderMerkleProof(
                inclusionProof.LeafIndex,
                inclusionProof.TreeSize,
                inclusionProof.LeafHash,
                inclusionProof.RootHash,
                inclusionProof.AuditPath),
        });

        string csaManifestJson = System.Text.Json.JsonSerializer.Serialize(new
        {
            standard = "GAMP 5 CSA / 21 CFR Part 11 / ICH E6(R3) / ALCOA+",
            binder_code = binderCode,
            study_code = studyCode,
            merkle_root_sha256 = merkleRoot,
        });
        string manifestDigest = AssureValidation.ComputeSha256(csaManifestJson);

        // Legacy pre-migration binder signed directly over manifestDigest without SignatureTokenId in HMAC.
        GxPSignatureReceipt legacyReceipt = signatures.Sign(new GxPSignatureRequest(
            tenantKey,
            "qa-legacy-auditor",
            "Dr. Legacy QA",
            AssureInspectionBinderVerifier.AttestInspectionBinderIntent,
            AssureInspectionBinderVerifier.TargetEntityName,
            legacyBinderId.ToString("D"),
            1,
            manifestDigest,
            "Legacy pre-migration binder"));

        byte[] pdfBytes = Encoding.Latin1.GetBytes("%PDF-1.7\n%LEGACY-BINDER\n%%EOF\n");
        string pdfSha256 = Convert.ToHexStringLower(SHA256.HashData(pdfBytes));

        db.InspectionBinders.Add(new AssureInspectionBinder
        {
            Id = legacyBinderId,
            TenantId = tenantKey,
            StudyKey = studyKey,
            BinderCode = binderCode,
            StudyCode = studyCode,
            Format = "PDF/A-2b",
            CtqFactorCount = 0,
            CapaCount = 0,
            OpenCapaCount = 0,
            IsStudyLocked = false,
            MerkleChainValid = true,
            VerifiedAuditEntries = 1,
            LatestKernelSealSequence = 0,
            MerkleRootSha256 = merkleRoot,
            BinderDigestSha256 = pdfSha256,
            PdfContentBytes = pdfBytes,
            MerkleProofsJson = proofsJson,
            LockCertificateRef = "UNLOCKED-INTERIM",
            CasebookDigestsJson = "[]",
            CsaManifestJson = csaManifestJson,
            ManifestDigestSha256 = null,
            SignerActorId = "qa-legacy-auditor",
            SignerDisplayName = "Dr. Legacy QA",
            SignatureReceiptId = legacyReceipt.SignatureId.ToString("D"),
            SignatureHash = legacyReceipt.SignatureHash,
            SignatureKeyId = null,
            SignatureTokenId = "legacy-http-jti",
            AuditBlockHash = "legacy-audit-hash",
            AssembledAtUtc = legacyReceipt.SignedAtUtc,
            CreatedAt = legacyReceipt.SignedAtUtc.UtcDateTime,
            CreatedBy = "qa-legacy-auditor",
            ReasonForChange = "Legacy pre-migration binder",
            VersionIndex = 1,
        });
        await db.SaveChangesAsync(ct);

        InspectionBinderVerificationResult? legacyValid = await binderService.VerifyInspectionBinderAsync(tenantKey, legacyBinderId, ct);
        legacyValid.Should().NotBeNull();
        legacyValid!.Verified.Should().BeTrue("legacy pre-migration binders must still verify cryptographically");
        legacyValid.SignatureReceiptValid.Should().BeTrue();
        legacyValid.CsaManifestValid.Should().BeTrue();

        // Tampering legacy binder's SignatureHash must still fail cryptographic verification.
        await db.InspectionBinders.Where(r => r.Id == legacyBinderId).ExecuteUpdateAsync(
            s => s.SetProperty(r => r.SignatureHash, new string('0', 64)),
            ct);

        InspectionBinderVerificationResult? legacyTampered = await binderService.VerifyInspectionBinderAsync(tenantKey, legacyBinderId, ct);
        legacyTampered!.Verified.Should().BeFalse();
        legacyTampered.SignatureReceiptValid.Should().BeFalse();
    }
}
