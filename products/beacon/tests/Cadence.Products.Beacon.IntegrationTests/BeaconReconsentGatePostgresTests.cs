using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.Domain;
using Cadence.Core.GxP.Identity;
using Cadence.Products.Beacon.Contracts;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.Products.Beacon.IntegrationTests;

/// <summary>
/// Proves on PostgreSQL that a participant can't pass the consent gate while a required re-consent is unsigned, and that
/// only a signature covering the required revision lifts it.
/// </summary>
[Trait("Category", "Integration")]
public sealed class BeaconReconsentGatePostgresTests(BeaconPostgresFixture fixture) : IClassFixture<BeaconPostgresFixture>
{
    private const string Reason = "Documented clinical justification for this consent change.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SigningTheOldFormAgain_DoesNotLiftAReconsentThatStaffRequired()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);

        Result<SubjectConsentResponse> required = await beacon.SubjectsAsync(s => s.RecordConsentAsync(
            beacon.Staff,
            subject.SubjectKey,
            new SubjectConsentRequest(new ProtocolVersionPayload(beacon.Study.ToString(), "v2.0", 2), IcfSigned: false, RequiresReconsent: true),
            Reason,
            Ct));
        required.IsSuccess.Should().BeTrue(required.Error?.ToString());
        (await beacon.UseDbAsync(db => db.ReconsentRequirements.CountAsync(r => r.RequiredRevision == "v2.0" && !r.IsSatisfied, Ct)))
            .Should().Be(1, "the requirement staff recorded must exist as a row, not only as a flag that any signature clears");

        await beacon.SignAsync(participant, "v1.0", Ct);
        await ExpectBlockedAsync(beacon, participant, "v1.0", "v2.0");

        await beacon.PinAsync("v2.0", requiresReconsent: false, Ct);
        await beacon.SignAsync(participant, "v2.0", Ct);
        (await beacon.SubmitEproAsync(participant, "v2.0", "after-reconsent", Ct)).Outcome.Should().Be("ACCEPTED");
    }

    [Fact]
    public async Task AHoldThatNamesNoRevision_StaysUntilStaffReleaseIt()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);

        await AdvanceAsync(beacon, subject, "RECONSENT_REQUIRED");
        await beacon.SignAsync(participant, "v1.0", Ct);
        await ExpectBlockedAsync(beacon, participant, "v1.0", "AMENDMENT_RECONSENT_REQUIRED");

        await AdvanceAsync(beacon, subject, "ENROLLED");
        (await beacon.SubmitEproAsync(participant, "v1.0", "after-release", Ct)).Outcome.Should().Be("ACCEPTED");
    }

    [Fact]
    public async Task PublishingARevisionThatRequiresReconsent_BlocksEveryoneWhoSignedAnEarlierOne()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);
        await AdvanceAsync(beacon, subject, "RECONSENT_REQUIRED");
        await beacon.PinAsync("v2.0", requiresReconsent: true, Ct);

        await ExpectBlockedAsync(beacon, participant, "v1.0", "v2.0");
        (await beacon.ReplayOfflineAsync(participant, "v1.0", "offline-blocked", Ct)).DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");

        // Someone who joins afterwards and still signs the superseded form is held too; signing the current one is enough.
        ClinicalParticipantId late = ClinicalParticipantId.New();
        await beacon.SignAsync(late, "v1.0", Ct);
        await ExpectBlockedAsync(beacon, late, "v1.0", "v2.0");
        ClinicalParticipantId current = ClinicalParticipantId.New();
        await beacon.SignAsync(current, "v2.0", Ct);
        (await beacon.SubmitEproAsync(current, "v2.0", "joined-on-v2", Ct)).Outcome.Should().Be("ACCEPTED");

        // The named revision also releases the unnamed hold, and a later revision covers one that was never signed.
        await beacon.SignAsync(participant, "v2.0", Ct);
        (await beacon.SubmitEproAsync(participant, "v2.0", "after-v2", Ct)).Outcome.Should().Be("ACCEPTED");
        (await StatusAsync(beacon, subject)).Should().Be("ENROLLED");
        await beacon.PinAsync("v3.0", requiresReconsent: false, Ct);
        await beacon.SignAsync(late, "v3.0", Ct);
        (await beacon.SubmitEproAsync(late, "v3.0", "late-after-v3", Ct)).Outcome.Should().Be("ACCEPTED");
    }

    [Fact]
    public async Task PublishingAnotherFormThatRequiresReconsent_BlocksOnlyParticipantsWhoHadAlreadyConsented()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (_, ClinicalParticipantId existing) = await EnrollWithSignedV1Async(beacon);
        await beacon.PinAsync("addendum-1", requiresReconsent: true, Ct, form: "ICF-ADDENDUM");
        ClinicalParticipantId joinedLater = ClinicalParticipantId.New();
        await beacon.SignAsync(joinedLater, "v1.0", Ct);

        await ExpectBlockedAsync(beacon, existing, "v1.0", "addendum-1");
        (await beacon.SubmitEproAsync(joinedLater, "v1.0", "joined-later", Ct)).Outcome.Should().Be("ACCEPTED");
    }

    [Fact]
    public async Task AStaffRecordedSignature_SettlesItsOwnVersionAndEarlierOnesOnly()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);
        await ReconsentAsync(beacon, subject, "protocol-v2.0", 2, signed: false);
        await ReconsentAsync(beacon, subject, "protocol-v3.0", 3, signed: false);
        await beacon.PinAsync("v3.0", requiresReconsent: true, Ct);

        await ReconsentAsync(beacon, subject, "protocol-v2.0", 2, signed: true);
        await ExpectBlockedAsync(beacon, participant, "v1.0", "protocol-v3.0");

        await ReconsentAsync(beacon, subject, "protocol-v3.0", 3, signed: true);
        (await beacon.SubmitEproAsync(participant, "v1.0", "paper-reconsent", Ct)).Outcome.Should().Be("ACCEPTED");
    }

    [Fact]
    public async Task ARequirementOrRevocationUnderTheSubjectId_AlsoStopsTheEnrollmentIdentity()
    {
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (SubjectResponse subject, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);
        var subjectKey = new ClinicalParticipantId(subject.Id);

        await beacon.ConsentAsync(async c =>
        {
            await c.RequireReconsentAsync(beacon.Staff, beacon.Tenant, beacon.Study, subjectKey, BeaconConsentPostgresHarness.FormCode, "v2.0", Reason, Ct);
            return true;
        });
        await ExpectBlockedAsync(beacon, participant, "v1.0", "v2.0");

        await beacon.ConsentAsync(c => c.RevokeEligibilityAsync(beacon.Staff, beacon.Tenant, beacon.Study, subjectKey, Reason, Ct));
        (await beacon.SubmitEproAsync(participant, "v1.0", "after-revocation", Ct)).DenialCode.Should().Be("BEACON.PARTICIPANT_INELIGIBLE");
    }

    [Fact]
    public async Task TwoFormsWithTheSameRevisionLabel_AreSeparateRequirements()
    {
        const string Addendum = "ICF-ADDENDUM";
        using BeaconConsentPostgresHarness beacon = CreateHarness();
        (_, ClinicalParticipantId participant) = await EnrollWithSignedV1Async(beacon);
        await beacon.PinAsync("v2.0", requiresReconsent: false, Ct);
        await beacon.PinAsync("v2.0", requiresReconsent: false, Ct, form: Addendum);
        foreach (string form in new[] { BeaconConsentPostgresHarness.FormCode, Addendum })
        {
            await beacon.ConsentAsync(async c =>
            {
                await c.RequireReconsentAsync(beacon.Staff, beacon.Tenant, beacon.Study, participant, form, "v2.0", Reason, Ct);
                return true;
            });
        }

        await beacon.SignAsync(participant, "v2.0", Ct);
        await ExpectBlockedAsync(beacon, participant, "v2.0", "v2.0");

        (await beacon.UseDbAsync(db => db.ReconsentRequirements.Where(r => !r.IsSatisfied)
            .Select(static r => r.TemplateCode).ToListAsync(Ct))).Should().Equal(Addendum);
    }

    /// <summary>Enrolls a subject and signs v1.0 under the kernel enrollment identifier, as a participant token can carry.</summary>
    private static async Task<(SubjectResponse Subject, ClinicalParticipantId Participant)> EnrollWithSignedV1Async(BeaconConsentPostgresHarness beacon)
    {
        SubjectResponse subject = await beacon.CreateSubjectAsync($"SUBJ-{Guid.CreateVersion7():N}", Ct);
        var participant = new ClinicalParticipantId(subject.KernelEnrollmentId!.Value);
        await beacon.PinAsync("v1.0", requiresReconsent: false, Ct);
        await beacon.SignAsync(participant, "v1.0", Ct);
        (await beacon.SubmitEproAsync(participant, "v1.0", "baseline", Ct)).Outcome.Should().Be("ACCEPTED");
        return (subject, participant);
    }

    private static async Task ExpectBlockedAsync(
        BeaconConsentPostgresHarness beacon, ClinicalParticipantId participant, string revision, string pending)
    {
        BeaconEproIngestionResult blocked = await beacon.SubmitEproAsync(participant, revision, $"blocked-{Guid.CreateVersion7():N}", Ct);
        blocked.DenialCode.Should().Be("BEACON.RECONSENT_REQUIRED");
        blocked.StatusCode.Should().Be(409);
        ParticipantEligibilityStatus status = await beacon.ConsentAsync(c => c.GetEligibilityStatusAsync(beacon.Tenant, beacon.Study, participant, Ct));
        status.PendingReconsentRevisions.Should().Contain(pending);
    }

    private static async Task AdvanceAsync(BeaconConsentPostgresHarness beacon, SubjectResponse subject, string target)
    {
        Result<SubjectResponse> advanced = await beacon.SubjectsAsync(s => s.AdvanceStateAsync(
            beacon.Staff, subject.SubjectKey, new SubjectStateUpdateRequest(target, null), Reason, Ct));
        advanced.IsSuccess.Should().BeTrue(advanced.Error?.ToString());
    }

    private static async Task ReconsentAsync(BeaconConsentPostgresHarness beacon, SubjectResponse subject, string version, int index, bool signed)
    {
        Result<SubjectConsentResponse> recorded = await beacon.SubjectsAsync(s => s.ReconsentAmendmentAsync(
            beacon.Staff, new SubjectReconsentRequest(subject.SubjectKey, beacon.Study.ToString(), version, VersionIndex: index, IcfSigned: signed), Reason, Ct));
        recorded.IsSuccess.Should().BeTrue(recorded.Error?.ToString());
    }

    private static async Task<string> StatusAsync(BeaconConsentPostgresHarness beacon, SubjectResponse subject)
    {
        Result<SubjectDetailResponse> detail = await beacon.SubjectsAsync(s => s.GetDetailAsync(beacon.Staff, subject.SubjectKey, Ct));
        return detail.Value!.Status;
    }

    private BeaconConsentPostgresHarness CreateHarness()
    {
        fixture.SkipIfUnavailable();
        return new BeaconConsentPostgresHarness(fixture.RlsConnectionString!);
    }
}
