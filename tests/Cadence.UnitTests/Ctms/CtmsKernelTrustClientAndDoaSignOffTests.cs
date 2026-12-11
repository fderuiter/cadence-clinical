using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Ctms.Application;
using Cadence.Apps.Ctms.Application.Services;
using Cadence.Apps.Ctms.Domain;
using Cadence.Apps.Ctms.Endpoints;
using Cadence.Apps.Ctms.Infrastructure.Kernel;
using Cadence.Apps.Ctms.Infrastructure.Persistence;
using Cadence.Kernel;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;
using Cadence.Testing.Security;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Xunit;

namespace Cadence.UnitTests.Ctms;

/// <summary>
/// Unit tests for <c>CORE-FEAT-728</c> Atlas DoA sign-off resilience:
/// <list type="bullet">
/// <item><see cref="HttpCtmsKernelTrustClient"/> queries active delegable parent grants cleanly and delegates via
/// <c>/delegate</c> (round-tripping versioned <c>NodeRef</c>s) without requiring <c>grant.issue</c>.</item>
/// <item>Parent-grant lookup failures never silently fall back to <c>POST /api/v1/kernel/grants</c>.</item>
/// <item><see cref="DoaMutationService.SignOffDelegationAsync"/> translates Kernel <c>403</c>/<c>409</c>/<c>400</c>
/// and upstream failures into structured ProblemDetails (never unhandled <c>500</c>) with zero unauthorized mutation.</item>
/// </list>
/// </summary>
[Trait("Category", "Unit")]
public sealed class CtmsKernelTrustClientAndDoaSignOffTests : IAsyncDisposable
{
    private const string StudyCode = "STUDY-728";
    private const string SiteCode = "SITE-101";

    private readonly CtmsDbContext _db;
    private readonly FakeClock _clock;

    public CtmsKernelTrustClientAndDoaSignOffTests()
    {
        var options = new DbContextOptionsBuilder<CtmsDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        _db = new CtmsDbContext(options);
        _clock = new FakeClock(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));
    }

    public ValueTask DisposeAsync() => _db.DisposeAsync();

    [Fact(DisplayName = "HttpCtmsKernelTrustClient_PiWithOnlyGrantDelegate_RoundTripsVersionedNodeRefAndSucceeds")]
    public async Task HttpCtmsKernelTrustClientPiWithOnlyGrantDelegateRoundTripsVersionedNodeRefAndSucceeds()
    {
        var ct = TestContext.Current.CancellationToken;
        var parentGrantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var childGrantId = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        var parentRef = $"grant:{parentGrantId:D}@1";
        var recordedCalls = new List<(HttpMethod Method, string PathAndQuery)>();

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            recordedCalls.Add((req.Method, pathAndQuery));

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { code = "SITE_CRC", capabilities = new[] { "collection.record" } },
                }));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                pathAndQuery.Should().Contain("include_inactive=false");
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new
                    {
                        @ref = parentRef,
                        grant_id = parentGrantId,
                        grantee_kind = "Person",
                        grantee_id = "pi-user",
                        role_code = "SITE_PI",
                        capabilities = new[] { "collection.record", "grant.delegate" },
                        scope_level = "StudySite",
                        study_code = StudyCode,
                        site_code = SiteCode,
                        with_grant_option = true,
                        issued_by = "platform",
                        in_effect = true,
                        valid_from = _clock.UtcNow.AddDays(-1),
                        valid_to = (DateTimeOffset?)null,
                        revoked = false,
                        periods = Array.Empty<object>(),
                    },
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery.EndsWith("/delegate", StringComparison.Ordinal))
            {
                pathAndQuery.Should().Contain(Uri.EscapeDataString(parentRef));
                return Task.FromResult(JsonResponse(HttpStatusCode.Created, new
                {
                    @ref = $"grant:{childGrantId:D}@1",
                    grant_id = childGrantId,
                    grantee_kind = "Person",
                    grantee_id = "staff-crc-01",
                    role_code = "SITE_CRC",
                    capabilities = new[] { "collection.record" },
                    scope_level = "StudySite",
                    study_code = StudyCode,
                    site_code = SiteCode,
                    with_grant_option = false,
                    issued_by = "pi-user",
                    in_effect = true,
                    valid_from = _clock.UtcNow,
                    valid_to = (DateTimeOffset?)null,
                    revoked = false,
                    periods = Array.Empty<object>(),
                }));
            }

            throw new InvalidOperationException($"Unexpected call {req.Method} {pathAndQuery}");
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedUnsignedEndorsementAsync(ct);
        var service = new DoaMutationService(_db, new CtmsUnitOfWork(_db), new CtmsSiteScopeService(_db), _clock, NullLogger<DoaMutationService>.Instance, client);
        var caller = BuildPiCaller("pi-user");

        var result = await service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off via grant.delegate"),
            caller,
            ct);

        var ok = result.Should().BeOfType<Ok<DelegationResponseDto>>().Subject;
        ok.Value!.SignedOff.Should().BeTrue();
        ok.Value.KernelGrantId.Should().Be(childGrantId);
        recordedCalls.Should().NotContain(c => c.Method == HttpMethod.Post && c.PathAndQuery == "/api/v1/kernel/grants",
            "PI holding a delegable parent grant must use /delegate and never POST /api/v1/kernel/grants");
    }

    [Fact(DisplayName = "HttpCtmsKernelTrustClient_ParentLookupFailure_NeverFallsBackToPostKernelGrants")]
    public async Task HttpCtmsKernelTrustClientParentLookupFailureNeverFallsBackToPostKernelGrants()
    {
        var ct = TestContext.Current.CancellationToken;
        var recordedCalls = new List<(HttpMethod Method, string PathAndQuery)>();

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            recordedCalls.Add((req.Method, pathAndQuery));

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, Array.Empty<object>()));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.BadRequest, new
                {
                    title = "Bad Request",
                    detail = "Simulated contract error on parent grant lookup",
                    status = 400,
                }));
            }

            throw new InvalidOperationException($"Unexpected fallback call {req.Method} {pathAndQuery}");
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedUnsignedEndorsementAsync(ct);
        var service = new DoaMutationService(_db, new CtmsUnitOfWork(_db), new CtmsSiteScopeService(_db), _clock, NullLogger<DoaMutationService>.Instance, client);

        var result = await service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off attempt"),
            BuildPiCaller("pi-user"),
            ct);

        var problem = result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        problem.ProblemDetails.Detail.Should().Contain("Simulated contract error");
        recordedCalls.Should().NotContain(c => c.Method == HttpMethod.Post,
            "parent-grant lookup contract/transport failures must never fall back to POST /api/v1/kernel/grants");

        var stored = await _db.CtmsDoaTaskEndorsements.FindAsync([endorsement.Id], ct);
        stored!.SignedOff.Should().BeFalse("failed sign-off must leave endorsement unsigned");
    }

    [Theory(DisplayName = "SignOffDelegation_TranslatesKernel403_409_400_IntoStructuredProblemDetailsNever500")]
    [InlineData(HttpStatusCode.Forbidden, "K.Authorization.Denied", "Principal Investigator lacks delegation authority.", StatusCodes.Status403Forbidden)]
    [InlineData(HttpStatusCode.Conflict, "K.Aggregate.ConcurrencyConflict", "The parent grant version changed; reload and retry.", StatusCodes.Status409Conflict)]
    [InlineData(HttpStatusCode.BadRequest, "K.Validation.Invalid", "Invalid grant delegation payload.", StatusCodes.Status400BadRequest)]
    public async Task SignOffDelegationTranslatesKernelClientErrorsIntoStructuredProblemDetailsNever500(
        HttpStatusCode kernelStatus,
        string kernelCode,
        string kernelDetail,
        int expectedStatus)
    {
        var ct = TestContext.Current.CancellationToken;
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, Array.Empty<object>()));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, Array.Empty<object>()));
            }

            return Task.FromResult(JsonResponse(kernelStatus, new
            {
                title = kernelCode,
                detail = kernelDetail,
                status = (int)kernelStatus,
                code = kernelCode,
            }));
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedUnsignedEndorsementAsync(ct);
        var service = new DoaMutationService(_db, new CtmsUnitOfWork(_db), new CtmsSiteScopeService(_db), _clock, NullLogger<DoaMutationService>.Instance, client);

        var result = await service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off attempt"),
            BuildPiCaller("pi-no-authority"),
            ct);

        var problem = result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(expectedStatus);
        problem.ProblemDetails.Detail.Should().Be(kernelDetail);
        problem.ProblemDetails.Extensions["code"].Should().Be(kernelCode);

        var stored = await _db.CtmsDoaTaskEndorsements.FindAsync([endorsement.Id], ct);
        stored!.SignedOff.Should().BeFalse();
        stored.KernelGrantId.Should().BeNull();
    }

    [Theory(DisplayName = "RevokeDelegation_TranslatesKernel403_409_IntoStructuredProblemDetails_AndLeavesEndorsementActive")]
    [InlineData(HttpStatusCode.Forbidden, "K.Authorization.Denied", "Principal Investigator lacks revocation authority.", StatusCodes.Status403Forbidden)]
    [InlineData(HttpStatusCode.Conflict, "K.Aggregate.ConcurrencyConflict", "The grant changed; reload and retry.", StatusCodes.Status409Conflict)]
    public async Task RevokeDelegationTranslatesKernelClientErrorsIntoStructuredProblemDetailsAndLeavesEndorsementActive(
        HttpStatusCode kernelStatus,
        string kernelCode,
        string kernelDetail,
        int expectedStatus)
    {
        var ct = TestContext.Current.CancellationToken;
        var kernelGrantId = Guid.Parse("cccccccc-cccc-cccc-cccc-cccccccccccc");
        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            req.Method.Should().Be(HttpMethod.Post);
            req.RequestUri!.PathAndQuery.Should().Be($"/api/v1/kernel/grants/{kernelGrantId:D}/revoke");
            return Task.FromResult(JsonResponse(kernelStatus, new
            {
                title = kernelCode,
                detail = kernelDetail,
                status = (int)kernelStatus,
                code = kernelCode,
            }));
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedSignedOffEndorsementAsync(kernelGrantId, versionIndex: 2, ct);
        var service = new DoaMutationService(_db, new CtmsUnitOfWork(_db), new CtmsSiteScopeService(_db), _clock, NullLogger<DoaMutationService>.Instance, client);

        var result = await service.RevokeDelegationAsync(
            new RevokeDelegationRequest(endorsement.Id, "Staff rotated off site"),
            BuildPiCaller("pi-no-revoke-authority"),
            ct);

        var problem = result.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(expectedStatus);
        problem.ProblemDetails.Detail.Should().Be(kernelDetail);
        problem.ProblemDetails.Extensions["code"].Should().Be(kernelCode);

        var stored = await _db.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(d => d.Id == endorsement.Id, ct);
        stored.IsActive.Should().BeTrue("failed Kernel revoke must keep the DoA endorsement active");
        stored.RevokedAt.Should().BeNull();
        stored.RevokedBy.Should().BeNull();
        stored.VersionIndex.Should().Be(2, "VersionIndex must remain unchanged when Kernel revoke fails");
        (await _db.CtmsAuditLogs.CountAsync(ct)).Should().Be(0, "no audit row may be written when Kernel revoke fails");
    }

    [Theory(DisplayName = "SignOffDelegation_PersistenceFailure_CompensatesByRevokingKernelGrant_AndRethrowsOriginal")]
    [InlineData(HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task SignOffDelegationPersistenceFailureCompensatesByRevokingKernelGrantAndRethrowsOriginal(
        HttpStatusCode compensateStatus)
    {
        var ct = TestContext.Current.CancellationToken;
        var parentGrantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var issuedGrantId = Guid.Parse("dddddddd-dddd-dddd-dddd-dddddddddddd");
        var revokeCalls = new List<(string PathAndQuery, string? IdempotencyKey)>();

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { code = "SITE_CRC", capabilities = new[] { "collection.record" } },
                }));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new
                    {
                        @ref = $"grant:{parentGrantId:D}@1",
                        grant_id = parentGrantId,
                        grantee_kind = "Person",
                        grantee_id = "pi-user",
                        role_code = "SITE_PI",
                        capabilities = new[] { "collection.record", "grant.delegate" },
                        scope_level = "StudySite",
                        study_code = StudyCode,
                        site_code = SiteCode,
                        with_grant_option = true,
                        issued_by = "platform",
                        in_effect = true,
                        valid_from = _clock.UtcNow.AddDays(-1),
                        valid_to = (DateTimeOffset?)null,
                        revoked = false,
                        periods = Array.Empty<object>(),
                    },
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery.EndsWith("/delegate", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.Created, new
                {
                    @ref = $"grant:{issuedGrantId:D}@1",
                    grant_id = issuedGrantId,
                    grantee_kind = "Person",
                    grantee_id = "staff-crc-01",
                    role_code = "SITE_CRC",
                    capabilities = new[] { "collection.record" },
                    scope_level = "StudySite",
                    study_code = StudyCode,
                    site_code = SiteCode,
                    with_grant_option = false,
                    issued_by = "pi-user",
                    in_effect = true,
                    valid_from = _clock.UtcNow,
                    valid_to = (DateTimeOffset?)null,
                    revoked = false,
                    periods = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery == $"/api/v1/kernel/grants/{issuedGrantId:D}/revoke")
            {
                string? idem = req.Headers.TryGetValues("Idempotency-Key", out var vals) ? vals.FirstOrDefault() : null;
                revokeCalls.Add((pathAndQuery, idem));
                return Task.FromResult(compensateStatus == HttpStatusCode.OK
                    ? JsonResponse(HttpStatusCode.OK, new
                    {
                        @ref = $"grant:{issuedGrantId:D}@2",
                        grant_id = issuedGrantId,
                        grantee_kind = "Person",
                        grantee_id = "staff-crc-01",
                        role_code = "SITE_CRC",
                        capabilities = new[] { "collection.record" },
                        scope_level = "StudySite",
                        study_code = StudyCode,
                        site_code = SiteCode,
                        with_grant_option = false,
                        issued_by = "pi-user",
                        in_effect = false,
                        valid_from = _clock.UtcNow,
                        valid_to = _clock.UtcNow,
                        revoked = true,
                        periods = Array.Empty<object>(),
                    })
                    : JsonResponse(compensateStatus, new
                    {
                        title = "Upstream Error",
                        detail = "Simulated revoke failure during compensation",
                        status = (int)compensateStatus,
                    }));
            }

            throw new InvalidOperationException($"Unexpected call {req.Method} {pathAndQuery}");
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedUnsignedEndorsementAsync(ct);
        var failingUnitOfWork = new FailingUnitOfWork(new DbUpdateConcurrencyException("Simulated CTMS concurrency conflict"));
        var logger = new CapturingLogger<DoaMutationService>();
        var service = new DoaMutationService(_db, failingUnitOfWork, new CtmsSiteScopeService(_db), _clock, logger, client);

        Func<Task> act = () => service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off with persistence failure"),
            BuildPiCaller("pi-user"),
            ct);

        await act.Should().ThrowAsync<DbUpdateConcurrencyException>()
            .WithMessage("Simulated CTMS concurrency conflict");

        revokeCalls.Should().ContainSingle();
        revokeCalls[0].PathAndQuery.Should().Be($"/api/v1/kernel/grants/{issuedGrantId:D}/revoke");
        revokeCalls[0].IdempotencyKey.Should().Be($"ctms-doa-signoff-compensate:{endorsement.Id}:{issuedGrantId:D}");

        var storedEndorsement = await _db.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(d => d.Id == endorsement.Id, ct);
        storedEndorsement.SignedOff.Should().BeFalse("failed sign-off persistence must leave endorsement unsigned");
        storedEndorsement.VersionIndex.Should().Be(1);

        var audits = await _db.CtmsAuditLogs.AsNoTracking().ToListAsync(ct);
        if (compensateStatus == HttpStatusCode.InternalServerError)
        {
            logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Error);
            var entry = logger.Entries.Single(e => e.Level == LogLevel.Error);
            entry.Message.Should().Contain(issuedGrantId.ToString("D"));
            entry.Message.Should().Contain(endorsement.Id);
            entry.Exception.Should().BeOfType<CtmsKernelTrustException>();

            audits.Should().ContainSingle(a => a.Action == "DOA_SIGN_OFF_COMPENSATION_FAILED");
            var compAudit = audits.Single(a => a.Action == "DOA_SIGN_OFF_COMPENSATION_FAILED");
            compAudit.Details.Should().Contain(issuedGrantId.ToString("D"));
            compAudit.Details.Should().Contain(endorsement.Id);
            compAudit.StudyId.Should().Be(StudyCode);
            compAudit.SiteId.Should().Be(SiteCode);
        }
        else
        {
            logger.Entries.Should().NotContain(e => e.Level == LogLevel.Error);
            audits.Should().BeEmpty();
        }
    }

    [Fact(DisplayName = "SignOffDelegation_TransientSaveFailure_CompensatesAdvancesAttemptAndFreshContextRetryCompletesWithOneActiveGrant")]
    public async Task SignOffDelegationTransientSaveFailureCompensatesAdvancesAttemptAndFreshContextRetryCompletesWithOneActiveGrant()
    {
        var ct = TestContext.Current.CancellationToken;
        var parentGrantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var firstGrantId = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee");
        var secondGrantId = Guid.Parse("ffffffff-ffff-ffff-ffff-ffffffffffff");
        var delegateIdempotencyKeys = new List<string>();
        var grantByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        var revokedGrants = new HashSet<Guid>();

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { code = "SITE_CRC", capabilities = new[] { "collection.record" } },
                }));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new
                    {
                        @ref = $"grant:{parentGrantId:D}@1",
                        grant_id = parentGrantId,
                        grantee_kind = "Person",
                        grantee_id = "pi-user",
                        role_code = "SITE_PI",
                        capabilities = new[] { "collection.record", "grant.delegate" },
                        scope_level = "StudySite",
                        study_code = StudyCode,
                        site_code = SiteCode,
                        with_grant_option = true,
                        issued_by = "platform",
                        in_effect = true,
                        valid_from = _clock.UtcNow.AddDays(-1),
                        valid_to = (DateTimeOffset?)null,
                        revoked = false,
                        periods = Array.Empty<object>(),
                    },
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery.EndsWith("/delegate", StringComparison.Ordinal))
            {
                string idem = req.Headers.GetValues("Idempotency-Key").Single();
                delegateIdempotencyKeys.Add(idem);
                if (!grantByKey.TryGetValue(idem, out var grantId))
                {
                    grantId = grantByKey.Count == 0 ? firstGrantId : secondGrantId;
                    grantByKey[idem] = grantId;
                }

                bool isRevoked = revokedGrants.Contains(grantId);
                return Task.FromResult(JsonResponse(HttpStatusCode.Created, new
                {
                    @ref = $"grant:{grantId:D}@{(isRevoked ? 2 : 1)}",
                    grant_id = grantId,
                    grantee_kind = "Person",
                    grantee_id = "staff-crc-01",
                    role_code = "SITE_CRC",
                    capabilities = new[] { "collection.record" },
                    scope_level = "StudySite",
                    study_code = StudyCode,
                    site_code = SiteCode,
                    with_grant_option = false,
                    issued_by = "pi-user",
                    in_effect = !isRevoked,
                    valid_from = _clock.UtcNow,
                    valid_to = isRevoked ? _clock.UtcNow : (DateTimeOffset?)null,
                    revoked = isRevoked,
                    periods = Array.Empty<object>(),
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery.EndsWith("/revoke", StringComparison.Ordinal))
            {
                string segment = pathAndQuery.Split('/')[5];
                var targetGrantId = Guid.Parse(segment);
                revokedGrants.Add(targetGrantId);
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new
                {
                    @ref = $"grant:{targetGrantId:D}@2",
                    grant_id = targetGrantId,
                    grantee_kind = "Person",
                    grantee_id = "staff-crc-01",
                    role_code = "SITE_CRC",
                    capabilities = new[] { "collection.record" },
                    scope_level = "StudySite",
                    study_code = StudyCode,
                    site_code = SiteCode,
                    with_grant_option = false,
                    issued_by = "pi-user",
                    in_effect = false,
                    valid_from = _clock.UtcNow,
                    valid_to = _clock.UtcNow,
                    revoked = true,
                    periods = Array.Empty<object>(),
                }));
            }

            throw new InvalidOperationException($"Unexpected call {req.Method} {pathAndQuery}");
        });

        string dbName = $"doa-signoff-retry-{Guid.NewGuid():N}";
        DbContextOptions<CtmsDbContext> BuildOptions() =>
            new DbContextOptionsBuilder<CtmsDbContext>().UseInMemoryDatabase(dbName).Options;

        var client = CreateTrustClient(handler);
        string endorsementId;
        await using (var seedDb = new CtmsDbContext(BuildOptions()))
        {
            var seeded = new CtmsDoaTaskEndorsement
            {
                StudyId = StudyCode,
                SiteId = SiteCode,
                StaffUserId = "staff-crc-01",
                TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
                StartDate = "2026-12-11",
                IsActive = true,
                SignedOff = false,
                CreatedAt = _clock.UtcNow.UtcDateTime,
                CreatedBy = "crc-1",
                ReasonForChange = "Initial delegation assignment",
                VersionIndex = 1,
            };
            seedDb.CtmsDoaTaskEndorsements.Add(seeded);
            await seedDb.SaveChangesAsync(ct);
            endorsementId = seeded.Id;
        }

        // Attempt 1: transient non-concurrency DB failure leaves the endorsement unsigned at VersionIndex == 1,
        // revokes the first grant, and advances persisted SignOffAttempt from 0 to 1.
        await using (var attempt1Db = new CtmsDbContext(BuildOptions()))
        {
            var transientFailureUow = new FailingUnitOfWork(new InvalidOperationException("Simulated transient DB timeout"));
            var failingService = new DoaMutationService(attempt1Db, transientFailureUow, new CtmsSiteScopeService(attempt1Db), _clock, NullLogger<DoaMutationService>.Instance, client);
            Func<Task> firstAttempt = () => failingService.SignOffDelegationAsync(
                new DoaSignOffRequest(endorsementId, "PI sign-off attempt 1"),
                BuildPiCaller("pi-user"),
                ct);
            await firstAttempt.Should().ThrowAsync<InvalidOperationException>()
                .WithMessage("Simulated transient DB timeout");
        }

        revokedGrants.Should().ContainSingle().Which.Should().Be(firstGrantId);

        // Attempt 2: retry from a fresh DbContext at the same VersionIndex == 1 without any unrelated edit.
        // Persisted SignOffAttempt == 1 produces a new idempotency key and completes sign-off with one active grant.
        await using (var attempt2Db = new CtmsDbContext(BuildOptions()))
        {
            var reloadedBeforeRetry = await attempt2Db.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(x => x.Id == endorsementId, ct);
            reloadedBeforeRetry.SignedOff.Should().BeFalse();
            reloadedBeforeRetry.VersionIndex.Should().Be(1);
            reloadedBeforeRetry.SignOffAttempt.Should().Be(1, "confirmed compensation must advance persisted SignOffAttempt");

            var succeedingService = new DoaMutationService(attempt2Db, new CtmsUnitOfWork(attempt2Db), new CtmsSiteScopeService(attempt2Db), _clock, NullLogger<DoaMutationService>.Instance, client);
            var retryResult = await succeedingService.SignOffDelegationAsync(
                new DoaSignOffRequest(endorsementId, "PI sign-off attempt 2", ExpectedVersionIndex: 1),
                BuildPiCaller("pi-user"),
                ct);

            var ok = retryResult.Should().BeOfType<Ok<DelegationResponseDto>>().Subject;
            ok.Value!.SignedOff.Should().BeTrue();
            ok.Value.KernelGrantId.Should().Be(secondGrantId);
            ok.Value.VersionIndex.Should().Be(2);
        }

        delegateIdempotencyKeys.Should().HaveCount(2);
        delegateIdempotencyKeys[1].Should().NotBe(delegateIdempotencyKeys[0], "advancing SignOffAttempt after confirmed revoke must produce a fresh key");
        grantByKey.Values.Where(id => !revokedGrants.Contains(id)).Should().ContainSingle()
            .Which.Should().Be(secondGrantId, "exactly one active grant must remain after recovery");

        await using (var verifyDb = new CtmsDbContext(BuildOptions()))
        {
            var storedAfterRetry = await verifyDb.CtmsDoaTaskEndorsements.AsNoTracking().SingleAsync(x => x.Id == endorsementId, ct);
            storedAfterRetry.SignedOff.Should().BeTrue();
            storedAfterRetry.KernelGrantId.Should().Be(secondGrantId);
            storedAfterRetry.VersionIndex.Should().Be(2);
            (await verifyDb.CtmsAuditLogs.CountAsync(a => a.Action == "DOA_PI_SIGN_OFF", ct)).Should().Be(1);
        }
    }

    [Fact(DisplayName = "SignOffDelegation_KernelTimeoutAfterCommit_RetryReplaysActiveGrantWithoutDuplication")]
    public async Task SignOffDelegationKernelTimeoutAfterCommitRetryReplaysActiveGrantWithoutDuplication()
    {
        var ct = TestContext.Current.CancellationToken;
        var parentGrantId = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        var committedGrantId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var delegateIdempotencyKeys = new List<string>();
        var grantByKey = new Dictionary<string, Guid>(StringComparer.Ordinal);
        int delegateAttempts = 0;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            string pathAndQuery = req.RequestUri!.PathAndQuery;
            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/roles", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new { code = "SITE_CRC", capabilities = new[] { "collection.record" } },
                }));
            }

            if (req.Method == HttpMethod.Get && pathAndQuery.StartsWith("/api/v1/kernel/grants", StringComparison.Ordinal))
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new[]
                {
                    new
                    {
                        @ref = $"grant:{parentGrantId:D}@1",
                        grant_id = parentGrantId,
                        grantee_kind = "Person",
                        grantee_id = "pi-user",
                        role_code = "SITE_PI",
                        capabilities = new[] { "collection.record", "grant.delegate" },
                        scope_level = "StudySite",
                        study_code = StudyCode,
                        site_code = SiteCode,
                        with_grant_option = true,
                        issued_by = "platform",
                        in_effect = true,
                        valid_from = _clock.UtcNow.AddDays(-1),
                        valid_to = (DateTimeOffset?)null,
                        revoked = false,
                        periods = Array.Empty<object>(),
                    },
                }));
            }

            if (req.Method == HttpMethod.Post && pathAndQuery.EndsWith("/delegate", StringComparison.Ordinal))
            {
                delegateAttempts++;
                string idem = req.Headers.GetValues("Idempotency-Key").Single();
                delegateIdempotencyKeys.Add(idem);
                if (!grantByKey.TryGetValue(idem, out var grantId))
                {
                    grantId = grantByKey.Count == 0 ? committedGrantId : Guid.NewGuid();
                    grantByKey[idem] = grantId;
                }

                if (delegateAttempts == 1)
                {
                    // Kernel committed the grant, but the response timed out in transit before reaching CTMS.
                    throw new HttpRequestException("Simulated transport timeout after Kernel commit");
                }

                return Task.FromResult(JsonResponse(HttpStatusCode.Created, new
                {
                    @ref = $"grant:{grantId:D}@1",
                    grant_id = grantId,
                    grantee_kind = "Person",
                    grantee_id = "staff-crc-01",
                    role_code = "SITE_CRC",
                    capabilities = new[] { "collection.record" },
                    scope_level = "StudySite",
                    study_code = StudyCode,
                    site_code = SiteCode,
                    with_grant_option = false,
                    issued_by = "pi-user",
                    in_effect = true,
                    valid_from = _clock.UtcNow,
                    valid_to = (DateTimeOffset?)null,
                    revoked = false,
                    periods = Array.Empty<object>(),
                }));
            }

            throw new InvalidOperationException($"Unexpected call {req.Method} {pathAndQuery}");
        });

        var client = CreateTrustClient(handler);
        var endorsement = await SeedUnsignedEndorsementAsync(ct);
        var service = new DoaMutationService(_db, new CtmsUnitOfWork(_db), new CtmsSiteScopeService(_db), _clock, NullLogger<DoaMutationService>.Instance, client);

        // Attempt 1: Kernel commits grant, CTMS sees transport failure and returns 503.
        var firstResult = await service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off attempt 1"),
            BuildPiCaller("pi-user"),
            ct);
        var problem = firstResult.Should().BeOfType<ProblemHttpResult>().Subject;
        problem.StatusCode.Should().Be(StatusCodes.Status503ServiceUnavailable);

        // Attempt 2: user retries; stable idempotency key replays the active grant without issuing a duplicate.
        var secondResult = await service.SignOffDelegationAsync(
            new DoaSignOffRequest(endorsement.Id, "PI sign-off attempt 2"),
            BuildPiCaller("pi-user"),
            ct);
        var ok = secondResult.Should().BeOfType<Ok<DelegationResponseDto>>().Subject;
        ok.Value!.SignedOff.Should().BeTrue();
        ok.Value.KernelGrantId.Should().Be(committedGrantId);
        delegateIdempotencyKeys.Should().HaveCount(2);
        delegateIdempotencyKeys[1].Should().Be(delegateIdempotencyKeys[0]);
        grantByKey.Should().ContainSingle("retrying after a post-commit timeout must replay the original grant, not create a duplicate");
    }

    private HttpCtmsKernelTrustClient CreateTrustClient(HttpMessageHandler handler)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("https://kernel.test") };
        var opts = new FixedOptionsMonitor<GatewayAuthenticationOptions>(new GatewayAuthenticationOptions
        {
            GatewaySecret = TestSecurityContext.GatewaySecret,
        });
        return new HttpCtmsKernelTrustClient(httpClient, opts, _clock);
    }

    private async Task<CtmsDoaTaskEndorsement> SeedUnsignedEndorsementAsync(CancellationToken ct)
    {
        var endorsement = new CtmsDoaTaskEndorsement
        {
            StudyId = StudyCode,
            SiteId = SiteCode,
            StaffUserId = "staff-crc-01",
            TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
            StartDate = "2026-12-11",
            IsActive = true,
            SignedOff = false,
            CreatedAt = _clock.UtcNow.UtcDateTime,
            CreatedBy = "crc-1",
            ReasonForChange = "Initial delegation assignment",
            VersionIndex = 1,
        };
        _db.CtmsDoaTaskEndorsements.Add(endorsement);
        await _db.SaveChangesAsync(ct);
        return endorsement;
    }

    private async Task<CtmsDoaTaskEndorsement> SeedSignedOffEndorsementAsync(Guid kernelGrantId, long versionIndex, CancellationToken ct)
    {
        var endorsement = new CtmsDoaTaskEndorsement
        {
            StudyId = StudyCode,
            SiteId = SiteCode,
            StaffUserId = "staff-crc-01",
            TaskCodes = JsonSerializer.Serialize(new[] { "CRF_DATA_ENTRY" }),
            StartDate = "2026-12-11",
            IsActive = true,
            SignedOff = true,
            SignedOffAt = _clock.UtcNow.AddHours(-1),
            SignedOffBy = "pi-user",
            KernelGrantId = kernelGrantId,
            CreatedAt = _clock.UtcNow.AddHours(-2).UtcDateTime,
            CreatedBy = "crc-1",
            ReasonForChange = "Initial PI sign-off",
            VersionIndex = versionIndex,
        };
        _db.CtmsDoaTaskEndorsements.Add(endorsement);
        await _db.SaveChangesAsync(ct);
        return endorsement;
    }

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception), exception));
    }

    private sealed class FailingUnitOfWork(Exception exception) : ICtmsUnitOfWork
    {
        public Task<int> PersistAuditedChangesAsync(CancellationToken cancellationToken = default) =>
            Task.FromException<int>(exception);

        public Task CommitExternalContextAsync(object? externalContext, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private static DefaultHttpContext BuildPiCaller(string userId)
    {
        var normalized = RoleNormalization.GetNormalizedRoles([RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR]);
        var ctx = new DefaultHttpContext();
        ctx.Items[GatewayAuthenticationHandler.PrincipalItemKey] = new Principal
        {
            UserId = userId,
            TenantId = TestSecurityContext.TenantCode,
            Roles = normalized,
            RawRoles = [RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR],
            AssignedStudies = [StudyCode],
            AssignedSites = [SiteCode],
        };
        return ctx;
    }

    private static HttpResponseMessage JsonResponse(HttpStatusCode status, object payload) =>
        new(status)
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json"),
        };

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }

    private sealed class FixedOptionsMonitor<T>(T currentValue) : IOptionsMonitor<T>
    {
        public T CurrentValue => currentValue;

        public T Get(string? name) => currentValue;

        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }
}
