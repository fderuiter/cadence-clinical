using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.E2E;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// The eCRF correction through the real kernel host on PostgreSQL (ADR-2620): a gateway-signed caller, the host's
/// tenant directory and authority evaluator, the command pipeline, and the reason from the signed identity, read back
/// from the kernel audit chain. Skipped unless <c>CADENCE_TEST_POSTGRES</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelObservationHostPostgresTests(KernelPostgresFixture fixture) : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private const string Crc = "crc@observation-host.test";
    private const string Monitor = "cra@observation-host.test";
    private const string Stranger = "stranger@observation-host.test";
    private const string CorrectionReason = "Transcription error – source reads 128";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, AllowOutOfOrderMetadataProperties = true };

    private readonly KernelProtocolScenario _scenario = new(fixture);
    private WebApplicationFactory<Cadence.Kernel.Host.Program>? _host;

    public void Dispose() => _host?.Dispose();

    /// <summary>
    /// A coordinator granted record and correct at their study site records a value, corrects it with a reason, and
    /// reads the correction back with the reason in the kernel audit trail. A stale version is 409, a missing reason 422,
    /// and after a study lock a correction is 423 and the read shows the lock. Each refusal carries its stable code.
    /// </summary>
    [Fact(DisplayName = "HostCorrection_RecordsCorrectsAndAuditsTheReason_AndRefusesStaleMissingReasonAndLocked")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task HostCorrectionRecordsCorrectsAndAuditsTheReasonAndRefusesStaleMissingReasonAndLocked()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);

        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = Systolic(182),
            observed_at = SystemClock.Instance.UtcNow.AddHours(-1),
        }, HttpStatusCode.Created, ct);
        recorded.Version.Should().Be(1);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();

        var corrected = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, $"observations/{observation}/corrections", CorrectionReason,
            Correction(enrollment, 128, 1), HttpStatusCode.OK, ct);
        corrected.Value.Should().Be(new QuantityValue(128m, "mm[Hg]"));
        corrected.Version.Should().Be(2);

        var read = await SendAsync<KernelObservationResponse>(crc, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        read.Value.Should().Be(new QuantityValue(128m, "mm[Hg]"));
        read.Revisions.Select(r => (r.Number, r.Value, r.ReasonForChange)).Should().Equal((1, Mmhg(182), "Initial entry"), (2, Mmhg(128), CorrectionReason));
        read.Audit.Should().Contain(a => a.Action == "Updated" && a.Version == 2 && a.ReasonForChange == CorrectionReason && a.ActorId == Crc);

        (await ProblemAsync(crc, $"observations/{observation}/corrections", CorrectionReason, Correction(enrollment, 129, 1), ct))
            .Should().Be((HttpStatusCode.Conflict, ObservationErrors.VersionStale.Code));
        (await ProblemAsync(crc, $"observations/{observation}/corrections", null, Correction(enrollment, 129, 2), ct))
            .Should().Be(((HttpStatusCode)422, KernelErrors.ReasonForChangeRequired.Code));

        // Database lock, signed by the data manager through the kernel (ADR-2621); its HTTP surface is #5466.
        var observations = new KernelObservationScenario(fixture);
        var obsId = ObservationId.FromGuid(observation.Id);
        var study = (await fixture.ObservationRecords.FindAsync(tenant, obsId, ct))!.StudyId;
        await _scenario.OkAsync(
            new VerifyObservation(tenant, AssertionId.New(), enrollment, obsId, 2, KernelProtocolScenario.Key(), "Verified corrected value before study lock"),
            ct);
        var locked = await _scenario.OkAsync(await observations.LockAsync(tenant, study, NodeRef.For(study), ct), ct);
        (await ProblemAsync(crc, $"observations/{observation}/corrections", CorrectionReason, Correction(enrollment, 129, 2), ct))
            .Should().Be(((HttpStatusCode)423, ObservationErrors.Locked.Code));
        var lockedRead = await SendAsync<KernelObservationResponse>(crc, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        lockedRead.Locks.Should().ContainSingle().Which.LockId.Should().Be(locked.LockId);
    }

    /// <summary>
    /// Verifies WORK-NFR-713 over HTTP: POST /observations persists source UTC offset and IANA timezone,
    /// GET /observations/{ref} returns observed_offset_minutes and observed_time_zone distinctly from receipt
    /// recorded_at, and DateTimeValue rejects DST spring-forward gaps and un-offset fall-back folds while
    /// accepting reduced-precision partial ISO dates and disambiguated fold offsets.
    /// </summary>
    [Fact(DisplayName = "HostObservation_PreservesSourceOffsetAndTimeZone_AndEnforcesDateTimeValueDstValidation")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task HostObservationPreservesSourceOffsetAndTimeZoneAndEnforcesDateTimeValueDstValidation()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);

        var observedAtEdt = new DateTimeOffset(2026, 6, 15, 9, 30, 0, TimeSpan.FromHours(-4));
        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Site local capture", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = new { type = "dateTime", value = "2026-03", time_zone = "America/New_York" },
            observed_at = observedAtEdt,
            observed_time_zone = "America/New_York",
        }, HttpStatusCode.Created, ct);

        var observation = NodeRef.Parse(recorded.Ref).Unversioned();
        var read = await SendAsync<KernelObservationResponse>(crc, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        var persisted = await fixture.ObservationRecords.FindAsync(tenant, ObservationId.FromGuid(observation.Id), ct);
        persisted.Should().NotBeNull();
        read.ObservedAt.Should().Be(observedAtEdt.ToUniversalTime());
        read.ObservedOffsetMinutes.Should().Be(-240);
        read.ObservedTimeZone.Should().Be("America/New_York");
        read.Revisions.Should().ContainSingle();
        read.Revisions[0].RecordedAt.Should().Be(persisted!.Revisions[0].RecordedAt);
        read.Revisions[0].RecordedAt.Should().NotBe(read.ObservedAt);

        // Spring-forward DST gap rejected (422)
        (await ProblemAsync(crc, "observations", "DST gap attempt", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = new { type = "dateTime", value = "2026-03-08T02:30", time_zone = "America/New_York" },
            observed_at = observedAtEdt,
            observed_time_zone = "America/New_York",
        }, ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));

        // Un-offset autumn DST fall-back fold rejected (422)
        (await ProblemAsync(crc, "observations", "DST fold attempt", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = new { type = "dateTime", value = "2026-11-01T01:30", time_zone = "America/New_York" },
            observed_at = observedAtEdt,
            observed_time_zone = "America/New_York",
        }, ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));

        // Disambiguated autumn DST fall-back fold accepted (201)
        var foldRecorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "DST fold disambiguated", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = new { type = "dateTime", value = "2026-11-01T01:30-04:00", time_zone = "America/New_York" },
            observed_at = observedAtEdt,
            observed_time_zone = "America/New_York",
        }, HttpStatusCode.Created, ct);
        foldRecorded.Version.Should().Be(1);
    }

    /// <summary>
    /// A caller with no grant at the observation's study site can neither correct it (403, the denial audited) nor read
    /// it (403); the value is unchanged.
    /// </summary>
    [Fact(DisplayName = "HostCorrection_WithoutAGrant_IsDeniedAndNotVisible")]
    public async Task HostCorrectionWithoutAGrantIsDeniedAndNotVisible()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);
        using var stranger = Client(code, Stranger);
        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = Systolic(182),
            observed_at = SystemClock.Instance.UtcNow.AddHours(-1),
        }, HttpStatusCode.Created, ct);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();

        (await ProblemAsync(stranger, $"observations/{observation}/corrections", CorrectionReason, Correction(enrollment, 128, 1), ct))
            .Should().Be((HttpStatusCode.Forbidden, KernelErrors.AuthorizationDenied.Code));
        using (var hidden = await stranger.GetAsync(new Uri($"/api/v1/kernel/observations/{observation}", UriKind.Relative), ct))
        {
            hidden.StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        var read = await SendAsync<KernelObservationResponse>(crc, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        read.Value.Should().Be(new QuantityValue(182m, "mm[Hg]"));
        read.Version.Should().Be(1);
    }

    /// <summary>
    /// A monitor verifies revision 1 of an observation with a mandatory reason, sees a correction move the observation to an
    /// unverified revision 2 while preserving the append-only assertion on revision 1, verifies revision 2 under a Frozen lock,
    /// withdraws that verification under Frozen, and is refused with 423 (<c>K.Assertion.Locked</c>) under a Locked assertion.
    /// </summary>
    [Fact(DisplayName = "HostVerification_VerifiesRetractsClearsOnCorrection_AndDistinguishesFrozenFromLocked")]
    public async Task HostVerificationVerifiesRetractsClearsOnCorrectionAndDistinguishesFrozenFromLocked()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);
        using var stranger = Client(code, Stranger);

        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = Systolic(120),
            observed_at = Tick().AddHours(-1),
        }, HttpStatusCode.Created, ct);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();
        var enrollmentRef = NodeRef.For(enrollment).ToString();

        // Mandatory reason and capability checks on verification.
        (await ProblemAsync(monitor, $"observations/{observation}/verifications", null, new { enrollment_ref = enrollmentRef, revision = 1 }, ct))
            .Should().Be(((HttpStatusCode)422, KernelErrors.ReasonForChangeRequired.Code));
        (await ProblemAsync(crc, $"observations/{observation}/verifications", "Coordinator attempted SDV", new { enrollment_ref = enrollmentRef, revision = 1 }, ct))
            .Should().Be((HttpStatusCode.Forbidden, KernelErrors.AuthorizationDenied.Code));
        (await ProblemAsync(stranger, $"observations/{observation}/verifications", "Stranger attempted SDV", new { enrollment_ref = enrollmentRef, revision = 1 }, ct))
            .Should().Be((HttpStatusCode.Forbidden, KernelErrors.AuthorizationDenied.Code));

        // Verify revision 1.
        var verifiedRev1 = await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"observations/{observation}/verifications", "Verified against inpatient chart",
            new { enrollment_ref = enrollmentRef, revision = 1 }, HttpStatusCode.Created, ct);
        verifiedRev1.Kind.Should().Be("Verified");
        verifiedRev1.Revision.Should().Be(1);
        verifiedRev1.AssertedBy.Should().Be(Monitor);

        // Stale revision check when asking to verify a non-current revision.
        (await ProblemAsync(monitor, $"observations/{observation}/verifications", "Wrong revision", new { enrollment_ref = enrollmentRef, revision = 2 }, ct))
            .Should().Be((HttpStatusCode.Conflict, AssertionErrors.RevisionStale.Code));

        // Correcting to revision 2 leaves the revision 1 verification intact while revision 2 has no active verification.
        await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, $"observations/{observation}/corrections", CorrectionReason,
            Correction(enrollment, 128, 1), HttpStatusCode.OK, ct);
        var afterCorrection = await SendAsync<KernelObservationResponse>(monitor, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        afterCorrection.Version.Should().Be(2);
        afterCorrection.Assertions.Should().ContainSingle(a => a.Kind == AssertionKind.Verified && a.Revision == 1 && a.RetractedAt == null);
        afterCorrection.Assertions.Should().NotContain(a => a.Kind == AssertionKind.Verified && a.Revision == 2 && a.RetractedAt == null);

        // Frozen blocks data edits (423) while allowing SDV verification and withdrawal!
        var observations = new KernelObservationScenario(fixture);
        var study = (await fixture.ObservationRecords.FindAsync(tenant, ObservationId.FromGuid(observation.Id), ct))!.StudyId;
        var frozen = await _scenario.OkAsync(await observations.LockAsync(tenant, study, NodeRef.For(study), ct, LockKind.Frozen), ct);

        (await ProblemAsync(crc, $"observations/{observation}/corrections", CorrectionReason, Correction(enrollment, 130, 2), ct))
            .Should().Be(((HttpStatusCode)423, ObservationErrors.Locked.Code));

        var verifiedRev2 = await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"observations/{observation}/verifications", "Verified corrected value during interim freeze",
            new { enrollment_ref = enrollmentRef, revision = 2 }, HttpStatusCode.Created, ct);
        var verifiedRev2Ref = NodeRef.Parse(verifiedRev2.Ref).Unversioned();

        var withdrawal = await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"assertions/{verifiedRev2Ref}/retraction", "Withdrawn after source addendum spotted",
            new { enrollment_ref = enrollmentRef }, HttpStatusCode.OK, ct);
        withdrawal.Kind.Should().Be("Verified");
        withdrawal.Retracts.Should().Be(verifiedRev2Ref.ToString());

        var afterRetraction = await SendAsync<KernelObservationResponse>(monitor, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        afterRetraction.Assertions.Single(a => a.AssertionId == AssertionId.FromGuid(verifiedRev2Ref.Id)).RetractedAt.Should().NotBeNull();

        // Release Frozen and apply Locked: Locked refuses both new verifications and verification withdrawals with 423 K.Assertion.Locked.
        await observations.OkReleaseAsync(tenant, study, frozen.LockId, ct);
        var reVerifiedRev2 = await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"observations/{observation}/verifications", "Re-verified against source addendum",
            new { enrollment_ref = enrollmentRef, revision = 2 }, HttpStatusCode.Created, ct);
        var reVerifiedRef = NodeRef.Parse(reVerifiedRev2.Ref).Unversioned();

        await _scenario.OkAsync(await observations.LockAsync(tenant, study, NodeRef.For(study), ct, LockKind.Locked), ct);
        (await ProblemAsync(monitor, $"observations/{observation}/verifications", "Attempted SDV while Locked", new { enrollment_ref = enrollmentRef, revision = 2 }, ct))
            .Should().Be(((HttpStatusCode)423, AssertionErrors.Locked.Code));
        (await ProblemAsync(monitor, $"assertions/{reVerifiedRef}/retraction", "Attempted withdrawal while Locked", new { enrollment_ref = enrollmentRef }, ct))
            .Should().Be(((HttpStatusCode)423, AssertionErrors.Locked.Code));
    }

    /// <summary>
    /// Through the kernel HTTP host, <c>POST /api/v1/kernel/observations/{observationRef}/verifications</c> returns 409
    /// (<c>K.Assertion.QueryOpen</c>) while an open query holds on the observation, succeeds once retracted, returns 409
    /// (<c>K.Assertion.AlreadyVerified</c>) on duplicate verification of the same revision, and <c>GET</c> returns both
    /// <c>Observation</c> and <c>Assertion</c> audit rows ordered by <c>sequence</c>.
    /// </summary>
    [Fact(DisplayName = "HostVerification_RefusesOpenQueryAndDuplicateVerification_AndReturnsAssertionAuditOrderedBySequence")]
    [GxPRequirement("PRD-QRY-005")]
    public async Task HostVerificationRefusesOpenQueryAndDuplicateVerificationAndReturnsAssertionAuditOrderedBySequence()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = Systolic(134),
            observed_at = Tick().AddHours(-1),
        }, HttpStatusCode.Created, ct);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();
        var observationId = ObservationId.FromGuid(observation.Id);
        var enrollmentRef = NodeRef.For(enrollment).ToString();

        var query = await _scenario.OkAsync(
            new RaiseQuery(tenant, AssertionId.New(), enrollment, observationId, "Confirm cuff calibration.", KernelProtocolScenario.Key(), "Monitor discrepancy check"),
            ct);
        var queryRef = NodeRef.For(query.AssertionId);

        (await ProblemAsync(monitor, $"observations/{observation}/verifications", "Attempted SDV with open query", new { enrollment_ref = enrollmentRef, revision = 1 }, ct))
            .Should().Be((HttpStatusCode.Conflict, AssertionErrors.QueryOpen.Code));

        await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"assertions/{queryRef}/retraction", "Calibration confirmed on source log",
            new { enrollment_ref = enrollmentRef }, HttpStatusCode.OK, ct);

        await SendAsync<KernelAssertionStateResponse>(
            monitor, HttpMethod.Post, $"observations/{observation}/verifications", "Verified against calibrated chart",
            new { enrollment_ref = enrollmentRef, revision = 1 }, HttpStatusCode.Created, ct);

        (await ProblemAsync(monitor, $"observations/{observation}/verifications", "Duplicate SDV on revision 1", new { enrollment_ref = enrollmentRef, revision = 1 }, ct))
            .Should().Be((HttpStatusCode.Conflict, AssertionErrors.AlreadyVerified.Code));

        var detail = await SendAsync<KernelObservationResponse>(monitor, HttpMethod.Get, $"observations/{observation}", null, null, HttpStatusCode.OK, ct);
        detail.Audit.Select(a => a.Sequence).Should().BeInAscendingOrder().And.OnlyHaveUniqueItems();
        detail.Audit.Should().Contain(a => a.Subject == nameof(Observation) && a.Action == "Created" && a.ActorId == Crc);
        detail.Audit.Should().Contain(a => a.Subject == nameof(Assertion) && a.ReasonForChange == "Monitor discrepancy check");
        detail.Audit.Should().Contain(a => a.Subject == nameof(Assertion) && a.ReasonForChange == "Calibration confirmed on source log" && a.ActorId == Monitor);
        detail.Audit.Should().Contain(a => a.Subject == nameof(Assertion) && a.ReasonForChange == "Verified against calibrated chart" && a.ActorId == Monitor);
    }

    /// <summary>
    /// The browser-to-database check (ADR-2620): Chromium opens the real ObservationView on the Vite dev server, the
    /// user corrects the value and gives a reason, and the screen shows the correction as saved with the reason in the
    /// audit trail. The test then reads the revision and the kernel audit entry from PostgreSQL. Keycloak and the
    /// gateway are replaced by a signing proxy on port 8000 that signs the coordinator's identity onto each request,
    /// as the gateway does; the reason travels from the browser's own header. Opt in with <c>CADENCE_TEST_BROWSER=1</c>
    /// (needs Node, pnpm and a Chromium); otherwise skipped.
    /// </summary>
    [Fact(DisplayName = "BrowserCorrection_ReachesTheDatabaseWithItsReason")]
    public async Task BrowserCorrectionReachesTheDatabaseWithItsReason()
    {
        fixture.SkipIfUnavailable();
        Assert.SkipUnless(Environment.GetEnvironmentVariable("CADENCE_TEST_BROWSER") == "1", "Set CADENCE_TEST_BROWSER=1 to run the browser check.");
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);
        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = $"{ConceptId.New()}@1",
            value = Systolic(182),
            observed_at = SystemClock.Instance.UtcNow.AddHours(-1),
        }, HttpStatusCode.Created, ct);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();
        const string Detail = "source reads 128 – transcription slip";

        using var rawHostClient = _host!.CreateClient();
        var crcIdentity = new GatewayIdentity(Crc, ["CRC", "Site Investigator"], [], TenantId: code, StudyIds: TestSecurityContext.AllStudies, ProductFamilies: TestSecurityContext.AllProductFamilies);
        await using (var proxy = await LiveStackSigningProxy.StartAsync(
            new Dictionary<string, HttpClient> { ["kernel"] = rawHostClient },
            crcIdentity,
            listenUrl: "http://localhost:8000",
            cancellationToken: ct))
        {
            var (exitCode, output) = await RunBrowserCheckAsync(observation.ToString(), Detail, ct);
            exitCode.Should().Be(0, output);
            output.Should().Contain("1 passed", "the browser spec must run, not skip");
        }

        await using var db = fixture.CreateContext(tenant);
        var key = ObservationId.FromGuid(observation.Id).ToString();
        var audit = await db.AuditEntries.AsNoTracking()
            .Where(a => a.AggregateId == key && a.AggregateType == nameof(Observation) && a.Action == "Updated")
            .ToListAsync(ct);
        audit.Should().ContainSingle().Which.ReasonForChange.Should().Be($"Typographical Error: {Detail}");
        audit[0].ActorId.Should().Be(Crc);
        var revisions = await db.ObservationRevisions.AsNoTracking().Where(r => r.ObservationId == ObservationId.FromGuid(observation.Id))
            .OrderBy(r => r.Number).Select(r => new { r.Number, r.Value, r.ReasonForChange }).ToListAsync(ct);
        revisions.Select(r => (r.Number, r.Value, r.ReasonForChange)).Should()
            .Equal((1, Mmhg(182), "Initial entry"), (2, Mmhg(128), $"Typographical Error: {Detail}"));
    }

    /// <summary>
    /// Verifies <see cref="CreateBrowserCheckStartInfo"/> resolves <c>pnpm</c> (<c>pnpm.cmd</c> and <c>pnpm.exe</c> on Windows,
    /// plus shebang-less POSIX <c>pnpm</c> via <see cref="PosixProcessLauncher"/>) using <see cref="ProcessStartInfo.ArgumentList"/>
    /// rather than bare string arguments.
    /// </summary>
    [Fact(DisplayName = "CreateBrowserCheckStartInfo_ResolvesPnpmViaPosixProcessLauncher_AndPopulatesArgumentList")]
    public void CreateBrowserCheckStartInfoResolvesPnpmViaPosixProcessLauncherAndPopulatesArgumentList()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"cadence-browser-psi-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempRoot);
        try
        {
            string winCmdDir = Path.Combine(tempRoot, "win-cmd");
            string winExeDir = Path.Combine(tempRoot, "win-exe");
            Directory.CreateDirectory(winCmdDir);
            Directory.CreateDirectory(winExeDir);

            File.WriteAllText(Path.Combine(winCmdDir, "pnpm"), "#!/bin/sh\n");
            string pnpmCmd = Path.Combine(winCmdDir, "pnpm.cmd");
            File.WriteAllText(pnpmCmd, "@echo off\r\n");
            string pnpmExe = Path.Combine(winExeDir, "pnpm.exe");
            File.WriteAllText(pnpmExe, "MZ");

            var cmdPsi = CreateBrowserCheckStartInfo(
                tempRoot,
                "observation:123",
                "slip detail",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = $"{winCmdDir};{winExeDir}" },
                isWindows: true);
            cmdPsi.FileName.Should().Be(pnpmCmd);
            cmdPsi.UseShellExecute.Should().BeFalse();
            cmdPsi.Arguments.Should().BeEmpty();
            cmdPsi.ArgumentList.Should().Equal("exec", "playwright", "test", "--config", "playwright.correction-check.config.ts");
            cmdPsi.Environment["OBSERVATION_REF"].Should().Be("observation:123");
            cmdPsi.Environment["CORRECTION_DETAIL"].Should().Be("slip detail");

            var exePsi = CreateBrowserCheckStartInfo(
                tempRoot,
                "observation:456",
                "other detail",
                new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = $"{winExeDir};{winCmdDir}" },
                isWindows: true);
            exePsi.FileName.Should().Be(pnpmExe);
            exePsi.ArgumentList.Should().Equal("exec", "playwright", "test", "--config", "playwright.correction-check.config.ts");

            if (!OperatingSystem.IsWindows() && File.Exists("/bin/sh"))
            {
                string posixBin = Path.Combine(tempRoot, "posix-bin");
                Directory.CreateDirectory(posixBin);
                string shebanglessPnpm = Path.Combine(posixBin, "pnpm");
                File.WriteAllText(
                    shebanglessPnpm,
                    "printf '%s|%s|%s\\n' \"$OBSERVATION_REF\" \"$CORRECTION_DETAIL\" \"$*\"\n");
                File.SetUnixFileMode(shebanglessPnpm, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

                var posixPsi = CreateBrowserCheckStartInfo(
                    tempRoot,
                    "observation:789",
                    "posix enoexec detail",
                    new Dictionary<string, string?>(StringComparer.Ordinal) { ["PATH"] = $"{posixBin}:/bin:/usr/bin" },
                    isWindows: false);
                posixPsi.FileName.Should().Be(shebanglessPnpm);
                posixPsi.ArgumentList.Should().Equal("exec", "playwright", "test", "--config", "playwright.correction-check.config.ts");

                using var proc = PosixProcessLauncher.Start(posixPsi)!;
                string output = proc.StandardOutput.ReadToEnd();
                string error = proc.StandardError.ReadToEnd();
                proc.WaitForExit();
                proc.ExitCode.Should().Be(0, error);
                output.Trim().Should().Be("observation:789|posix enoexec detail|exec playwright test --config playwright.correction-check.config.ts");
            }
        }
        finally
        {
            Directory.Delete(tempRoot, recursive: true);
        }
    }

    [Fact(DisplayName = "HostObservation_RejectsReservedNullFlavorsAndShortReasonsWith422_AndRecordsMissingDetail")]
    public async Task HostObservationRejectsReservedNullFlavorsAndShortReasonsWith422AndRecordsMissingDetail()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, _, enrollment) = await SeedAsync(grant: true, ct);
        using var crc = Client(code, Crc);
        var enrollmentRef = NodeRef.For(enrollment).ToString();
        var concept = $"{ConceptId.New()}@1";
        var observedAt = SystemClock.Instance.UtcNow.AddHours(-1);

        foreach (var reserved in new[] { "Masked", "NotAsked" })
        {
            (await ProblemAsync(crc, "observations", "Attempt reserved null flavor", new
            {
                enrollment_ref = enrollmentRef,
                concept,
                value = new { type = "missing", reason = reserved },
                observed_at = observedAt,
            }, ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));
        }

        var recorded = await SendAsync<KernelObservationStateResponse>(crc, HttpMethod.Post, "observations", "Initial entry", new
        {
            enrollment_ref = enrollmentRef,
            concept,
            value = Systolic(126),
            observed_at = observedAt,
        }, HttpStatusCode.Created, ct);
        var observation = NodeRef.Parse(recorded.Ref).Unversioned();

        foreach (var reserved in new[] { "Masked", "NotAsked" })
        {
            (await ProblemAsync(crc, $"observations/{observation}/corrections", CorrectionReason, new
            {
                enrollment_ref = enrollmentRef,
                value = new { type = "missing", reason = reserved },
                expected_version = 1,
            }, ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));
        }

        (await ProblemAsync(crc, $"observations/{observation}/corrections", "TooShort9", Correction(enrollment, 130, 1), ct))
            .Should().Be(((HttpStatusCode)422, KernelErrors.ReasonForChangeRequired.Code));

        var corrected = await SendAsync<KernelObservationStateResponse>(
            crc,
            HttpMethod.Post,
            $"observations/{observation}/corrections",
            "Subject declined repeat cuff check",
            new
            {
                enrollment_ref = enrollmentRef,
                value = new { type = "missing", reason = "NotDone", detail = "Subject declined repeat cuff" },
                expected_version = 1,
            },
            HttpStatusCode.OK,
            ct);
        corrected.Value.Should().Be(new MissingValue(NullFlavor.NotDone, "Subject declined repeat cuff"));
        corrected.Version.Should().Be(2);
    }

    /// <summary>
    /// Over HTTP, a value of another type than the governing protocol declares for its concept is 422 on recording and on
    /// correction, and a value of the right type is recorded however far out of range it is (spec §10.2, WORK-FEAT-753).
    /// </summary>
    [Fact(DisplayName = "HostObservation_OfAnotherTypeThanTheProtocolDeclares_IsRefusedWith422")]
    public async Task HostObservationOfAnotherTypeThanTheProtocolDeclaresIsRefusedWith422()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, enrollment) = await SeedAsync(grant: true, ct);
        StudyId study;
        await using (var db = fixture.CreateContext(tenant))
        {
            study = await db.Enrollments.AsNoTracking().Where(e => e.Id == enrollment).Select(e => e.StudyId).SingleAsync(ct);
        }

        var version = await new KernelCollectionScenario(fixture).EffectiveVersionAsync(tenant, study, ct);
        ConceptRef diastolic;
        await using (var db = fixture.CreateContext(tenant))
        {
            var content = (await db.ProtocolVersions.AsNoTracking().SingleAsync(v => v.Id == version, ct)).Content;
            diastolic = ProtocolDesignDocument.Read(content).Design!.CollectionSpecs
                .SelectMany(s => s.Items)
                .Single(i => i.Id == KernelCollectionScenario.Diastolic)
                .Concept;
        }

        using var crc = Client(code, Crc);
        var observedAt = Tick();
        object Entry(object value) => new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            concept = diastolic.ToString(),
            value,
            observed_at = observedAt,
        };

        (await ProblemAsync(crc, "observations", "Initial entry", Entry(new { type = "text", value = "80" }), ct))
            .Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));

        var recorded = await SendAsync<KernelObservationStateResponse>(
            crc, HttpMethod.Post, "observations", "Initial entry", Entry(Systolic(900)), HttpStatusCode.Created, ct);
        recorded.Value.Should().Be(Mmhg(900));

        (await ProblemAsync(crc, $"observations/{NodeRef.Parse(recorded.Ref).Unversioned()}/corrections", CorrectionReason, new
        {
            enrollment_ref = NodeRef.For(enrollment).ToString(),
            value = new { type = "text", value = "80" },
            expected_version = 1,
        }, ct)).Should().Be(((HttpStatusCode)422, ObservationErrors.ValueInvalid.Code));
    }

    private static object Correction(EnrollmentId enrollment, decimal systolic, long expectedVersion) =>
        new { enrollment_ref = NodeRef.For(enrollment).ToString(), value = Systolic(systolic), expected_version = expectedVersion };

    // A typed value as a client sends it (ADR-2623).
    private static object Systolic(decimal value) => new { type = "quantity", value, unit = "mm[Hg]" };

    private static ObservationValue Mmhg(decimal value) => new QuantityValue(value, "mm[Hg]");

    /// <summary>A tenant with a study, a study site and one screened participant; the coordinator granted at the site.</summary>
    private async Task<(string Code, TenantId Tenant, EnrollmentId Enrollment)> SeedAsync(bool grant, CancellationToken ct)
    {
        var code = $"T-OBS-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(tenant, code, "Observation host tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        StudySiteId studySite;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var suffix = Guid.NewGuid().ToString("N")[..10];
            var site = new Site(SiteId.New(), tenant, sponsor, $"SITE-{suffix}", "Memorial Hospital", "US", KernelPostgresFixture.ActorId, "Seeded for test");
            var link = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, "Seeded for test");
            await fixture.SeedAsync(site, link);
            studySite = link.Id;
        }

        var participant = await _scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant consented"), ct);
        SubjectCode.TryFrom("OBS-001", out var subject);
        var enrollment = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant, studySite, subject, Tick(), KernelProtocolScenario.Key(), "Screening visit"), ct);
        if (grant)
        {
            foreach (var capability in new[] { "observation.record", "observation.correct" })
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(Crc), capability, null, AuthorityScope.StudySite(studySite), Tick(), null, false,
                        KernelProtocolScenario.Key(), "Appointed to role"),
                    ct);
            }

            foreach (var capability in new[] { "observation.verify", "observation.query", "assertion.retract" })
            {
                await _scenario.OkAsync(
                    new IssueGrant(tenant, GrantId.New(), Actor.Person(Monitor), capability, null, AuthorityScope.StudySite(studySite), Tick(), null, false,
                        KernelProtocolScenario.Key(), "Appointed monitor"),
                    ct);
            }
        }

        Tick();
        return (code, tenant, enrollment.EnrollmentId);
    }

    private HttpClient Client(string tenantCode, string userId)
    {
        _host ??= new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder => builder
            .UseTestGatewaySecret()
            .UseTestBiometricLivenessKey()
            .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)

            // Every error an observation endpoint returns must be one its command declares (ADR-2600 §4.5).
            .ConfigureTestServices(services => services.AddDeclaredKernelErrorsCheck()));
        return _host.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));
    }

    private static async Task<T> SendAsync<T>(
        HttpClient client, HttpMethod method, string path, string? reason, object? body, HttpStatusCode? expected, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(method, path, reason, body), ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        response.StatusCode.Should().Be(expected ?? HttpStatusCode.OK, text);
        return JsonSerializer.Deserialize<T>(text, Json)!;
    }

    private static async Task<(HttpStatusCode Status, string? Code)> ProblemAsync(
        HttpClient client, string path, string? reason, object body, CancellationToken ct)
    {
        using var response = await client.SendAsync(Request(HttpMethod.Post, path, reason, body), ct);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return (response.StatusCode, problem.RootElement.TryGetProperty("code", out var code) ? code.GetString() : null);
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? reason, object? body)
    {
        var request = new HttpRequestMessage(method, new Uri($"/api/v1/kernel/{path}", UriKind.Relative));
        request.Headers.Add(KernelObservationEndpoints.IdempotencyKeyHeader, KernelProtocolScenario.Key());
        if (reason is not null)
        {
            request.Headers.Add(GatewayHeaders.ChangeReason, ChangeReasonHeader.Encode(reason));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    /// <summary>Runs the Playwright half of the browser check (apps/web/playwright.correction-check.config.ts).</summary>
    private static async Task<(int ExitCode, string Output)> RunBrowserCheckAsync(string observationRef, string detail, CancellationToken ct)
    {
        var web = Path.Combine(RepositoryRoot(), "apps", "web");
        var start = CreateBrowserCheckStartInfo(web, observationRef, detail);
        using var process = PosixProcessLauncher.Start(start)!;

        var stdout = process.StandardOutput.ReadToEndAsync(ct);
        var stderr = process.StandardError.ReadToEndAsync(ct);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(5));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await stdout + await stderr);
    }

    private const string PreinstalledChromium = "/opt/pw-browsers/chromium";

    internal static ProcessStartInfo CreateBrowserCheckStartInfo(
        string web,
        string observationRef,
        string detail,
        IReadOnlyDictionary<string, string?>? environment = null,
        bool? isWindows = null)
    {
        string pnpmExecutable = PosixProcessLauncher.ResolveExecutablePath("pnpm", web, environment, isWindows) ?? "pnpm";
        var start = new ProcessStartInfo(pnpmExecutable)
        {
            WorkingDirectory = web,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("exec");
        start.ArgumentList.Add("playwright");
        start.ArgumentList.Add("test");
        start.ArgumentList.Add("--config");
        start.ArgumentList.Add("playwright.correction-check.config.ts");

        if (environment is not null)
        {
            foreach (var (key, value) in environment)
            {
                start.Environment[key] = value;
            }
        }

        start.Environment["OBSERVATION_REF"] = observationRef;
        start.Environment["CORRECTION_DETAIL"] = detail;
        if (File.Exists(PreinstalledChromium) && Environment.GetEnvironmentVariable("PLAYWRIGHT_CHROMIUM_PATH") is null)
        {
            start.Environment["PLAYWRIGHT_CHROMIUM_PATH"] = PreinstalledChromium;
        }

        return start;
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Cadence.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Cadence.slnx not found above the test output directory.");
    }

    private DateTimeOffset Tick() => fixture.Clock.Advance(TimeSpan.FromSeconds(1));
}
