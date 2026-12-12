using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Governance;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Security.Audit;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 qualification suite for <c>PLAT-FEAT-703</c> (<c>bc-03-audit-and-signatures.md</c>):
/// <list type="bullet">
/// <item>Req 5 / Scenario 5: Asymmetric <c>ECDSA-P256-SHA256</c> signed checkpoints persisted in
/// <c>kernel.audit_chain_seals</c>, dispatched to <see cref="IAuditCheckpointCustodySink"/>, and verified offline
/// with zero database access (including tail truncation and swapped sequence detection).</item>
/// <item>Req 8 / Scenarios 6–7: Unified <see cref="ILegalHoldGuard"/> integrating <c>kernel.studies.legal_hold_active</c>
/// to block IdentityVault erasure with immutable <c>Refused</c> audit entries, synchronize study hold state on
/// <see cref="PlaceLegalHold"/>/<see cref="ReleaseLegalHold"/>, and enforce forced PostgreSQL Tenant RLS +
/// insert-only <c>KA001</c> triggers on <c>kernel.legal_holds</c> and <c>kernel.disposition_decisions</c>.</item>
/// <item>Req 1–4, 7 / Scenarios 1–4: Persisted Kernel <c>Attestation</c> + <see cref="GxPSignatureReceipt"/>
/// export-and-restoration round-trip verifying attribution, signing meaning, reason, timestamp, and exact revision binding.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlatFeat703PostgresQualificationTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Reason = "PLAT-FEAT-703 PostgreSQL qualification test";
    private const string HmacKeyV1 = "plat-feat-703-pg-esign-key-v1-0123456789abcdef0123456789abcdef"; // pragma: allowlist secret

    private readonly KernelProtocolScenario _scenario = new(fixture);

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
            fixture.Authorizer.Policy = null;
        }
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5 / Scenario 5: Signed checkpoint persists in audit_chain_seals, dispatches to custody sink, and verifies DB-free offline")]
    public async Task SignedCheckpointPersistsDispatchesToCustodySinkAndVerifiesOfflineDbFree()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        // Verify EF Core 11 model snapshot matches migrations with zero pending changes.
        await using (var adminDb = fixture.CreateAdminContext())
        {
            adminDb.Database.HasPendingModelChanges().Should().BeFalse(
                "EF Core model snapshot must match migrations with zero pending changes");
        }

        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        // Emit enough real Kernel commands so the tenant's audit chain has >= 12 entries.
        for (int i = 0; i < 10; i++)
        {
            await _scenario.OkAsync(
                new RegisterParticipant(tenant, ParticipantId.New(), Key(), $"Seed audit chain entry #{i + 1}"),
                ct);
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string privatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        string publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "pg-audit-k1");
        var custodySink = new CapturingCustodySink();

        var chainVerifier = new KernelAuditChainVerifier(fixture.TenantContexts);
        var sealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            chainVerifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signer,
            custodySink);

        SealResult sealResult = await sealer.SealAsync(tenant, ct);

        sealResult.Outcome.Should().Be(SealOutcome.Sealed);
        sealResult.Checkpoint.Should().NotBeNull();
        sealResult.Verification.EntriesChecked.Should().BeGreaterThanOrEqualTo(12);
        custodySink.Published.Should().ContainSingle().Which.Should().Be(sealResult.Checkpoint);

        // Confirm persisted checkpoint reads back identically from kernel.audit_chain_seals.
        var checkpointReader = new KernelAuditCheckpointReader(fixture.TenantContexts);
        AuditCheckpointEnvelope? persisted = await checkpointReader.GetLatestAsync(tenant, ct);
        persisted.Should().NotBeNull();
        persisted!.CheckpointId.Should().Be(sealResult.Checkpoint!.CheckpointId);
        persisted.EntryCount.Should().Be(sealResult.Verification.EntriesChecked);
        persisted.SignatureBase64.Should().Be(sealResult.Checkpoint.SignatureBase64);
        persisted.KeyId.Should().Be("pg-audit-k1");
        persisted.Algorithm.Should().Be(AuditCheckpointCrypto.DefaultAlgorithm);

        // Export the tenant's real audit entries from PostgreSQL (ordered ascending 1..N) and verify DB-free offline.
        List<AuditEvidenceEntry> exported;
        await using (var db = fixture.CreateContext(tenant))
        {
            exported = await db.AuditEntries.AsNoTracking()
                .OrderBy(a => a.Sequence)
                .Select(a => new AuditEvidenceEntry(
                    a.Id,
                    a.Sequence,
                    a.RecordedAt,
                    a.OccurredValid,
                    a.ActorId,
                    a.DelegatedClientId,
                    a.Action,
                    a.Outcome,
                    a.AggregateType,
                    a.AggregateId,
                    a.AggregateVersion,
                    a.ReasonForChange,
                    a.ActivityId,
                    a.Changes,
                    a.PredecessorHash,
                    a.Hash,
                    a.HashVersion))
                .ToListAsync(ct);
        }

        exported.Count.Should().Be((int)persisted.EntryCount);

        AuditCheckpointVerificationResult intact = AuditCheckpointVerifier.Instance.Verify(
            persisted,
            exported,
            publicPem,
            expectedCutoffAtUtc: persisted.CutoffAtUtc);
        intact.IsValid.Should().BeTrue();
        intact.VerifiedEntryCount.Should().Be(persisted.EntryCount);

        // Tail omission (drop final entry) must fail offline verification.
        AuditCheckpointVerificationResult tailOmitted = AuditCheckpointVerifier.Instance.Verify(
            persisted,
            exported.Take(exported.Count - 1).ToList(),
            publicPem,
            expectedCutoffAtUtc: persisted.CutoffAtUtc);
        tailOmitted.IsValid.Should().BeFalse();
        tailOmitted.FailureCode.Should().Be("terminal_count_mismatch");

        // Swapped sequences 8 and 9 must fail offline verification at sequence 8.
        List<AuditEvidenceEntry> swapped = [.. exported];
        (swapped[7], swapped[8]) = (swapped[8], swapped[7]);
        AuditCheckpointVerificationResult swappedResult = AuditCheckpointVerifier.Instance.Verify(
            persisted,
            swapped,
            publicPem);
        swappedResult.IsValid.Should().BeFalse();
        swappedResult.FailedAtSequence.Should().Be(8);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8 / Scenario 7: Study.LegalHoldActive blocks IdentityVault erasure with immutable Refused audit entries")]
    public async Task StudyWithdrawalLegalHoldBlocksIdentityVaultErasureAndPreservesVaultRecords()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, study) = await _scenario.NewStudyAsync(ct);

        // Register site + study site, participant, screen into study, register person, link person -> participant.
        var orgId = (await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct)).SponsorId;
        var siteId = SiteId.New();
        await _scenario.OkAsync(new RegisterSite(tenant, siteId, orgId, "SITE-703", "Qualification Site", "US", Key(), Reason), ct);
        var studySiteId = StudySiteId.New();
        await _scenario.OkAsync(new LinkSiteToStudy(tenant, studySiteId, study, siteId, Key(), Reason), ct);

        var participantId = ParticipantId.New();
        await _scenario.OkAsync(new RegisterParticipant(tenant, participantId, Key(), Reason), ct);
        await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participantId, studySiteId, SubjectCode.From("SUBJ-703-01"), fixture.Clock.UtcNow, Key(), Reason),
            ct);

        var personId = PersonId.New();
        await _scenario.OkAsync(new RegisterPerson(tenant, personId, Key(), Reason), ct);
        await _scenario.OkAsync(new RegisterTenantMembership(tenant, TenantMembershipId.New(), personId, Key(), Reason), ct);
        await _scenario.OkAsync(new LinkParticipantToPerson(tenant, participantId, personId, Key(), Reason), ct);

        await _scenario.OkAsync(
            new RecordSiteLocalIdentity(tenant, participantId, new IdentityDetails { SiteLocalNumber = "SCR-703-01" }, Key(), Reason),
            ct);
        await _scenario.OkAsync(
            new RecordPersonIdentity(tenant, personId, new IdentityDetails { GivenName = "Ada", FamilyName = "Lovelace" }, Key(), Reason),
            ct);

        // Withdraw study under active legal hold (sets kernel.studies.legal_hold_active = true).
        var studyBefore = await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct);
        var withdrawAttest = await _scenario.OkAsync(
            new Attest(
                tenant,
                AttestationId.New(),
                AttestationMeaning.Withdrawn,
                studyBefore.SignableTarget,
                fixture.Clock.UtcNow,
                "step_up",
                Key(),
                "Sign study withdrawal under legal hold",
                Scope: NodeRef.For(study)),
            ct);
        await _scenario.OkAsync(
            new WithdrawStudy(
                tenant,
                study,
                withdrawAttest,
                Key(),
                "Regulatory inspection legal hold",
                LegalHoldActive: true,
                RetentionPolicy: "FDA-21CFR312-25Y",
                RetentionUntil: fixture.Clock.UtcNow.AddYears(25)),
            ct);

        // Attempting EraseSiteLocalIdentity must be refused fail-closed, emit Refused audit entry, and preserve vault record.
        var eraseSiteResult = await fixture.Sender.SendAsync(
            new EraseSiteLocalIdentity(tenant, participantId, Key(), "Attempted erasure under legal hold"),
            cancellationToken: ct);
        eraseSiteResult.IsSuccess.Should().BeFalse();
        eraseSiteResult.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

        // Attempting ErasePersonIdentity must also be refused transitively via person->participant->enrollment->study hold.
        var erasePersonResult = await fixture.Sender.SendAsync(
            new ErasePersonIdentity(tenant, personId, Key(), "Attempted person erasure under legal hold"),
            cancellationToken: ct);
        erasePersonResult.IsSuccess.Should().BeFalse();
        erasePersonResult.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

        // Both vault records remain intact and revealable.
        var revealedSite = await fixture.IdentityVault.RevealAsync(new RevealSiteLocalIdentity(tenant, participantId, Key(), Reason), ct);
        revealedSite.Value!.SiteLocalNumber.Should().Be("SCR-703-01");
        var revealedPerson = await fixture.IdentityVault.RevealAsync(new RevealPersonIdentity(tenant, personId, Key(), Reason), ct);
        revealedPerson.Value!.GivenName.Should().Be("Ada");

        // Immutable Refused audit entries were persisted for both blocked erasure commands.
        await using var db = fixture.CreateContext(tenant);
        List<AuditEntryRecord> refusals = await db.AuditEntries.AsNoTracking()
            .Where(a => a.Outcome == "Refused"
                && a.Action == "Refused"
                && (a.Changes.Contains(nameof(EraseSiteLocalIdentity)) || a.Changes.Contains(nameof(ErasePersonIdentity))))
            .ToListAsync(ct);
        refusals.Should().HaveCount(2);
        refusals.Should().OnlyContain(r => r.Changes.Contains(LegalHoldErrors.DispositionBlocked.Code));
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: PlaceLegalHold/ReleaseLegalHold sync kernel.studies.legal_hold_active and enforce forced Tenant RLS + KA001 insert-only triggers")]
    public async Task PlaceAndReleaseLegalHoldSyncStudyFlagAndEnforceRlsAndInsertOnlyTriggers()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenantA, studyA) = await _scenario.NewStudyAsync(ct);
        var (tenantB, _) = await _scenario.NewStudyAsync(ct);
        var holdId = Guid.CreateVersion7();

        // 1. PlaceLegalHold on studyA sets kernel.studies.legal_hold_active = true.
        LegalHoldRecord placed = await _scenario.OkAsync(
            new PlaceLegalHold(tenantA, holdId, LegalHoldScope.Study, studyA.Value.ToString("D"), Key(), "FDA inspection hold"),
            ct);
        placed.Status.Should().Be(LegalHoldStatus.Active);

        await using (var dbA = fixture.CreateContext(tenantA))
        {
            (await dbA.Studies.AsNoTracking().SingleAsync(s => s.Id == studyA, ct)).LegalHoldActive.Should().BeTrue();
        }

        var guard = new KernelLegalHoldGuard(fixture.TenantContexts, fixture.IdentityVaultStore);
        LegalHoldEvaluation blockedEval = await guard.EvaluateAsync(
            new LegalHoldCheckRequest(tenantA, LegalHoldScope.Study, studyA.Value.ToString("D"), "Disposition", StudyId: studyA),
            ct);
        blockedEval.Decision.Should().Be(LegalHoldDecision.BlockedActive);
        blockedEval.BlockingHoldIds.Should().Contain(holdId);
        blockedEval.BlockingStudyIds.Should().Contain(studyA);

        // Record a disposition decision in tenantA.
        var decisionId = Guid.CreateVersion7();
        await guard.RecordDispositionDecisionAsync(
            new DispositionDecisionRecord(
                decisionId,
                tenantA,
                LegalHoldScope.Study,
                studyA.Value.ToString("D"),
                "StudyArchive",
                "Disposition",
                LegalHoldDecision.BlockedActive,
                blockedEval.Reason,
                KernelPostgresFixture.ActorId,
                fixture.Clock.UtcNow),
            ct);

        // 2. Forced PostgreSQL Tenant RLS: tenantB sees 0 legal_holds and 0 disposition_decisions from tenantA.
        await using (var dbB = fixture.CreateContext(tenantB))
        {
            (await dbB.LegalHolds.AsNoTracking().Where(h => h.HoldId == holdId).CountAsync(ct)).Should().Be(0);
            (await dbB.DispositionDecisions.AsNoTracking().Where(d => d.DecisionId == decisionId).CountAsync(ct)).Should().Be(0);
        }

        // 3. Insert-only KA001 trigger rejects UPDATE and DELETE on kernel.legal_holds and kernel.disposition_decisions.
        await using (var adminConn = new NpgsqlConnection(fixture.AdminConnectionString))
        {
            await adminConn.OpenAsync(ct);

            await using var updateHoldCmd = new NpgsqlCommand(
                "UPDATE kernel.legal_holds SET reason = 'tampered' WHERE hold_id = @id", adminConn);
            updateHoldCmd.Parameters.AddWithValue("id", holdId);
            Func<Task> updateHold = () => updateHoldCmd.ExecuteNonQueryAsync(ct);
            (await updateHold.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(InsertOnlySql.ViolationSqlState);

            await using var deleteDecisionCmd = new NpgsqlCommand(
                "DELETE FROM kernel.disposition_decisions WHERE decision_id = @id", adminConn);
            deleteDecisionCmd.Parameters.AddWithValue("id", decisionId);
            Func<Task> deleteDecision = () => deleteDecisionCmd.ExecuteNonQueryAsync(ct);
            (await deleteDecision.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(InsertOnlySql.ViolationSqlState);
        }

        // 4. ReleaseLegalHold clears kernel.studies.legal_hold_active back to false and guard returns Clear.
        LegalHoldRecord released = await _scenario.OkAsync(
            new ReleaseLegalHold(tenantA, holdId, Key(), "Inspection closed without findings"),
            ct);
        released.Status.Should().Be(LegalHoldStatus.Released);

        await using (var dbA = fixture.CreateContext(tenantA))
        {
            (await dbA.Studies.AsNoTracking().SingleAsync(s => s.Id == studyA, ct)).LegalHoldActive.Should().BeFalse();
        }

        LegalHoldEvaluation clearEval = await guard.EvaluateAsync(
            new LegalHoldCheckRequest(tenantA, LegalHoldScope.Study, studyA.Value.ToString("D"), "Disposition", StudyId: studyA),
            ct);
        clearEval.Decision.Should().Be(LegalHoldDecision.Clear);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 1-4, 7 / Scenarios 1-4: Persisted Kernel Attestation and GxPSignatureReceipt export/restoration round-trip")]
    public async Task PersistedAttestationAndSignatureReceiptExportAndRestorationRoundTrip()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, study) = await _scenario.NewStudyAsync(ct);
        var studyRow = await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct);

        // 1. Persist a Part 11 Kernel Attestation bound to exact study target & version.
        var attestId = AttestationId.New();
        await _scenario.OkAsync(
            new Attest(
                tenant,
                attestId,
                AttestationMeaning.Approved,
                studyRow.SignableTarget with { Version = studyRow.VersionIndex },
                fixture.Clock.UtcNow,
                "step_up",
                Key(),
                "Approve study master metadata",
                Scope: NodeRef.For(study)),
            ct);

        await using var db = fixture.CreateContext(tenant);
        var storedAttestation = await db.Attestations.AsNoTracking().SingleAsync(a => a.Id == attestId, ct);

        // Export Kernel Attestation to JSON and restore.
        string attestationJson = JsonSerializer.Serialize(new
        {
            storedAttestation.Id,
            storedAttestation.ActorId,
            Meaning = storedAttestation.Meaning.ToString(),
            storedAttestation.ReasonForChange,
            storedAttestation.RecordedAt,
            storedAttestation.TargetKind,
            storedAttestation.TargetId,
            storedAttestation.TargetVersion,
            storedAttestation.TargetContentHash,
        });
        using JsonDocument restoredAttestDoc = JsonDocument.Parse(attestationJson);
        restoredAttestDoc.RootElement.GetProperty("ActorId").GetString().Should().Be(KernelPostgresFixture.ActorId);
        restoredAttestDoc.RootElement.GetProperty("Meaning").GetString().Should().Be(nameof(AttestationMeaning.Approved));
        restoredAttestDoc.RootElement.GetProperty("ReasonForChange").GetString().Should().Be("Approve study master metadata");
        restoredAttestDoc.RootElement.GetProperty("TargetVersion").GetInt64().Should().Be(studyRow.VersionIndex);

        // 2. Persist a 21 CFR Part 11 GxPSignatureReceipt with keyed HMAC-SHA256 and verify export/restoration.
        var gxpClock = new FixedGxPClock(fixture.Clock.UtcNow);
        var receiptStore = new InMemoryGxPSignatureReceiptStore();
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["GXP_ESIGN_HMAC_KEY_ID"] = "pg-sig-v1",
                ["GXP_ESIGN_HMAC_KEY"] = HmacKeyV1,
            })
            .Build();

        using ServiceProvider sp = new ServiceCollection()
            .AddSingleton<IConfiguration>(config)
            .AddSingleton<IGxPClock>(gxpClock)
            .AddCadenceCoreGxP()
            .AddSingleton<IGxPSignatureReceiptStore>(receiptStore)
            .BuildServiceProvider();

        IGxPESignatureService sigService = sp.GetRequiredService<IGxPESignatureService>();
        GxPSignatureReceipt receipt = sigService.Sign(new GxPSignatureRequest(
            new ClinicalTenantId(tenant.Value),
            KernelPostgresFixture.ActorId,
            "Dr. Principal Investigator, MD",
            "APPROVE_STUDY",
            "Study",
            study.Value.ToString("D"),
            (int)studyRow.VersionIndex,
            storedAttestation.TargetContentHash,
            "Approve study master metadata",
            SignatureTokenId: "jti-pg-stepup-703"));

        string exportedReceiptJson = JsonSerializer.Serialize(receipt);
        GxPSignatureReceipt restoredReceipt = JsonSerializer.Deserialize<GxPSignatureReceipt>(exportedReceiptJson)!;

        restoredReceipt.SignerDisplayName.Should().Be("Dr. Principal Investigator, MD");
        restoredReceipt.Intent.Should().Be("APPROVE_STUDY");
        restoredReceipt.ReasonForChange.Should().Be("Approve study master metadata");
        restoredReceipt.TargetRevision.Should().Be((int)studyRow.VersionIndex);

        (await sigService.VerifyPersistedAsync(restoredReceipt.SignatureId, storedAttestation.TargetContentHash, (int)studyRow.VersionIndex, ct))
            .Should().BeTrue();
        sigService.Verify(restoredReceipt, storedAttestation.TargetContentHash, (int)studyRow.VersionIndex + 1)
            .Should().BeFalse("signature must not verify against a different revision");
    }

    private static string Key() => KernelProtocolScenario.Key();

    private sealed class CapturingCustodySink : IAuditCheckpointCustodySink
    {
        public List<AuditCheckpointEnvelope> Published { get; } = [];

        public Task PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
        {
            Published.Add(checkpoint);
            return Task.CompletedTask;
        }
    }

    private sealed class FixedGxPClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
