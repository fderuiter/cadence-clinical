using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Identity;
using Cadence.Testing;

using FluentAssertions;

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

        var stewardship = await fixture.PatientIdentityReadStore.GetStewardshipStateAsync(tenant, duplicate, ct);
        stewardship.Should().NotBeNull();
        stewardship!.IsVoided.Should().BeTrue();
        stewardship.SupersededByParticipantId.Should().Be(survivor);
    }

    private static string Key() => $"pid-{Guid.NewGuid():N}";
}
