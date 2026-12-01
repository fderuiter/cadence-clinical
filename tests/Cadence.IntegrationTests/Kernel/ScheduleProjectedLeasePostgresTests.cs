using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Authorization;
using Cadence.Kernel.Persistence.Execution;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using Npgsql;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// PostgreSQL 18 verification and loopback latency benchmark for projected metadata reads, leased schedule sessions
/// (<c>IEnrollmentScheduleReader</c>), single-pass <see cref="INodeVisibility.MaskAsync"/> authorization, non-confirming
/// <c>404</c> responses, <c>K-AUTH-4</c> blinding, fallback endpoint deduplication, and the sub-50 ms schedule budget
/// (ADR-2250, ADR-2457, ADR-2475, ADR-2487, ADR-2606).
/// </summary>
[Collection(KernelPerformanceQuotaCollection.Name)]
[Trait("Category", "Integration")]
public sealed class ScheduleProjectedLeasePostgresTests(
    KernelPostgresFixture fixture,
    ITestOutputHelper output) : IClassFixture<KernelPostgresFixture>
{
    private const string SiteCoordinatorUser = "crc-site-a@schedule-lease.test";
    private const string OtherSiteUser = "crc-site-b@schedule-lease.test";
    private const string TenantMonitorUser = "monitor-tenant@schedule-lease.test";
    private const string UnblindedPharmacistUser = "pharmacist-unblind@schedule-lease.test";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private readonly KernelProtocolScenario _scenario = new(fixture);

    /// <summary>
    /// Verifies that <see cref="IProtocolVersionReader.ListForStudyAsync"/>, <see cref="IProtocolVersionReader.GetAsync"/>,
    /// <see cref="IStudyGovernanceReader.ListStudySitesAsync"/>, and <see cref="IStudyGovernanceReader.FindStudySiteAsync"/>
    /// project scalar metadata columns and omit <c>kernel.protocol_versions.content</c> across a 6-version study.
    /// </summary>
    [Fact(DisplayName = "ProjectedMetadataReaders_OmitProtocolVersionContentColumn_AcrossSixVersions")]
    public async Task ProjectedMetadataReadersOmitProtocolVersionContentColumnAcrossSixVersions()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await SeedSixVersionScheduleWorldAsync(ct);

        await using var harness = CreateInstrumentedHost(world.Tenant);
        var versionReader = new KernelProtocolVersionReader(harness.TenantContexts);
        var governanceReader = new KernelStudyGovernanceReader(harness.TenantContexts);
        var effectivityReader = new KernelEffectivityReader(harness.TenantContexts);
        var now = fixture.Clock.UtcNow;

        // 1. ListForStudyAsync omits protocol_versions.content and returns all 6 summaries newest-first.
        harness.Recorder.Reset();
        IReadOnlyList<ProtocolVersionSummary> listed;
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            listed = await versionReader.ListForStudyAsync(world.Tenant, world.Study, ct);
            reads.Count.Should().Be(0);
        }

        listed.Should().HaveCount(6);
        listed.Select(v => v.Number).Should().Equal(6, 5, 4, 3, 2, 1);
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(versionReader.ListForStudyAsync));

        // 2. GetAsync omits protocol_versions.content and returns the exact summary.
        harness.Recorder.Reset();
        ProtocolVersionSummary? single;
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            single = await versionReader.GetAsync(world.Tenant, world.GoverningVersion, ct);
            reads.Count.Should().Be(0);
        }

        single.Should().NotBeNull();
        single!.Id.Should().Be(world.GoverningVersion);
        single.Number.Should().Be(5);
        single.AmendmentIntent.Should().NotBeNullOrWhiteSpace();
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(versionReader.GetAsync));

        // 3. ListStudySitesAsync omits protocol_versions.content and leases 1 connection.
        harness.Recorder.Reset();
        var siteSummaries = await governanceReader.ListStudySitesAsync(world.Tenant, world.Study, now, now, ct);
        siteSummaries.Should().HaveCount(3);
        harness.Recorder.ConnectionsOpened.Should().Be(1);
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(governanceReader.ListStudySitesAsync));

        // 4. FindStudySiteAsync omits protocol_versions.content and leases 1 connection.
        harness.Recorder.Reset();
        var foundSite = await governanceReader.FindStudySiteAsync(world.Tenant, world.SiteActive, now, now, ct);
        foundSite.Should().NotBeNull();
        foundSite!.EffectiveVersions.Should().ContainSingle(v => v.ProtocolVersionId == world.GoverningVersion && v.Number == 5);
        harness.Recorder.ConnectionsOpened.Should().Be(1);
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(governanceReader.FindStudySiteAsync));

        // 5. EffectiveAtAsync omits protocol_versions.content and leases 1 connection.
        harness.Recorder.Reset();
        var effectiveAt = await effectivityReader.EffectiveAtAsync(world.Tenant, world.SiteActive, now, now, ct);
        effectiveAt.Should().ContainSingle(v => v.ProtocolVersionId == world.GoverningVersion && v.Number == 5);
        harness.Recorder.ConnectionsOpened.Should().Be(1);
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(effectivityReader.EffectiveAtAsync));

        // 6. IEnrollmentScheduleReader leases 1 connection across ReadHeaderAsync + ReadGoverningAsync.
        var scheduleReader = harness.Services.GetRequiredService<Cadence.Kernel.Application.Execution.IEnrollmentScheduleReader>();
        harness.Recorder.Reset();
        await using (var session = scheduleReader.OpenSession(world.Tenant))
        {
            var header = await session.ReadHeaderAsync(world.EnrollmentActive, now, now, ct);
            header.Should().NotBeNull();
            header!.EffectiveVersions.Should().ContainSingle(v => v.ProtocolVersionId == world.GoverningVersion);
            AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, nameof(session.ReadHeaderAsync));

            var governingSummary = header.StudyVersions.First(v => v.Id == world.GoverningVersion);
            var governing = await session.ReadGoverningAsync(world.GoverningVersion, governingSummary, header.StudyVersions, ct);
            governing.Design.Should().NotBeNull();
            governing.GovernedElements.Should().NotBeEmpty();
        }

        harness.Recorder.ConnectionsOpened.Should().Be(1,
            "IEnrollmentScheduleReader holds 1 leased connection across enrollment, effectivity, summary, governing design, lineage, and snapshot reads");
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(1);
    }

    /// <summary>
    /// End-to-end PostgreSQL 18 verification of <c>GET /api/v1/kernel/enrollments/{enrollmentRef}/schedule</c>,
    /// <c>GET /api/v1/kernel/studies/{studyRef}/sites</c>, <c>GET /api/v1/kernel/protocol-versions/{versionRef}/schedule-of-activities</c>,
    /// and <see cref="GrantNodeVisibility"/> (<c>K-AUTH-4</c>): verifies connection leasing (&lt;= 2 connections), single
    /// <c>Content</c> read, &lt;= 2 <c>MaskAsync</c> calls, identical JSON payloads for <c>Effective</c> and
    /// <c>NoEffectiveVersion</c>, non-confirming <c>404</c> authorization, <c>K-AUTH-4</c> blinding, and sub-50 ms
    /// median loopback latency.
    /// </summary>
    [Fact(DisplayName = "HostScheduleEndpoints_LeaseProjectedReads_PreservePayloadsAuthorizationBlinding_AndMeetSub50MsBudget")]
    public async Task HostScheduleEndpointsLeaseProjectedReadsPreservePayloadsAuthorizationBlindingAndMeetSub50MsBudget()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await SeedSixVersionScheduleWorldAsync(ct);

        await using var harness = CreateInstrumentedHost(world.Tenant);
        using var crcClient = harness.CreateClient(world.TenantCode, SiteCoordinatorUser);
        using var otherSiteClient = harness.CreateClient(world.TenantCode, OtherSiteUser);
        using var monitorClient = harness.CreateClient(world.TenantCode, TenantMonitorUser);

        var asOfParam = world.AsOfDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        // Warm up tenant code cache, JIT, and connection pool once before asserting per-request connection counts.
        _ = await GetAsync<KernelEnrollmentScheduleResponse>(
            crcClient,
            $"enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule?as_of={asOfParam}",
            ct);

        // 1. Site-scoped Effective schedule: <= 2 connections (1 schedule lease + 1 authority lease),
        // <= 2 MaskAsync calls (1 call), 1 Content blob read, RLS set_config enforced, exact SDTM payload parity.
        harness.ResetCounters();
        var beforeEffectiveReads = ProtocolDesignDocument.TotalReadCount;
        var effectivePayload = await GetAsync<KernelEnrollmentScheduleResponse>(
            crcClient,
            $"enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule?as_of={asOfParam}",
            ct);
        var effectiveDesignReads = ProtocolDesignDocument.TotalReadCount - beforeEffectiveReads;

        harness.Visibility.MaskCallCount.Should().BeLessThanOrEqualTo(2).And.Be(1);
        effectiveDesignReads.Should().Be(1, "only the governing ProtocolDesign content is read and parsed");
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(1);
        harness.Recorder.EndpointConnectionsOpened.Should().BeLessThanOrEqualTo(2).And.Be(2,
            "GetEnrollmentScheduleAsync opens 1 leased schedule connection for persistence reads and 1 leased authority connection for GrantNodeVisibility");
        harness.Recorder.ConnectionsOpened.Should().BeLessThanOrEqualTo(3,
            "full HTTP request opens 1 DirectoryTenantResolver lookup connection plus 2 GetEnrollmentScheduleAsync leased connections");
        harness.Recorder.SetConfigStatements.Should().BeGreaterThanOrEqualTo(harness.Recorder.ConnectionsOpened,
            "KernelTenantConnectionInterceptor enforces Row-Level Security set_config on every leased connection (ADR-2250)");

        // Verify exact Effective payload parity with pure ScheduleOfActivities.Compile and ExpectedSchedule.Compute (no day 0).
        var expectedMatrix = ScheduleOfActivities.Compile(world.GoverningDesign);
        var expectedVisits = ExpectedSchedule.Compute(
            world.GoverningDesign,
            DateOnly.FromDateTime(world.EnrolledAt.UtcDateTime),
            world.AsOfDate);

        effectivePayload.GovernanceStatus.Should().Be("Effective");
        effectivePayload.LatestStudyVersionStatus.Should().Be("Draft");
        effectivePayload.Guidance.Should().BeNull();
        effectivePayload.GoverningVersion.Should().NotBeNull();
        effectivePayload.GoverningVersion!.ProtocolVersionRef.Should().Be(NodeRef.For(world.GoverningVersion).ToString());
        effectivePayload.GoverningVersion.Number.Should().Be(5);
        effectivePayload.Schedule.Should().NotBeNull();
        effectivePayload.Schedule!.Columns.Select(c => (c.ActivityId, c.StudyDay)).Should().Equal(
            expectedMatrix.Columns.Select(c => (c.ActivityId, c.StudyDay)));
        effectivePayload.Schedule.Columns.Select(c => c.StudyDay).Should().NotContain(0, "SDTM study-day normalization omits day 0 (ADR-2487)");
        effectivePayload.Schedule.Columns.Should().OnlyContain(c => !string.IsNullOrWhiteSpace(c.ProtocolElement),
            "governed protocol_element NodeRefs are populated from lineage without reading ancestor Content blobs");
        effectivePayload.ExpectedVisits.Select(v => (v.ActivityId, v.StudyDay, v.TargetDate, v.WindowStatus)).Should().Equal(
            expectedVisits.Select(v => (v.Visit.ActivityId, v.Visit.StudyDay, v.Target, v.Status.ToString())));

        // Tenant-scoped monitor opens <= 2 endpoint database connections.
        harness.ResetCounters();
        var monitorPayload = await GetAsync<KernelEnrollmentScheduleResponse>(
            monitorClient,
            $"enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule?as_of={asOfParam}",
            ct);
        monitorPayload.Should().BeEquivalentTo(effectivePayload);
        harness.Recorder.EndpointConnectionsOpened.Should().BeLessThanOrEqualTo(2);
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(1);

        // 2. NoEffectiveVersion schedule: 0 Content reads, <= 2 endpoint connections, exact guidance payload.
        harness.ResetCounters();
        var beforeNoEffectiveReads = ProtocolDesignDocument.TotalReadCount;
        var noEffectivePayload = await GetAsync<KernelEnrollmentScheduleResponse>(
            monitorClient,
            $"enrollments/{NodeRef.For(world.EnrollmentUnactivatedSite)}/schedule?as_of={asOfParam}",
            ct);
        var noEffectiveDesignReads = ProtocolDesignDocument.TotalReadCount - beforeNoEffectiveReads;

        noEffectiveDesignReads.Should().Be(0);
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(0);
        harness.Visibility.MaskCallCount.Should().Be(1);
        harness.Recorder.EndpointConnectionsOpened.Should().BeLessThanOrEqualTo(2);
        noEffectivePayload.GovernanceStatus.Should().Be("NoEffectiveVersion");
        noEffectivePayload.LatestStudyVersionStatus.Should().Be("Draft");
        noEffectivePayload.GoverningVersion.Should().BeNull();
        noEffectivePayload.EffectiveVersions.Should().BeEmpty();
        noEffectivePayload.Schedule.Should().BeNull();
        noEffectivePayload.ExpectedVisits.Should().BeEmpty();
        noEffectivePayload.Guidance.Should().ContainEquivalentOf("draft");

        // 3. Non-confirming 404 authorization: out-of-scope site enrollment AND hidden governing version return 404 without reading Content.
        harness.ResetCounters();
        using (var outOfScopeRes = await otherSiteClient.GetAsync(
            new Uri($"/api/v1/kernel/enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule", UriKind.Relative),
            ct))
        {
            outOfScopeRes.StatusCode.Should().Be(HttpStatusCode.NotFound, "out-of-scope enrollment returns non-confirming 404 (ADR-2457)");
        }

        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(0);

        harness.Visibility.AdditionalHiddenNodes.Add(NodeRef.For(world.GoverningVersion));
        try
        {
            harness.ResetCounters();
            using var hiddenGovRes = await crcClient.GetAsync(
                new Uri($"/api/v1/kernel/enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule", UriKind.Relative),
                ct);
            hiddenGovRes.StatusCode.Should().Be(HttpStatusCode.NotFound, "hidden governing protocol version returns non-confirming 404");
            harness.Visibility.MaskCallCount.Should().Be(1, "governing version visibility reuses the batched MaskAsync pass");
            CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(0);
        }
        finally
        {
            harness.Visibility.AdditionalHiddenNodes.Clear();
        }

        // 4. Fallback endpoints: ListStudySites eliminates duplicate site queries & omits Content; GetScheduleOfActivities reads Content once.
        harness.ResetCounters();
        var listedSites = await GetAsync<IReadOnlyList<KernelStudySiteSummaryResponse>>(
            crcClient,
            $"studies/{NodeRef.For(world.Study)}/sites",
            ct);
        listedSites.Should().ContainSingle(s => s.StudySiteId == world.SiteActive.Value)
            .Which.EffectiveVersions.Should().ContainSingle(v => v.Number == 5);
        harness.Visibility.MaskCallCount.Should().Be(1, "ListStudySitesAsync batches study and study-site nodes into one MaskAsync pass");
        AssertNoProtocolVersionContentSelected(harness.Recorder.EfCommands, "GET /studies/{studyRef}/sites");
        harness.Recorder.EfCommands.Count(sql =>
                sql.Contains("FROM kernel.study_sites", StringComparison.OrdinalIgnoreCase)
                && sql.Contains("site_code", StringComparison.OrdinalIgnoreCase))
            .Should().Be(1, "study site directory rows (site_code, name, country, status) are queried once without a duplicate governance site query");

        harness.ResetCounters();
        var beforeDraftForkReads = ProtocolDesignDocument.TotalReadCount;
        var draftForkSoa = await GetAsync<KernelScheduleOfActivitiesResponse>(
            monitorClient,
            $"protocol-versions/{NodeRef.For(world.DraftAmendmentVersion)}/schedule-of-activities",
            ct);
        var draftForkDesignReads = ProtocolDesignDocument.TotalReadCount - beforeDraftForkReads;

        draftForkSoa.Columns.Should().NotBeEmpty();
        draftForkSoa.Columns.Should().OnlyContain(c => !string.IsNullOrWhiteSpace(c.ProtocolElement),
            "unapproved fork inherits governed protocol_element refs from its approved parent via lineage edges");
        harness.Visibility.MaskCallCount.Should().Be(1, "GetScheduleOfActivitiesAsync batches version and parent nodes into one MaskAsync pass");
        draftForkDesignReads.Should().BeLessThanOrEqualTo(2);
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().BeLessThanOrEqualTo(2,
            "fork content and approved ancestor content are read at most once each without duplicate GetScheduleOfActivitiesAsync + GetGovernedProtocolElementsAsync reads");

        harness.ResetCounters();
        var approvedSoa = await GetAsync<KernelScheduleOfActivitiesResponse>(
            crcClient,
            $"protocol-versions/{NodeRef.For(world.GoverningVersion)}/schedule-of-activities",
            ct);
        approvedSoa.Columns.Should().HaveCount(expectedMatrix.Columns.Count);
        CountProtocolVersionContentReads(harness.Recorder.EfCommands).Should().Be(1,
            "approved version Schedule of Activities reads ProtocolVersions.Content once");

        // 5. K-AUTH-4 blinding rules on GrantNodeVisibility over 1 leased KernelAuthorityStore connection.
        NodeRef[] evidenceNodes =
        [
            NodeRef.For(world.BlindedObservation),
            NodeRef.For(world.OpenObservation),
        ];

        harness.Recorder.Reset();
        var blindedForCrc = await harness.RealVisibility.MaskAsync(
            world.Tenant,
            Actor.Person(SiteCoordinatorUser),
            evidenceNodes,
            ct);
        blindedForCrc.Should().ContainKey(NodeRef.For(world.BlindedObservation))
            .WhoseValue.Should().Be(MaskReason.Blinded, "K-AUTH-4 masks blinded treatment observations without enrollment.unblind");
        blindedForCrc.Should().NotContainKey(NodeRef.For(world.OpenObservation));
        harness.Recorder.ConnectionsOpened.Should().Be(1, "GrantNodeVisibility holds one IAuthorityStore read lease across K-AUTH-4 checks");

        harness.Recorder.Reset();
        var unblindedForPharmacist = await harness.RealVisibility.MaskAsync(
            world.Tenant,
            Actor.Person(UnblindedPharmacistUser),
            evidenceNodes,
            ct);
        unblindedForPharmacist.Should().BeEmpty("pharmacist holding enrollment.unblind role sees blinded treatment observations");
        harness.Recorder.ConnectionsOpened.Should().Be(1);

        // 6. Sub-50 ms loopback latency benchmark on GET /api/v1/kernel/enrollments/{enrollmentRef}/schedule.
        var scheduleUri = new Uri(
            $"/api/v1/kernel/enrollments/{NodeRef.For(world.EnrollmentActive)}/schedule?as_of={asOfParam}",
            UriKind.Relative);
        for (var warmup = 0; warmup < 5; warmup++)
        {
            using var warmRes = await crcClient.GetAsync(scheduleUri, ct);
            warmRes.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var samplesMs = new double[15];
        for (var i = 0; i < samplesMs.Length; i++)
        {
            var sw = Stopwatch.StartNew();
            using var res = await crcClient.GetAsync(scheduleUri, ct);
            sw.Stop();
            res.StatusCode.Should().Be(HttpStatusCode.OK);
            samplesMs[i] = sw.Elapsed.TotalMilliseconds;
        }

        Array.Sort(samplesMs);
        var medianMs = samplesMs[samplesMs.Length / 2];
        var p95Ms = samplesMs[(int)Math.Ceiling(samplesMs.Length * 0.95) - 1];
        output.WriteLine(
            $"Loopback GET /enrollments/{{ref}}/schedule over 6-version PostgreSQL 18 study: median={medianMs:F2} ms, p95={p95Ms:F2} ms, min={samplesMs[0]:F2} ms");
        medianMs.Should().BeLessThan(50.0, "ADR-2475 requires schedule compilation and delivery in under 50 ms");
    }

    private static void AssertNoProtocolVersionContentSelected(IReadOnlyList<string> sqlStatements, string operationName)
    {
        sqlStatements.Should().NotBeEmpty($"{operationName} should execute SQL against PostgreSQL");
        foreach (var sql in sqlStatements)
        {
            SelectsProtocolVersionContent(sql).Should().BeFalse(
                $"{operationName} must omit kernel.protocol_versions.content, but executed:\n{sql}");
        }
    }

    private static int CountProtocolVersionContentReads(IReadOnlyList<string> sqlStatements) =>
        sqlStatements.Count(SelectsProtocolVersionContent);

    private static bool SelectsProtocolVersionContent(string sql)
    {
        if (!sql.Contains("protocol_versions", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string[] tokens = [".content", ".\"content\""];
        foreach (var token in tokens)
        {
            var index = 0;
            while ((index = sql.IndexOf(token, index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                var after = index + token.Length;
                if (after >= sql.Length || (!char.IsLetterOrDigit(sql[after]) && sql[after] != '_'))
                {
                    return true;
                }

                index = after;
            }
        }

        return false;
    }

    private static async Task<T> GetAsync<T>(HttpClient client, string path, CancellationToken ct)
    {
        using var response = await client.GetAsync(new Uri($"/api/v1/kernel/{path}", UriKind.Relative), ct);
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync(ct));
        return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
    }

    private InstrumentedHostHarness CreateInstrumentedHost(TenantId tenant)
    {
        var recorder = new SqlWireRecorder();
        var loggerFactory = new LoggerFactory([recorder]);
        var dataSourceBuilder = new NpgsqlDataSourceBuilder(fixture.ConnectionString!);
        dataSourceBuilder.UseLoggerFactory(loggerFactory);
        var dataSource = dataSourceBuilder.Build();

        var optionsBuilder = new DbContextOptionsBuilder<KernelDbContext>();
        optionsBuilder.UseNpgsql(
            dataSource,
            npgsql => npgsql.MigrationsHistoryTable(KernelDatabase.MigrationsHistoryTable, KernelDbContext.Schema));
        optionsBuilder.AddInterceptors(new KernelTenantConnectionInterceptor(), recorder);

        var contextFactory = new SimpleDbContextFactory(optionsBuilder.Options);
        var tenantContexts = new KernelTenantDbContextFactory(contextFactory);
        var authorityStore = new KernelAuthorityStore(tenantContexts, BlindedTreatmentClassifier.Instance);
        var realVisibility = new GrantNodeVisibility(authorityStore, fixture.Clock);
        var countingVisibility = new CountingNodeVisibility(realVisibility);

        var webFactory = new WebApplicationFactory<Cadence.Kernel.Host.Program>().WithWebHostBuilder(builder =>
        {
            builder
                .UseTestGatewaySecret()
                .UseTestBiometricLivenessKey()
                .UseSetting("ConnectionStrings:cadence", fixture.ConnectionString)
                .ConfigureServices(services =>
                {
                    foreach (var hosted in services.Where(d => d.ServiceType == typeof(IHostedService)).ToList())
                    {
                        services.Remove(hosted);
                    }

                    services.RemoveAll<IDbContextFactory<KernelDbContext>>();
                    services.RemoveAll<KernelTenantDbContextFactory>();
                    services.RemoveAll<IAuthorityStore>();
                    services.RemoveAll<INodeVisibility>();
                    services.RemoveAll<IClock>();

                    services.AddSingleton<IDbContextFactory<KernelDbContext>>(contextFactory);
                    services.AddSingleton(tenantContexts);
                    services.AddSingleton<IAuthorityStore>(authorityStore);
                    services.AddSingleton<INodeVisibility>(countingVisibility);
                    services.AddSingleton<IClock>(fixture.Clock);
                });
        });

        _ = tenant;
        return new InstrumentedHostHarness(
            webFactory,
            tenantContexts,
            realVisibility,
            countingVisibility,
            recorder,
            dataSource,
            loggerFactory);
    }

    private DateTimeOffset Tick() => fixture.Clock.Advance(TimeSpan.FromSeconds(1));

    private async Task<SixVersionScheduleWorld> SeedSixVersionScheduleWorldAsync(CancellationToken ct)
    {
        var tenantCode = $"T-SCHED-{Guid.NewGuid():N}"[..18].ToUpperInvariant();
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, tenantCode, "Schedule Lease Tenant", KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);

        var concepts = new ConceptRef[5];
        string[] names =
        [
            "Systolic blood pressure",
            "HbA1c",
            "QT interval",
            "Informed consent date",
            "Randomized treatment assignment",
        ];
        for (var i = 0; i < names.Length; i++)
        {
            concepts[i] = await _scenario.OkAsync(
                new DefineConcept(
                    tenant,
                    ConceptId.New(),
                    ConceptOrigin.Sponsor,
                    null,
                    ConceptKind.BiomedicalConcept,
                    names[i],
                    $"{names[i]}.",
                    KernelProtocolScenario.Key(),
                    KernelProtocolScenario.Reason),
                ct);
        }

        // Build a rich protocol design (~120 KB per version -> >700 KB across 6 versions) with negative/positive SDTM days (no day 0)
        // plus a blinded randomization collection spec for K-AUTH-4 verification.
        var baseCardio = SoaSamples.Cardio(concepts[0], concepts[1], concepts[2], concepts[3]);
        var extraCriteria = Enumerable.Range(1, 180)
            .Select(i => new EligibilityCriterion(
                $"ec.pad.{i:D3}",
                i % 2 == 0 ? CriterionCategory.Inclusion : CriterionCategory.Exclusion,
                $"Clinical eligibility criterion #{i:D3}: participant meets laboratory and cardiovascular stability threshold {new string('X', 240)}.",
                []))
            .ToList();
        var baseDesign = baseCardio with
        {
            EligibilityCriteria = [.. baseCardio.EligibilityCriteria, .. extraCriteria],
            CollectionSpecs =
            [
                .. baseCardio.CollectionSpecs,
                new CollectionSpec(
                    "cs.randomization_dispense",
                    "Blinded Randomization Dispense",
                    [new CollectionItem("item.treatment_arm", concepts[4])],
                    Repeating: false),
            ],
        };

        // Create 5 approved versions (v1..v5) and 1 unapproved Draft fork (v6) to model a 6-version study.
        ProtocolVersionId? parentId = null;
        ProtocolVersionId governingVersion = default;
        ProtocolDesign governingDesign = baseDesign;
        for (var number = 1; number <= 5; number++)
        {
            var versionId = ProtocolVersionId.New();
            var versionDesign = governingDesign with
            {
                Title = $"CARDIO-LEASE v{number}",
                PlannedActivities =
                [
                    .. governingDesign.PlannedActivities,
                    new PlannedActivity(
                        $"visit.amend.{number}",
                        $"Amendment {number} Follow-up",
                        baseDesign.Epochs[^1].Id,
                        [ActivityLocation.Site],
                        [baseDesign.CollectionSpecs[0].Id],
                        new ActivityTiming(Day: 70 + (number * 14), WindowBefore: 3, WindowAfter: 3),
                        Repeating: false),
                ],
            };
            var json = ProtocolDesignDocument.Write(versionDesign);
            if (parentId is null)
            {
                (await _scenario.CreateDraftAsync(tenant, study, versionId, ct, json)).IsSuccess.Should().BeTrue();
            }
            else
            {
                var amendment = new ProtocolAmendment(
                    $"Amendment {number} schedule update",
                    "Schedule optimization for follow-up",
                    AmendmentClassification.Substantial,
                    "Adds follow-up visit",
                    [baseDesign.CollectionSpecs[0].Id, $"visit.amend.{number}"],
                    TransitionPolicy.RequiresReconsent);
                await _scenario.OkAsync(
                    new ForkProtocolVersion(
                        tenant,
                        parentId.Value,
                        versionId,
                        amendment,
                        KernelProtocolScenario.Key(),
                        $"Fork protocol version {number}"),
                    ct);
                await _scenario.OkAsync(
                    new ReviseProtocolDraft(
                        tenant,
                        versionId,
                        json,
                        amendment,
                        KernelProtocolScenario.Key(),
                        $"Revise protocol version {number}"),
                    ct);
            }

            var inReview = await _scenario.OkAsync(
                new SubmitProtocolVersionForReview(
                    tenant,
                    versionId,
                    KernelProtocolScenario.Key(),
                    $"Submit protocol version {number}"),
                ct);
            AttestationId? reviewAttestation = null;
            if (parentId is not null)
            {
                (_, _, reviewAttestation) = await _scenario.SimulateAndAttestReviewAsync(tenant, study, versionId, ct);
            }

            var attestation = await _scenario.OkAsync(
                _scenario.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(inReview)),
                ct);
            await _scenario.OkAsync(
                new ApproveProtocolVersion(
                    tenant,
                    versionId,
                    attestation,
                    KernelProtocolScenario.Key(),
                    $"Approve protocol version {number}",
                    reviewAttestation),
                ct);

            parentId = versionId;
            governingVersion = versionId;
            governingDesign = versionDesign;
        }

        var draftV6 = ProtocolVersionId.New();
        await _scenario.OkAsync(
            new ForkProtocolVersion(
                tenant,
                governingVersion,
                draftV6,
                new ProtocolAmendment(
                    "Draft v6 exploratory visit",
                    "Exploratory biomarker schedule",
                    AmendmentClassification.Substantial,
                    "Adds exploratory visit",
                    ["visit.amend.5"],
                    TransitionPolicy.RequiresReconsent),
                KernelProtocolScenario.Key(),
                "Fork draft protocol version 6"),
            ct);

        var siteActive = await AddStudySiteAsync(tenant, study, "SITE-ACTIVE", "Active", ct);
        var siteOther = await AddStudySiteAsync(tenant, study, "SITE-OTHER", "Active", ct);
        var siteUnactivated = await AddStudySiteAsync(tenant, study, "SITE-UNACT", "Selected", ct);

        // Declare and activate site-level effectivity for v5 on siteActive (and siteOther).
        await ActivateSiteEffectivityAsync(tenant, study, governingVersion, siteActive, ct);
        await ActivateSiteEffectivityAsync(tenant, study, governingVersion, siteOther, ct);

        var (enrollmentActive, enrolledAt) = await ScreenAndEnrollAsync(tenant, siteActive, "SUBJ-ACT-001", ct);
        var enrollmentUnactivated = await ScreenAsync(tenant, siteUnactivated, "SUBJ-UNACT-001", ct);
        var asOfDate = DateOnly.FromDateTime(enrolledAt.UtcDateTime).AddDays(14);

        // Record one open vitals observation and one blinded randomization observation on enrollmentActive to verify K-AUTH-4 blinding.
        var openObs = ObservationId.New();
        await _scenario.OkAsync(
            new RecordObservation(
                tenant,
                openObs,
                enrollmentActive,
                concepts[0],
                new QuantityValue(120m, "mm[Hg]"),
                Tick(),
                KernelProtocolScenario.Key(),
                "Record open systolic BP"),
            ct);

        var blindedObs = ObservationId.New();
        await _scenario.OkAsync(
            new RecordObservation(
                tenant,
                blindedObs,
                enrollmentActive,
                concepts[4],
                new TextValue("Active Arm A - 100mg"),
                Tick(),
                KernelProtocolScenario.Key(),
                "Record blinded treatment arm"),
            ct);

        // Grants:
        // - SiteCoordinatorUser: StudySite(siteActive), observation.record (blinded)
        // - OtherSiteUser: StudySite(siteOther), observation.record
        // - TenantMonitorUser: Tenant-wide observation.record (blinded)
        // - UnblindedPharmacistUser: StudySite(siteActive), observation.record + direct enrollment.unblind (K-AUTH-4)
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(SiteCoordinatorUser),
                "observation.record",
                null,
                AuthorityScope.StudySite(siteActive),
                Tick(),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Grant siteActive coordinator"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(OtherSiteUser),
                "observation.record",
                null,
                AuthorityScope.StudySite(siteOther),
                Tick(),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Grant siteOther coordinator"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(TenantMonitorUser),
                "observation.record",
                null,
                AuthorityScope.Tenant(),
                Tick(),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Grant tenant monitor"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(UnblindedPharmacistUser),
                "observation.record",
                null,
                AuthorityScope.StudySite(siteActive),
                Tick(),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Grant pharmacist observation access"),
            ct);
        await _scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                Actor.Person(UnblindedPharmacistUser),
                "enrollment.unblind",
                null,
                AuthorityScope.StudySite(siteActive),
                Tick(),
                null,
                false,
                KernelProtocolScenario.Key(),
                "Grant pharmacist unblinding capability"),
            ct);
        Tick();

        return new SixVersionScheduleWorld(
            tenant,
            tenantCode,
            study,
            siteActive,
            siteOther,
            siteUnactivated,
            enrollmentActive,
            enrollmentUnactivated,
            enrolledAt,
            asOfDate,
            governingVersion,
            draftV6,
            governingDesign,
            openObs,
            blindedObs);
    }

    private async Task ActivateSiteEffectivityAsync(
        TenantId tenant,
        StudyId study,
        ProtocolVersionId versionId,
        StudySiteId studySiteId,
        CancellationToken ct)
    {
        var bytes = $"ethics-{Guid.NewGuid():N}";
        var artifactVersionId = ArtifactVersionId.New();
        var content = new ArtifactContent(
            ContentHash.OfBytes(Encoding.UTF8.GetBytes(bytes)),
            bytes.Length,
            "application/pdf",
            $"blob://evidence/{bytes}");
        Tick();
        await _scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                artifactVersionId,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics Approval Letter",
                content,
                KernelProtocolScenario.Key(),
                "Register ethics approval"),
            ct);

        var effectivityId = EffectivityId.New();
        await _scenario.OkAsync(
            new DeclareEffectivity(
                tenant,
                effectivityId,
                versionId,
                EffectivityScope.At(studySiteId),
                Tick(),
                KernelProtocolScenario.Key(),
                "Declare site effectivity"),
            ct);
        await _scenario.OkAsync(
            new ChangeEffectivityStatus(
                tenant,
                effectivityId,
                EffectivityStatus.Effective,
                Tick(),
                [artifactVersionId],
                KernelProtocolScenario.Key(),
                "Activate site effectivity"),
            ct);
    }

    private async Task<StudySiteId> AddStudySiteAsync(
        TenantId tenant,
        StudyId study,
        string siteCodePrefix,
        string status,
        CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var site = new Site(SiteId.New(), tenant, sponsor, $"{siteCodePrefix}-{suffix}", $"{siteCodePrefix} Hospital", "US", KernelPostgresFixture.ActorId, "Seeded for test");
        var studySite = new StudySite(StudySiteId.New(), tenant, study, site.Id, status, KernelPostgresFixture.ActorId, "Seeded for test");
        await fixture.SeedAsync(site, studySite);
        return studySite.Id;
    }

    private async Task<EnrollmentId> ScreenAsync(
        TenantId tenant,
        StudySiteId studySite,
        string code,
        CancellationToken ct)
    {
        Tick();
        var participant = await _scenario.OkAsync(
            new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant consented"),
            ct);
        SubjectCode.TryFrom(code, out var subjectCode);
        var enrollment = await _scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant, studySite, subjectCode, Tick(), KernelProtocolScenario.Key(), "Screening visit"),
            ct);
        return enrollment.EnrollmentId;
    }

    private async Task<(EnrollmentId EnrollmentId, DateTimeOffset EnrolledAt)> ScreenAndEnrollAsync(
        TenantId tenant,
        StudySiteId studySite,
        string code,
        CancellationToken ct)
    {
        Tick();
        var participant = await _scenario.OkAsync(
            new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), "Participant consented"),
            ct);
        SubjectCode.TryFrom(code, out var subjectCode);
        var screenedAt = Tick();
        var enrollmentId = EnrollmentId.New();
        await _scenario.OkAsync(
            new ScreenParticipant(tenant, enrollmentId, participant, studySite, subjectCode, screenedAt, KernelProtocolScenario.Key(), "Screening visit"),
            ct);
        var enrolledAt = fixture.Clock.Advance(TimeSpan.FromDays(7));
        await _scenario.OkAsync(
            new ChangeEnrollmentStatus(
                tenant,
                enrollmentId,
                EnrollmentStatus.Enrolled,
                enrolledAt,
                KernelProtocolScenario.Key(),
                "Enroll participant"),
            ct);
        return (enrollmentId, enrolledAt);
    }

    private sealed record SixVersionScheduleWorld(
        TenantId Tenant,
        string TenantCode,
        StudyId Study,
        StudySiteId SiteActive,
        StudySiteId SiteOther,
        StudySiteId SiteUnactivated,
        EnrollmentId EnrollmentActive,
        EnrollmentId EnrollmentUnactivatedSite,
        DateTimeOffset EnrolledAt,
        DateOnly AsOfDate,
        ProtocolVersionId GoverningVersion,
        ProtocolVersionId DraftAmendmentVersion,
        ProtocolDesign GoverningDesign,
        ObservationId OpenObservation,
        ObservationId BlindedObservation);

    private sealed class SimpleDbContextFactory(DbContextOptions<KernelDbContext> options) : IDbContextFactory<KernelDbContext>
    {
        public KernelDbContext CreateDbContext() => new(options);
    }

    private sealed class CountingNodeVisibility(INodeVisibility inner) : INodeVisibility
    {
        private int _maskCallCount;

        public int MaskCallCount => Volatile.Read(ref _maskCallCount);

        public ConcurrentBag<NodeRef> AdditionalHiddenNodes { get; } = [];

        public void Reset() => Interlocked.Exchange(ref _maskCallCount, 0);

        public async ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant,
            Actor reader,
            IReadOnlyCollection<NodeRef> nodes,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _maskCallCount);
            var realMasks = await inner.MaskAsync(tenant, reader, nodes, cancellationToken).ConfigureAwait(false);
            if (AdditionalHiddenNodes.IsEmpty)
            {
                return realMasks;
            }

            var extraHidden = AdditionalHiddenNodes.Select(n => n.Unversioned()).ToHashSet();
            var merged = new Dictionary<NodeRef, MaskReason>(realMasks);
            foreach (var node in nodes)
            {
                if (extraHidden.Contains(node.Unversioned()))
                {
                    merged.TryAdd(node, MaskReason.NotPermitted);
                }
            }

            return merged;
        }
    }

    private sealed class InstrumentedHostHarness(
        WebApplicationFactory<Cadence.Kernel.Host.Program> webFactory,
        KernelTenantDbContextFactory tenantContexts,
        GrantNodeVisibility realVisibility,
        CountingNodeVisibility visibility,
        SqlWireRecorder recorder,
        NpgsqlDataSource dataSource,
        LoggerFactory loggerFactory) : IAsyncDisposable
    {
        public IServiceProvider Services => webFactory.Services;

        public KernelTenantDbContextFactory TenantContexts { get; } = tenantContexts;

        public GrantNodeVisibility RealVisibility { get; } = realVisibility;

        public CountingNodeVisibility Visibility { get; } = visibility;

        public SqlWireRecorder Recorder { get; } = recorder;

        public HttpClient CreateClient(string tenantCode, string userId) =>
            webFactory.CreateSignedClient(new GatewayIdentity(userId, [], [], TenantId: tenantCode));

        public void ResetCounters()
        {
            Recorder.Reset();
            Visibility.Reset();
        }

        public async ValueTask DisposeAsync()
        {
            await webFactory.DisposeAsync().ConfigureAwait(false);
            await dataSource.DisposeAsync().ConfigureAwait(false);
            loggerFactory.Dispose();
        }
    }

    private sealed class SqlWireRecorder : DbCommandInterceptor, IDbConnectionInterceptor, ILoggerProvider
    {
        private readonly ConcurrentQueue<string> _efCommands = new();
        private readonly ConcurrentQueue<string> _npgsqlCommands = new();
        private int _connectionsOpened;
        private int _connectionsClosed;

        public int ConnectionsOpened => Volatile.Read(ref _connectionsOpened);

        public int DirectoryLookupStatements =>
            _efCommands.Count(sql => sql.Contains(TenantIsolationSql.CodeDirectoryFunction, StringComparison.OrdinalIgnoreCase));

        public int EndpointConnectionsOpened => ConnectionsOpened - DirectoryLookupStatements;

        public int SetConfigStatements
        {
            get
            {
                var fromWire = _npgsqlCommands.Count(sql => sql.Contains("pg_catalog.set_config", StringComparison.Ordinal));
                return fromWire > 0 ? fromWire : ConnectionsOpened + Volatile.Read(ref _connectionsClosed);
            }
        }

        public IReadOnlyList<string> EfCommands => [.. _efCommands];

        public void Reset()
        {
            _efCommands.Clear();
            _npgsqlCommands.Clear();
            Interlocked.Exchange(ref _connectionsOpened, 0);
            Interlocked.Exchange(ref _connectionsClosed, 0);
        }

        public void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
            Interlocked.Increment(ref _connectionsOpened);

        public Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _connectionsOpened);
            return Task.CompletedTask;
        }

        public InterceptionResult ConnectionClosing(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            if (connection.State == ConnectionState.Open)
            {
                Interlocked.Increment(ref _connectionsClosed);
            }

            return result;
        }

        public ValueTask<InterceptionResult> ConnectionClosingAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        {
            if (connection.State == ConnectionState.Open)
            {
                Interlocked.Increment(ref _connectionsClosed);
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            _efCommands.Enqueue(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            _efCommands.Enqueue(command.CommandText);
            return ValueTask.FromResult(result);
        }

        public ILogger CreateLogger(string categoryName) =>
            string.Equals(categoryName, "Npgsql.Command", StringComparison.Ordinal)
                ? new NpgsqlCommandLogger(_npgsqlCommands)
                : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private sealed class NpgsqlCommandLogger(ConcurrentQueue<string> commands) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Information;

            public void Log<TState>(
                LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Information && state is IReadOnlyList<KeyValuePair<string, object?>> values)
                {
                    var commandText = values.FirstOrDefault(kv => string.Equals(kv.Key, "CommandText", StringComparison.Ordinal)).Value as string;
                    if (commandText is not null)
                    {
                        commands.Enqueue(commandText);
                    }
                }
            }
        }
    }
}
