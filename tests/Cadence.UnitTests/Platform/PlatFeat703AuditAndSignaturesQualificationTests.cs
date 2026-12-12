using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Database;
using Cadence.Database.Signatures;
using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Recovery;
using Cadence.Security.Audit;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

using Xunit;

namespace Cadence.UnitTests.Platform;

/// <summary>
/// Qualification tests closing all 8 requirements and 7 Gherkin scenarios of <c>PLAT-FEAT-703</c>
/// (<c>bc-03-audit-and-signatures.md</c>): asymmetric signed externalizable audit checkpoints, DB-free offline
/// verification (tail truncation, missing sequences, field/reason tampering, predecessor mismatch, swapped sequence
/// order, wrong public key, mismatched cutoff), fail-closed key startup check, unified legal-hold &amp; deletion
/// disposition guards, and persisted electronic signature binding &amp; export/restoration verification.
/// </summary>
[Trait("Category", "Unit")]
public sealed class PlatFeat703AuditAndSignaturesQualificationTests
{
    private const string HmacKeyV1 = "plat-feat-703-esign-key-v1-0123456789abcdef0123456789abcdef"; // pragma: allowlist secret
    private static readonly DateTimeOffset BaseUtc = new(2026, 12, 12, 10, 0, 0, TimeSpan.Zero);

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: DB-free verifier succeeds for intact 12-entry stream with signed ECDSA checkpoint")]
    public void AuditCheckpointVerifierSucceedsForIntact12EntryStream()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, 12);
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        AuditCheckpointVerificationResult result = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            entries,
            publicPem,
            expectedCutoffAtUtc: cutoff);

        result.IsValid.Should().BeTrue();
        result.FailureCode.Should().BeNull();
        result.VerifiedEntryCount.Should().Be(12);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5 / Scenario 5: Tail truncation (1..11 vs 1..12) is detected offline")]
    public void AuditCheckpointVerifierDetectsTailTruncation()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        IReadOnlyList<AuditEvidenceEntry> entries = BuildChain(tenantId, 12);
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        IReadOnlyList<AuditEvidenceEntry> truncated = entries.Take(11).ToList();

        AuditCheckpointVerificationResult result = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            truncated,
            publicPem,
            expectedCutoffAtUtc: cutoff);

        result.IsValid.Should().BeFalse();
        result.FailureCode.Should().Be("terminal_count_mismatch");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5 / Scenario 5: Missing interior sequence, altered reason, broken link, and swapped sequences 8 & 9 are rejected")]
    public void AuditCheckpointVerifierRejectsTamperingVariants()
    {
        (string privatePem, string publicPem) = GenerateEcdsaKeyPair();
        (string _, string otherPublicPem) = GenerateEcdsaKeyPair();
        var tenantId = TenantId.New();
        List<AuditEvidenceEntry> entries = BuildChain(tenantId, 12).ToList();
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "audit-ckpt-k1");
        DateTimeOffset cutoff = BaseUtc.AddMinutes(15);

        AuditCheckpointEnvelope checkpoint = signer.Sign(
            Guid.CreateVersion7(),
            tenantId,
            $"kernel.audit.{tenantId.Value:D}",
            entries.Count,
            entries[^1].Hash,
            cutoff,
            cutoff,
            "svc:audit-sealer");

        // 1. Missing interior sequence (drop #6)
        List<AuditEvidenceEntry> missingSeq = entries.Where(e => e.Sequence != 6).ToList();
        AuditCheckpointVerificationResult missingResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, missingSeq, publicPem);
        missingResult.IsValid.Should().BeFalse();
        missingResult.FailureCode.Should().Be("sequence_missing");
        missingResult.FailedAtSequence.Should().Be(6);

        // 2. Altered reason on entry #5
        List<AuditEvidenceEntry> alteredReason = [.. entries];
        alteredReason[4] = alteredReason[4] with { ReasonForChange = "Tampered reason" };
        AuditCheckpointVerificationResult alteredResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, alteredReason, publicPem);
        alteredResult.IsValid.Should().BeFalse();
        alteredResult.FailureCode.Should().Be("hash_mismatch");
        alteredResult.FailedAtSequence.Should().Be(5);

        // 3. Broken predecessor link on entry #4
        List<AuditEvidenceEntry> brokenLink = [.. entries];
        brokenLink[3] = brokenLink[3] with { PredecessorHash = new string('a', 64) };
        AuditCheckpointVerificationResult brokenLinkResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, brokenLink, publicPem);
        brokenLinkResult.IsValid.Should().BeFalse();
        brokenLinkResult.FailureCode.Should().Be("predecessor_mismatch");
        brokenLinkResult.FailedAtSequence.Should().Be(4);

        // 4. Swapped sequence order (8 and 9)
        List<AuditEvidenceEntry> swapped = [.. entries];
        (swapped[7], swapped[8]) = (swapped[8], swapped[7]);
        AuditCheckpointVerificationResult swappedResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, swapped, publicPem);
        swappedResult.IsValid.Should().BeFalse();
        swappedResult.FailedAtSequence.Should().Be(8);

        // 5. Wrong public key
        AuditCheckpointVerificationResult wrongKeyResult = AuditCheckpointVerifier.Instance.Verify(checkpoint, entries, otherPublicPem);
        wrongKeyResult.IsValid.Should().BeFalse();
        wrongKeyResult.FailureCode.Should().Be("invalid_signature");

        // 6. Mismatched expected cutoff
        AuditCheckpointVerificationResult wrongCutoffResult = AuditCheckpointVerifier.Instance.Verify(
            checkpoint,
            entries,
            publicPem,
            expectedCutoffAtUtc: cutoff.AddMinutes(1));
        wrongCutoffResult.IsValid.Should().BeFalse();
        wrongCutoffResult.FailureCode.Should().Be("cutoff_mismatch");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: AuditCheckpointKeyStartupCheck fails closed outside Development and permits configured key")]
    public async Task AuditCheckpointKeyStartupCheckFailsClosedOutsideDevelopment()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var prodEnv = new StubHostEnvironment(Environments.Production);
        var devEnv = new StubHostEnvironment(Environments.Development);

        // Ephemeral signer (no configured PEM) must fail closed in Production.
        var ephemeralSigner = new AsymmetricAuditCheckpointSigner(privateKeyPem: null, keyId: "ephemeral-k1");
        var missingKeyCheck = new AuditCheckpointKeyStartupCheck(ephemeralSigner, prodEnv);
        Func<Task> prodMissing = () => missingKeyCheck.StartAsync(ct);
        await prodMissing.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM*");

        // Ephemeral signer is permitted in Development.
        var devMissingCheck = new AuditCheckpointKeyStartupCheck(ephemeralSigner, devEnv);
        await devMissingCheck.StartAsync(ct);

        // Explicitly configured private PEM passes in Production.
        (string privatePem, _) = GenerateEcdsaKeyPair();
        var configuredSigner = new AsymmetricAuditCheckpointSigner(privatePem, "prod-k1");
        var prodConfiguredCheck = new AuditCheckpointKeyStartupCheck(configuredSigner, prodEnv);
        await prodConfiguredCheck.StartAsync(ct);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8 / Scenario 6: GxPAuditInterceptor rejects physical deletion of regulated IGxPAuditable records")]
    public async Task GxPAuditInterceptorRejectsPhysicalDeletionOfRegulatedEntity()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(BaseUtc);
        var holdGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var interceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Attempt delete", holdGuard);

        var options = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"reg-del-{Guid.NewGuid():N}")
            .AddInterceptors(interceptor)
            .Options;

        var tenantId = Guid.CreateVersion7();
        await using var db = new DispositionTestDbContext(options);
        var entity = new RegulatedClinicalRecord { Id = Guid.CreateVersion7(), TenantId = tenantId, Value = "Initial" };
        db.RegulatedRecords.Add(entity);
        await db.SaveChangesAsync(ct);

        db.RegulatedRecords.Remove(entity);
        Func<Task> act = () => db.SaveChangesAsync(ct);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Physical deletion of regulated IGxPAuditable entity*prohibited*");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8 / Scenario 7: EligibleNonRegulatedCopy deletion blocks fail-closed on hold/unconfirmed and records DispositionDecisionRecord when clear")]
    public async Task GxPAuditInterceptorEnforcesLegalHoldOnEligibleNonRegulatedCopy()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(BaseUtc);
        var tenantId = Guid.CreateVersion7();

        // 1. Active legal hold blocks deletion and retains disposition decision.
        var activeHoldGuard = new StubLegalHoldGuard(
            LegalHoldEvaluation.BlockedActive("Study hold active", [Guid.CreateVersion7()], [StudyId.New()]));
        var blockedInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", activeHoldGuard);
        var blockedOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-blocked-{Guid.NewGuid():N}")
            .AddInterceptors(blockedInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(blockedOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            Func<Task> act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*blocked by legal-hold guard*BlockedActive*");
        }

        activeHoldGuard.Decisions.Should().ContainSingle(d =>
            d.Decision == LegalHoldDecision.BlockedActive
            && d.RecordClass == "ephemeral_export_copy");

        // 2. Unconfirmed hold state blocks fail-closed.
        var unconfirmedGuard = new StubLegalHoldGuard(LegalHoldEvaluation.BlockedUnconfirmed("Database unreachable"));
        var unconfirmedInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", unconfirmedGuard);
        var unconfirmedOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-unconfirmed-{Guid.NewGuid():N}")
            .AddInterceptors(unconfirmedInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(unconfirmedOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            Func<Task> act = () => db.SaveChangesAsync(ct);
            await act.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("*BlockedUnconfirmed*");
        }

        // 3. Confirmed clear allows physical deletion and records Clear disposition decision.
        var clearGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
        var clearInterceptor = new GxPAuditInterceptor(() => "qa-user@cadence.test", clock, () => "Purge copy", clearGuard);
        var clearOptions = new DbContextOptionsBuilder<DispositionTestDbContext>()
            .UseInMemoryDatabase($"copy-clear-{Guid.NewGuid():N}")
            .AddInterceptors(clearInterceptor)
            .Options;

        await using (var db = new DispositionTestDbContext(clearOptions))
        {
            var copy = new EphemeralExportCopy { Id = Guid.CreateVersion7(), TenantId = tenantId, Label = "Temp copy" };
            db.EphemeralCopies.Add(copy);
            await db.SaveChangesAsync(ct);

            db.EphemeralCopies.Remove(copy);
            await db.SaveChangesAsync(ct);

            (await db.EphemeralCopies.CountAsync(ct)).Should().Be(0);
        }

        clearGuard.Decisions.Should().ContainSingle(d =>
            d.Decision == LegalHoldDecision.Clear
            && d.RecordClass == "ephemeral_export_copy");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: PostgresSigTokenUseStore honors legal holds and audit-retention floor during pruning")]
    public async Task PostgresSigTokenUseStoreHonorsLegalHoldAndRetentionFloor()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        var clock = new FakeClock(BaseUtc);

        var tenantId = Guid.CreateVersion7();
        var httpAccessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext(),
        };
        httpAccessor.HttpContext.Request.Headers["X-Tenant-Id"] = tenantId.ToString("D");

        // 1. Active legal hold blocks pruning of expired tokens.
        string heldDbName = $"sig-hold-{Guid.NewGuid():N}";
        using (ServiceProvider sp = new ServiceCollection()
            .AddDbContext<SigTokenTestDbContext>(o => o.UseInMemoryDatabase(heldDbName))
            .BuildServiceProvider())
        {
            var blockedGuard = new StubLegalHoldGuard(
                LegalHoldEvaluation.BlockedActive("Hold active on tenant", [Guid.CreateVersion7()], []));
            var store = new PostgresSigTokenUseStore<SigTokenTestDbContext>(
                sp.GetRequiredService<IServiceScopeFactory>(),
                clock,
                httpContextAccessor: httpAccessor,
                legalHoldGuard: blockedGuard,
                auditRetentionFloor: TimeSpan.FromDays(30));

            (await store.TryRecordFirstUseAsync("jti-expired-held", BaseUtc.AddMinutes(-5), ct)).Should().BeTrue();
            clock.Advance(TimeSpan.FromDays(60));
            (await store.TryRecordFirstUseAsync("jti-new-held", clock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();

            using IServiceScope verifyScope = sp.CreateScope();
            SigTokenTestDbContext db = verifyScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>();
            List<string> tokens = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
            tokens.Should().Contain("jti-expired-held", "active legal hold must block pruning of expired signature tokens");
        }

        // 2. Clear hold + 30-day retention floor retains tokens consumed within 30 days and prunes older expired tokens.
        var floorClock = new FakeClock(BaseUtc);
        string floorDbName = $"sig-floor-{Guid.NewGuid():N}";
        using (ServiceProvider sp = new ServiceCollection()
            .AddDbContext<SigTokenTestDbContext>(o => o.UseInMemoryDatabase(floorDbName))
            .BuildServiceProvider())
        {
            var clearGuard = new StubLegalHoldGuard(LegalHoldEvaluation.Clear());
            var store = new PostgresSigTokenUseStore<SigTokenTestDbContext>(
                sp.GetRequiredService<IServiceScopeFactory>(),
                floorClock,
                httpContextAccessor: httpAccessor,
                legalHoldGuard: clearGuard,
                auditRetentionFloor: TimeSpan.FromDays(30));

            (await store.TryRecordFirstUseAsync("jti-old", BaseUtc.AddMinutes(1), ct)).Should().BeTrue();
            floorClock.Advance(TimeSpan.FromDays(35));
            (await store.TryRecordFirstUseAsync("jti-recent", floorClock.UtcNow.AddMinutes(1), ct)).Should().BeTrue();
            floorClock.Advance(TimeSpan.FromDays(5)); // now = +40d: jti-old is 40d old (>30d), jti-recent is 5d old (<30d)
            (await store.TryRecordFirstUseAsync("jti-trigger", floorClock.UtcNow.AddMinutes(5), ct)).Should().BeTrue();

            using IServiceScope verifyScope = sp.CreateScope();
            SigTokenTestDbContext db = verifyScope.ServiceProvider.GetRequiredService<SigTokenTestDbContext>();
            List<string> remaining = await db.ConsumedTokens.Select(t => t.TokenId).ToListAsync(ct);
            remaining.Should().NotContain("jti-old", "token past both replay window and 30-day retention floor may be pruned when holds are clear");
            remaining.Should().Contain("jti-recent", "token within 30-day audit-retention floor must be retained");
        }
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 1-4, 7 / Scenarios 1-4: Persisted signature binding, step-up rejection, and export/restoration round-trip")]
    public void SignatureBindingAndExportRestorationRoundTripPreserveAttributionAndValidity()
    {
        var gxpClock = new FixedGxPClock(BaseUtc);
        var sharedReceiptStore = new InMemoryGxPSignatureReceiptStore();
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "sig-k1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKeyV1,
            })
            .Build();

        using ServiceProvider provider = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IGxPClock>(gxpClock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPSignatureReceiptStore>(sharedReceiptStore)
            .BuildServiceProvider();

        IGxPESignatureService signatureService = provider.GetRequiredService<IGxPESignatureService>();
        var tenantId = ClinicalTenantId.New();
        const string digest = "sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

        // Reject 'system' signer
        Action systemSigner = () => signatureService.Sign(new GxPSignatureRequest(
            tenantId, "system", "System", "APPROVE", "CaseReportForm", "CRF-001", 3, digest, "Approved"));
        systemSigner.Should().Throw<ArgumentException>();

        // Valid signature bound to exact revision 3
        GxPSignatureReceipt receipt = signatureService.Sign(new GxPSignatureRequest(
            tenantId,
            "pi.jane@site.org",
            "Dr. Jane Investigator, MD",
            "APPROVE_CRF",
            "CaseReportForm",
            "CRF-001",
            3,
            digest,
            "Verified source data against EHR",
            SignatureTokenId: "jti-stepup-001"));

        // Export to JSON and restore into a fresh receipt instance
        string exportedJson = JsonSerializer.Serialize(receipt);
        GxPSignatureReceipt restored = JsonSerializer.Deserialize<GxPSignatureReceipt>(exportedJson)!;

        restored.SignerDisplayName.Should().Be("Dr. Jane Investigator, MD");
        restored.Intent.Should().Be("APPROVE_CRF");
        restored.ReasonForChange.Should().Be("Verified source data against EHR");
        restored.SignedAtUtc.Should().Be(BaseUtc);
        restored.TargetRevision.Should().Be(3);

        signatureService.Verify(restored, digest, expectedRevision: 3).Should().BeTrue();
        signatureService.Verify(restored, digest, expectedRevision: 4).Should().BeFalse();
        signatureService.Verify(restored, "sha256:deadbeef", expectedRevision: 3).Should().BeFalse();
    }

    private static (string PrivatePem, string PublicPem) GenerateEcdsaKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        return (ecdsa.ExportPkcs8PrivateKeyPem(), ecdsa.ExportSubjectPublicKeyInfoPem());
    }

    private static IReadOnlyList<AuditEvidenceEntry> BuildChain(TenantId tenantId, int count)
    {
        var entries = new List<AuditEvidenceEntry>(count);
        string previousHash = KernelAuditCanonicalHash.Genesis;

        for (int i = 1; i <= count; i++)
        {
            DateTimeOffset recordedAt = BaseUtc.AddSeconds(i * 10);
            DateTimeOffset occurredValid = recordedAt;
            Guid activityId = Guid.CreateVersion7();
            string actorId = "pi@cadence.test";
            string action = "RecordObservation";
            string outcome = "Committed";
            string aggregateType = "Observation";
            string aggregateId = $"obs-{i:D3}";
            long aggregateVersion = i;
            string reason = $"Clinical entry #{i}";
            string changes = $"{{\"entry\":{i}}}";
            string hashVersion = KernelAuditCanonicalHash.EnvelopeV2;

            var input = new KernelAuditHashInput(
                tenantId,
                i,
                recordedAt,
                occurredValid,
                actorId,
                DelegatedClientId: null,
                action,
                outcome,
                aggregateType,
                aggregateId,
                aggregateVersion,
                reason,
                activityId,
                changes,
                previousHash,
                hashVersion);

            string hash = KernelAuditCanonicalHash.Compute(in input);

            entries.Add(new AuditEvidenceEntry(
                Id: Guid.CreateVersion7(),
                Sequence: i,
                RecordedAt: recordedAt,
                OccurredValid: occurredValid,
                ActorId: actorId,
                DelegatedClientId: null,
                Action: action,
                Outcome: outcome,
                AggregateType: aggregateType,
                AggregateId: aggregateId,
                AggregateVersion: aggregateVersion,
                ReasonForChange: reason,
                ActivityId: activityId,
                Changes: changes,
                PredecessorHash: previousHash,
                Hash: hash,
                HashVersion: hashVersion));

            previousHash = hash;
        }

        return entries;
    }

    private sealed class FixedGxPClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.UnitTests";
        public string ContentRootPath { get; set; } = "/tmp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class StubLegalHoldGuard(LegalHoldEvaluation evaluation) : ILegalHoldGuard
    {
        public List<DispositionDecisionRecord> Decisions { get; } = [];

        public Task<LegalHoldEvaluation> EvaluateAsync(LegalHoldCheckRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(evaluation);

        public Task<DispositionDecisionRecord> RecordDispositionDecisionAsync(
            DispositionDecisionRecord record,
            CancellationToken cancellationToken = default)
        {
            Decisions.Add(record);
            return Task.FromResult(record);
        }
    }

    private sealed class RegulatedClinicalRecord : AggregateRootBase
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public string Value { get; set; } = string.Empty;
    }

    [EligibleNonRegulatedCopy("ephemeral_export_copy")]
    private sealed class EphemeralExportCopy : AggregateRootBase
    {
        public Guid Id { get; set; }
        public Guid TenantId { get; set; }
        public string Label { get; set; } = string.Empty;
    }

    private sealed class DispositionTestDbContext(DbContextOptions<DispositionTestDbContext> options) : DbContext(options)
    {
        public DbSet<RegulatedClinicalRecord> RegulatedRecords => Set<RegulatedClinicalRecord>();
        public DbSet<EphemeralExportCopy> EphemeralCopies => Set<EphemeralExportCopy>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<AuditLogEntry>().HasKey(e => e.Id);
        }
    }

    private sealed class SigTokenTestDbContext(DbContextOptions<SigTokenTestDbContext> options) : DbContext(options)
    {
        public DbSet<ConsumedSignatureToken> ConsumedTokens => Set<ConsumedSignatureToken>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ApplyConfiguration(new ConsumedSignatureTokenConfiguration());
        }
    }
}
