using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Identity;
using Cadence.Testing;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL 18 integration tests for vault-backed patient identity stewardship, configurable identifier
/// validation, partial-unique scope enforcement, preferred identifier transitions, blind-indexed unified search,
/// identifier withdrawal, and duplicate patient consolidation (<c>WORK-FEAT-739..745</c>, <c>WORK-AMB-716</c>).
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelPatientIdentityPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Reason = "Patient identity stewardship PG18 verification";

    private readonly KernelProtocolScenario _scenario = new(fixture);

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.Authorizer.Inner = null;
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
        }
    }

    [Fact(DisplayName = "RegisterPatient_SealsDemographicsAndIdentifiersInVault_WithZeroPlaintextInKernelSchema")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-1")]
    public async Task RegisterPatientSealsDemographicsAndIdentifiersInVaultWithZeroPlaintextInKernelSchema()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        var mrnTypeId = Guid.CreateVersion7();
        var configResult = await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(
                tenant,
                mrnTypeId,
                "MRN",
                "Medical Record Number",
                @"^[0-9]{11}$",
                CheckDigitAlgorithm.Luhn,
                IdentifierUniquenessScope.Global,
                MinSearchLength: 3,
                IsRequiredForRegistration: true,
                IsActive: true,
                Key(),
                Reason),
            cancellationToken: ct);
        configResult.IsSuccess.Should().BeTrue();

        var participantId = ParticipantId.New();
        const string validMrn = "79927398713";
        var uniqueFamily = $"Lovelace{Guid.NewGuid():N}";

        // Invalid Luhn check digit must be rejected
        var invalidResult = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                ParticipantId.New(),
                new IdentityDetails { GivenName = "Ada", FamilyName = uniqueFamily },
                [new PatientIdentifierInput(mrnTypeId, "79927398714", null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        invalidResult.Error.Should().NotBeNull();
        invalidResult.Error!.Code.Should().Be(PatientIdentityErrors.IdentifierValueInvalid.Code);

        // Valid registration succeeds atomically
        var registered = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                participantId,
                new IdentityDetails { GivenName = "Ada", FamilyName = uniqueFamily },
                [new PatientIdentifierInput(mrnTypeId, validMrn, null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        registered.IsSuccess.Should().BeTrue();
        registered.Value!.ParticipantId.Should().Be(participantId);
        registered.Value.Identifiers.Should().ContainSingle(i => i.IsPreferred && !i.IsVoided);

        // Verify vault ciphertext contains no plaintext MRN or surname
        var storedIds = await fixture.PatientIdentityReadStore.ListIdentifiersForPatientAsync(tenant, participantId, ct);
        storedIds.Should().ContainSingle();
        Encoding.UTF8.GetString(storedIds[0].Ciphertext!).Should().NotContain(validMrn);

        var unsealed = fixture.IdentitySealer.UnsealPatientIdentifier(
            tenant,
            storedIds[0].IdentifierId,
            storedIds[0].KeyId!,
            storedIds[0].WrappedDataKey!,
            storedIds[0].Ciphertext!);
        unsealed.Should().Be(validMrn);

        // Verify application role cannot directly SELECT from identity_vault.patient_identifiers
        await using var appConn = new NpgsqlConnection(fixture.ConnectionString);
        await appConn.OpenAsync(ct);
        await using var directCmd = new NpgsqlCommand("SELECT count(*) FROM identity_vault.patient_identifiers;", appConn);
        var act = async () => await directCmd.ExecuteScalarAsync(ct);
        await act.Should().ThrowAsync<PostgresException>()
            .Where(ex => ex.SqlState == PostgresErrorCodes.InsufficientPrivilege);
    }

    [Fact(DisplayName = "UniquenessScopes_EnforceGlobalAndLocationPartialUniqueIndexes_AndReleaseOnWithdraw")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task UniquenessScopesEnforceGlobalAndLocationPartialUniqueIndexesAndReleaseOnWithdraw()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        var globalTypeId = Guid.CreateVersion7();
        var locationTypeId = Guid.CreateVersion7();
        var noneTypeId = Guid.CreateVersion7();

        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, globalTypeId, "NAT_ID", "National ID", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, locationTypeId, "SITE_CHART", "Site Chart", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Location, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, noneTypeId, "LEGACY_REF", "Legacy Ref", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.None, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var locA = Guid.CreateVersion7();
        var locB = Guid.CreateVersion7();
        var globalValue = $"NID-{Guid.NewGuid():N}"[..16].ToUpperInvariant();
        var chartValue = $"CHT-{Guid.NewGuid():N}"[..16].ToUpperInvariant();

        // Register patient 1 with global + locationA + none
        var p1 = ParticipantId.New();
        var reg1 = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                p1,
                new IdentityDetails { GivenName = "Grace", FamilyName = "Hopper" },
                [
                    new PatientIdentifierInput(globalTypeId, globalValue, null, IsPreferred: true),
                    new PatientIdentifierInput(locationTypeId, chartValue, locA, IsPreferred: false),
                    new PatientIdentifierInput(noneTypeId, "SHARED-001", null, IsPreferred: false),
                ],
                Key(),
                Reason),
            cancellationToken: ct);
        reg1.IsSuccess.Should().BeTrue();

        // Duplicate global value must fail with DuplicateIdentifier (409)
        var dupGlobal = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                ParticipantId.New(),
                new IdentityDetails { GivenName = "Alan", FamilyName = "Turing" },
                [new PatientIdentifierInput(globalTypeId, globalValue, null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        dupGlobal.Error!.Code.Should().Be(PatientIdentityErrors.DuplicateIdentifier.Code);

        // Duplicate location value at SAME location must fail
        var dupSameLoc = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                ParticipantId.New(),
                new IdentityDetails { GivenName = "Alan", FamilyName = "Turing" },
                [new PatientIdentifierInput(locationTypeId, chartValue, locA, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        dupSameLoc.Error!.Code.Should().Be(PatientIdentityErrors.DuplicateIdentifier.Code);

        // Same location value at DIFFERENT location + same None-scoped value must succeed
        var p2 = ParticipantId.New();
        var diffLoc = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                p2,
                new IdentityDetails { GivenName = "Alan", FamilyName = "Turing" },
                [
                    new PatientIdentifierInput(locationTypeId, chartValue, locB, IsPreferred: true),
                    new PatientIdentifierInput(noneTypeId, "SHARED-001", null, IsPreferred: false),
                ],
                Key(),
                Reason),
            cancellationToken: ct);
        diffLoc.IsSuccess.Should().BeTrue();

        // Withdraw p1's global identifier -> uniqueness slot released -> p3 can register with globalValue
        var globalIdentifierId = reg1.Value!.Identifiers.Single(i => i.IdentifierTypeId == globalTypeId).IdentifierId;
        var withdrawn = await fixture.Sender.SendAsync(
            new WithdrawPatientIdentifier(tenant, p1, globalIdentifierId, Key(), "Entered on wrong patient"),
            cancellationToken: ct);
        withdrawn.IsSuccess.Should().BeTrue();
        withdrawn.Value!.IsVoided.Should().BeTrue();

        var p3 = ParticipantId.New();
        var reRegistered = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                p3,
                new IdentityDetails { GivenName = "Katherine", FamilyName = "Johnson" },
                [new PatientIdentifierInput(globalTypeId, globalValue, null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        reRegistered.IsSuccess.Should().BeTrue();
    }

    [Fact(DisplayName = "PreferredIdentifier_SearchDeduplication_AndDuplicateConsolidation_WorkEndToEnd")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task PreferredIdentifierSearchDeduplicationAndDuplicateConsolidationWorkEndToEnd()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        var mrnTypeId = Guid.CreateVersion7();
        var altTypeId = Guid.CreateVersion7();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, mrnTypeId, "MRN", "MRN", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, altTypeId, "ALT", "Alternate ID", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var survivor = ParticipantId.New();
        var duplicate = ParticipantId.New();
        var uniqueSurname = $"Curie{Guid.NewGuid():N}"[..14];
        var mrn1 = $"MRN{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var alt1 = $"ALT{Guid.NewGuid():N}"[..12].ToUpperInvariant();
        var mrnDup = $"DUP{Guid.NewGuid():N}"[..12].ToUpperInvariant();

        var regSurvivor = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                survivor,
                new IdentityDetails { GivenName = "Marie", FamilyName = uniqueSurname },
                [
                    new PatientIdentifierInput(mrnTypeId, mrn1, null, IsPreferred: true),
                    new PatientIdentifierInput(altTypeId, alt1, null, IsPreferred: false),
                ],
                Key(),
                Reason),
            cancellationToken: ct);
        regSurvivor.IsSuccess.Should().BeTrue();

        var altIdentifierId = regSurvivor.Value!.Identifiers.Single(i => i.IdentifierTypeId == altTypeId).IdentifierId;

        // Switch preferred identifier atomically (WORK-FEAT-742)
        var switched = await fixture.Sender.SendAsync(
            new SetPreferredPatientIdentifier(tenant, survivor, altIdentifierId, Key(), "Promote alternate ID"),
            cancellationToken: ct);
        switched.IsSuccess.Should().BeTrue();
        switched.Value!.IsPreferred.Should().BeTrue();

        var afterSwitch = await fixture.PatientIdentityReadStore.ListIdentifiersForPatientAsync(tenant, survivor, ct);
        afterSwitch.Count(i => i.IsPreferred && !i.IsVoided).Should().Be(1);
        afterSwitch.Single(i => i.IsPreferred).IdentifierId.Should().Be(altIdentifierId);

        // Register duplicate patient with same surname
        (await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                duplicate,
                new IdentityDetails { GivenName = "Marie", FamilyName = uniqueSurname },
                [new PatientIdentifierInput(mrnTypeId, mrnDup, null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        // Blind-indexed search by surname prefix matches both active patients, each deduplicated to 1 entry (WORK-FEAT-743)
        var prefixHash = fixture.IdentitySealer.NameTokenBlindIndex(tenant, uniqueSurname[..6]);
        var beforeConsolidation = await fixture.PatientIdentityReadStore.SearchActivePatientsAsync(
            tenant,
            [prefixHash],
            [],
            null,
            null,
            25,
            ct);
        beforeConsolidation.Should().Contain(survivor);
        beforeConsolidation.Should().Contain(duplicate);
        beforeConsolidation.Distinct().Count().Should().Be(beforeConsolidation.Count);

        // Blind-indexed search by identifier matches only survivor
        var idHash = fixture.IdentitySealer.IdentifierBlindIndex(tenant, altTypeId, alt1);
        var byIdentifier = await fixture.PatientIdentityReadStore.SearchActivePatientsAsync(
            tenant,
            [],
            [idHash],
            altTypeId,
            null,
            25,
            ct);
        byIdentifier.Should().ContainSingle().Which.Should().Be(survivor);

        // Consolidate duplicate into survivor (WORK-FEAT-745)
        var consolidated = await fixture.Sender.SendAsync(
            new ConsolidateDuplicatePatients(tenant, survivor, duplicate, Key(), "Confirmed duplicate registration"),
            cancellationToken: ct);
        consolidated.IsSuccess.Should().BeTrue();
        consolidated.Value!.SurvivorId.Should().Be(survivor);
        consolidated.Value.DuplicateId.Should().Be(duplicate);
        consolidated.Value.MovedLinkCount.Should().Be(1);

        // Superseded duplicate must be excluded from active search
        var afterConsolidation = await fixture.PatientIdentityReadStore.SearchActivePatientsAsync(
            tenant,
            [prefixHash],
            [],
            null,
            null,
            25,
            ct);
        afterConsolidation.Should().Contain(survivor);
        afterConsolidation.Should().NotContain(duplicate);

        // Duplicate's MRN was moved to survivor in the same transaction -> searching duplicate's MRN finds survivor
        var dupMrnHash = fixture.IdentitySealer.IdentifierBlindIndex(tenant, mrnTypeId, mrnDup);
        var byDuplicateMrn = await fixture.PatientIdentityReadStore.SearchActivePatientsAsync(
            tenant,
            [],
            [dupMrnHash],
            mrnTypeId,
            null,
            25,
            ct);
        byDuplicateMrn.Should().ContainSingle().Which.Should().Be(survivor);

        // Re-registering the moved MRN returns typed DuplicateIdentifier (409), matching the unique index
        var dupRegAfterConsolidation = await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                ParticipantId.New(),
                new IdentityDetails { GivenName = "Pierre", FamilyName = uniqueSurname },
                [new PatientIdentifierInput(mrnTypeId, mrnDup, null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct);
        dupRegAfterConsolidation.IsSuccess.Should().BeFalse();
        dupRegAfterConsolidation.Error!.Code.Should().Be(PatientIdentityErrors.DuplicateIdentifier.Code);

        // Moved link resolves duplicate -> survivor
        var resolvedCanonical = await fixture.PatientIdentityReadStore.ResolveCanonicalParticipantAsync(tenant, duplicate, ct);
        resolvedCanonical.Should().Be(survivor);

        // Reverse consolidation (survivor into already-voided duplicate) must be refused with SurvivorNotActive
        var reverseConsolidation = await fixture.Sender.SendAsync(
            new ConsolidateDuplicatePatients(tenant, duplicate, survivor, Key(), "Attempt reverse consolidation"),
            cancellationToken: ct);
        reverseConsolidation.IsSuccess.Should().BeFalse();
        reverseConsolidation.Error!.Code.Should().Be(PatientIdentityErrors.SurvivorNotActive.Code);

        // Survivor remains active and searchable after refused reverse consolidation
        var survivorState = await fixture.PatientIdentityReadStore.GetStewardshipStateAsync(tenant, survivor, ct);
        survivorState.Should().NotBeNull();
        survivorState!.IsVoided.Should().BeFalse();
        survivorState.SupersededByParticipantId.Should().BeNull();

        var stewardship = await fixture.PatientIdentityReadStore.GetStewardshipStateAsync(tenant, duplicate, ct);
        stewardship.Should().NotBeNull();
        stewardship!.IsVoided.Should().BeTrue();
        stewardship.SupersededByParticipantId.Should().Be(survivor);
    }

    [Fact(DisplayName = "ConsolidateDuplicatePatients_RefusesWith403_WhenCallerHoldsAuthorityOnlyOnSurvivorSite")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-AUTH-1")]
    public async Task ConsolidateDuplicatePatientsRefusesWith403WhenCallerHoldsAuthorityOnlyOnSurvivorSite()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, study) = await _scenario.NewStudyAsync(ct);

        var mrnTypeId = Guid.CreateVersion7();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, mrnTypeId, "MRN", "MRN", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var siteA = await AddStudySiteAsync(tenant, study, ct);
        var siteB = await AddStudySiteAsync(tenant, study, ct);

        var survivor = ParticipantId.New();
        var duplicate = ParticipantId.New();
        (await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                survivor,
                new IdentityDetails { GivenName = "Rosalind", FamilyName = "Franklin" },
                [new PatientIdentifierInput(mrnTypeId, $"MRN-A-{Guid.NewGuid():N}"[..14].ToUpperInvariant(), null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();
        (await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                duplicate,
                new IdentityDetails { GivenName = "Rosalind", FamilyName = "Franklin" },
                [new PatientIdentifierInput(mrnTypeId, $"MRN-B-{Guid.NewGuid():N}"[..14].ToUpperInvariant(), null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        SubjectCode.TryFrom("SITEA-001", out var codeA);
        SubjectCode.TryFrom("SITEB-001", out var codeB);
        await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), survivor, siteA, codeA, fixture.Clock.UtcNow, Key(), Reason), ct);
        await _scenario.OkAsync(new ScreenParticipant(tenant, EnrollmentId.New(), duplicate, siteB, codeB, fixture.Clock.UtcNow, Key(), Reason), ct);

        var coordinator = Actor.Person($"crc-site-a-{Guid.NewGuid():N}"[..24]);
        var platform = Actor.ServiceAccount("platform-admin");
        UseProductionAuthorization(platform);

        // Grant patient.consolidate ONLY on Site A (survivor's site), NOT on Site B (duplicate's site)
        fixture.CurrentActor.Actor = platform;
        await _scenario.OkAsync(
            new IssueGrant(tenant, GrantId.New(), coordinator, PatientIdentityCapabilities.ConsolidatePatients, null, AuthorityScope.StudySite(siteA), fixture.Clock.UtcNow, null, false, Key(), "Site A coordinator"),
            ct);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));

        fixture.CurrentActor.Actor = coordinator;
        var denied = await fixture.Sender.SendAsync(
            new ConsolidateDuplicatePatients(tenant, survivor, duplicate, Key(), "Cross-site consolidation attempt"),
            cancellationToken: ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        denied.Error.HttpStatus.Should().Be(403);

        // Duplicate must remain active after refused cross-site attempt
        var dupStateAfterDeny = await fixture.PatientIdentityReadStore.GetStewardshipStateAsync(tenant, duplicate, ct);
        dupStateAfterDeny!.IsVoided.Should().BeFalse();

        // Once granted on Site B as well, consolidation succeeds
        fixture.CurrentActor.Actor = platform;
        await _scenario.OkAsync(
            new IssueGrant(tenant, GrantId.New(), coordinator, PatientIdentityCapabilities.ConsolidatePatients, null, AuthorityScope.StudySite(siteB), fixture.Clock.UtcNow, null, false, Key(), "Site B coordinator"),
            ct);
        fixture.Clock.Advance(TimeSpan.FromSeconds(1));

        fixture.CurrentActor.Actor = coordinator;
        var permitted = await fixture.Sender.SendAsync(
            new ConsolidateDuplicatePatients(tenant, survivor, duplicate, Key(), "Authorized dual-site consolidation"),
            cancellationToken: ct);
        permitted.IsSuccess.Should().BeTrue(permitted.Error?.Message);
    }

    [Fact(DisplayName = "RevealPatientIdentity_WritesDurableAuditEntry_AndRejectsUnauthorized")]
    [GxPRequirement("PRD-SYS-001")]
    [KernelRule("K-IDN-1")]
    public async Task RevealPatientIdentityWritesDurableAuditEntryAndRejectsUnauthorized()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        var mrnTypeId = Guid.CreateVersion7();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, mrnTypeId, "MRN", "MRN", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var participantId = ParticipantId.New();
        (await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                participantId,
                new IdentityDetails { GivenName = "Clara", FamilyName = "Barton" },
                [new PatientIdentifierInput(mrnTypeId, $"MRN-R-{Guid.NewGuid():N}"[..14].ToUpperInvariant(), null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var revealReason = "Clinical safety follow-up identity check";
        var revealKey = Key();
        var revealed = await fixture.Sender.SendAsync(
            new RevealPatientIdentity(tenant, participantId, revealKey, revealReason),
            cancellationToken: ct);
        revealed.IsSuccess.Should().BeTrue();
        revealed.Replayed.Should().BeFalse();

        // Replay must be detected so endpoint refuses unsealing on replay
        var replayed = await fixture.Sender.SendAsync(
            new RevealPatientIdentity(tenant, participantId, revealKey, revealReason),
            cancellationToken: ct);
        replayed.IsSuccess.Should().BeTrue();
        replayed.Replayed.Should().BeTrue();

        // Durable audit entry must exist in kernel.audit_entries
        await using (var db = fixture.CreateContext(tenant))
        {
            var audit = await db.AuditEntries
                .AsNoTracking()
                .Where(a => a.TenantId == tenant && a.ReasonForChange == revealReason && a.Outcome == "Committed")
                .ToListAsync(ct);
            audit.Should().ContainSingle();
        }

        // Caller lacking identity.person.reveal must be refused with 403
        var platform = Actor.ServiceAccount("platform-admin");
        UseProductionAuthorization(platform);
        fixture.CurrentActor.Actor = Actor.Person($"no-reveal-{Guid.NewGuid():N}"[..24]);
        var denied = await fixture.Sender.SendAsync(
            new RevealPatientIdentity(tenant, participantId, Key(), "Unauthorized reveal"),
            cancellationToken: ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        denied.Error.HttpStatus.Should().Be(403);
    }

    [Fact(DisplayName = "MultiWordNameSearch_IntersectsAllTokens_AndReturnsExactMatchOnPageOne")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task MultiWordNameSearchIntersectsAllTokensAndReturnsExactMatchOnPageOne()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (tenant, _) = await _scenario.NewStudyAsync(ct);

        var mrnTypeId = Guid.CreateVersion7();
        (await fixture.Sender.SendAsync(
            new ConfigureIdentifierType(tenant, mrnTypeId, "MRN", "MRN", null, CheckDigitAlgorithm.None, IdentifierUniquenessScope.Global, 3, false, true, Key(), Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        var sharedFirst = $"Maria{Guid.NewGuid():N}"[..10];
        var targetSurname = $"Lopez{Guid.NewGuid():N}"[..10];

        // Register 12 earlier patients sharing the same first name
        for (var i = 0; i < 12; i++)
        {
            var distractor = ParticipantId.New();
            (await fixture.Sender.SendAsync(
                new RegisterPatient(
                    tenant,
                    distractor,
                    new IdentityDetails { GivenName = sharedFirst, FamilyName = $"Distractor{i:D2}" },
                    [new PatientIdentifierInput(mrnTypeId, $"MRN-D{i:D2}-{Guid.NewGuid():N}"[..16].ToUpperInvariant(), null, IsPreferred: true)],
                    Key(),
                    Reason),
                cancellationToken: ct)).IsSuccess.Should().BeTrue();
        }

        // Register the target patient AFTER all 12 distractors
        var target = ParticipantId.New();
        (await fixture.Sender.SendAsync(
            new RegisterPatient(
                tenant,
                target,
                new IdentityDetails { GivenName = sharedFirst, FamilyName = targetSurname },
                [new PatientIdentifierInput(mrnTypeId, $"MRN-TGT-{Guid.NewGuid():N}"[..16].ToUpperInvariant(), null, IsPreferred: true)],
                Key(),
                Reason),
            cancellationToken: ct)).IsSuccess.Should().BeTrue();

        // Multi-word search ("<sharedFirst> <targetSurname>") with page limit 5 must return ONLY the exact match on page 1
        var firstHash = fixture.IdentitySealer.NameTokenBlindIndex(tenant, sharedFirst);
        var lastHash = fixture.IdentitySealer.NameTokenBlindIndex(tenant, targetSurname);
        var matches = await fixture.PatientIdentityReadStore.SearchActivePatientsAsync(
            tenant,
            [firstHash, lastHash],
            [],
            null,
            null,
            limit: 5,
            ct);

        matches.Should().ContainSingle().Which.Should().Be(target);
    }

    private void UseProductionAuthorization(Actor platform) =>
        fixture.Authorizer.Inner = new KernelAuthorization(
            new AuthorityEvaluator(fixture.AuthorityStore, new KernelAuthorityOptions(new HashSet<string>([platform.Id]))),
            fixture.CurrentActor,
            KernelCommandCatalog.Kernel,
            fixture.Clock,
            NullLogger<KernelAuthorization>.Instance);

    private async Task<StudySiteId> AddStudySiteAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
        var suffix = Guid.NewGuid().ToString("N")[..10];
        var site = new Site(SiteId.New(), tenant, sponsor, $"SITE-{suffix}", "Clinical Site", "US", KernelPostgresFixture.ActorId, Reason);
        var studySite = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, Reason);
        await fixture.SeedAsync(site, studySite);
        return studySite.Id;
    }

    private static string Key() => $"pid-{Guid.NewGuid():N}";
}
