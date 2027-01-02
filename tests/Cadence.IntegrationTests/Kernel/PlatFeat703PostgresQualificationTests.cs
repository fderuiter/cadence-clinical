using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Signatures;
using Cadence.Core.GxP.Time;
using Cadence.Kernel;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Identity;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Governance;
using Cadence.Kernel.Identity;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Audit;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Governance;
using Cadence.Kernel.Persistence.Migrations;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.References;
using Cadence.Kernel.Trust;
using Cadence.Security.Audit;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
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
            fixture.UnitOfWork.FaultInjector = null;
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

        // Advance clock after appending entries so sealedAt > last entry RecordedAt, proving cutoffAt pins to the last verified entry.
        fixture.Clock.Advance(TimeSpan.FromMinutes(15));

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        string privatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        string publicPem = ecdsa.ExportSubjectPublicKeyInfoPem();
        var signer = new AsymmetricAuditCheckpointSigner(privatePem, "pg-audit-k1");
        var flakySink = new FlakyOnceCustodySink();

        var chainVerifier = new KernelAuditChainVerifier(fixture.TenantContexts);

        // Verify sealer refuses to seal unsigned outside Development when signer is missing.
        var unsignedProdSealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            chainVerifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            checkpointSigner: null,
            custodySink: null,
            hostEnvironment: new StubHostEnv(Environments.Production));
        Func<Task> unsignedSeal = () => unsignedProdSealer.SealAsync(tenant, ct);
        await unsignedSeal.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*IAuditCheckpointSigner is required*");

        var sealer = new KernelAuditChainSealer(
            fixture.TenantContexts,
            chainVerifier,
            fixture.Clock,
            NullLogger<KernelAuditChainSealer>.Instance,
            signer,
            flakySink);

        // First attempt throws in custodySink: no seal row is written so next pass retries and succeeds.
        Func<Task> firstSeal = () => sealer.SealAsync(tenant, ct);
        await firstSeal.Should().ThrowAsync<InvalidOperationException>().WithMessage("*Transient custody*");
        var checkpointReader = new KernelAuditCheckpointReader(fixture.TenantContexts);
        (await checkpointReader.GetLatestAsync(tenant, ct)).Should().BeNull(
            "failed custody publish must not mark the sequence sealed");

        SealResult sealResult = await sealer.SealAsync(tenant, ct);

        sealResult.Outcome.Should().Be(SealOutcome.Sealed);
        sealResult.Checkpoint.Should().NotBeNull();
        sealResult.Verification.EntriesChecked.Should().BeGreaterThanOrEqualTo(12);
        flakySink.Published.Should().ContainSingle().Which.Should().Be(sealResult.Checkpoint);

        // Confirm persisted checkpoint reads back identically from kernel.audit_chain_seals.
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
        persisted.CutoffAtUtc.Should().Be(exported[^1].RecordedAt,
            "checkpoint CutoffAtUtc must match the RecordedAt of the last verified entry, not a later wall-clock seal time");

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

        // Placing and then releasing an additional explicit study hold must NOT clear the withdrawal-time legal hold.
        var extraHoldId = Guid.CreateVersion7();
        await _scenario.OkAsync(
            new PlaceLegalHold(tenant, extraHoldId, LegalHoldScope.Study, study.Value.ToString("D"), Key(), "Secondary audit hold"),
            ct);
        await _scenario.OkAsync(
            new ReleaseLegalHold(tenant, extraHoldId, Key(), "Release secondary audit hold"),
            ct);

        await using (var dbCheck = fixture.CreateContext(tenant))
        {
            (await dbCheck.Studies.AsNoTracking().SingleAsync(s => s.Id == study, ct)).LegalHoldActive.Should().BeTrue(
                "releasing a secondary study hold must not clear the study withdrawal legal hold");
        }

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

        // 0. Fault injected mid-commit rolls back BOTH kernel.legal_holds and kernel.studies.legal_hold_active atomically.
        var abortedHoldId = Guid.CreateVersion7();
        fixture.UnitOfWork.FaultInjector = stage =>
        {
            if (stage == CommitStage.Saved)
            {
                throw new IOException("Simulated failure after SaveChanges before commit");
            }
        };
        try
        {
            Func<Task> abortedPlace = () => fixture.Sender.SendAsync(
                new PlaceLegalHold(tenantA, abortedHoldId, LegalHoldScope.Study, studyA.Value.ToString("D"), Key(), "Aborted hold"),
                cancellationToken: ct);
            await abortedPlace.Should().ThrowAsync<IOException>();
        }
        finally
        {
            fixture.UnitOfWork.FaultInjector = null;
        }

        await using (var dbRollback = fixture.CreateContext(tenantA))
        {
            (await dbRollback.LegalHolds.AsNoTracking().AnyAsync(h => h.HoldId == abortedHoldId, ct)).Should().BeFalse(
                "rolled-back PlaceLegalHold must not leave an orphan row in kernel.legal_holds");
            (await dbRollback.Studies.AsNoTracking().SingleAsync(s => s.Id == studyA, ct)).LegalHoldActive.Should().BeFalse(
                "rolled-back PlaceLegalHold must not leave study.legal_hold_active = true");
        }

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

    [Fact(DisplayName = "PLAT-FEAT-703 Req 5: Real Kernel host starts in Production with ephemeral test signing key and fails closed when omitted")]
    public async Task KernelHostServiceProviderResolvesAuditCheckpointSignerAndStartupCheck()
    {
        fixture.SkipIfUnavailable();

        await using var host = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Production)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestAuditCheckpointKey()
            .UseTestAuditCheckpointCustody()
            .UseTestExportSigningKey()
            .UseTestIdentityVaultMasterKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
            .UseSetting(AuditCheckpointSignerOptions.KeyIdEnvironmentVariable, "kernel-host-di-test")
            .ConfigureServices(s =>
            {
                ServiceDescriptor? sealingLoop = s.FirstOrDefault(d => d.ImplementationType?.Name == "KernelAuditSealingService");
                if (sealingLoop is not null)
                {
                    s.Remove(sealingLoop);
                }
            }));

        IServiceProvider services = host.Services;
        IAuditCheckpointSigner signer = services.GetRequiredService<IAuditCheckpointSigner>();
        IAuditCheckpointVerifier verifier = services.GetRequiredService<IAuditCheckpointVerifier>();
        IAuditCheckpointTrustStore trustStore = services.GetRequiredService<IAuditCheckpointTrustStore>();
        IAuditCheckpointCustodySink custodySink = services.GetRequiredService<IAuditCheckpointCustodySink>();
        IEnumerable<IHostedService> hostedServices = services.GetServices<IHostedService>();

        signer.Should().BeOfType<AsymmetricAuditCheckpointSigner>();
        signer.IsExplicitlyConfigured.Should().BeTrue();
        signer.KeyId.Should().Be("kernel-host-di-test");
        verifier.Should().NotBeNull();
        trustStore.TrustedKeyIds.Should().Contain("kernel-host-di-test");
        custodySink.IsIndependentDurableCustody.Should().BeTrue();
        custodySink.ProviderName.Should().Be("s3-worm");
        hostedServices.Should().ContainSingle(s => s is AuditCheckpointKeyStartupCheck);
        hostedServices.Should().ContainSingle(s => s is Cadence.Storage.AuditCheckpointCustodyStartupCheck);

        // Production host without checkpoint signing configuration MUST fail closed at startup.
        await using var unconfiguredHost = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Production)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestAuditCheckpointCustody()
            .UseTestExportSigningKey()
            .UseTestIdentityVaultMasterKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString));

        Action startWithoutKey = () => _ = unconfiguredHost.Services;
        startWithoutKey.Should().Throw<InvalidOperationException>()
            .WithMessage("*CADENCE_AUDIT_CHECKPOINT_PRIVATE_KEY_PEM*");

        // Production host without independent WORM custody configuration MUST fail closed at startup.
        await using var unconfiguredCustodyHost = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment(Environments.Production)
            .UseSetting("CADENCE_ALLOWED_HOSTS", "localhost")
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseTestAuditCheckpointKey()
            .UseTestExportSigningKey()
            .UseTestIdentityVaultMasterKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString));

        Action startWithoutCustody = () => _ = unconfiguredCustodyHost.Services;
        startWithoutCustody.Should().Throw<InvalidOperationException>()
            .WithMessage("*CADENCE_AUDIT_CHECKPOINT_CUSTODY_BUCKET*");
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: Transitive Participant->Person->Study holds, linked Person Subject holds, null vault fail-closed, and PlaceLegalHold idempotency")]
    public async Task TransitiveParticipantToPersonToStudyHoldAndPlaceLegalHoldIdempotency()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, studyUnheld) = await _scenario.NewStudyAsync(ct);
        var orgId = (await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == studyUnheld, ct)).SponsorId;
        var studyHeld = StudyId.New();
        await _scenario.OkAsync(
            new RegisterStudy(tenant, studyHeld, orgId, "PLAT-703-HELD", "Held Study", "Phase III", Key(), Reason),
            ct);

        var siteId = SiteId.New();
        await _scenario.OkAsync(new RegisterSite(tenant, siteId, orgId, "SITE-TR-1", "Site One", "US", Key(), Reason), ct);
        var studySiteUnheld = StudySiteId.New();
        var studySiteHeld = StudySiteId.New();
        await _scenario.OkAsync(new LinkSiteToStudy(tenant, studySiteUnheld, studyUnheld, siteId, Key(), Reason), ct);
        await _scenario.OkAsync(new LinkSiteToStudy(tenant, studySiteHeld, studyHeld, siteId, Key(), Reason), ct);

        var participant1 = ParticipantId.New();
        var participant2 = ParticipantId.New();
        await _scenario.OkAsync(new RegisterParticipant(tenant, participant1, Key(), Reason), ct);
        await _scenario.OkAsync(new RegisterParticipant(tenant, participant2, Key(), Reason), ct);
        await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant1, studySiteUnheld, SubjectCode.From("SUBJ-TR-01"), fixture.Clock.UtcNow, Key(), Reason),
            ct);
        await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant2, studySiteHeld, SubjectCode.From("SUBJ-TR-02"), fixture.Clock.UtcNow, Key(), Reason),
            ct);

        var person = PersonId.New();
        await _scenario.OkAsync(new RegisterPerson(tenant, person, Key(), Reason), ct);
        await _scenario.OkAsync(new RegisterTenantMembership(tenant, TenantMembershipId.New(), person, Key(), Reason), ct);
        await _scenario.OkAsync(new LinkParticipantToPerson(tenant, participant1, person, Key(), Reason), ct);
        await _scenario.OkAsync(new LinkParticipantToPerson(tenant, participant2, person, Key(), Reason), ct);

        await _scenario.OkAsync(new RecordSiteLocalIdentity(tenant, participant1, new IdentityDetails { SiteLocalNumber = "SCR-TR-01" }, Key(), Reason), ct);
        await _scenario.OkAsync(new RecordSiteLocalIdentity(tenant, participant2, new IdentityDetails { SiteLocalNumber = "SCR-TR-02" }, Key(), Reason), ct);
        await _scenario.OkAsync(new RecordPersonIdentity(tenant, person, new IdentityDetails { GivenName = "Grace", FamilyName = "Hopper" }, Key(), Reason), ct);

        // Place study hold on studyHeld using Guid.Empty HoldId and verify identical retry with same Idempotency-Key returns same HoldId.
        string idemKey = Key();
        LegalHoldRecord firstHold = await _scenario.OkAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Study, studyHeld.Value.ToString("D"), idemKey, "Hold study 2"),
            ct);
        LegalHoldRecord retryHold = await _scenario.OkAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Study, studyHeld.Value.ToString("D"), idemKey, "Hold study 2"),
            ct);
        retryHold.HoldId.Should().Be(firstHold.HoldId);

        // Erasing participant1 (enrolled only in studyUnheld) MUST be blocked transitively via participant1 -> person -> participant2 -> studyHeld!
        var blockedByTransitiveStudy = await fixture.Sender.SendAsync(
            new EraseSiteLocalIdentity(tenant, participant1, Key(), "Attempt site-local erasure under transitive study hold"),
            cancellationToken: ct);
        blockedByTransitiveStudy.IsSuccess.Should().BeFalse();
        blockedByTransitiveStudy.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

        // Release studyHeld hold, then place a Subject hold on the linked PersonId: participant1 erasure MUST still be blocked!
        await _scenario.OkAsync(new ReleaseLegalHold(tenant, firstHold.HoldId, Key(), "Release study 2 hold"), ct);
        LegalHoldRecord personHold = await _scenario.OkAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Subject, $"person:{person.Value:D}", Key(), "Hold linked person"),
            ct);

        var blockedByPersonSubjectHold = await fixture.Sender.SendAsync(
            new EraseSiteLocalIdentity(tenant, participant1, Key(), "Attempt site-local erasure under linked person hold"),
            cancellationToken: ct);
        blockedByPersonSubjectHold.IsSuccess.Should().BeFalse();
        blockedByPersonSubjectHold.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

        // Guard constructed without IIdentityVaultStore MUST fail closed (BlockedUnconfirmed) when ParticipantId is supplied.
        var nullVaultGuard = new KernelLegalHoldGuard(fixture.TenantContexts, identityVaultStore: null);
        LegalHoldEvaluation unconfirmed = await nullVaultGuard.EvaluateAsync(
            new LegalHoldCheckRequest(tenant, LegalHoldScope.Subject, participant1.Value.ToString("D"), "EraseSiteLocalIdentity", ParticipantId: participant1),
            ct);
        unconfirmed.Decision.Should().Be(LegalHoldDecision.BlockedUnconfirmed);
        unconfirmed.IsBlocked.Should().BeTrue();

        // Release person hold -> participant1 erasure now succeeds.
        await _scenario.OkAsync(new ReleaseLegalHold(tenant, personHold.HoldId, Key(), "Release linked person hold"), ct);
        await _scenario.OkAsync(new EraseSiteLocalIdentity(tenant, participant1, Key(), "Erase participant 1 after all holds released"), ct);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: Re-placing a legal hold on the same scope with the same reason and a fresh Idempotency-Key creates a new Active hold")]
    public async Task RePlacingLegalHoldWithSameReasonAndFreshIdempotencyKeyCreatesNewActiveHold()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        var (tenant, studyId) = await _scenario.NewStudyAsync(ct);
        const string sharedReason = "FDA BIMO inspection preservation notice";

        LegalHoldRecord firstHold = await _scenario.OkAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Study, studyId.Value.ToString("D"), Key(), sharedReason),
            ct);
        firstHold.Status.Should().Be(LegalHoldStatus.Active);

        LegalHoldRecord releasedFirst = await _scenario.OkAsync(
            new ReleaseLegalHold(tenant, firstHold.HoldId, Key(), "Initial inspection closed"),
            ct);
        releasedFirst.Status.Should().Be(LegalHoldStatus.Released);

        await using (var dbAfterRelease = fixture.CreateContext(tenant))
        {
            (await dbAfterRelease.Studies.AsNoTracking().SingleAsync(s => s.Id == studyId, ct))
                .LegalHoldActive.Should().BeFalse();
        }

        // Second placement on the exact same scope and reason with a fresh per-submission Idempotency-Key
        // must NOT replay the released hold; it must create a brand-new Active hold row and re-arm study.legal_hold_active.
        LegalHoldRecord secondHold = await _scenario.OkAsync(
            new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Study, studyId.Value.ToString("D"), Key(), sharedReason),
            ct);
        secondHold.HoldId.Should().NotBe(firstHold.HoldId);
        secondHold.Status.Should().Be(LegalHoldStatus.Active);

        await using (var dbAfterSecondPlace = fixture.CreateContext(tenant))
        {
            (await dbAfterSecondPlace.Studies.AsNoTracking().SingleAsync(s => s.Id == studyId, ct))
                .LegalHoldActive.Should().BeTrue();
        }

        ILegalHoldRegistry registry = fixture.LegalHoldRegistry;
        IReadOnlyList<LegalHoldRecord> activeHolds = await registry.ListActiveAsync(tenant, ct);
        activeHolds.Should().ContainSingle(h => h.HoldId == secondHold.HoldId && h.Status == LegalHoldStatus.Active);

        IReadOnlyList<LegalHoldRecord> history = await registry.ListHistoryAsync(tenant, cancellationToken: ct);
        history.Should().Contain(h => h.HoldId == firstHold.HoldId && h.Status == LegalHoldStatus.Released);
        history.Should().Contain(h => h.HoldId == secondHold.HoldId && h.Status == LegalHoldStatus.Active);
    }

    [Fact(DisplayName = "PLAT-FEAT-703 Req 8: Pre-migration withdrawn study under legal hold is backfilled on upgrade and stays protected across later hold lifecycle")]
    public async Task PreMigrationWithdrawnStudyLegalHoldSurvivesUpgradeAndLaterHoldLifecycle()
    {
        fixture.SkipIfUnavailable();
        CancellationToken ct = TestContext.Current.CancellationToken;

        string upgradeDbName = $"cadence_upgrade_703_{Guid.NewGuid():N}";
        var serverBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Database = "postgres" };
        var upgradeBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString) { Database = upgradeDbName };

        await using (var serverConn = new NpgsqlConnection(serverBuilder.ConnectionString))
        {
            await serverConn.OpenAsync(ct);
            await using var createCmd = new NpgsqlCommand($"CREATE DATABASE \"{upgradeDbName}\";", serverConn);
            await createCmd.ExecuteNonQueryAsync(ct);
        }

        try
        {
            var preUpgradeOptions = new DbContextOptionsBuilder<KernelDbContext>()
                .UseNpgsql(upgradeBuilder.ConnectionString)
                .Options;

            var tenant = TenantId.New();
            var orgId = OrganizationId.New();
            var studyId = StudyId.New();
            var unattestedStudyId = StudyId.New();
            var withdrawalAttestationId = AttestationId.New();
            var siteId = SiteId.New();
            var studySiteId = StudySiteId.New();
            var participantId = ParticipantId.New();
            var enrollmentId = EnrollmentId.New();
            DateTimeOffset withdrawnAt = new(2026, 12, 10, 14, 30, 0, TimeSpan.Zero);
            const string legacyWithdrawalReason = "Pre-upgrade regulatory inspection preservation";
            const string studyCreatorActor = "study-creator@sponsor.test";
            const string withdrawalAttesterActor = "withdrawal-attester@sponsor.test";
            string targetHash = "sha256:" + new string('a', 64);

            // 1. Migrate ONLY up to AddMultiSchemaRecoveryFencingTriggers (immediately preceding AddAuditCheckpointsAndLegalHolds).
            await using (var preDb = new KernelDbContext(preUpgradeOptions))
            {
                IMigrator migrator = preDb.GetService<IMigrator>();
                string preUpgradeMigrationId = typeof(AddMultiSchemaRecoveryFencingTriggers)
                    .GetCustomAttribute<MigrationAttribute>()?.Id
                    ?? throw new InvalidOperationException(
                        $"Missing {nameof(MigrationAttribute)} on {nameof(AddMultiSchemaRecoveryFencingTriggers)}.");
                await migrator.MigrateAsync(preUpgradeMigrationId, ct);

                // Seed a pre-migration withdrawn study with legal_hold_active = TRUE and an enrolled participant.
                await preDb.Database.ExecuteSqlAsync(
                    $"SELECT set_config('cadence.tenant_id', {tenant.Value.ToString("D")}, false)", ct);

                await preDb.Database.ExecuteSqlAsync($"""
                    INSERT INTO kernel.tenants (id, code, name, is_active, created_at, created_by, reason_for_change, version_index)
                    VALUES ({tenant.Value}, {$"upg-{tenant.Value:N}"[..20]}, 'Upgrade Tenant', TRUE, {withdrawnAt}, 'legacy-admin', 'Seed tenant', 1);
                    INSERT INTO kernel.organizations (id, tenant_id, code, name, kind, is_active, created_at, created_by, reason_for_change, version_index)
                    VALUES ({orgId.Value}, {tenant.Value}, 'ORG-UPG', 'Upgrade Sponsor', 'Sponsor', TRUE, {withdrawnAt}, 'legacy-admin', 'Seed org', 1);
                    INSERT INTO kernel.attestations (
                        id, tenant_id, actor_id, meaning, target_kind, target_id, target_version, target_content_hash,
                        authenticated_at, method, reason, recorded_at, created_at, created_by, reason_for_change, version_index)
                    VALUES (
                        {withdrawalAttestationId.Value}, {tenant.Value}, {withdrawalAttesterActor}, 'Withdrawn', 'Study', {studyId.Value}, 1, {targetHash},
                        {withdrawnAt}, 'step_up', {legacyWithdrawalReason}, {withdrawnAt}, {withdrawnAt}, {withdrawalAttesterActor}, {legacyWithdrawalReason}, 1);
                    INSERT INTO kernel.studies (
                        id, tenant_id, sponsor_id, study_code, title, phase, status, is_active,
                        withdrawn_at, withdrawal_reason, withdrawal_attestation_id, legal_hold_active, retention_policy,
                        created_at, created_by, reason_for_change, version_index)
                    VALUES (
                        {studyId.Value}, {tenant.Value}, {orgId.Value}, 'UPG-703', 'Pre-Upgrade Withdrawn Study', 'Phase III', 'Withdrawn', FALSE,
                        {withdrawnAt}, {legacyWithdrawalReason}, {withdrawalAttestationId.Value}, TRUE, 'regulatory-hold-indefinite',
                        {withdrawnAt}, {studyCreatorActor}, 'Withdrawn before legal_holds table', 2);
                    INSERT INTO kernel.studies (
                        id, tenant_id, sponsor_id, study_code, title, phase, status, is_active,
                        legal_hold_active, created_at, created_by, reason_for_change, version_index)
                    VALUES (
                        {unattestedStudyId.Value}, {tenant.Value}, {orgId.Value}, 'UPG-703-NOATT', 'Pre-Upgrade Held Study Without Attestation', 'Phase II', 'Active', TRUE,
                        TRUE, {withdrawnAt}, {studyCreatorActor}, 'Legacy study hold without attestation', 1);
                    INSERT INTO kernel.sites (id, tenant_id, institution_id, site_code, name, country, is_active, created_at, created_by, reason_for_change, version_index)
                    VALUES ({siteId.Value}, {tenant.Value}, {orgId.Value}, 'SITE-UPG', 'Upgrade Site', 'US', TRUE, {withdrawnAt}, 'legacy-admin', 'Seed site', 1);
                    INSERT INTO kernel.study_sites (id, tenant_id, study_id, site_id, status, is_active, created_at, created_by, reason_for_change, version_index)
                    VALUES ({studySiteId.Value}, {tenant.Value}, {studyId.Value}, {siteId.Value}, 'Active', TRUE, {withdrawnAt}, 'legacy-admin', 'Seed study site', 1);
                    INSERT INTO kernel.participants (id, tenant_id, created_at, created_by, reason_for_change, version_index)
                    VALUES ({participantId.Value}, {tenant.Value}, {withdrawnAt}, 'legacy-admin', 'Seed participant', 1);
                    INSERT INTO kernel.enrollments (id, tenant_id, participant_id, study_site_id, study_id, subject_code, status, status_since, created_at, created_by, reason_for_change, version_index)
                    VALUES ({enrollmentId.Value}, {tenant.Value}, {participantId.Value}, {studySiteId.Value}, {studyId.Value}, 'SUBJ-UPG-01', 'Screening', {withdrawnAt}, {withdrawnAt}, 'legacy-admin', 'Seed enrollment', 1);
                    """, ct);
            }

            // 2. Apply the upgrade migration (20261212140418_AddAuditCheckpointsAndLegalHolds) and verify backfill.
            await using (var postDb = new KernelDbContext(preUpgradeOptions))
            {
                await postDb.Database.MigrateAsync(ct);
            }

            // 3. Boot a real Kernel pipeline against the upgraded database.
            var clock = new Cadence.Testing.Time.FakeClock(withdrawnAt.AddDays(1));
            var currentActor = new TestCurrentActor { Actor = Actor.Person(KernelPostgresFixture.ActorId) };
            var authorizer = new TestAuthorizer();
            string vaultKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

            await using ServiceProvider sp = new ServiceCollection()
                .AddLogging()
                .AddSingleton<Cadence.Kernel.Time.IClock>(clock)
                .AddSingleton<ICurrentActor>(currentActor)
                .AddSingleton<IAuthorizer>(authorizer)
                .AddKernelPersistence(upgradeBuilder.ConnectionString)
                .AddKernelCommandPipeline()
                .AddKernelIdentityVault()
                .AddKernelIdentityVaultPersistence(vaultKey, KernelPostgresFixture.VaultRegion)
                .BuildServiceProvider();

            var registry = sp.GetRequiredService<ILegalHoldRegistry>();
            var sender = sp.GetRequiredService<IKernelCommandSender>();
            var vault = sp.GetRequiredService<IIdentityVault>();
            var tenantContexts = sp.GetRequiredService<KernelTenantDbContextFactory>();

            // Backfilled holds must exist in kernel.legal_holds with accurate attribution (withdrawal attestation actor or system migration actor, never study creator).
            IReadOnlyList<LegalHoldRecord> activeHolds = await registry.ListActiveAsync(tenant, ct);
            activeHolds.Should().ContainSingle(h =>
                h.HoldId == studyId.Value
                && h.Scope == LegalHoldScope.Study
                && h.ScopeKey == $"study:{studyId.Value:D}"
                && h.Status == LegalHoldStatus.Active
                && h.Reason.Contains(legacyWithdrawalReason, StringComparison.Ordinal)
                && h.PlacedBy == withdrawalAttesterActor);
            activeHolds.Should().ContainSingle(h =>
                h.HoldId == unattestedStudyId.Value
                && h.Scope == LegalHoldScope.Study
                && h.ScopeKey == $"study:{unattestedStudyId.Value:D}"
                && h.Status == LegalHoldStatus.Active
                && h.PlacedBy == "system:migration:AddAuditCheckpointsAndLegalHolds");

            // Record a site-local identity for the enrolled participant and verify erasure is refused immediately after upgrade.
            var recordResult = await sender.SendAsync(
                new RecordSiteLocalIdentity(tenant, participantId, new IdentityDetails { SiteLocalNumber = "SCR-UPG-01" }, Key(), Reason),
                cancellationToken: ct);
            recordResult.IsSuccess.Should().BeTrue();

            var eraseBeforeLifecycle = await sender.SendAsync(
                new EraseSiteLocalIdentity(tenant, participantId, Key(), "Attempt erasure after upgrade"),
                cancellationToken: ct);
            eraseBeforeLifecycle.IsSuccess.Should().BeFalse();
            eraseBeforeLifecycle.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

            // 4. Place and then release a separate explicit study hold on the upgraded withdrawn study.
            var explicitHold = await sender.SendAsync(
                new PlaceLegalHold(tenant, Guid.Empty, LegalHoldScope.Study, studyId.Value.ToString("D"), Key(), "Additional litigation hold"),
                cancellationToken: ct);
            explicitHold.IsSuccess.Should().BeTrue();

            var releaseExplicit = await sender.SendAsync(
                new ReleaseLegalHold(tenant, explicitHold.Value!.HoldId, Key(), "Litigation hold lifted"),
                cancellationToken: ct);
            releaseExplicit.IsSuccess.Should().BeTrue();

            // The pre-migration withdrawal hold MUST remain active on both kernel.studies and kernel.legal_holds.
            await using (var verifyDb = tenantContexts.Create(tenant))
            {
                Study reloaded = await verifyDb.Studies.AsNoTracking().SingleAsync(s => s.Id == studyId, ct);
                reloaded.LegalHoldActive.Should().BeTrue("releasing a later explicit hold must not clear a backfilled pre-migration withdrawal hold");
            }

            var eraseAfterLifecycle = await sender.SendAsync(
                new EraseSiteLocalIdentity(tenant, participantId, Key(), "Attempt erasure after later hold release"),
                cancellationToken: ct);
            eraseAfterLifecycle.IsSuccess.Should().BeFalse();
            eraseAfterLifecycle.Error!.Code.Should().Be(LegalHoldErrors.DispositionBlocked.Code);

            var preserved = await vault.RevealAsync(new RevealSiteLocalIdentity(tenant, participantId, Key(), Reason), ct);
            preserved.IsSuccess.Should().BeTrue();
            preserved.Value!.SiteLocalNumber.Should().Be("SCR-UPG-01");
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var serverConn = new NpgsqlConnection(serverBuilder.ConnectionString);
            await serverConn.OpenAsync(ct);
            await using var dropCmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{upgradeDbName}\" WITH (FORCE);", serverConn);
            await dropCmd.ExecuteNonQueryAsync(ct);
        }
    }

    private static string Key() => KernelProtocolScenario.Key();

    private sealed class FlakyOnceCustodySink : IAuditCheckpointCustodySink
    {
        private int _attempts;

        public List<AuditCheckpointEnvelope> Published { get; } = [];

        public Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new InvalidOperationException("Transient custody publish failure");
            }

            Published.Add(checkpoint);
            return Task.FromResult(checkpoint);
        }
    }

    private sealed class StubHostEnv(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "Cadence.IntegrationTests";
        public string ContentRootPath { get; set; } = "/tmp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class FixedGxPClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
