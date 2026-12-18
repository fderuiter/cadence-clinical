using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Bitemporal;
using Cadence.Kernel.Events;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Navigation;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Products.Folio.Ecrf.Application;
using Cadence.Products.Folio.Ecrf.Domain;
using Cadence.Products.Folio.Ecrf.Endpoints;
using Cadence.Products.Folio.Ecrf.Infrastructure;
using Cadence.Rules.Evaluation;
using Cadence.Rules.Expressions;
using Cadence.Rules.Packs;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using NSubstitute;

using Xunit;

namespace Cadence.Products.Folio.UnitTests.Ecrf;

public sealed partial class ExecutionFormProjectionDedupeTests
{
    [Fact(DisplayName = "FormQueryEndpoints_ListQueries_PreFiltersAndPagesBitemporalSnapshotsBeforeFindQueryTargetsAsync")]
    public async Task ListQueriesPreFiltersAndPagesBitemporalSnapshotsBeforeFindQueryTargetsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var tenant = TenantId.New();
        var studyId = StudyId.New();
        var siteA = StudySiteId.New();
        var siteB = StudySiteId.New();
        var enrollmentA = EnrollmentId.New();
        var enrollmentB = EnrollmentId.New();

        await using var sqlite = await SqliteExecutionContextFactory.CreateAsync(ct);
        var headers = new Dictionary<CollectionInstanceId, CollectionInstanceHeader>();
        var targets = new Dictionary<CollectionInstanceId, CollectionInstanceQueryTarget>();
        var revisionsAsOf = new Dictionary<ObservationId, int>();

        // Seed 6 forms across enrollmentA (site 017) and enrollmentB (site 022); only 3 match status=open & value_changed=true at AsOf,
        // and pagination (Offset=1, Limit=1) should hydrate ONLY the 1 form on that page via FindQueryTargetsAsync!
        var matchingFormIds = new List<CollectionInstanceId>();
        await using (var db = sqlite.Create(tenant))
        {
            for (var i = 0; i < 6; i++)
            {
                var isSiteA = i < 4;
                var enr = isSiteA ? enrollmentA : enrollmentB;
                var site = isSiteA ? siteA : siteB;
                var formId = CollectionInstanceId.New();
                var obsId = ObservationId.New();
                var openedAt = At.AddMinutes(i);
                var (q, _) = FormQuery.Raise(
                    FormQueryId.New(), tenant, formId, enr, "sbp", obsId, 1,
                    $"Query {i}", AssertionId.New(), "cra", openedAt, "SDV");
                q.CreatedAt = openedAt.UtcDateTime;

                // Make i == 0 answered before AsOf so it is filtered out by status=open at AsOf.
                if (i == 0)
                {
                    var ansAt = At.AddMinutes(10);
                    q.Answer("Answered early", AssertionId.New(), "crc", ansAt, "Reply");
                }

                // Make i == 1, 2, 3 have revision 2 (value_changed = true) at AsOf; i == 0, 4, 5 stay at revision 1.
                var revAtAsOf = i is 1 or 2 or 3 ? 2 : 1;
                revisionsAsOf[obsId] = revAtAsOf;
                if (isSiteA && i is 1 or 2 or 3)
                {
                    matchingFormIds.Add(formId);
                }

                var pv = ProtocolVersionId.New();
                headers[formId] = new CollectionInstanceHeader(
                    formId, enr, ParticipantId.New(), studyId, site, pv, "cs.vitals", "act.week12", openedAt, openedAt, 1);
                targets[formId] = new CollectionInstanceQueryTarget(
                    formId,
                    enr,
                    studyId,
                    site,
                    pv,
                    "cs.vitals",
                    "act.week12",
                    new Dictionary<ObservationId, int> { [obsId] = revAtAsOf },
                    new Dictionary<string, int>(StringComparer.Ordinal) { ["sbp"] = revAtAsOf });
                db.FormQueries.Add(q);
            }

            using (db.PermitCommandWrites())
            {
                await db.SaveChangesAsync(ct);
            }
        }

        var http = await ContextWithTenantAsync(tenant);
        var records = new CountingCollectionInstanceRecords(
            headers: headers,
            queryTargets: targets,
            observationRevisions: revisionsAsOf,
            throwOnFind: true);
        var navigator = new CountingNavigator(
            studyId,
            siteA,
            enrollmentA,
            siteCode: "017",
            subjectCode: "017-0001",
            extraEnrollments: [new StudyEnrollmentNode(enrollmentB, "022-0001", siteB, "022")]);
        var access = new StubReadAccess(canSee: true, canUnblind: true);
        var clock = new FakeClock(At.AddHours(2));

        // Matches ordered by OpenedAt descending: i=3, i=2, i=1. Offset=1, Limit=1 selects ONLY i=2!
        var filter = new FormQueryListFilter(
            StudyId: studyId.Value,
            Status: "open",
            Site: "017",
            ValueChanged: true,
            AsOf: At.AddMinutes(30),
            Limit: 1,
            Offset: 1);

        var response = await FormQueryEndpoints.ListQueriesAsync(
            filter,
            http,
            records,
            sqlite,
            access,
            navigator,
            clock,
            ct);

        var page = response.Result.Should().BeOfType<Ok<IReadOnlyList<FormQueryResponse>>>().Subject.Value!;
        page.Should().ContainSingle();
        page[0].FormId.Should().Be(matchingFormIds[1].Value, "ordered matches [1, 2, 3] at offset 1 returns index 1 (form 2)");
        page[0].ValueChanged.Should().BeTrue();
        records.FindCalls.Should().Be(0);
        records.FindQueryTargetsCalls.Should().Be(1);
        records.LastQueriedTargetIds.Should().ContainSingle()
            .Which.Should().Be(matchingFormIds[1], "FindQueryTargetsAsync must only hydrate the 1 paged form, not all 6 forms");
    }
}
