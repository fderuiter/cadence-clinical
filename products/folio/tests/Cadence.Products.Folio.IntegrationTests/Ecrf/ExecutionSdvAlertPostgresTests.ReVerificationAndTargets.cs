using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Commands;
using Cadence.Testing.Security;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

using Xunit;

using static Cadence.Products.Folio.IntegrationTests.Ecrf.FolioEcrfScenario;

namespace Cadence.Products.Folio.IntegrationTests.Ecrf;

public sealed partial class ExecutionSdvAlertPostgresTests
{
    [Fact(DisplayName = "ThreeHundredReVerifiedHistoricalEdits_PreFiltersInSql_ZeroFindForReader_ZeroProtocolReads_ZeroAuditQueries")]
    [GxPRequirement("PRD-QRY-006")]
    public async Task ThreeHundredReVerifiedHistoricalEditsPreFiltersInSqlZeroFindForReaderZeroProtocolReadsZeroAuditQueries()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        const int formCount = 6;
        const int itemsPerForm = 50;
        const int totalObservations = formCount * itemsPerForm;

        fixture.Clock.Set(SystemClock.Instance.UtcNow.AddHours(-4));
        var code = $"T-300-{Guid.NewGuid():N}"[..16];
        var tenant = TenantId.New();
        await _scenario.OkAsync(
            new ProvisionTenant(tenant, code, "300 historical SDV alerts tenant", FolioEcrfScenario.Key(), FolioEcrfScenario.Reason), ct);
        var (_, study) = await _scenario.NewStudyAsync(tenant, ct);
        var studyCode = await GetStudyCodeAsync(tenant, study, ct);

        var sbpConcept = await DefineConceptAsync(tenant, "Systolic blood pressure", ct);
        var collectionItems = Enumerable.Range(1, itemsPerForm)
            .Select(idx => new CollectionItem($"item.metric_{idx:D3}", sbpConcept, "mm[Hg]", Required: false))
            .ToArray();

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new PlannedActivity(VisitId, "Week 12 visit", "ep.treatment", [ActivityLocation.Site], [SpecId], new ActivityTiming(84, 3, 3)),
            ],
            CollectionSpecs =
            [
                new CollectionSpec(SpecId, "High-density vitals panel", collectionItems),
            ],
        };

        var version = await MakeEffectiveAsync(tenant, study, design, ct);
        var studySite = await _scenario.AddStudySiteAsync(tenant, study, ct);

        await GrantAsync(
            tenant,
            [
                (Actor.Person(Monitor), ["observation.verify", "assertion.retract", "execution.query.raise", "execution.query.manage"], AuthorityScope.Study(study)),
                (Actor.ServiceAccount("execution-forms"), ["execution.form.open"], AuthorityScope.Tenant()),
                (Actor.ServiceAccount("execution-queries"), ["observation.query", "observation.query.answer", "assertion.retract"], AuthorityScope.Tenant()),
                (Actor.ServiceAccount(AlertMonitorOnVerifiedObservationCorrected.Name), ["execution.query.manage"], AuthorityScope.Tenant()),
            ],
            ct);

        var recordedObservations = new List<(EnrollmentId Enrollment, ObservationId Observation)>(totalObservations);
        for (var f = 0; f < formCount; f++)
        {
            var enrollment = await _scenario.ScreenAsync(tenant, studySite, ct);
            var subject = new FolioEcrfScenario.Subject(tenant, study, studySite, enrollment);
            var opened = await _scenario.OkAsync(Open(subject, CollectionInstanceId.New(), _scenario.Tick()), ct);
            var form = new Form(subject, version, opened.CollectionInstanceId);

            var initialValues = collectionItems
                .Select((item, idx) => Value(item.Id, Mmhg(100 + idx), expectedRevision: 0))
                .ToArray();
            var savedRev1 = await _scenario.OkAsync(Save(form, initialValues), ct);

            foreach (var v in savedRev1.Values)
            {
                await _scenario.OkAsync(
                    new VerifyObservation(tenant, AssertionId.New(), enrollment, v.ObservationId, 1, FolioEcrfScenario.Key(), "Verified rev 1"),
                    ct);
                recordedObservations.Add((enrollment, v.ObservationId));
            }

            var updatedValues = collectionItems
                .Select((item, idx) => Value(item.Id, Mmhg(110 + idx), expectedRevision: 1))
                .ToArray();
            await _scenario.OkAsync(Save(form, updatedValues), ct);
        }

        recordedObservations.Should().HaveCount(totalObservations);
        await RelayOutboxAsync(tenant, ct);

        await using (var execDb = CreateExecutionContext())
        {
            var alertRows = await execDb.FormSdvAlerts.IgnoreQueryFilters()
                .CountAsync(a => a.TenantId == tenant && a.StudyId == study, ct);
            alertRows.Should().Be(totalObservations, "all 300 verified-then-edited observations produce historical FormSdvAlert rows");
        }

        // Re-verify all 300 observations at revision 2 so all 300 historical alert rows are now resolved.
        foreach (var (enrollment, observation) in recordedObservations)
        {
            await _scenario.OkAsync(
                new VerifyObservation(tenant, AssertionId.New(), enrollment, observation, 2, FolioEcrfScenario.Key(), "Re-verified rev 2"),
                ct);
        }

        using var monitor = Client(code, Monitor);

        // Warm caches/connections once before measuring steady-state SQL and port calls.
        var warmAlerts = await SendAsync<FormSdvAlertResponse[]>(
            monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/sdv-alerts?study_code={studyCode}", null, null, HttpStatusCode.OK, ct);
        warmAlerts.Should().BeEmpty();

        // Measure GET /api/v1/execution/forms/sdv-alerts?study_code=...
        _probes.Reset();
        _sql.Reset();
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            var activeAlerts = await SendAsync<FormSdvAlertResponse[]>(
                monitor, HttpMethod.Get, $"{FormEndpoints.RoutePrefix}/sdv-alerts?study_code={studyCode}", null, null, HttpStatusCode.OK, ct);
            activeAlerts.Should().BeEmpty("all 300 historical edits were re-verified at their current revision");
            reads.Count.Should().Be(0, "300 re-verified historical edits must execute zero ProtocolDesignDocument.Read calls");
        }

        var sdvSql = _sql.Snapshot();
        _probes.FindForReaderCalls.Should().Be(0, "300 re-verified historical edits must execute zero FindForReaderAsync calls");
        _probes.FindUnverifiedSdvTargetsCalls.Should().Be(1);
        _probes.CanUnblindCalls.Should().Be(0, "re-verified rows are pre-filtered in SQL before unblinding checks");
        sdvSql.Should().NotContain(sql => sql.Contains("audit_entries", StringComparison.OrdinalIgnoreCase));
        sdvSql.Should().NotContain(sql => sql.Contains("code_system_entries", StringComparison.OrdinalIgnoreCase));
        sdvSql.Count(sql => sql.Contains("kernel.observations", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
        sdvSql.Count.Should().BeLessThanOrEqualTo(10, "300 historical alerts collapse to constant bounded SQL queries instead of an O(N) waterfall");

        // Measure Wave-1 GET /api/v1/kernel/studies/{studyCode}/attention under the same 300 historical alerts.
        _probes.Reset();
        _sql.Reset();
        using (var reads = ProtocolDesignDocument.MeasureReads())
        {
            var attention = await SendAsync<KernelStudyAttentionResponse>(
                monitor, HttpMethod.Get, $"/api/v1/kernel/studies/{studyCode}/attention", null, null, HttpStatusCode.OK, ct);
            attention.SdvAlerts.Should().NotBeNull().And.BeEmpty();
            reads.Count.Should().Be(0, "Wave-1 /attention with 300 re-verified SDV alerts must execute zero ProtocolDesignDocument.Read calls");
        }

        var attentionSql = _sql.Snapshot();
        _probes.FindForReaderCalls.Should().Be(0);
        _probes.FindUnverifiedSdvTargetsCalls.Should().Be(1);
        attentionSql.Should().NotContain(sql => sql.Contains("audit_entries", StringComparison.OrdinalIgnoreCase));
        attentionSql.Should().NotContain(sql => sql.Contains("code_system_entries", StringComparison.OrdinalIgnoreCase));
        attentionSql.Count(sql => sql.Contains("WITH unverified AS MATERIALIZED", StringComparison.OrdinalIgnoreCase)).Should().Be(1);
    }

    [Fact(DisplayName = "FindUnverifiedSdvTargets_OnPostgres_ExcludesNotAskedPlaceholderObservations")]
    public async Task FindUnverifiedSdvTargetsOnPostgresExcludesNotAskedPlaceholderObservations()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (_, tenant, _, _, enrollment, form, systolicObs, diastolicObs) = await SeedAsync(ct);

        var unasked = await _scenario.OkAsync(
            new RecordUnaskedCollectionItem(
                tenant,
                CollectionInstanceId.FromGuid(form),
                enrollment,
                Comment,
                null,
                FolioEcrfScenario.Key(),
                "Raise query on blank comment item"),
            ct);

        var targets = await fixture.ObservationRecords.FindUnverifiedSdvTargetsAsync(
            tenant,
            [
                ObservationId.FromGuid(systolicObs),
                ObservationId.FromGuid(diastolicObs),
                unasked.ObservationId,
            ],
            (_, _) => ValueTask.FromResult(true),
            ct);

        targets.Keys.Should().Contain(ObservationId.FromGuid(systolicObs));
        targets.Keys.Should().Contain(ObservationId.FromGuid(diastolicObs));
        targets.Keys.Should().NotContain(unasked.ObservationId);
    }

    [Fact(DisplayName = "FindUnverifiedSdvTargetsAndSdvAlerts_OnPostgres_DistinguishObservedAtFromLatestRevisionRecordedAt")]
    [GxPRequirement("PRD-SYS-001")]
    public async Task FindUnverifiedSdvTargetsAndSdvAlertsOnPostgresDistinguishObservedAtFromLatestRevisionRecordedAt()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var (code, tenant, study, _, enrollment, form, systolicObs, _) = await SeedAsync(ct);
        var systolicObsId = ObservationId.FromGuid(systolicObs);
        await RelayOutboxAsync(tenant, ct);

        using var crc = Client(code, Crc);
        using var monitor = Client(code, Monitor);

        // Verify revision 1 so subsequent corrections emit an SDV alert.
        await SendAsync<KernelAssertionStateResponse>(
            monitor,
            HttpMethod.Post,
            $"/api/v1/kernel/observations/observation:{systolicObs:D}/verifications",
            "Verified initial systolic reading",
            new { enrollment_ref = $"enrollment:{enrollment.Value:D}", revision = 1 },
            HttpStatusCode.Created,
            ct);

        // Revision 2: triggers the SDV alert row (alert.NewRevision == 2).
        fixture.Clock.Set(fixture.Clock.UtcNow.AddMinutes(10));
        await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            "First post-SDV correction",
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 128m, unit = "mm[Hg]" }, expected_revision = 1 },
                },
            },
            HttpStatusCode.OK,
            ct);
        await RelayOutboxAsync(tenant, ct);

        // Revision 3: later unverified revision at a newer receipt timestamp.
        fixture.Clock.Set(fixture.Clock.UtcNow.AddMinutes(15));
        await SendAsync<FormSavedResponse>(
            crc,
            HttpMethod.Put,
            $"{FormEndpoints.RoutePrefix}/{form:D}/values",
            "Second post-SDV correction",
            new
            {
                values = new object[]
                {
                    new { item_id = Systolic, value = new { type = "quantity", value = 134m, unit = "mm[Hg]" }, expected_revision = 2 },
                },
            },
            HttpStatusCode.OK,
            ct);

        var persisted = await fixture.ObservationRecords.FindAsync(tenant, systolicObsId, ct);
        persisted.Should().NotBeNull();
        persisted!.Revisions.Should().HaveCount(3);
        var rev2RecordedAt = persisted.Revisions[1].RecordedAt;
        var rev3RecordedAt = persisted.Revisions[2].RecordedAt;
        rev3RecordedAt.Should().BeAfter(rev2RecordedAt);
        rev3RecordedAt.Should().BeAfter(persisted.ObservedAt);

        // 1. Direct Postgres query via KernelObservationRecords.FindUnverifiedSdvTargetsAsync.
        var targets = await fixture.ObservationRecords.FindUnverifiedSdvTargetsAsync(
            tenant,
            [systolicObsId],
            (_, _) => ValueTask.FromResult(true),
            ct);
        targets.Should().ContainKey(systolicObsId);
        var target = targets[systolicObsId];
        target.CurrentRevision.Should().Be(3);
        target.LatestRecordedAt.Should().Be(rev3RecordedAt);
        target.ObservedAt.Should().Be(persisted.ObservedAt);
        target.LatestRecordedAt.Should().NotBe(target.ObservedAt);

        // 2. End-to-end SDV alert query via FormSdvAlertQueryService with a later revision present.
        var alerts = await SendAsync<FormSdvAlertResponse[]>(
            monitor,
            HttpMethod.Get,
            $"{FormEndpoints.RoutePrefix}/sdv-alerts?study_id={study.Value:D}",
            null,
            null,
            HttpStatusCode.OK,
            ct);
        var alert = alerts.Should().ContainSingle(a => a.ObservationId == systolicObs).Subject;
        alert.CurrentRevision.Should().Be(3);
        alert.ModifiedAt.Should().Be(rev3RecordedAt);
        alert.ModifiedAt.Should().NotBe(persisted.ObservedAt);
        alert.ModifiedAt.Should().NotBe(rev2RecordedAt);
    }
}
