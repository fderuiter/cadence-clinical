using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Interop.Application;
using Cadence.Apps.Interop.Application.Services;
using Cadence.Apps.Interop.Domain;
using Cadence.Apps.Interop.Endpoints;
using Cadence.Apps.Interop.Infrastructure.Persistence;
using Cadence.Apps.Interop.Infrastructure.Security;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Interop;

/// <summary>
/// Verifies SMART on FHIR patient launch scope intersection on eSource routes:
/// bound patient records are accessible, out-of-scope subjects and scopes are denied with zero existence signal
/// (identical 404 body whether the record exists or not), missing patient launch binding on patient/* scopes fails
/// closed, and stale X-Authority-Checked-At (&gt; 1s) fails closed with 503 (CORE-FEAT-731, PLAT-FEAT-701).
/// </summary>
public sealed class SmartLaunchScopeIntersectionTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task ListAndGetCandidates_PatientBoundSmartCaller_SeesOnlyBoundSubjectWithZeroExistenceSignalForOthers()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext(nameof(ListAndGetCandidates_PatientBoundSmartCaller_SeesOnlyBoundSubjectWithZeroExistenceSignalForOthers));
        var clock = new FakeClock(FixedNow);
        var service = new EsourceReconciliationService(db, new InteropUnitOfWork(db), clock);

        db.EhrReconciliationCandidateRecords.AddRange(
            BuildCandidate("cand-a", "STUDY-1", "SITE-01", "SUBJ-A"),
            BuildCandidate("cand-b", "STUDY-1", "SITE-01", "SUBJ-B"));
        await db.SaveChangesAsync(ct);

        var smartContext = CreateSmartHttpContext(
            clock: clock,
            scopes: ["launch/patient", "patient/Observation.read"],
            patientId: "SUBJ-A",
            authorityCheckedAt: FixedNow);

        // 1. Listing returns only SUBJ-A and TotalCount == 1 (does not leak SUBJ-B count).
        var listResult = await service.ListCandidatesAsync("STUDY-1", null, null, null, null, 0, 50, smartContext, ct);
        var (listStatus, listBody) = await ExecuteResultAsync(listResult, clock);
        listStatus.Should().Be(StatusCodes.Status200OK);
        using (var doc = JsonDocument.Parse(listBody))
        {
            doc.RootElement.GetProperty("totalCount").GetInt32().Should().Be(1);
            var items = doc.RootElement.GetProperty("candidates");
            items.GetArrayLength().Should().Be(1);
            items[0].GetProperty("id").GetString().Should().Be("cand-a");
            listBody.Should().NotContain("SUBJ-B").And.NotContain("cand-b");
        }

        // 2. Direct get of SUBJ-A succeeds.
        var getAResult = await service.GetCandidateByIdAsync("cand-a", smartContext, ct);
        var (getAStatus, _) = await ExecuteResultAsync(getAResult, clock);
        getAStatus.Should().Be(StatusCodes.Status200OK);

        // 3. Direct get of existing SUBJ-B vs non-existent ID returns identical 404 zero-disclosure response.
        var getBResult = await service.GetCandidateByIdAsync("cand-b", smartContext, ct);
        var getMissingResult = await service.GetCandidateByIdAsync("cand-does-not-exist", smartContext, ct);
        var (statusB, bodyB) = await ExecuteResultAsync(getBResult, clock);
        var (statusMissing, bodyMissing) = await ExecuteResultAsync(getMissingResult, clock);

        statusB.Should().Be(StatusCodes.Status404NotFound);
        statusMissing.Should().Be(StatusCodes.Status404NotFound);
        bodyB.Should().Be(bodyMissing);
        bodyB.Should().NotContain("cand-b").And.NotContain("SUBJ-B");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task WriteOperations_ReadOnlySmartScopeOrOtherPatient_DeniedWithZeroExistenceSignal()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext(nameof(WriteOperations_ReadOnlySmartScopeOrOtherPatient_DeniedWithZeroExistenceSignal));
        var clock = new FakeClock(FixedNow);
        var service = new EsourceReconciliationService(db, new InteropUnitOfWork(db), clock);

        db.EhrReconciliationCandidateRecords.AddRange(
            BuildCandidate("cand-a", "STUDY-1", "SITE-01", "SUBJ-A"),
            BuildCandidate("cand-b", "STUDY-1", "SITE-01", "SUBJ-B"));
        await db.SaveChangesAsync(ct);

        // Read-only SMART caller cannot accept even SUBJ-A.
        var readOnlyContext = CreateSmartHttpContext(
            clock: clock,
            scopes: ["launch/patient", "patient/Observation.read"],
            patientId: "SUBJ-A",
            authorityCheckedAt: FixedNow);

        var roAccept = await service.AcceptCandidateAsync(
            new EhrReconcileAcceptRequest("cand-a", "commit", "reason"),
            readOnlyContext,
            ct);
        var (roStatus, roBody) = await ExecuteResultAsync(roAccept, clock);
        roStatus.Should().Be(StatusCodes.Status404NotFound);
        roBody.Should().NotContain("cand-a");

        // Write-capable SMART caller bound to SUBJ-A can accept SUBJ-A, but gets identical 404 on SUBJ-B vs missing.
        var writeContext = CreateSmartHttpContext(
            clock: clock,
            scopes: ["launch/patient", "patient/Observation.read", "patient/Observation.write"],
            patientId: "SUBJ-A",
            authorityCheckedAt: FixedNow);

        var okAccept = await service.AcceptCandidateAsync(
            new EhrReconcileAcceptRequest("cand-a", "commit", "reason"),
            writeContext,
            ct);
        var (okStatus, _) = await ExecuteResultAsync(okAccept, clock);
        okStatus.Should().Be(StatusCodes.Status200OK);

        var deniedB = await service.RejectCandidateAsync(
            new EhrReconcileRejectRequest("cand-b", "clinical rationale", "reason"),
            writeContext,
            ct);
        var deniedMissing = await service.RejectCandidateAsync(
            new EhrReconcileRejectRequest("cand-unknown", "clinical rationale", "reason"),
            writeContext,
            ct);
        var (bStatus, bBody) = await ExecuteResultAsync(deniedB, clock);
        var (mStatus, mBody) = await ExecuteResultAsync(deniedMissing, clock);
        bStatus.Should().Be(StatusCodes.Status404NotFound);
        mStatus.Should().Be(StatusCodes.Status404NotFound);
        bBody.Should().Be(mBody);

        // Batch accept mixing SUBJ-A and SUBJ-B fails closed with zero disclosure and mutates nothing.
        var batchDenied = await service.BatchAcceptCandidatesAsync(
            new EhrReconcileBatchAcceptRequest(["cand-a", "cand-b"], "commit", "reason"),
            writeContext,
            ct);
        var (batchStatus, batchBody) = await ExecuteResultAsync(batchDenied, clock);
        batchStatus.Should().Be(StatusCodes.Status404NotFound);
        batchBody.Should().NotContain("cand-b").And.NotContain("SUBJ-B");
        (await db.EhrReconciliationCandidateRecords.AsNoTracking().SingleAsync(c => c.Id == "cand-b", ct))
            .Status.Should().Be("PENDING_REVIEW");
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public async Task PatientScopeWithoutBoundPatient_AndStaleAuthorityCheckedAt_FailClosed()
    {
        var ct = TestContext.Current.CancellationToken;
        using var db = CreateDbContext(nameof(PatientScopeWithoutBoundPatient_AndStaleAuthorityCheckedAt_FailClosed));
        var clock = new FakeClock(FixedNow);
        var service = new EsourceReconciliationService(db, new InteropUnitOfWork(db), clock);

        db.EhrReconciliationCandidateRecords.Add(BuildCandidate("cand-a", "STUDY-1", "SITE-01", "SUBJ-A"));
        await db.SaveChangesAsync(ct);

        // 1. patient/* scope without bound patient launch context -> fails closed (404 zero-disclosure).
        var unboundContext = CreateSmartHttpContext(
            clock: clock,
            scopes: ["patient/Observation.read"],
            patientId: null,
            authorityCheckedAt: FixedNow);
        var unboundResult = await service.GetCandidateByIdAsync("cand-a", unboundContext, ct);
        var (unboundStatus, unboundBody) = await ExecuteResultAsync(unboundResult, clock);
        unboundStatus.Should().Be(StatusCodes.Status404NotFound);
        unboundBody.Should().NotContain("cand-a");

        // 2. AuthorityCheckedAt older than 1 second (1.2s stale) -> fails closed (503 Service Unavailable).
        var staleContext = CreateSmartHttpContext(
            clock: clock,
            scopes: ["launch/patient", "patient/Observation.read"],
            patientId: "SUBJ-A",
            authorityCheckedAt: FixedNow.AddMilliseconds(-1200));
        var staleResult = await service.GetCandidateByIdAsync("cand-a", staleContext, ct);
        var (staleStatus, staleBody) = await ExecuteResultAsync(staleResult, clock);
        staleStatus.Should().Be(StatusCodes.Status503ServiceUnavailable);
        staleBody.Should().Contain("K.Authority.FreshnessExceeded");

        // 3. PollHospitalEhrAsync also enforces patient scope and stale authority.
        var pollDenied = EsourceEndpoints.PollHospitalEhrAsync(
            new EhrPollRequest("STUDY-1", "SUBJ-B", "SITE-01", "epic-test"),
            CreateSmartHttpContext(clock, ["patient/Observation.write"], "SUBJ-A", FixedNow));
        var (pollStatus, _) = await ExecuteResultAsync(pollDenied, clock);
        pollStatus.Should().Be(StatusCodes.Status404NotFound);
    }

    [Fact]
    [Trait("Category", "GxP_OQ")]
    public void SmartLaunchContext_SupportsSmartV1AndV2GranularScopes()
    {
        var v2 = new SmartLaunchContext(
            Issuer: "https://issuer.test",
            ClientId: "app-v2",
            Scopes: ["patient/Observation.rs", "patient/Patient.r"],
            PatientId: "SUBJ-A");

        v2.HasSmartScope("Observation", "read").Should().BeTrue();
        v2.HasSmartScope("Observation", "write").Should().BeFalse();
        v2.HasSmartScope("Patient", "read").Should().BeTrue();
        v2.HasSmartScope("Condition", "read").Should().BeFalse();

        var v2Write = v2 with { Scopes = ["patient/Observation.cruds"] };
        v2Write.HasSmartScope("Observation", "write").Should().BeTrue();
    }

    private static InteropDbContext CreateDbContext(string dbName) =>
        new(new DbContextOptionsBuilder<InteropDbContext>().UseInMemoryDatabase(dbName).Options);

    private static EhrReconciliationCandidateRecord BuildCandidate(string id, string studyId, string siteId, string subjectId) =>
        new()
        {
            Id = id,
            StudyId = studyId,
            SiteId = siteId,
            SubjectId = subjectId,
            SubjectPseudonym = subjectId,
            EhrSystemId = "epic-test",
            FhirResourceType = "Observation",
            FhirResourceId = $"obs-{id}",
            SourceTimestamp = FixedNow.AddMinutes(-5),
            TargetDomain = "VS",
            TargetVariable = "SYSBP",
            CandidateValueJson = "{\"value\":122,\"unit\":\"mmHg\"}",
            CurrentEcrfValueJson = "{\"value\":120,\"unit\":\"mmHg\"}",
            Status = "PENDING_REVIEW",
            DiscrepancyType = "VALUE_MISMATCH",
            CreatedAt = FixedNow.AddMinutes(-5),
            VersionIndex = 1,
        };

    private static HttpContext CreateSmartHttpContext(
        IClock clock,
        IReadOnlyList<string> scopes,
        string? patientId,
        DateTimeOffset authorityCheckedAt)
    {
        var services = new ServiceCollection()
            .AddSingleton(clock)
            .AddLogging()
            .BuildServiceProvider();

        var smart = new SmartLaunchContext(
            Issuer: "https://keycloak.test/realms/cadence",
            ClientId: "ehr-smart-app",
            Scopes: scopes,
            PatientId: patientId,
            AuthenticatedAt: FixedNow.AddMinutes(-1),
            Amr: ["pwd", "mfa"],
            SessionId: "sess-smart-1",
            AuthorityCheckedAt: authorityCheckedAt);

        var principal = new Principal
        {
            UserId = "crc-01",
            TenantId = "tenant-test",
            Roles = ["crc"],
            RawRoles = ["crc"],
            AssignedStudies = ["STUDY-1"],
            AssignedSites = ["SITE-01"],
            SmartLaunch = smart,
        };

        var claims = new List<Claim>
        {
            new(CadenceClaimTypes.Subject, "crc-01"),
            new(ClaimTypes.Role, "crc"),
            new(CadenceClaimTypes.TenantId, "tenant-test"),
            new(CadenceClaimTypes.StudyIds, "STUDY-1"),
            new(CadenceClaimTypes.SiteId, "SITE-01"),
        };

        var context = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, GatewayAuthenticationHandler.SchemeName)),
        };
        context.Items[GatewayAuthenticationHandler.PrincipalItemKey] = principal;
        return context;
    }

    private static async Task<(int StatusCode, string Body)> ExecuteResultAsync(IResult result, IClock clock)
    {
        var services = new ServiceCollection()
            .AddSingleton(clock)
            .AddLogging()
            .BuildServiceProvider();
        var ctx = new DefaultHttpContext
        {
            RequestServices = services,
            Response = { Body = new MemoryStream() },
        };
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var reader = new StreamReader(ctx.Response.Body);
        return (ctx.Response.StatusCode, await reader.ReadToEndAsync());
    }
}
