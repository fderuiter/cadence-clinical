using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.Domain.Audit;
using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Database;
using Cadence.Products.Beacon.Audit;
using Cadence.Products.Beacon.Consumers;
using Cadence.Products.Beacon.Contracts;
using Cadence.Products.Beacon.Persistence;
using Cadence.Security.Authentication;
using Cadence.TestSupport.Database;

using FluentAssertions;

using MassTransit;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Proves on PostgreSQL that Beacon records and their audit entries commit together, that every identifier of one
/// participant reaches the same lock, that a disclosure can't be decided on consent withdrawn before it is recorded,
/// and that two studies can use the same submission key.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconConsentAtomicityPostgresTests(BeaconPostgresFixture fixture) : IClassFixture<BeaconPostgresFixture>
{
    private const string Reason = "Documented clinical justification for this consent change.";
    private static readonly TimeSpan BlockedLongEnough = TimeSpan.FromMilliseconds(750);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, int> WritesAndFailingSaves()
    {
        var data = new TheoryData<string, int>();
        foreach (string action in new[]
        {
            "PIN_CONSENT_TEMPLATE", "CAPTURE_CONSENT", "REQUIRE_RECONSENT", "WITHDRAW_CONSENT", "REVOKE_ELIGIBILITY",
            "EPRO_SUBMISSION_ACCEPTED", "EPRO_SUBMISSION_QUARANTINED", "OFFLINE_SUBMISSION_CONFIRMED", "SUBJECT_CREATED",
            "SUBJECT_CONSENT_RECORDED", "SUBJECT_STATE_CHANGED", "AMENDMENT_RECONSENT", "ECONSENT_COMPLETED",
            "EPRO_SUBMISSION_DENIED", "DISCLOSURE_PERMITTED",
        })
        {
            data.Add(action, 1);
            data.Add(action, 2);
        }

        return data;
    }

    /// <summary>
    /// Fails the first or the second database save of each write. A write that audits in its own transaction saves twice,
    /// so failing the second save leaves a record without its audit entry or an audit entry without its record.
    /// </summary>
    [Theory]
    [MemberData(nameof(WritesAndFailingSaves))]
    public async Task ARecordAndItsAuditEntry_ExistTogetherOrNotAtAll(string action, int failingSave)
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollAsync(beacon);
        (Func<Task> write, Func<BeaconDbContext, Task<bool>> recordExists) = await PrepareWriteAsync(beacon, action, subject, participant);
        Dictionary<string, int> before = await CountAuditAsync(beacon, action);

        using (GxPProductTransactionFaultInjectorAmbient.Push(new FailNthSave(failingSave)))
        {
            Func<Task> attempt = write;
            if (failingSave == 1)
            {
                await attempt.Should().ThrowAsync<InvalidOperationException>().WithMessage("Simulated save failure*");
            }
            else
            {
                await attempt.Should().NotThrowAsync("one write is one transaction, so there is no second save to fail");
            }
        }

        bool written = failingSave != 1;
        (await beacon.UseDbAsync(recordExists)).Should().Be(written);
        Dictionary<string, int> after = await CountAuditAsync(beacon, action);
        (after.Values.Sum() - before.Values.Sum()).Should().Be(written ? 1 : 0, "the audit trail records exactly what was stored");
    }

    /// <summary>The Core schema also holds the used attestations, so a failed consent must leave them unused as well.</summary>
    [Fact]
    public async Task ASignedConsentThatFailsToSave_LeavesNoSignatureEvidence()
    {
        fixture.SkipIfUnavailable();
        var harnesses = new List<BeaconConsentPostgresHarness>();
        try
        {
            await ProductWriteAtomicity.VerifySignedWriteAsync(
                fixture.AdminDatabaseConnectionString!,
                async ct =>
                {
                    BeaconConsentPostgresHarness beacon = CreateHarness();
                    harnesses.Add(beacon);
                    (_, ClinicalParticipantId participant) = await EnrollAsync(beacon);
                    Func<Task<ParticipantConsentCaptureOutcome>> sign = await beacon.PrepareSignatureAsync(participant, "v1.0", ct);
                    return new ArrangedProductWrite(
                        beacon.Tenant,
                        async _ =>
                        {
                            (await sign()).Succeeded.Should().BeTrue();
                            return null;
                        },
                        ExpectedAuditEntries: 2);
                },
                Ct);
        }
        finally
        {
            harnesses.ForEach(static harness => harness.Dispose());
        }
    }

    [Theory]
    [InlineData(GxPProductTransactionStage.BeforeSave)]
    [InlineData(GxPProductTransactionStage.AfterSaveBeforeSigEnlist)]
    [InlineData(GxPProductTransactionStage.AfterSigEnlistBeforeCommit)]
    public async Task AConsentThatFailsToSave_CanBeRetriedOnceWithTheSameAttestations(GxPProductTransactionStage failingStage)
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        ClinicalParticipantId participant = await PinForNewParticipantAsync(beacon);
        Func<Task<ParticipantConsentCaptureOutcome>> sign = await beacon.PrepareSignatureAsync(participant, "v1.0", Ct);

        using (GxPProductTransactionFaultInjectorAmbient.Push(new FailAtStage(failingStage)))
        {
            await sign.Should().ThrowAsync<InvalidOperationException>().WithMessage("Simulated failure*");
        }

        (await CountStoredConsentsAsync(beacon)).Should().Be((0, 0), "the failed consent was rolled back");

        (await sign()).Succeeded.Should().BeTrue("the failed consent used neither attestation");
        (await CountStoredConsentsAsync(beacon)).Should().Be((1, 1));

        (await sign()).FailureCode.Should().Be("BEACON.COMPREHENSION_REPLAYED");
        (await CountStoredConsentsAsync(beacon)).Should().Be((1, 1));
    }

    [Fact]
    public async Task EitherAttestationOfAStoredConsent_IsRefused_WithoutUsingTheOther()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        ClinicalParticipantId participant = await PinForNewParticipantAsync(beacon);
        ConsentAttestations used = await beacon.PassChecksAsync(participant, "v1.0", Ct);
        ConsentAttestations unused = await beacon.PassChecksAsync(participant, "v1.0", Ct);
        (await beacon.SubmitConsentAsync(participant, "v1.0", used, Ct)).Succeeded.Should().BeTrue();

        (await beacon.SubmitConsentAsync(participant, "v1.0", unused with { Comprehension = used.Comprehension }, Ct))
            .FailureCode.Should().Be("BEACON.COMPREHENSION_REPLAYED");
        (await beacon.SubmitConsentAsync(participant, "v1.0", unused with { Liveness = used.Liveness }, Ct))
            .FailureCode.Should().Be("BEACON.LIVENESS_REPLAYED");
        (await CountStoredConsentsAsync(beacon)).Should().Be((1, 1));

        (await beacon.SubmitConsentAsync(participant, "v1.0", unused, Ct)).Succeeded
            .Should().BeTrue("a refused submission uses neither attestation");
        (await CountStoredConsentsAsync(beacon)).Should().Be((2, 2));
    }

    [Theory]
    [InlineData(true, true, "BEACON.COMPREHENSION_REPLAYED")]
    [InlineData(true, false, "BEACON.COMPREHENSION_REPLAYED")]
    [InlineData(false, true, "BEACON.LIVENESS_REPLAYED")]
    public async Task TwoSubmissionsAtOnce_CannotShareAnAttestation(bool shareComprehension, bool shareLiveness, string expectedError)
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        ClinicalParticipantId participant = await PinForNewParticipantAsync(beacon);
        ConsentAttestations first = await beacon.PassChecksAsync(participant, "v1.0", Ct);
        ConsentAttestations second = await beacon.PassChecksAsync(participant, "v1.0", Ct);
        second = new ConsentAttestations(
            shareComprehension ? first.Comprehension : second.Comprehension,
            shareLiveness ? first.Liveness : second.Liveness);

        var pause = new PauseBeforeCommit();
        Task<ParticipantConsentCaptureOutcome> stored = Task.Run(async () =>
        {
            using IDisposable lease = GxPProductTransactionFaultInjectorAmbient.Push(pause);
            return await beacon.SubmitConsentAsync(participant, "v1.0", first, Ct);
        }, Ct);
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        Task<ParticipantConsentCaptureOutcome> concurrent = Task.Run(
            () => beacon.SubmitConsentAsync(participant, "v1.0", second, Ct), Ct);
        await Task.WhenAny(concurrent, Task.Delay(BlockedLongEnough, Ct));
        pause.Release();

        (await stored).Succeeded.Should().BeTrue();
        ParticipantConsentCaptureOutcome refused = await concurrent;
        refused.Succeeded.Should().BeFalse();
        refused.FailureCode.Should().Be(expectedError);
        (await CountStoredConsentsAsync(beacon)).Should().Be((1, 1));
    }

    [Fact]
    public async Task AnAttestation_CannotBeRecordedOutsideAWrite()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        var store = new SigTokenUseStoreGxPAdapter(beacon.Services.GetRequiredService<ISigTokenUseStore>());
        string tokenId = Guid.CreateVersion7().ToString("D");

        Func<Task> record = () => beacon.UseDbAsync(db => store.TryRecordFirstUseInWriteAsync(db, tokenId, beacon.Clock.UtcNow, Ct));

        await record.Should().ThrowAsync<InvalidOperationException>().WithMessage("*open transaction*");
        (await store.TryRecordFirstUseAsync(tokenId, beacon.Clock.UtcNow, Ct)).Should().BeTrue("the refused call recorded nothing");
    }

    [Theory]
    [InlineData("CAPTURE_CONSENT")]
    [InlineData("EPRO_SUBMISSION_ACCEPTED")]
    [InlineData("OFFLINE_SUBMISSION_CONFIRMED")]
    [InlineData("WITHDRAW_CONSENT")]
    public async Task ARetriedTransaction_LeavesOneAuditEntry(string action)
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollAsync(beacon);
        (Func<Task> write, Func<BeaconDbContext, Task<bool>> recordExists) = await PrepareWriteAsync(beacon, action, subject, participant);
        Dictionary<string, int> before = await CountAuditAsync(beacon, action);

        var injector = new FailFirstCommitTransiently();
        using (GxPProductTransactionFaultInjectorAmbient.Push(injector))
        {
            await write();
        }

        injector.Attempts.Should().Be(2);
        (await beacon.UseDbAsync(recordExists)).Should().BeTrue();
        ((await CountAuditAsync(beacon, action)).Values.Sum() - before.Values.Sum()).Should().Be(1);
        foreach (string entity in before.Keys.Union((await CountAuditAsync(beacon, action)).Keys))
        {
            (await beacon.Audit.VerifyChainAsync(beacon.Tenant, entity, Ct)).IsValid.Should().BeTrue();
        }
    }

    [Fact]
    public async Task ASubmissionUnderTheEnrollmentId_WaitsForAWithdrawalUnderTheSubjectId()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollAsync(beacon);

        var pause = new PauseBeforeCommit();
        Task<Result<SubjectResponse>> withdrawal = Task.Run(async () =>
        {
            using IDisposable lease = GxPProductTransactionFaultInjectorAmbient.Push(pause);
            return await beacon.SubjectsAsync(s => s.AdvanceStateAsync(
                beacon.Staff, subject.SubjectKey, new SubjectStateUpdateRequest("WITHDRAWN", null), Reason, Ct));
        }, Ct);
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        Task<BeaconEproIngestionResult> submission = Task.Run(() => beacon.SubmitEproAsync(participant, "v1.0", "during-withdrawal", Ct), Ct);
        Task first = await Task.WhenAny(submission, Task.Delay(BlockedLongEnough, Ct));
        pause.Release();
        (await withdrawal).IsSuccess.Should().BeTrue();

        first.Should().NotBe(submission, "the withdrawal holds the participant lock until it commits");
        BeaconEproIngestionResult outcome = await submission;
        outcome.DenialCode.Should().Be("BEACON.CONSENT_WITHDRAWN");
        outcome.Accepted.Should().BeFalse();
    }

    [Fact]
    public async Task AWithdrawal_CannotCommitBetweenADisclosureDecisionAndItsRecord()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollAsync(beacon);
        var subjectKey = new ClinicalParticipantId(subject.Id);

        var pause = new PauseBeforeSave();
        Task<ConsentDisclosureAuditRecord> disclosure = Task.Run(async () =>
        {
            using IDisposable lease = GxPProductTransactionFaultInjectorAmbient.Push(pause);
            return await DiscloseAsync(beacon, participant);
        }, Ct);
        await pause.Reached.WaitAsync(TimeSpan.FromSeconds(20), Ct);

        Task withdrawal = Task.Run(() => beacon.ConsentAsync(c => c.WithdrawConsentAsync(
            beacon.Staff, beacon.Tenant, beacon.Study, subjectKey, Reason, Ct)), Ct);
        Task first = await Task.WhenAny(withdrawal, Task.Delay(BlockedLongEnough, Ct));
        pause.Release();

        ConsentDisclosureAuditRecord permitted = await disclosure;
        await withdrawal;
        first.Should().NotBe(withdrawal, "the disclosure holds the participant lock from its evaluation until its record commits");
        permitted.Outcome.Should().Be(ConsentDisclosureOutcome.Permitted);

        ConsentDisclosureAuditRecord afterwards = await DiscloseAsync(beacon, participant);
        afterwards.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        afterwards.PolicyContext.DenialCode.Should().Be(BeaconConsentDisclosureEvaluator.ConsentWithdrawnCode);
    }

    /// <summary>
    /// A decorator that only implements Core's interface would record the decision in a transaction of its own, so the
    /// evaluator refuses it. The module registers a service that joins the transaction.
    /// </summary>
    [Fact]
    public async Task ADisclosureService_ThatCannotJoinTheTransaction_IsRefused()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (_, ClinicalParticipantId participant) = await EnrollAsync(beacon);
        IConsentDisclosureAuditService decorator = Substitute.For<IConsentDisclosureAuditService>();

        Func<Task> disclose = () => DiscloseAsync(beacon, participant, decorator);

        await disclose.Should().ThrowAsync<InvalidOperationException>().WithMessage("*IStagedConsentDisclosureAuditService*");
        decorator.ReceivedCalls().Should().BeEmpty();

        IConfiguration configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:cadence"] = fixture.RlsConnectionString })
            .Build();
        var services = new ServiceCollection();
        new BeaconModule().RegisterServices(services, configuration);
        services.Last(static d => d.ServiceType == typeof(IConsentDisclosureAuditService)).ImplementationType
            .Should().BeAssignableTo<IStagedConsentDisclosureAuditService>();
    }

    [Fact]
    public async Task TwoStudies_CanUseTheSameSubmissionKey()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        ClinicalStudyId otherStudy = ClinicalStudyId.New();
        ClinicalParticipantId participant = ClinicalParticipantId.New();
        foreach (ClinicalStudyId study in new[] { beacon.Study, otherStudy })
        {
            await beacon.PinAsync("v1.0", requiresReconsent: false, Ct, study: study);
            await beacon.SignAsync(participant, "v1.0", Ct, study: study);
        }

        BeaconEproIngestionResult first = await beacon.SubmitEproAsync(participant, "v1.0", "shared-key", Ct);
        BeaconEproIngestionResult second = await beacon.SubmitEproAsync(participant, "v1.0", "shared-key", Ct, otherStudy);
        first.Outcome.Should().Be("ACCEPTED");
        second.Outcome.Should().Be("ACCEPTED", "the other study's submission is not a replay of this one");
        (await beacon.SubmitEproAsync(participant, "v1.0", "shared-key", Ct, otherStudy)).RecordId.Should().Be(second.RecordId);

        OfflineSubmissionResult firstOffline = await beacon.ReplayOfflineAsync(participant, "v1.0", "shared-key", Ct);
        OfflineSubmissionResult secondOffline = await beacon.ReplayOfflineAsync(participant, "v1.0", "shared-key", Ct, otherStudy);
        firstOffline.StatusCode.Should().Be(201);
        secondOffline.StatusCode.Should().Be(201);
        OfflineSubmissionResult replay = await beacon.ReplayOfflineAsync(participant, "v1.0", "shared-key", Ct, otherStudy);
        (replay.StatusCode, replay.WasDuplicateReplay).Should().Be((200, true));

        foreach (ClinicalStudyId study in new[] { beacon.Study, otherStudy })
        {
            (await beacon.UseDbAsync(db => db.EproSubmissions.CountAsync(s => s.StudyKey == study, Ct))).Should().Be(1);
            (await beacon.UseDbAsync(db => db.OfflineSubmissionReceipts.CountAsync(r => r.StudyKey == study, Ct))).Should().Be(1);
        }
    }

    /// <summary>
    /// The model check only compares the model with its snapshot, so an index left out of a hand-written migration passes
    /// it. Indexes are compared by table, columns and uniqueness, because older migrations truncate some names differently.
    /// </summary>
    [Fact]
    public async Task EveryIndexTheModelDeclares_ExistsInTheMigratedDatabase()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        string[] declared = await beacon.UseDbAsync(db => Task.FromResult<string[]>(
            [.. db.Model.GetEntityTypes()
                .Where(static t => t.GetTableName() is not null)
                .SelectMany(static t => t.GetIndexes(), static (t, i) =>
                    $"{t.GetTableName()}({string.Join(",", i.Properties.Select(static p => ((IReadOnlyProperty)p).GetColumnName()))}) unique={i.IsUnique}")]));

        var actual = new HashSet<string>(StringComparer.Ordinal);
        await using var connection = new NpgsqlConnection(fixture.AdminDatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            """
            SELECT t.relname, i.indisunique,
                   ARRAY(SELECT a.attname::text
                         FROM unnest(i.indkey::int2[]) WITH ORDINALITY AS k(attnum, position)
                         JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = k.attnum
                         ORDER BY k.position)
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            WHERE t.relnamespace = 'beacon'::regnamespace
            """,
            connection);
        await using NpgsqlDataReader reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            actual.Add($"{reader.GetString(0)}({string.Join(",", await reader.GetFieldValueAsync<string[]>(2, Ct))}) unique={reader.GetBoolean(1)}");
        }

        declared.Should().NotBeEmpty();
        declared.Except(actual).Should().BeEmpty();
    }

    private static async Task<(SubjectResponse Subject, ClinicalParticipantId Participant)> EnrollAsync(BeaconConsentPostgresHarness beacon)
    {
        SubjectResponse subject = await beacon.CreateSubjectAsync($"SUBJ-{Guid.CreateVersion7():N}", Ct);
        var participant = new ClinicalParticipantId(subject.KernelEnrollmentId!.Value);
        await beacon.PinAsync("v1.0", requiresReconsent: false, Ct);
        await beacon.SignAsync(participant, "v1.0", Ct);
        return (subject, participant);
    }

    private static async Task<ClinicalParticipantId> PinForNewParticipantAsync(BeaconConsentPostgresHarness beacon)
    {
        await beacon.PinAsync("v1.0", requiresReconsent: false, Ct);
        return ClinicalParticipantId.New();
    }

    private static async Task<(int Records, int AuditEntries)> CountStoredConsentsAsync(BeaconConsentPostgresHarness beacon) =>
        (await beacon.UseDbAsync(static db => db.ConsentRecords.CountAsync(Ct)),
            (await CountAuditAsync(beacon, "CAPTURE_CONSENT")).Values.Sum());

    private static async Task<(Func<Task> Write, Func<BeaconDbContext, Task<bool>> RecordExists)> PrepareWriteAsync(
        BeaconConsentPostgresHarness beacon, string action, SubjectResponse subject, ClinicalParticipantId participant)
    {
        var protocolV2 = new ProtocolVersionPayload(beacon.Study.ToString(), "protocol-v2.0", 2);
        switch (action)
        {
            case "PIN_CONSENT_TEMPLATE":
                return (() => beacon.PinAsync("v9.0", requiresReconsent: false, Ct),
                    db => db.ConsentTemplates.AnyAsync(t => t.ConsentRevision == "v9.0", Ct));
            case "CAPTURE_CONSENT":
                Func<Task<ParticipantConsentCaptureOutcome>> sign = await beacon.PrepareSignatureAsync(participant, "v1.0", Ct);
                return (async () => (await sign()).Succeeded.Should().BeTrue(), async db => await db.ConsentRecords.CountAsync(Ct) == 2);
            case "REQUIRE_RECONSENT":
                return (() => beacon.ConsentAsync(async c =>
                    {
                        await c.RequireReconsentAsync(
                            beacon.Staff, beacon.Tenant, beacon.Study, participant, BeaconConsentPostgresHarness.FormCode, "v2.0", Reason, Ct);
                        return true;
                    }),
                    db => db.ReconsentRequirements.AnyAsync(Ct));
            case "WITHDRAW_CONSENT":
                return (() => beacon.ConsentAsync(c => c.WithdrawConsentAsync(beacon.Staff, beacon.Tenant, beacon.Study, participant, Reason, Ct)),
                    db => db.ParticipantEligibilities.AnyAsync(e => e.IsWithdrawn, Ct));
            case "REVOKE_ELIGIBILITY":
                return (() => beacon.ConsentAsync(c => c.RevokeEligibilityAsync(beacon.Staff, beacon.Tenant, beacon.Study, participant, Reason, Ct)),
                    db => db.ParticipantEligibilities.AnyAsync(e => !e.IsEligible, Ct));
            case "EPRO_SUBMISSION_ACCEPTED":
                return (() => beacon.SubmitEproAsync(participant, "v1.0", "audited", Ct), db => db.EproSubmissions.AnyAsync(Ct));
            case "EPRO_SUBMISSION_QUARANTINED":
                return (() => beacon.UseDbAsync(db => new Epro.BeaconEproIngestionService(db, beacon.Clock, beacon.Audit, AlwaysWritableClinicalLock.Instance).IngestSubmissionAsync(
                        beacon.Participant(participant, beacon.Study),
                        beacon.Tenant,
                        beacon.Study,
                        new BeaconEproSubmissionRequest(
                            participant, "DIARY-01", "quarantined", "v1.0", beacon.Clock.UtcNow, "{}", ValidationErrors: ["out of range"]),
                        Ct)),
                    db => db.EproQuarantinedSubmissions.AnyAsync(Ct));
            case "EPRO_SUBMISSION_DENIED":
                return (async () => (await beacon.SubmitEproAsync(participant, "v0.9", "denied", Ct)).Accepted.Should().BeFalse(),
                    db => db.Set<AuditLogEntry>().AnyAsync(e => e.Action == action, Ct));
            case "DISCLOSURE_PERMITTED":
                return (() => DiscloseAsync(beacon, participant), db => db.ConsentDisclosureAuditRecords.AnyAsync(Ct));
            case "OFFLINE_SUBMISSION_CONFIRMED":
                return (() => beacon.ReplayOfflineAsync(participant, "v1.0", "audited", Ct), db => db.OfflineSubmissionReceipts.AnyAsync(Ct));
            case "SUBJECT_CREATED":
                return (() => beacon.CreateSubjectAsync("SUBJ-SECOND", Ct), async db => await db.ClinicalSubjects.CountAsync(Ct) == 2);
            case "SUBJECT_CONSENT_RECORDED":
                return (() => beacon.SubjectsAsync(s => s.RecordConsentAsync(
                        beacon.Staff, subject.SubjectKey, new SubjectConsentRequest(protocolV2, IcfSigned: false, RequiresReconsent: true), Reason, Ct)),
                    db => db.SubjectConsents.AnyAsync(Ct));
            case "SUBJECT_STATE_CHANGED":
                return (() => beacon.SubjectsAsync(s => s.AdvanceStateAsync(
                        beacon.Staff, subject.SubjectKey, new SubjectStateUpdateRequest("WITHDRAWN", null), Reason, Ct)),
                    db => db.ParticipantEligibilities.AnyAsync(e => e.IsWithdrawn, Ct));
            case "AMENDMENT_RECONSENT":
                return (() => beacon.SubjectsAsync(s => s.ReconsentAmendmentAsync(
                        beacon.Staff,
                        new SubjectReconsentRequest(subject.SubjectKey, beacon.Study.ToString(), "protocol-v2.0", VersionIndex: 2, IcfSigned: false),
                        Reason,
                        Ct)),
                    db => db.ReconsentRequirements.AnyAsync(Ct));
            case "ECONSENT_COMPLETED":
                return (() => ConsumeEConsentAsync(beacon, subject), db => db.SubjectConsents.AnyAsync(c => c.IcfSigned, Ct));
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "No write is defined for this audit action.");
        }
    }

    private static Task<bool> ConsumeEConsentAsync(BeaconConsentPostgresHarness beacon, SubjectResponse subject) =>
        beacon.UseDbAsync(async db =>
        {
            ConsumeContext<EConsentCompletedEvent> context = Substitute.For<ConsumeContext<EConsentCompletedEvent>>();
            Headers headers = Substitute.For<Headers>();
            headers.TryGetHeader("X-Tenant-Id", out Arg.Any<object?>()).Returns(call =>
            {
                call[1] = beacon.Tenant.ToString();
                return true;
            });
            context.Message.Returns(new EConsentCompletedEvent(
                subject.SubjectKey, beacon.Study.ToString(), beacon.Site.ToString(), "protocol-v1.0", 1, beacon.Clock.UtcNow));
            context.Headers.Returns(headers);
            context.CancellationToken.Returns(Ct);
            await new EConsentCompletedConsumer(
                db, beacon.Clock, beacon.Audit, beacon.Services, NullLogger<EConsentCompletedConsumer>.Instance, AlwaysWritableClinicalLock.Instance).Consume(context);
            return true;
        });

    private static Task<ConsentDisclosureAuditRecord> DiscloseAsync(
        BeaconConsentPostgresHarness beacon, ClinicalParticipantId participant, IConsentDisclosureAuditService? auditService = null) =>
        beacon.UseDbAsync(async db =>
        {
            IConsentDisclosureAuditService audit = auditService ?? new PostgresBeaconConsentDisclosureAuditService(
                beacon.Services.GetRequiredService<IServiceScopeFactory>(), beacon.Audit, beacon.Clock);
            BeaconConsentDisclosureDecision decision = await new BeaconConsentDisclosureEvaluator(audit, db).EvaluateAndRecordAsync(
                new ConsentDisclosureEvaluationRequest(
                    TenantId: beacon.Tenant,
                    StudyKey: beacon.Study.Value,
                    SiteKey: null,
                    ParticipantKey: participant.Value,
                    ActorId: beacon.Staff.ActorId,
                    RecipientId: "org:central-lab",
                    Outcome: ConsentDisclosureOutcome.Denied,
                    PolicyContext: new ConsentDisclosurePolicyContext("POL-CONSENT-01", "2.0", "ClinicalTrialSafetyMonitoring"),
                    ReasonForChange: Reason),
                requestedSiteKey: null,
                static _ => true,
                Ct);
            return decision.Record!;
        });

    private static Task<Dictionary<string, int>> CountAuditAsync(BeaconConsentPostgresHarness beacon, string action) =>
        beacon.UseDbAsync(db => db.Set<AuditLogEntry>()
            .AsNoTracking()
            .Where(e => e.Action == action)
            .GroupBy(static e => e.EntityName)
            .Select(static g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(static g => g.Key, static g => g.Count, Ct));

    private BeaconConsentPostgresHarness CreateHarness()
    {
        fixture.SkipIfUnavailable();
        return new BeaconConsentPostgresHarness(fixture.RlsConnectionString!);
    }

    private sealed class FailNthSave(int failing) : IGxPProductTransactionFaultInjector
    {
        private int _saves;

        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default) =>
            stage == GxPProductTransactionStage.BeforeSave && Interlocked.Increment(ref _saves) == failing
                ? throw new InvalidOperationException($"Simulated save failure {failing}.")
                : ValueTask.CompletedTask;
    }

    private sealed class FailAtStage(GxPProductTransactionStage failingStage) : IGxPProductTransactionFaultInjector
    {
        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default) =>
            stage == failingStage
                ? throw new InvalidOperationException($"Simulated failure at {stage}.")
                : ValueTask.CompletedTask;
    }

    private sealed class FailFirstCommitTransiently : IGxPProductTransactionFaultInjector
    {
        private int _attempts;

        public int Attempts => _attempts;

        public ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default) =>
            stage == GxPProductTransactionStage.AfterSigEnlistBeforeCommit && Interlocked.Increment(ref _attempts) == 1
                ? throw new PostgresException("Simulated serialization failure", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure)
                : ValueTask.CompletedTask;
    }

    private abstract class PauseAt(GxPProductTransactionStage pausedStage) : IGxPProductTransactionFaultInjector
    {
        private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task Reached => _reached.Task;

        public void Release() => _release.TrySetResult();

        public async ValueTask OnStageAsync(GxPProductTransactionStage stage, CancellationToken cancellationToken = default)
        {
            if (stage == pausedStage && _reached.TrySetResult())
            {
                await _release.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
        }
    }

    private sealed class PauseBeforeSave() : PauseAt(GxPProductTransactionStage.BeforeSave);

    private sealed class PauseBeforeCommit() : PauseAt(GxPProductTransactionStage.AfterSigEnlistBeforeCommit);
}
