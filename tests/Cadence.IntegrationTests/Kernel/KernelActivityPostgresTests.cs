using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Activity;
using Cadence.Kernel.Application.Activity;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Events;
using Cadence.Kernel.Application.Navigation;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Background;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Domain.Standards;
using Cadence.Kernel.Domain.Validation;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Persistence.Activity;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Commands;
using Cadence.Kernel.Persistence.Lineage;
using Cadence.Kernel.Persistence.Migrations;
using Cadence.Kernel.Persistence.Navigation;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Protocol.Design;
using Cadence.Kernel.References;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;
using Cadence.Kernel.Validation;
using Cadence.Testing;
using Cadence.Testing.Persistence;
using Cadence.TestSupport.Database;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Npgsql;

using NpgsqlTypes;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// The activity stream against PostgreSQL (ADR-2485): the projector turns outbox envelopes into activity entries
/// scoped by the subject's zoom path, idempotently and without touching the outbox; reads filter by scope, family,
/// actor and time, page by cursor, stay inside the tenant, and mask entries the reader may not see. Skipped unless
/// <c>CADENCE_TEST_POSTGRES</c> or <c>CADENCE_TEST_DOCKER=1</c> is set.
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelActivityPostgresTests(KernelPostgresFixture fixture, ITestOutputHelper output) : IClassFixture<KernelPostgresFixture>
{
    private static readonly string[] ProtocolEvents =
    [
        "ProtocolVersionDrafted", "ProtocolVersionSubmittedForReview", "AttestationRecorded", "ProtocolVersionApproved",
    ];

    /// <summary>The study's own registration (#5485) and its protocol's events: everything scoped to the study.</summary>
    private static readonly string[] StudyEvents = ["StudyRegistered", .. ProtocolEvents];

    /// <summary>
    /// A study's activity holds its protocol events and the attestation that signed its protocol version, not the
    /// tenant's own events; the tenant's activity holds all of them. Projecting again writes nothing, and the outbox
    /// the projector reads is left exactly as it was.
    /// </summary>
    [Fact(DisplayName = "Projection_ScopesByZoomPath_AndIsIdempotent")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionScopesByZoomPathAndIsIdempotent()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, study) = await scenario.NewStudyAsync(ct);
        var (version, _) = await scenario.ApprovedAsync(tenant, study, ct);
        var outboxBefore = await OutboxAsync(tenant, ct);

        var written = await Projector().ProjectAsync(tenant, ct);
        var again = await Projector().ProjectAsync(tenant, ct);

        written.Should().Be(outboxBefore.Count);
        again.Should().Be(0);
        (await OutboxAsync(tenant, ct)).Should().BeEquivalentTo(outboxBefore);

        var everything = await ReadAsync(tenant, new ActivityQuery(), ct);
        var inStudy = await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(study)), ct);
        everything.Entries.Select(e => e.Type).Should().Contain(["TenantProvisioned", "OrganizationRegistered", .. StudyEvents]);
        inStudy.Entries.Select(e => e.Type).Should().BeEquivalentTo(StudyEvents);
        inStudy.Entries.Should().BeInDescendingOrder(e => e.Recorded);
        inStudy.Entries.Single(e => e.Type == "ProtocolVersionApproved").Subject.Should()
            .Be(NodeRef.For(version.ProtocolVersionId, 3), "the entry names the version the event produced");
        (await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(version.ProtocolVersionId, 1)), ct)).Entries
            .Should().HaveCount(ProtocolEvents.Length, "a scope is matched whatever version it names");
    }

    /// <summary>Family, actor and time filters narrow the stream, and combine.</summary>
    [Fact(DisplayName = "Read_FiltersByFamilyActorAndTime")]
    public async Task ReadFiltersByFamilyActorAndTime()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, study) = await scenario.NewStudyAsync(ct);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        var afterSetup = fixture.Clock.UtcNow;
        await scenario.ApprovedAsync(tenant, study, ct);
        await Projector().ProjectAsync(tenant, ct);

        var trust = await ReadAsync(tenant, new ActivityQuery(Families: [EventFamily.Trust]), ct);
        var byActor = await ReadAsync(tenant, new ActivityQuery(ActorId: KernelPostgresFixture.ActorId), ct);
        var byStranger = await ReadAsync(tenant, new ActivityQuery(ActorId: "someone-else@cadence.test"), ct);
        var recent = await ReadAsync(tenant, new ActivityQuery(From: afterSetup), ct);

        trust.Entries.Should().ContainSingle().Which.Should().Match<ActivityEntry>(e =>
            e.Type == "AttestationRecorded" && e.Family == EventFamily.Trust && e.SubjectKind == NodeKinds.Attestation);
        byActor.Entries.Should().NotBeEmpty().And.OnlyContain(e => e.ActorId == KernelPostgresFixture.ActorId);
        byStranger.Entries.Should().BeEmpty();
        recent.Entries.Select(e => e.Type).Should().BeEquivalentTo(ProtocolEvents);
    }

    /// <summary>Following the cursor page by page returns every entry exactly once, in the same order as one read.</summary>
    [Fact(DisplayName = "Read_CursorPagesThroughEveryEntryOnce")]
    public async Task ReadCursorPagesThroughEveryEntryOnce()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, study) = await scenario.NewStudyAsync(ct);
        await scenario.ApprovedAsync(tenant, study, ct);
        foreach (var code in new[] { "CRO", "LAB", "IRB" })
        {
            await scenario.OkAsync(new RegisterOrganization(tenant, OrganizationId.New(), $"{code}-{Guid.NewGuid():N}"[..20], code, OrganizationKind.Vendor, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        }

        await Projector().ProjectAsync(tenant, ct);

        var all = (await ReadAsync(tenant, new ActivityQuery(Limit: ActivityQuery.MaxLimit), ct)).Entries;
        var paged = new List<ActivityEntry>();
        ActivityCursor? cursor = null;
        do
        {
            var page = await ReadAsync(tenant, new ActivityQuery(Before: cursor, Limit: 2), ct);
            page.Entries.Should().HaveCountLessThanOrEqualTo(2);
            paged.AddRange(page.Entries);
            cursor = page.Next;
        }
        while (cursor is not null);

        all.Should().HaveCount(10, "two tenant events, the study's registration, four protocol events and three organizations");
        paged.Select(e => e.EventId).Should().Equal(all.Select(e => e.EventId));
    }

    /// <summary>
    /// An event recorded before the newest projected entry, as when a transaction commits after a later one, is still
    /// projected on the next pass: the projector looks back before its high-water mark.
    /// </summary>
    [Fact(DisplayName = "Projection_PicksUpEventsThatCommitLate")]
    public async Task ProjectionPicksUpEventsThatCommitLate()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, _) = await scenario.NewStudyAsync(ct);
        await Projector().ProjectAsync(tenant, ct);
        var now = fixture.Clock.UtcNow;

        fixture.Clock.Set(now.AddMinutes(-2));
        var late = OrganizationId.New();
        await scenario.OkAsync(new RegisterOrganization(tenant, late, $"LATE-{late.Value:N}"[..20], "Late CRO", OrganizationKind.Vendor, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        fixture.Clock.Set(now);

        (await Projector().ProjectAsync(tenant, ct)).Should().Be(1);
        (await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(late)), ct)).Entries.Should().ContainSingle()
            .Which.Recorded.Should().Be(now.AddMinutes(-2));
    }

    /// <summary>
    /// A participant's screening sits in its study's and study site's activity through its enrollment, while the
    /// participant's registration, which belongs to no single study, is in the tenant's activity only.
    /// </summary>
    [Fact(DisplayName = "Projection_ScopesEnrollmentEventsUnderTheirStudySite")]
    public async Task ProjectionScopesEnrollmentEventsUnderTheirStudySite()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, study) = await scenario.NewStudyAsync(ct);
        StudySiteId studySite;
        await using (var db = fixture.CreateContext(tenant))
        {
            var sponsor = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            var site = new Site(SiteId.New(), tenant, sponsor, $"ACT-{Guid.NewGuid():N}"[..20], "Activity Clinic", "NL", KernelPostgresFixture.ActorId, KernelProtocolScenario.Reason);
            var link = new StudySite(StudySiteId.New(), tenant, study, site.Id, "Selected", KernelPostgresFixture.ActorId, KernelProtocolScenario.Reason);
            await fixture.SeedAsync(site, link);
            studySite = link.Id;
        }

        var participant = await scenario.OkAsync(new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), KernelProtocolScenario.Reason), ct);
        SubjectCode.TryFrom("NL-001", out var code).Should().BeTrue();
        await scenario.OkAsync(
            new ScreenParticipant(tenant, EnrollmentId.New(), participant, studySite, code, fixture.Clock.UtcNow.AddMinutes(-1), KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        await Projector().ProjectAsync(tenant, ct);

        var inSite = await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(studySite)), ct);
        var inStudy = await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(study), Families: [EventFamily.Execution]), ct);
        var inTenant = await ReadAsync(tenant, new ActivityQuery(Families: [EventFamily.Execution]), ct);

        inSite.Entries.Select(e => e.Type).Should().Equal("ParticipantScreened");
        inSite.Entries[0].SubjectKind.Should().Be(NodeKinds.Enrollment);
        inStudy.Entries.Select(e => e.Type).Should().Equal("ParticipantScreened");
        inTenant.Entries.Select(e => e.Type).Should().Contain(["ParticipantRegistered", "ParticipantScreened"]);
    }

    /// <summary>
    /// A reader for whom the protocol version is blinded sees its entries in place, with the reason and without the
    /// reference; a reader with no mask sees the reference. The stream never shortens.
    /// </summary>
    [Fact(DisplayName = "Read_MasksEntriesTheReaderMayNotSee")]
    [KernelRule("K-EVT-3")]
    public async Task ReadMasksEntriesTheReaderMayNotSee()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, study) = await scenario.NewStudyAsync(ct);
        var (version, _) = await scenario.ApprovedAsync(tenant, study, ct);
        await Projector().ProjectAsync(tenant, ct);
        var hidden = NodeRef.For(version.ProtocolVersionId);

        var blinded = await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(study)), ct, new MaskKind(hidden, MaskReason.Blinded));
        var open = await ReadAsync(tenant, new ActivityQuery(Scope: NodeRef.For(study)), ct);

        blinded.Entries.Select(e => e.EventId).Should().Equal(open.Entries.Select(e => e.EventId));
        blinded.Entries.Where(e => e.SubjectKind == NodeKinds.ProtocolVersion).Should().HaveCount(3)
            .And.OnlyContain(e => e.Subject == null && e.Masked == MaskReason.Blinded);
        blinded.Entries.Single(e => e.SubjectKind == NodeKinds.Attestation).Masked.Should().BeNull();
        open.Entries.Should().OnlyContain(e => e.Subject != null && e.Masked == null);
    }

    /// <summary>
    /// Two tenants' activity never mixes: each tenant's stream holds only its own events, and a scope naming another
    /// tenant's study returns nothing, because every read runs under the tenant's Row-Level Security.
    /// @req:PRD-CRF-013
    /// </summary>
    [Fact(DisplayName = "Read_NeverReturnsAnotherTenantsActivity")]
    [Trait("Category", "GxP_OQ")]
    [GxPRequirement("PRD-CRF-013")]
    public async Task ReadNeverReturnsAnotherTenantsActivity()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (first, firstStudy) = await scenario.NewStudyAsync(ct);
        var (second, secondStudy) = await scenario.NewStudyAsync(ct);
        await scenario.ApprovedAsync(first, firstStudy, ct);
        await scenario.ApprovedAsync(second, secondStudy, ct);
        await Projector().ProjectAllAsync(ct);

        var firstEvents = (await OutboxAsync(first, ct)).Select(o => o.EventId);
        var secondEvents = (await OutboxAsync(second, ct)).Select(o => o.EventId);
        var firstStream = await ReadAsync(first, new ActivityQuery(Limit: ActivityQuery.MaxLimit), ct);
        var secondStream = await ReadAsync(second, new ActivityQuery(Limit: ActivityQuery.MaxLimit), ct);
        var crossScope = await ReadAsync(first, new ActivityQuery(Scope: NodeRef.For(secondStudy)), ct);

        firstStream.Entries.Select(e => e.EventId).Should().BeEquivalentTo(firstEvents);
        secondStream.Entries.Select(e => e.EventId).Should().BeEquivalentTo(secondEvents);
        crossScope.Entries.Should().BeEmpty();
    }

    /// <summary>
    /// Projecting a tenant with all 10 signed attestation target kinds (including an unrecorded lock assertion and a
    /// tenant-wide artifact version) records study, study-site and enrollment scopes on clinical and study signatures
    /// while keeping tenant-wide and unrecorded lock signatures in the tenant stream only.
    /// </summary>
    [Fact(DisplayName = "Projection_ScopesAllTenSignedTargetKindsAcrossStudySiteEnrollmentAndTenant")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionScopesAllTenSignedTargetKindsAcrossStudySiteEnrollmentAndTenant()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await new KernelSignedTargetsScenario(fixture).CreateAsync(ct);

        var written = await Projector().ProjectAsync(world.Tenant, ct);
        written.Should().BeGreaterThan(0);

        var tenantTrust = await ReadAsync(world.Tenant, new ActivityQuery(Families: [EventFamily.Trust], Limit: ActivityQuery.MaxLimit), ct);
        var studyAll = await ReadAsync(world.Tenant, new ActivityQuery(Scope: NodeRef.For(world.Study), Limit: ActivityQuery.MaxLimit), ct);
        var siteAll = await ReadAsync(world.Tenant, new ActivityQuery(Scope: NodeRef.For(world.StudySite), Limit: ActivityQuery.MaxLimit), ct);
        var enrollmentAll = await ReadAsync(world.Tenant, new ActivityQuery(Scope: NodeRef.For(world.Enrollment), Limit: ActivityQuery.MaxLimit), ct);

        static HashSet<Guid> AttestationSubjects(ActivityPage page) =>
            [.. page.Entries.Where(e => e.SubjectKind == NodeKinds.Attestation && e.Subject is not null).Select(e => e.Subject!.Id)];

        var tenantAttestations = AttestationSubjects(tenantTrust);
        var studyAttestations = AttestationSubjects(studyAll);
        var siteAttestations = AttestationSubjects(siteAll);
        var enrollmentAttestations = AttestationSubjects(enrollmentAll);

        tenantAttestations.Should().Contain([
            world.ProtocolVersionAttestation.Value,
            world.StandardVersionAttestation.Value,
            world.LibraryItemAttestation.Value,
            world.EnrollmentAttestation.Value,
            world.StudyArtifactAttestation.Value,
            world.TenantArtifactAttestation.Value,
            world.CollectionInstanceAttestation.Value,
            world.RecordedLockAttestation.Value,
            world.UnrecordedLockAttestation.Value,
            world.ProposalAttestation.Value,
            world.ValidationFindingAttestation.Value,
            world.TaskConfigurationAttestation.Value,
        ]);

        studyAttestations.Should().Contain([
            world.ProtocolVersionAttestation.Value,
            world.EnrollmentAttestation.Value,
            world.StudyArtifactAttestation.Value,
            world.CollectionInstanceAttestation.Value,
            world.RecordedLockAttestation.Value,
            world.ProposalAttestation.Value,
            world.ValidationFindingAttestation.Value,
        ]);
        studyAttestations.Should().NotContain([
            world.StandardVersionAttestation.Value,
            world.LibraryItemAttestation.Value,
            world.TenantArtifactAttestation.Value,
            world.UnrecordedLockAttestation.Value,
            world.TaskConfigurationAttestation.Value,
        ]);

        Guid[] expectedEnrollmentScopedAttestations =
        [
            world.EnrollmentAttestation.Value,
            world.CollectionInstanceAttestation.Value,
            world.RecordedLockAttestation.Value,
        ];
        siteAttestations.Should().BeEquivalentTo(expectedEnrollmentScopedAttestations);
        enrollmentAttestations.Should().BeEquivalentTo(expectedEnrollmentScopedAttestations);

        string[] expectedEvidenceSubjectKinds =
        [
            NodeKinds.CollectionInstance,
            NodeKinds.Observation,
            NodeKinds.Assertion,
        ];
        studyAll.Entries.Select(e => e.SubjectKind).Should().Contain(expectedEvidenceSubjectKinds);
        siteAll.Entries.Select(e => e.SubjectKind).Should().Contain(expectedEvidenceSubjectKinds);
        enrollmentAll.Entries.Select(e => e.SubjectKind).Should().Contain(expectedEvidenceSubjectKinds);
    }

    /// <summary>
    /// With 200,000 dispatched historical rows in <c>kernel.outbox_messages</c> across 20 tenants, PostgreSQL serves
    /// <c>ProjectBatchAsync</c>'s range query via <c>IX_outbox_messages_tenant_id_enqueued_at_id</c> with zero sequential
    /// scans on <c>kernel.outbox_messages</c>, and idle 20-tenant sweeps complete in milliseconds.
    /// </summary>
    [Fact(DisplayName = "OutboxIndex_ServesIdleSweepOver200kDispatchedRowsWithoutSeqScan")]
    [KernelRule("K-EVT-3")]
    public async Task OutboxIndexServesIdleSweepOver200kDispatchedRowsWithoutSeqScan()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var now = fixture.Clock.UtcNow;
        var tenants = Enumerable.Range(0, 20).Select(_ => TenantId.New()).ToArray();
        var tenantGuids = tenants.Select(t => t.Value).ToArray();

        await using (var admin = new NpgsqlConnection(fixture.AdminConnectionString!))
        {
            await admin.OpenAsync(ct);
            await using var seedCmd = new NpgsqlCommand(
                """
                INSERT INTO kernel.tenants (id, code, name, is_active, residency, created_at, created_by, reason_for_change, version_index)
                SELECT t.id, 'OBX-' || lpad(row_number() OVER ()::text, 2, '0') || '-' || right(replace(t.id::text, '-', ''), 12), 'Outbox Index Tenant', TRUE, NULL, @now, 'bench@cadence.test', 'Seed 200k benchmark', 1
                FROM unnest(@tenants) AS t(id);

                WITH generated AS (
                    SELECT
                        gen_random_uuid() AS id,
                        gen_random_uuid() AS event_id,
                        t.id AS tenant_id,
                        gs AS seq,
                        CASE
                            WHEN gs = 10000 THEN @now - interval '10 seconds'
                            ELSE @now - interval '30 days' + (gs * interval '2 seconds')
                        END AS enqueued_at
                    FROM unnest(@tenants) AS t(id)
                    CROSS JOIN generate_series(1, 10000) AS gs
                )
                INSERT INTO kernel.outbox_messages (id, event_id, tenant_id, stream_key, type, envelope, enqueued_at, dispatched_at, attempts)
                SELECT
                    g.id,
                    g.event_id,
                    g.tenant_id,
                    'tenant:' || g.tenant_id::text,
                    'OrganizationRegistered',
                    jsonb_build_object(
                        'eventId', g.event_id,
                        'type', 'OrganizationRegistered',
                        'schemaVersion', 1,
                        'tenant', g.tenant_id,
                        'recorded', g.enqueued_at,
                        'actor', 'bench@cadence.test',
                        'activityId', g.id,
                        'correlationId', g.id,
                        'payload', '{}'::jsonb),
                    g.enqueued_at,
                    g.enqueued_at + interval '1 second',
                    1
                FROM generated AS g;

                INSERT INTO kernel.activity_entries (tenant_id, event_id, recorded, occurred_valid, actor_id, type, family, subject_kind, subject, scope, correlation_id)
                SELECT
                    o.tenant_id,
                    o.event_id,
                    o.enqueued_at,
                    NULL,
                    'bench@cadence.test',
                    o.type,
                    'Governance',
                    NULL,
                    NULL,
                    ARRAY['tenant:' || o.tenant_id::text],
                    o.id
                FROM kernel.outbox_messages AS o
                WHERE o.tenant_id = ANY(@tenants)
                  AND o.enqueued_at >= @now - interval '1 minute';

                ANALYZE kernel.outbox_messages;
                ANALYZE kernel.activity_entries;
                """,
                admin);
            seedCmd.Parameters.AddWithValue("tenants", tenantGuids);
            seedCmd.Parameters.AddWithValue("now", now);
            await seedCmd.ExecuteNonQueryAsync(ct);
        }

        var sampleTenant = tenants[0];
        var since = now - new KernelBackgroundOptions().ActivityLookBack;
        var planLines = new List<string>();
        await using (var db = fixture.CreateContext(sampleTenant))
        {
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                await using var explainCmd = db.Database.GetDbConnection().CreateCommand();
                explainCmd.CommandText = """
                    EXPLAIN (ANALYZE, BUFFERS)
                    SELECT o.enqueued_at, o.id, o.envelope
                    FROM kernel.outbox_messages AS o
                    WHERE o.tenant_id = @tenant
                      AND o.enqueued_at >= @since
                      AND NOT EXISTS (
                          SELECT 1
                          FROM kernel.activity_entries AS a
                          WHERE a.tenant_id = @tenant AND a.event_id = o.event_id)
                    ORDER BY o.enqueued_at, o.id
                    LIMIT 200
                    """;
                explainCmd.Parameters.Add(new NpgsqlParameter("tenant", sampleTenant.Value));
                explainCmd.Parameters.Add(new NpgsqlParameter("since", since));
                await using var reader = await explainCmd.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    planLines.Add(reader.GetString(0));
                }
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        }

        var planText = string.Join('\n', planLines);
        planText.Should().Contain("IX_outbox_messages_tenant_id_enqueued_at_id");
        planText.Should().NotContain("Seq Scan on outbox_messages");

        var projector = Projector();
        foreach (var tenant in tenants)
        {
            (await projector.ProjectAsync(tenant, ct)).Should().Be(0);
        }

        var sw = Stopwatch.StartNew();
        foreach (var tenant in tenants)
        {
            (await projector.ProjectAsync(tenant, ct)).Should().Be(0);
        }

        sw.Stop();
        output.WriteLine($"EXPLAIN (ANALYZE, BUFFERS) outbox query:\n{planText}");
        output.WriteLine($"Indexed 20-tenant idle sweep over 200,000 dispatched rows: {sw.Elapsed.TotalMilliseconds:F2} ms");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(800), "indexed 20-tenant idle sweep must stay well below the 1.19s unindexed baseline");
    }

    /// <summary>
    /// Projecting 200 form-bound observations across enrollments and forms leases one <see cref="KernelDbContext"/>
    /// connection, resolves parent scopes in <c>O(D)</c> scalar queries, avoids <c>AutoInclude</c> loads of
    /// <c>Observation.Revisions</c> and <c>CollectionInstance.Members</c>, never reads <c>ProtocolVersions.Content</c>,
    /// <c>Concepts</c>, or <c>ConceptRevisions</c>, and resets <c>cadence.tenant_id</c> on close.
    /// </summary>
    [Fact(DisplayName = "Projection_Batches200ObservationsOnOneLeasedConnectionWithoutAutoIncludesOrProtocolContent")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionBatches200ObservationsOnOneLeasedConnectionWithoutAutoIncludesOrProtocolContent()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var forms = new KernelCollectionScenario(fixture);
        var (tenant, study) = await forms.Protocol.NewStudyAsync(ct);

        const int itemCount = 20;
        const int formCount = 10;
        var items = new List<CollectionItem>(itemCount);
        for (var i = 0; i < itemCount; i++)
        {
            var concept = await forms.Protocol.OkAsync(
                new DefineConcept(
                    tenant,
                    ConceptId.New(),
                    ConceptOrigin.Sponsor,
                    null,
                    ConceptKind.BiomedicalConcept,
                    $"Vital metric {i + 1}",
                    $"Definition {i + 1}",
                    KernelProtocolScenario.Key(),
                    KernelProtocolScenario.Reason),
                ct);
            items.Add(new CollectionItem($"item.vital_{i + 1:D2}", concept, "mm[Hg]"));
        }

        var design = ProtocolDesignSamples.MinimalDesign() with
        {
            Epochs = [new Epoch("ep.treatment", "Treatment", 1)],
            PlannedActivities =
            [
                new PlannedActivity(
                    KernelCollectionScenario.VisitId,
                    "Week 12 visit",
                    "ep.treatment",
                    [ActivityLocation.Site],
                    [KernelCollectionScenario.SpecId],
                    new ActivityTiming(84, 3, 3),
                    Repeating: true),
            ],
            CollectionSpecs =
            [
                new CollectionSpec(KernelCollectionScenario.SpecId, "20-item vitals panel", items, Repeating: true),
            ],
        };

        var protocolVersion = ProtocolVersionId.New();
        (await forms.Protocol.CreateDraftAsync(tenant, study, protocolVersion, ct, ProtocolDesignDocument.Write(design)))
            .IsSuccess.Should().BeTrue();
        var submitted = await forms.Protocol.OkAsync(
            new SubmitProtocolVersionForReview(tenant, protocolVersion, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        var signature = await forms.Protocol.OkAsync(
            forms.Protocol.AttestCommand(tenant, AttestationMeaning.Approved, KernelProtocolScenario.Target(submitted)),
            ct);
        await forms.Protocol.OkAsync(
            new ApproveProtocolVersion(tenant, protocolVersion, signature, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);

        var effectivity = EffectivityId.New();
        await forms.Protocol.OkAsync(
            new DeclareEffectivity(tenant, effectivity, protocolVersion, EffectivityScope.Study(), forms.Tick(), KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        var ethicsBytes = Encoding.UTF8.GetBytes("ethics-200-obs");
        var ethicsVersion = ArtifactVersionId.New();
        await forms.Protocol.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                ethicsVersion,
                ArtifactKind.EthicsApproval,
                study,
                "Ethics approval",
                new ArtifactContent(ContentHash.OfBytes(ethicsBytes), ethicsBytes.Length, "application/pdf", "blob://ethics/200"),
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        await forms.Protocol.OkAsync(
            new ChangeEffectivityStatus(tenant, effectivity, EffectivityStatus.Effective, forms.Tick(), [ethicsVersion], KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);

        var studySite = await forms.Observations.AddStudySiteAsync(tenant, study, ct);
        var enrollments = new[]
        {
            await forms.Observations.ScreenAsync(tenant, studySite, ct),
            await forms.Observations.ScreenAsync(tenant, studySite, ct),
        };

        var openedForms = new List<(EnrollmentId Enrollment, CollectionInstanceId FormId)>(formCount);
        for (var f = 0; f < formCount; f++)
        {
            var enrollment = enrollments[f % enrollments.Length];
            var subject = new KernelObservationScenario.Subject(tenant, study, studySite, enrollment);
            var opened = await forms.Protocol.OkAsync(
                KernelCollectionScenario.Open(subject, CollectionInstanceId.New(), forms.Tick()),
                ct);
            openedForms.Add((enrollment, opened.CollectionInstanceId));
        }

        var formObservations = new List<(EnrollmentId Enrollment, ObservationId ObservationId)>(formCount * itemCount);
        foreach (var (enrollment, formId) in openedForms)
        {
            var values = items
                .Select((item, idx) => KernelCollectionScenario.Value(item.Id, KernelCollectionScenario.Mmhg(110m + idx)))
                .ToArray();
            var saved = await forms.Protocol.OkAsync(
                new RecordCollectedValues(tenant, formId, enrollment, values, KernelProtocolScenario.Key(), KernelCollectionScenario.SaveReason),
                ct);
            foreach (var v in saved.Values)
            {
                formObservations.Add((enrollment, v.ObservationId));
            }
        }

        // Drain setup, form-open, and initial page-save events so the timed pass projects 200 form-bound observation events.
        (await Projector().ProjectAsync(tenant, ct)).Should().BeGreaterThan(0);

        foreach (var (enrollment, observationId) in formObservations)
        {
            await forms.Protocol.OkAsync(
                new CorrectObservation(
                    tenant,
                    observationId,
                    enrollment,
                    KernelCollectionScenario.Mmhg(140m),
                    ExpectedVersion: 1,
                    KernelProtocolScenario.Key(),
                    KernelCollectionScenario.SaveReason),
                ct);
        }

        await using var harness = CreateProjectionHarness(new KernelBackgroundOptions());
        harness.Recorder.Reset();

        var sw = Stopwatch.StartNew();
        var projected = await harness.Projector.ProjectAsync(tenant, ct);
        sw.Stop();

        projected.Should().Be(200, "200 form-bound ObservationCorrected events must be projected in one pass");
        output.WriteLine(
            $"200-observation batch projection: {sw.Elapsed.TotalMilliseconds:F2} ms, " +
            $"connections={harness.Recorder.ConnectionsOpened}, " +
            $"efCommands={harness.Recorder.SqlCommands.Count}, " +
            $"setConfig={harness.Recorder.SetConfigStatements}, " +
            $"wireTotal={harness.Recorder.SqlCommands.Count + harness.Recorder.SetConfigStatements}");
        sw.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(5), "projecting 200 observations must stay well under ADR-2485's 5s target and the 9.41s baseline");
        harness.Recorder.ConnectionsOpened.Should().Be(1, "one leased connection serves the entire tenant pass");
        harness.Recorder.SetConfigStatements.Should().Be(2, "cadence.tenant_id is set once on open and cleared once on close");
        harness.Recorder.SqlCommands.Count.Should().BeLessThanOrEqualTo(15, "depth-bounded batched scope queries replace the 2,205 per-event queries");

        harness.Recorder.SqlCommands.Should().NotContain(sql => sql.Contains("protocol_versions", StringComparison.OrdinalIgnoreCase));
        harness.Recorder.SqlCommands.Should().NotContain(sql => sql.Contains("observation_revisions", StringComparison.OrdinalIgnoreCase));
        harness.Recorder.SqlCommands.Should().NotContain(sql => sql.Contains("concept_revisions", StringComparison.OrdinalIgnoreCase));
        harness.Recorder.SqlCommands.Should().NotContain(sql => sql.Contains("kernel.concepts", StringComparison.OrdinalIgnoreCase)
            || sql.Contains("\"concepts\"", StringComparison.OrdinalIgnoreCase));
        harness.Recorder.SqlCommands
            .Where(sql => sql.Contains("FROM kernel.collection_instances", StringComparison.OrdinalIgnoreCase)
                || sql.Contains("FROM \"kernel\".\"collection_instances\"", StringComparison.OrdinalIgnoreCase))
            .Should().NotContain(sql => sql.Contains("collection_instance_members", StringComparison.OrdinalIgnoreCase));

        await using (var db = fixture.CreateContext(tenant))
        {
            var obsEntries = await db.Set<ActivityEntryRecord>().AsNoTracking()
                .Where(a => a.TenantId == tenant && a.SubjectKind == NodeKinds.Observation)
                .ToListAsync(ct);
            obsEntries.Should().HaveCount(200);
            var tenantNode = NodeRef.For(tenant).ToString();
            var studyNode = NodeRef.For(study).ToString();
            var siteNode = NodeRef.For(studySite).ToString();
            foreach (var entry in obsEntries)
            {
                entry.Scope.Should().HaveCount(6);
                entry.Scope[0].Should().Be(tenantNode);
                entry.Scope[1].Should().Be(studyNode);
                entry.Scope[2].Should().Be(siteNode);
                entry.Scope[3].Should().StartWith("enrollment:");
                entry.Scope[4].Should().StartWith("collection_instance:");
                entry.Scope[5].Should().Be(NodeRef.Parse(entry.Subject!).Unversioned().ToString());
            }
        }

        await using var rawConn = await harness.DataSource.OpenConnectionAsync(ct);
        await using var checkCmd = rawConn.CreateCommand();
        checkCmd.CommandText = $"SELECT COALESCE(pg_catalog.current_setting('{TenantIsolationSql.TenantSetting}', true), '')";
        var setting = (string?)await checkCmd.ExecuteScalarAsync(ct);
        setting.Should().BeEmpty("CloseConnectionAsync in finally resets cadence.tenant_id before returning the connection");
    }

    /// <summary>
    /// When pending events exceed <see cref="KernelBackgroundOptions.ActivityBatchSize"/>, consecutive batches within
    /// the same pass advance a monotonic <c>(EnqueuedAt, Id)</c> keyset cursor—including across identical-timestamp
    /// ties—instead of rescanning from <c>highWater - ActivityLookBack</c>.
    /// </summary>
    [Fact(DisplayName = "Projection_AdvancesCursorAcrossConsecutiveBatchesWithoutRescanning")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionAdvancesCursorAcrossConsecutiveBatchesWithoutRescanning()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, _) = await scenario.NewStudyAsync(ct);

        // Project initial setup events so they remain inside the 5-minute look-back window while new batches run.
        (await Projector().ProjectAsync(tenant, ct)).Should().Be(3);

        // Record 6 organizations at the exact same clock tick (tie-broken by UUIDv7 Id) and 6 across later ticks.
        var createdOrgs = new List<OrganizationId>(12);
        for (var i = 0; i < 12; i++)
        {
            if (i >= 6)
            {
                fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            }

            var orgId = OrganizationId.New();
            await scenario.OkAsync(
                new RegisterOrganization(
                    tenant,
                    orgId,
                    $"CUR-{i:D2}-{orgId.Value:N}"[..20],
                    $"Cursor Org {i}",
                    OrganizationKind.Vendor,
                    KernelProtocolScenario.Key(),
                    KernelProtocolScenario.Reason),
                ct);
            createdOrgs.Add(orgId);
        }

        await using var harness = CreateProjectionHarness(new KernelBackgroundOptions { ActivityBatchSize = 4 });
        harness.Recorder.Reset();

        var written = await harness.Projector.ProjectAsync(tenant, ct);
        written.Should().Be(12);
        harness.Recorder.ConnectionsOpened.Should().Be(1);

        var outboxQueries = harness.Recorder.Commands
            .Where(c => c.Sql.Contains("outbox_messages", StringComparison.OrdinalIgnoreCase)
                && c.Sql.TrimStart().StartsWith("SELECT", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Batch 1 (4 rows), Batch 2 (4 rows), Batch 3 (4 rows), Batch 4 (0 rows -> terminates).
        outboxQueries.Should().HaveCount(4);
        outboxQueries[0].Sql.Should().NotContain("cursorId", "the first batch scans from the initial look-back bound");
        foreach (var followUp in outboxQueries.Skip(1))
        {
            followUp.Sql.Should().Contain("cursorEnqueuedAt", "subsequent batches advance the keyset EnqueuedAt cursor");
            followUp.Sql.Should().Contain("cursorId", "subsequent batches break ties with the keyset Id cursor");
        }

        var stream = await ReadAsync(tenant, new ActivityQuery(Limit: ActivityQuery.MaxLimit), ct);
        var orgSubjects = stream.Entries
            .Where(e => e.SubjectKind == NodeKinds.Organization && e.Subject is not null)
            .Select(e => e.Subject!.Id)
            .ToList();
        orgSubjects.Should().Contain(createdOrgs.Select(o => o.Value));
    }

    /// <summary>
    /// Full-history <see cref="KernelActivityProjector.RebuildAsync"/> from <see cref="DateTimeOffset.MinValue"/>
    /// preserves exact zoom-path scope membership across all 38 registered <see cref="NodeKinds"/>, recovers events
    /// older than <see cref="KernelBackgroundOptions.ActivityLookBack"/>, and preserves <c>K-AUTH-4</c> blinding and
    /// site-permission masks under <see cref="GrantNodeVisibility"/>.
    /// </summary>
    [Fact(DisplayName = "RebuildAsync_PreservesExactScopesOrderingAndBlindingAcrossAll38NodeKinds")]
    [KernelRule("K-EVT-3")]
    [KernelRule("K-AUTH-4")]
    public async Task RebuildAsyncPreservesExactScopesOrderingAndBlindingAcrossAll38NodeKinds()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var world = await new KernelSignedTargetsScenario(fixture).CreateAsync(ct);
        var tenant = world.Tenant;
        var study = world.Study;
        var scenario = new KernelProtocolScenario(fixture);

        // Create instances and commands for the remaining NodeKinds not already in KernelSignedTargetsScenario.
        var personId = await scenario.OkAsync(
            new RegisterPerson(tenant, PersonId.New(), KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        var membershipId = await scenario.OkAsync(
            new RegisterTenantMembership(tenant, TenantMembershipId.New(), personId, KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);

        var siteReader = Actor.Person("site-crc@cadence.test");
        var unblindedReader = Actor.Person("unblinded- safety@cadence.test".Replace(" ", string.Empty, StringComparison.Ordinal));
        var roleState = await scenario.OkAsync(
            new DefineRole(
                tenant,
                RoleId.New(),
                "SITE_CRC",
                "Site Clinical Research Coordinator",
                ["observation.record"],
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var siteGrantState = await scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                siteReader,
                Capability: null,
                roleState.RoleId,
                AuthorityScope.StudySite(world.StudySite),
                fixture.Clock.UtcNow.AddDays(-1),
                ValidTo: null,
                WithGrantOption: false,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        await scenario.OkAsync(
            new IssueGrant(
                tenant,
                GrantId.New(),
                unblindedReader,
                "enrollment.unblind",
                RoleId: null,
                AuthorityScope.Study(study),
                fixture.Clock.UtcNow.AddDays(-1),
                ValidTo: null,
                WithGrantOption: false,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        var trainingBytes = Encoding.UTF8.GetBytes("gcp-certificate");
        var trainingVersion = ArtifactVersionId.New();
        await scenario.OkAsync(
            new RegisterArtifact(
                tenant,
                ArtifactId.New(),
                trainingVersion,
                ArtifactKind.TrainingRecord,
                StudyId: null,
                "GCP Certificate",
                new ArtifactContent(ContentHash.OfBytes(trainingBytes), trainingBytes.Length, "application/pdf", "blob://training/gcp"),
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var qualificationState = await scenario.OkAsync(
            new RecordQualification(
                tenant,
                QualificationId.New(),
                siteReader,
                QualificationKind.Training,
                "gcp",
                ProtocolVersionId: null,
                trainingVersion,
                fixture.Clock.UtcNow.AddDays(-10),
                ValidTo: null,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var requirementState = await scenario.OkAsync(
            new DefineQualificationRequirement(
                tenant,
                QualificationRequirementId.New(),
                "observation.record",
                "gcp",
                ProtocolVersionId: null,
                AuthorityScope.Study(study),
                fixture.Clock.UtcNow.AddDays(-1),
                ValidTo: null,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        var codeSystemId = await scenario.OkAsync(
            new RegisterCodeSystem(
                tenant,
                CodeSystemId.New(),
                "https://terminology.sponsor.test/all38",
                "Sponsor Dictionary",
                "Sponsor",
                LicenseClass.Open,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var codeSystemVersionId = await scenario.OkAsync(
            new ImportCodeSystemVersion(
                tenant,
                CodeSystemVersionId.New(),
                codeSystemId,
                "2026-01",
                new DateOnly(2026, 1, 15),
                new TerminologyPackage(new string('b', 64), "dict.json", "https://terminology.sponsor.test/all38/2026-01.json", 256, "json"),
                [new CodeSystemEntryData("ARM_A", "Active Treatment Arm")],
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var blindedConcept = await scenario.OkAsync(
            new DefineConcept(
                tenant,
                ConceptId.New(),
                ConceptOrigin.Sponsor,
                null,
                ConceptKind.BiomedicalConcept,
                "Treatment assignment",
                "Randomized treatment arm allocation.",
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var conceptMappingId = await scenario.OkAsync(
            new MapConcept(
                tenant,
                ConceptMappingId.New(),
                blindedConcept,
                new Coding(codeSystemVersionId, "ARM_A"),
                MappingRelation.Exact,
                "Randomization schedule specification",
                Confirmed: true,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);
        var blindedObservationState = await scenario.OkAsync(
            new RecordObservation(
                tenant,
                ObservationId.New(),
                world.Enrollment,
                blindedConcept,
                new CodedValue(codeSystemVersionId, "ARM_A"),
                fixture.Clock.UtcNow.AddMinutes(-1),
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        var workQueueState = await scenario.OkAsync(
            new DefineWorkQueue(
                tenant,
                WorkQueueDefinitionId.New(),
                "protocol_approvals",
                "Protocol approvals",
                "protocol.approve",
                VerbClass.Approve,
                KernelWorkItemSources.ProtocolVersionsInReview,
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        var subscriptionId = await scenario.OkAsync(
            new ProvisionSubscription(
                tenant,
                SubscriptionId.New(),
                CommercialTier.Select,
                SubscriptionStatus.Trialing,
                fixture.Clock.UtcNow.AddDays(30),
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        // Add a second study site and enrollment so siteReader (granted only world.StudySite) masks it as NotPermitted.
        OrganizationId sponsorId;
        SiteId existingSiteId;
        ProtocolElementId protocolElementId;
        ValidationRunId validationRunId;
        FormVersionSnapshotId snapshotId;
        ProductEntitlementId entitlementId;
        await using (var db = fixture.CreateContext(tenant))
        {
            sponsorId = await db.Studies.AsNoTracking().Where(s => s.Id == study).Select(s => s.SponsorId).SingleAsync(ct);
            existingSiteId = await db.Sites.AsNoTracking().Where(s => s.TenantId == tenant).Select(s => s.Id).FirstAsync(ct);
            var elementGuid = await db.LineageEdges.AsNoTracking()
                .Where(e => e.TenantId == tenant && e.ToKind == NodeKinds.ProtocolElement)
                .Select(e => e.ToId)
                .FirstAsync(ct);
            protocolElementId = ProtocolElementId.FromGuid(elementGuid);
            validationRunId = await db.Set<ValidationRun>().AsNoTracking()
                .Where(r => r.TenantId == tenant && r.StudyId == study)
                .Select(r => r.Id)
                .FirstAsync(ct);
            snapshotId = await db.FormVersionSnapshots.AsNoTracking()
                .Where(s => s.TenantId == tenant && s.StudyId == study)
                .Select(s => s.Id)
                .FirstOrDefaultAsync(ct);
            entitlementId = await db.Set<ProductEntitlement>().AsNoTracking()
                .Where(e => e.TenantId == tenant && e.SubscriptionId == subscriptionId)
                .Select(e => e.Id)
                .FirstAsync(ct);
        }

        if (snapshotId.IsEmpty)
        {
            snapshotId = FormVersionSnapshotId.New();
            await fixture.SeedAsync(new FormVersionSnapshot(
                snapshotId,
                tenant,
                study,
                world.ProtocolVersion,
                "1.0",
                KernelCollectionScenario.SpecId,
                ContentHash.Compute("snapshot-form"),
                "<openrosa/>",
                "{}",
                recordedAt: fixture.Clock.UtcNow));
        }

        var otherSite = new Site(SiteId.New(), tenant, sponsorId, $"SITE-B-{Guid.NewGuid():N}"[..16], "Second Site", "FR", KernelPostgresFixture.ActorId, KernelProtocolScenario.Reason);
        var otherStudySite = new StudySite(StudySiteId.New(), tenant, study, otherSite.Id, "Active", KernelPostgresFixture.ActorId, KernelProtocolScenario.Reason);
        await fixture.SeedAsync(otherSite, otherStudySite);
        var otherParticipant = await scenario.OkAsync(
            new RegisterParticipant(tenant, ParticipantId.New(), KernelProtocolScenario.Key(), KernelProtocolScenario.Reason),
            ct);
        SubjectCode.TryFrom("FR-901", out var otherSubjectCode).Should().BeTrue();
        var otherEnrollmentState = await scenario.OkAsync(
            new ScreenParticipant(
                tenant,
                EnrollmentId.New(),
                otherParticipant,
                otherStudySite.Id,
                otherSubjectCode,
                fixture.Clock.UtcNow.AddSeconds(-10),
                KernelProtocolScenario.Key(),
                KernelProtocolScenario.Reason),
            ct);

        // Seed FormQuery lineage (governed by world.Enrollment) and ensure outbox envelopes exist for any sub-entity kinds.
        var formQueryId = FormQueryId.New();
        var activityId = Guid.CreateVersion7();
        var recordedNow = fixture.Clock.UtcNow;
        await fixture.SeedAsync(
            new LineageNodeRecord
            {
                TenantId = tenant,
                Kind = NodeKinds.FormQuery,
                NodeId = formQueryId.Value,
                Version = 1,
                Derived = false,
                ActivityId = activityId,
                RecordedAt = recordedNow,
            },
            new LineageEdgeRecord
            {
                Id = Guid.CreateVersion7(),
                TenantId = tenant,
                FromKind = NodeKinds.Enrollment,
                FromId = world.Enrollment.Value,
                FromVersion = 1,
                ToKind = NodeKinds.FormQuery,
                ToId = formQueryId.Value,
                ToVersion = 1,
                Kind = LineageEdgeKind.GovernedBy,
                ActivityId = activityId,
                RecordedAt = recordedNow,
            });

        NodeRef[] representativeNodesForAll38Kinds =
        [
            NodeRef.For(tenant, 1),
            NodeRef.For(sponsorId, 1),
            NodeRef.For(personId, 1),
            NodeRef.For(existingSiteId, 1),
            NodeRef.For(study, 1),
            NodeRef.For(world.StudySite, 1),
            NodeRef.For(otherParticipant, 1),
            NodeRef.For(world.Enrollment, 1),
            NodeRef.For(world.ProtocolVersion, 3),
            NodeRef.For(world.FormObservation, 1),
            NodeRef.For(world.VerificationAssertion, 1),
            NodeRef.For(world.CollectionInstance, 1),
            NodeRef.For(world.ProtocolVersionAttestation, 1),
            NodeRef.For(world.StudyArtifact, 1),
            NodeRef.For(world.StudyArtifactVersion, 1),
            NodeRef.For(roleState.RoleId, 1),
            NodeRef.For(siteGrantState.GrantId, 1),
            NodeRef.For(qualificationState.QualificationId, 1),
            NodeRef.For(requirementState.RequirementId, 1),
            NodeRef.For((await EffectivityIdForAsync(tenant, study, ct)), 1),
            NodeRef.For(membershipId, 1),
            NodeRef.For(codeSystemId, 1),
            NodeRef.For(codeSystemVersionId, 1),
            NodeRef.For(blindedConcept.ConceptId, 1),
            NodeRef.For(conceptMappingId, 1),
            NodeRef.For(world.StandardVersion, 1),
            NodeRef.For(world.LibraryItem, 1),
            NodeRef.For((await StudyStandardsProfileIdForAsync(tenant, study, ct)), 1),
            NodeRef.For(workQueueState.WorkQueueDefinitionId, 1),
            NodeRef.For(validationRunId, 1),
            NodeRef.For(world.ValidationFinding, 1),
            NodeRef.For(protocolElementId, 1),
            NodeRef.For(world.Proposal, 1),
            NodeRef.For(snapshotId, 1),
            NodeRef.For(formQueryId, 1),
            NodeRef.For(subscriptionId, 1),
            NodeRef.For(entitlementId, 1),
            NodeRef.For(world.AttestedTaskConfiguration, 1),
            NodeRef.For(Cadence.Kernel.Notifications.ClinicalNotificationSubscriptionId.New(), 1),
        ];

        representativeNodesForAll38Kinds.Select(n => n.Kind).Should().BeEquivalentTo(
            NodeKinds.All,
            "the regression suite must exercise every registered NodeKind in NodeKinds.All");

        // Ensure every representative node across all 38 kinds appears as an outbox event Subject in kernel.outbox_messages.
        HashSet<NodeRef> existingOutboxSubjects;
        await using (var db = fixture.CreateContext(tenant))
        {
            var envelopes = await db.OutboxMessages.AsNoTracking()
                .Where(o => o.TenantId == tenant)
                .Select(o => o.Envelope)
                .ToListAsync(ct);
            existingOutboxSubjects = envelopes
                .Select(json => JsonSerializer.Deserialize<EventEnvelope>(json, JsonSerializerOptions.Web)?.Subject?.Unversioned())
                .Where(s => s is not null)
                .Select(s => s!)
                .ToHashSet();
        }

        var missingSubjectNodes = representativeNodesForAll38Kinds
            .Where(n => !existingOutboxSubjects.Contains(n.Unversioned()))
            .ToList();
        if (missingSubjectNodes.Count > 0)
        {
            var syntheticOutboxRows = missingSubjectNodes
                .Select((subjectRef, idx) => BuildSyntheticOutboxMessage(
                    tenant,
                    "execution.ScopeRegressionRecorded",
                    subjectRef,
                    recordedNow.AddMilliseconds(idx + 1)))
                .ToArray();
            await fixture.SeedAsync([.. syntheticOutboxRows.Cast<object>()]);
        }

        // Initial pass projects everything currently in the outbox.
        (await Projector().ProjectAsync(tenant, ct)).Should().BeGreaterThan(0);

        // Insert a historical event 45 minutes before high-water: ProjectAsync (5m look-back) skips it, RebuildAsync catches it.
        var historicalOrg = new Organization(
            OrganizationId.New(),
            tenant,
            "HIST-ORG",
            "Historical Sponsor",
            OrganizationKind.Sponsor,
            KernelPostgresFixture.ActorId,
            KernelProtocolScenario.Reason);
        var historicalOutbox = BuildSyntheticOutboxMessage(
            tenant,
            "OrganizationRegistered",
            NodeRef.For(historicalOrg.Id, 1),
            recordedNow.AddMinutes(-45));
        await fixture.SeedAsync(historicalOrg, historicalOutbox);

        (await Projector().ProjectAsync(tenant, ct)).Should().Be(0, "ProjectAsync scans only highWater - ActivityLookBack");
        (await Projector().RebuildAsync(tenant, ct)).Should().Be(1, "RebuildAsync scans from DateTimeOffset.MinValue");

        // Verify every one of the 38 NodeKinds has an ActivityEntryRecord whose Scope matches single-node GetZoomPathAsync.
        var navigator = new KernelNavigator(new KernelScopeGraph(fixture.TenantContexts));
        List<ActivityEntryRecord> baselineRows;
        await using (var db = fixture.CreateContext(tenant))
        {
            baselineRows = await db.Set<ActivityEntryRecord>().AsNoTracking()
                .Where(a => a.TenantId == tenant)
                .OrderBy(a => a.Recorded).ThenBy(a => a.EventId)
                .ToListAsync(ct);
        }

        baselineRows.Select(r => r.SubjectKind).Where(k => k is not null).Distinct()
            .Should().BeEquivalentTo(NodeKinds.All);

        foreach (var node in representativeNodesForAll38Kinds)
        {
            var zoom = await navigator.GetZoomPathAsync(tenant, node, ct);
            var expectedScope = zoom is null || zoom.Count == 0
                ? new[] { NodeRef.For(tenant).ToString(), node.Unversioned().ToString() }
                : zoom.Where(s => s.Ref is not null).Select(s => s.Ref!.Unversioned().ToString()).ToArray();
            var matchingEntries = baselineRows
                .Where(r => r.Subject is not null && NodeRef.Parse(r.Subject).Unversioned() == node.Unversioned())
                .ToList();
            matchingEntries.Should().NotBeEmpty($"node {node} ({node.Kind}) must be projected into activity_entries");
            foreach (var entry in matchingEntries)
            {
                entry.Scope.Should().Equal(expectedScope, $"projected scope for {node.Kind} ({node}) must match GetZoomPathAsync");
            }
        }

        // Snapshot GrantNodeVisibility reads before rebuild (K-AUTH-4 Blinded + site-scoped NotPermitted + unblinded).
        var grantVisibility = new GrantNodeVisibility(fixture.AuthorityStore, fixture.Clock);
        var blindedObservationRef = NodeRef.For(blindedObservationState.ObservationId);
        var otherEnrollmentRef = NodeRef.For(otherEnrollmentState.EnrollmentId);

        ActivityPage preRebuildSitePage;
        ActivityPage preRebuildUnblindedPage;
        var savedActor = fixture.CurrentActor.Actor;
        try
        {
            fixture.CurrentActor.Actor = siteReader;
            preRebuildSitePage = await ReadAsync(
                tenant,
                new ActivityQuery(Scope: NodeRef.For(study), Limit: ActivityQuery.MaxLimit),
                ct,
                grantVisibility);

            fixture.CurrentActor.Actor = unblindedReader;
            preRebuildUnblindedPage = await ReadAsync(
                tenant,
                new ActivityQuery(Scope: NodeRef.For(study), Limit: ActivityQuery.MaxLimit),
                ct,
                grantVisibility);
        }
        finally
        {
            fixture.CurrentActor.Actor = savedActor;
        }

        var blindedEventId = preRebuildUnblindedPage.Entries
            .Single(e => e.Subject?.Unversioned() == blindedObservationRef).EventId;
        var otherSiteEventId = preRebuildUnblindedPage.Entries
            .Single(e => e.Subject?.Unversioned() == otherEnrollmentRef).EventId;

        preRebuildSitePage.Entries.Single(e => e.EventId == blindedEventId)
            .Should().Match<ActivityEntry>(e => e.Subject == null && e.Masked == MaskReason.Blinded);
        preRebuildSitePage.Entries.Single(e => e.EventId == otherSiteEventId)
            .Should().Match<ActivityEntry>(e => e.Subject == null && e.Masked == MaskReason.NotPermitted);

        // Simulate recreating kernel.activity_entries from retained outbox history across small multi-batch passes.
        await using (var admin = new NpgsqlConnection(fixture.AdminConnectionString!))
        {
            await admin.OpenAsync(ct);
            await using var clearCmd = new NpgsqlCommand(
                """
                ALTER TABLE kernel.activity_entries DISABLE TRIGGER USER;
                DELETE FROM kernel.activity_entries WHERE tenant_id = @tenant;
                ALTER TABLE kernel.activity_entries ENABLE TRIGGER USER;
                """,
                admin);
            clearCmd.Parameters.AddWithValue("tenant", tenant.Value);
            await clearCmd.ExecuteNonQueryAsync(ct);
        }

        var smallBatchProjector = new KernelActivityProjector(
            fixture.TenantContexts,
            navigator,
            new KernelBackgroundOptions { ActivityBatchSize = 7 });

        var rebuiltCount = await smallBatchProjector.RebuildAsync(tenant, ct);
        rebuiltCount.Should().Be(baselineRows.Count);
        (await smallBatchProjector.RebuildAsync(tenant, ct)).Should().Be(0, "RebuildAsync is idempotent once caught up");

        List<ActivityEntryRecord> rebuiltRows;
        await using (var db = fixture.CreateContext(tenant))
        {
            rebuiltRows = await db.Set<ActivityEntryRecord>().AsNoTracking()
                .Where(a => a.TenantId == tenant)
                .OrderBy(a => a.Recorded).ThenBy(a => a.EventId)
                .ToListAsync(ct);
        }

        rebuiltRows.Should().BeEquivalentTo(baselineRows, opts => opts.WithStrictOrdering());

        try
        {
            fixture.CurrentActor.Actor = siteReader;
            var postRebuildSitePage = await ReadAsync(
                tenant,
                new ActivityQuery(Scope: NodeRef.For(study), Limit: ActivityQuery.MaxLimit),
                ct,
                grantVisibility);

            fixture.CurrentActor.Actor = unblindedReader;
            var postRebuildUnblindedPage = await ReadAsync(
                tenant,
                new ActivityQuery(Scope: NodeRef.For(study), Limit: ActivityQuery.MaxLimit),
                ct,
                grantVisibility);

            postRebuildSitePage.Should().BeEquivalentTo(preRebuildSitePage, opts => opts.WithStrictOrdering());
            postRebuildUnblindedPage.Should().BeEquivalentTo(preRebuildUnblindedPage, opts => opts.WithStrictOrdering());
        }
        finally
        {
            fixture.CurrentActor.Actor = savedActor;
        }
    }

    /// <summary>
    /// <see cref="KernelActivityProjectionService"/> acquires the <c>activity-projection</c> session leader lock via
    /// <see cref="IKernelLeaderLock"/> so a standby replica skips passes while another replica holds the lock and takes
    /// over once the lock is released.
    /// </summary>
    [Fact(DisplayName = "ProjectionService_AcquiresLeaderLockSoOnlyOneReplicaRunsPass")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionServiceAcquiresLeaderLockSoOnlyOneReplicaRunsPass()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, _) = await scenario.NewStudyAsync(ct);

        var connection = new KernelConnectionString(fixture.ConnectionString!);
        var leaderA = new KernelLeaderLock(connection);
        var leaderB = new KernelLeaderLock(connection);

        var lockAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseLock = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var holderTask = leaderA.TryRunAsync(
            KernelActivityProjectionService.LeaderJobName,
            async token =>
            {
                lockAcquired.SetResult();
                await releaseLock.Task.WaitAsync(token);
            },
            ct);
        await lockAcquired.Task.WaitAsync(ct);

        var options = new KernelBackgroundOptions { ActivityInterval = TimeSpan.FromMilliseconds(40) };
        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddSingleton(options)
            .AddSingleton<IKernelLeaderLock>(leaderB)
            .AddScoped(_ => new KernelActivityProjector(
                fixture.TenantContexts,
                new KernelNavigator(new KernelScopeGraph(fixture.TenantContexts)),
                options))
            .BuildServiceProvider();

        using var service = new KernelActivityProjectionService(
            provider.GetRequiredService<IServiceScopeFactory>(),
            leaderB,
            options,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<KernelActivityProjectionService>.Instance);

        await service.StartAsync(ct);
        try
        {
            await Task.Delay(150, ct);
            await using (var db = fixture.CreateContext(tenant))
            {
                (await db.Set<ActivityEntryRecord>().AsNoTracking().CountAsync(a => a.TenantId == tenant, ct))
                    .Should().Be(0, "standby replica must skip passes while leaderA holds activity-projection");
            }

            releaseLock.SetResult();
            (await holderTask).Should().BeTrue();

            var deadline = Stopwatch.StartNew();
            var projectedCount = 0;
            while (deadline.Elapsed < TimeSpan.FromSeconds(5))
            {
                await using var db = fixture.CreateContext(tenant);
                projectedCount = await db.Set<ActivityEntryRecord>().AsNoTracking().CountAsync(a => a.TenantId == tenant, ct);
                if (projectedCount >= 3)
                {
                    break;
                }

                await Task.Delay(40, ct);
            }

            projectedCount.Should().BeGreaterThanOrEqualTo(3, "standby replica takes the leader lock and projects once leaderA releases it");
        }
        finally
        {
            releaseLock.TrySetResult();
            await service.StopAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// <see cref="IndexOutboxMessagesForActivityProjection"/> emits non-transactional <c>CONCURRENTLY</c> DDL, keeps
    /// clinical command writes (<c>INSERT INTO kernel.outbox_messages</c>) unblocked while the index build is active on
    /// PostgreSQL, drops cleanly on <c>Down</c>, and recovers from an interrupted <c>indisvalid = false</c> index on retry.
    /// </summary>
    [Fact(DisplayName = "OutboxIndexMigration_BuildsConcurrentlyWithoutBlockingCommandWritesAndRecoversFromInvalidIndex")]
    [KernelRule("K-EVT-3")]
    public async Task OutboxIndexMigrationBuildsConcurrentlyWithoutBlockingCommandWritesAndRecoversFromInvalidIndex()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        const string indexName = "IX_outbox_messages_tenant_id_enqueued_at_id";

        string targetMigrationId;
        string downSql;
        await using (var inspectDb = fixture.CreateAdminContext())
        {
            var sqlGenerator = inspectDb.GetService<IMigrationsSqlGenerator>();
            var migration = new IndexOutboxMessagesForActivityProjection();
            var upCommands = sqlGenerator.Generate(migration.UpOperations, inspectDb.Model);
            var downCommands = sqlGenerator.Generate(migration.DownOperations, inspectDb.Model);

            upCommands.Should().HaveCount(2);
            upCommands.Should().OnlyContain(cmd => cmd.TransactionSuppressed, "CONCURRENTLY index DDL must execute outside a transaction");
            upCommands[0].CommandText.Should().Contain($"DROP INDEX CONCURRENTLY IF EXISTS kernel.\"{indexName}\"");
            upCommands[1].CommandText.Should().Contain($"CREATE INDEX CONCURRENTLY \"{indexName}\" ON kernel.outbox_messages (tenant_id, enqueued_at, id)");

            downCommands.Should().ContainSingle().Which.TransactionSuppressed.Should().BeTrue();
            downSql = downCommands[0].CommandText;
            downSql.Should().Contain($"DROP INDEX CONCURRENTLY IF EXISTS kernel.\"{indexName}\"");

            var allMigrations = inspectDb.Database.GetMigrations().ToList();
            targetMigrationId = allMigrations.Single(m => m.EndsWith("_" + nameof(IndexOutboxMessagesForActivityProjection), StringComparison.Ordinal));
            var targetIndex = allMigrations.IndexOf(targetMigrationId);
            targetIndex.Should().BeGreaterThan(0);
        }

        var serverAdminBuilder = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!) { Database = "postgres" };
        var serverAdminConnectionString = serverAdminBuilder.ConnectionString;
        var tempDbName = $"cadence_outbox_mig_{Guid.NewGuid():N}";
        var tempAppRole = $"{tempDbName}_app";
        var tempPassword = Guid.NewGuid().ToString("N");

        await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConnectionString, $"CREATE DATABASE \"{tempDbName}\"", ct);
        await PostgresTestServer.ExecuteAdminDdlAsync(
            serverAdminConnectionString,
            $"CREATE ROLE \"{tempAppRole}\" LOGIN NOSUPERUSER NOBYPASSRLS NOCREATEDB NOCREATEROLE PASSWORD '{tempPassword}'",
            ct);

        var tempAdminConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!)
        {
            Database = tempDbName,
        }.ConnectionString;
        var tempAppConn = new NpgsqlConnectionStringBuilder(fixture.AdminConnectionString!)
        {
            Database = tempDbName,
            Username = tempAppRole,
            Password = tempPassword,
        }.ConnectionString;

        try
        {
            await KernelDatabase.MigrateAsync(tempAdminConn, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(tempAdminConn, downSql, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(
                tempAdminConn,
                $"DELETE FROM kernel.\"{KernelDatabase.MigrationsHistoryTable}\" WHERE \"MigrationId\" = '{targetMigrationId}';",
                ct);

            await PostgresTestServer.ExecuteAdminDdlAsync(tempAdminConn, KernelDatabase.GrantAppRoleSql(tempAppRole), ct);
            (await QueryIndexValidityAsync(tempAdminConn, indexName, ct)).Should().BeNull("target outbox history index has not been built yet");

            await using var appServices = new ServiceCollection()
                .AddLogging()
                .AddSingleton<IClock>(fixture.Clock)
                .AddSingleton<ICurrentActor>(fixture.CurrentActor)
                .AddSingleton<IAuthorizer>(fixture.Authorizer)
                .AddSingleton<IAuthorizationProbe>(fixture.AuthorizationProbe)
                .AddSingleton<INodeVisibility>(fixture.Visibility)
                .AddSingleton<IKernelEventPublisher>(fixture.Publisher)
                .AddKernelPersistence(tempAppConn)
                .AddKernelScopeGraph()
                .AddKernelNavigation()
                .AddKernelCommandPipeline()
                .BuildServiceProvider();

            Task<CommandResult<TResponse>> SendAppCommandAsync<TResponse>(ICommand<TResponse> command)
                where TResponse : notnull
            {
                return ExecuteScopedSendAsync(appServices, command, ct);
            }

            var suffix = Guid.NewGuid().ToString("N")[..8];
            var tenant = TenantId.New();
            (await SendAppCommandAsync(new ProvisionTenant(tenant, $"MIG-{suffix}", $"Migration Tenant {suffix}", $"mig-tenant-{suffix}", KernelProtocolScenario.Reason)))
                .IsSuccess.Should().BeTrue();
            var initialSponsor = OrganizationId.New();
            (await SendAppCommandAsync(new RegisterOrganization(tenant, initialSponsor, $"SP-{suffix}", "Initial Sponsor", OrganizationKind.Sponsor, $"mig-sp-{suffix}", KernelProtocolScenario.Reason)))
                .IsSuccess.Should().BeTrue();

            // Seed retained outbox history before building the index online.
            var now = fixture.Clock.UtcNow;
            await using (var seedAdmin = new NpgsqlConnection(tempAdminConn))
            {
                await seedAdmin.OpenAsync(ct);
                await using var seedCmd = new NpgsqlCommand(
                    """
                    WITH generated AS (
                        SELECT
                            gen_random_uuid() AS id,
                            gen_random_uuid() AS event_id,
                            @now - interval '7 days' + (gs * interval '1 second') AS enqueued_at
                        FROM generate_series(1, 2000) AS gs
                    )
                    INSERT INTO kernel.outbox_messages (id, event_id, tenant_id, stream_key, type, envelope, enqueued_at, dispatched_at, attempts)
                    SELECT
                        g.id,
                        g.event_id,
                        @tenant,
                        'tenant:' || @tenant::text,
                        'OrganizationRegistered',
                        jsonb_build_object(
                            'eventId', g.event_id,
                            'type', 'OrganizationRegistered',
                            'schemaVersion', 1,
                            'tenant', @tenant,
                            'recorded', g.enqueued_at,
                            'actor', 'mig@cadence.test',
                            'activityId', g.id,
                            'correlationId', g.id,
                            'payload', '{}'::jsonb),
                        g.enqueued_at,
                        g.enqueued_at,
                        1
                    FROM generated AS g;
                    """,
                    seedAdmin);
                seedCmd.Parameters.AddWithValue("tenant", tenant.Value);
                seedCmd.Parameters.AddWithValue("now", now);
                await seedCmd.ExecuteNonQueryAsync(ct);
            }

            // Hold an older REPEATABLE READ snapshot so PostgreSQL's CREATE INDEX CONCURRENTLY advances into its
            // snapshot-wait phase while actively holding ShareUpdateExclusiveLock on kernel.outbox_messages.
            await using (var snapshotHolder = new NpgsqlConnection(tempAdminConn))
            {
                await snapshotHolder.OpenAsync(ct);
                await ExecuteRawSqlAsync(snapshotHolder, "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ; SELECT COUNT(*) FROM kernel.tenants;", ct);

                var migrateTask = KernelDatabase.MigrateAsync(tempAdminConn, ct);
                try
                {
                    var builderPid = await WaitForActiveConcurrentIndexBuildAsync(tempAdminConn, ct);
                    builderPid.Should().BeGreaterThan(0);
                    migrateTask.IsCompleted.Should().BeFalse("CREATE INDEX CONCURRENTLY must still be in progress while clinical commands execute");

                    // Execute live clinical commands that append to kernel.outbox_messages while the concurrent index build holds its lock.
                    var liveOrg = OrganizationId.New();
                    var orgResult = await SendAppCommandAsync(
                        new RegisterOrganization(
                            tenant,
                            liveOrg,
                            $"LIVE-{suffix}",
                            "Concurrent Write CRO",
                            OrganizationKind.Vendor,
                            $"mig-live-org-{suffix}",
                            KernelProtocolScenario.Reason))
                        .WaitAsync(TimeSpan.FromSeconds(5), ct);
                    orgResult.IsSuccess.Should().BeTrue("clinical command writes must not block behind CREATE INDEX CONCURRENTLY");

                    var studyResult = await SendAppCommandAsync(
                        new RegisterStudy(
                            tenant,
                            StudyId.New(),
                            initialSponsor,
                            $"ST-{suffix}",
                            "Concurrent Write Study",
                            "Phase 2",
                            $"mig-live-study-{suffix}",
                            KernelProtocolScenario.Reason))
                        .WaitAsync(TimeSpan.FromSeconds(5), ct);
                    studyResult.IsSuccess.Should().BeTrue("study registration appending to outbox_messages must succeed during the online index build");
                }
                finally
                {
                    await ExecuteRawSqlAsync(snapshotHolder, "COMMIT;", CancellationToken.None);
                }

                await migrateTask;
            }

            (await QueryIndexValidityAsync(tempAdminConn, indexName, ct)).Should().BeTrue("completed online build marks the index valid");
            (await IsMigrationRecordedAsync(tempAdminConn, targetMigrationId, ct)).Should().BeTrue();

            // Execute Down() DDL online, remove migration record, then simulate an interrupted build leaving indisvalid = false.
            await PostgresTestServer.ExecuteAdminDdlAsync(tempAdminConn, downSql, ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(
                tempAdminConn,
                $"DELETE FROM kernel.\"{KernelDatabase.MigrationsHistoryTable}\" WHERE \"MigrationId\" = '{targetMigrationId}';",
                ct);

            (await QueryIndexValidityAsync(tempAdminConn, indexName, ct)).Should().BeNull("Down migration drops the index online");

            await using (var snapshotHolder = new NpgsqlConnection(tempAdminConn))
            {
                await snapshotHolder.OpenAsync(ct);
                await ExecuteRawSqlAsync(snapshotHolder, "BEGIN TRANSACTION ISOLATION LEVEL REPEATABLE READ; SELECT COUNT(*) FROM kernel.tenants;", ct);

                var interruptedMigrateTask = KernelDatabase.MigrateAsync(tempAdminConn, ct);
                try
                {
                    var builderPid = await WaitForActiveConcurrentIndexBuildAsync(tempAdminConn, ct);
                    await using var cancelConn = new NpgsqlConnection(tempAdminConn);
                    await cancelConn.OpenAsync(ct);
                    await using var cancelCmd = new NpgsqlCommand("SELECT pg_cancel_backend(@pid);", cancelConn);
                    cancelCmd.Parameters.AddWithValue("pid", builderPid);
                    await cancelCmd.ExecuteNonQueryAsync(ct);

                    var failedAct = () => interruptedMigrateTask;
                    (await failedAct.Should().ThrowAsync<PostgresException>())
                        .Which.SqlState.Should().Be(PostgresErrorCodes.QueryCanceled);
                }
                finally
                {
                    await ExecuteRawSqlAsync(snapshotHolder, "COMMIT;", CancellationToken.None);
                }
            }

            (await QueryIndexValidityAsync(tempAdminConn, indexName, ct))
                .Should().BeFalse("an interrupted CREATE INDEX CONCURRENTLY leaves an INVALID index catalog entry behind");
            (await IsMigrationRecordedAsync(tempAdminConn, targetMigrationId, ct))
                .Should().BeFalse("failed migration must not be recorded in __ef_migrations_history");

            // Retrying MigrateAsync drops the invalid index CONCURRENTLY without blocking clinical writes and builds a valid index.
            await KernelDatabase.MigrateAsync(tempAdminConn, ct);

            (await QueryIndexValidityAsync(tempAdminConn, indexName, ct))
                .Should().BeTrue("retrying MigrateAsync drops the invalid remnant online and builds a valid index");
            (await IsMigrationRecordedAsync(tempAdminConn, targetMigrationId, ct)).Should().BeTrue();

            var postRetryOrg = OrganizationId.New();
            (await SendAppCommandAsync(new RegisterOrganization(tenant, postRetryOrg, $"POST-{suffix}", "Post Retry Lab", OrganizationKind.Vendor, $"mig-post-{suffix}", KernelProtocolScenario.Reason)))
                .IsSuccess.Should().BeTrue();
        }
        finally
        {
            using (var appPool = new NpgsqlConnection(tempAppConn))
            {
                NpgsqlConnection.ClearPool(appPool);
            }

            using (var adminPool = new NpgsqlConnection(tempAdminConn))
            {
                NpgsqlConnection.ClearPool(adminPool);
            }

            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConnectionString, $"DROP DATABASE IF EXISTS \"{tempDbName}\" WITH (FORCE)", ct);
            await PostgresTestServer.ExecuteAdminDdlAsync(serverAdminConnectionString, $"DROP ROLE IF EXISTS \"{tempAppRole}\"", ct);
        }
    }

    /// <summary>
    /// When a concurrent writer wins part of a batch and triggers <c>23505</c> (<see cref="PostgresErrorCodes.UniqueViolation"/>),
    /// <c>ProjectIndividuallyAsync</c> recovers on the pass's existing leased connection—even when the Npgsql pool is
    /// capped at <c>Max Pool Size = 1</c>—without opening a second connection or corrupting subsequent batches.
    /// </summary>
    [Fact(DisplayName = "Projection_DuplicateEventFallbackReusesSingleLeasedConnectionInConstrainedPool")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionDuplicateEventFallbackReusesSingleLeasedConnectionInConstrainedPool()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, _) = await scenario.NewStudyAsync(ct);

        for (var i = 0; i < 3; i++)
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            var orgId = OrganizationId.New();
            await scenario.OkAsync(
                new RegisterOrganization(
                    tenant,
                    orgId,
                    $"POOL1-{i}-{orgId.Value:N}"[..20],
                    $"Pool1 Org {i}",
                    OrganizationKind.Vendor,
                    KernelProtocolScenario.Key(),
                    KernelProtocolScenario.Reason),
                ct);
        }

        // Total pending outbox events = 6 (3 from NewStudyAsync + 3 organizations). BatchSize = 4 forces 2 batches (4 + 2).
        List<OutboxMessageRecord> orderedOutbox;
        await using (var db = fixture.CreateContext(tenant))
        {
            orderedOutbox = await db.OutboxMessages.AsNoTracking()
                .Where(o => o.TenantId == tenant)
                .OrderBy(o => o.EnqueuedAt).ThenBy(o => o.Id)
                .ToListAsync(ct);
        }

        orderedOutbox.Should().HaveCount(6);
        var navigator = new KernelNavigator(new KernelScopeGraph(fixture.TenantContexts));
        var preInsertTargets = orderedOutbox.Take(2).ToList();

        var injectedConflict = 0;
        var raceInjector = new PreSaveActivityConflictInterceptor(async token =>
        {
            if (Interlocked.Exchange(ref injectedConflict, 1) != 0)
            {
                return;
            }

            // Insert 2 of Batch 1's 4 staged rows via the superuser connection right before Batch 1 calls SaveChangesAsync,
            // while the MaxPoolSize=1 app connection is leased by RunPassAsync.
            var racedEntries = new List<ActivityEntryRecord>(preInsertTargets.Count);
            foreach (var outboxRow in preInsertTargets)
            {
                var envelope = JsonSerializer.Deserialize<EventEnvelope>(outboxRow.Envelope, JsonSerializerOptions.Web)!;
                var unversioned = envelope.Subject?.Unversioned();
                var scopes = unversioned is null
                    ? null
                    : await navigator.ResolveScopesAsync(tenant, [unversioned], token);
                racedEntries.Add(new ActivityEntryRecord
                {
                    TenantId = tenant,
                    EventId = envelope.EventId,
                    Recorded = envelope.Recorded,
                    OccurredValid = envelope.OccurredValid,
                    ActorId = envelope.Actor,
                    Type = envelope.Type,
                    Family = KernelEventFamilies.Of(envelope.Type).ToString(),
                    SubjectKind = envelope.Subject?.Kind,
                    Subject = envelope.Subject?.ToString(),
                    Scope = unversioned is null ? [NodeRef.For(tenant).ToString()] : scopes![unversioned],
                    CorrelationId = envelope.CorrelationId,
                });
            }

            await fixture.SeedAsync([.. racedEntries.Cast<object>()]);
        });

        await using var harness = CreateConstrainedPoolHarness(
            new KernelBackgroundOptions { ActivityBatchSize = 4 },
            maxPoolSize: 1,
            poolTimeoutSeconds: 5,
            extraInterceptor: raceInjector);
        harness.Recorder.Reset();

        var written = await harness.Projector.ProjectAsync(tenant, ct).WaitAsync(TimeSpan.FromSeconds(10), ct);

        injectedConflict.Should().Be(1, "the pre-save interceptor must force a 23505 duplicate-event race on Batch 1");
        written.Should().Be(4, "2 remaining rows from Batch 1 plus 2 rows from Batch 2 are written by the pass");
        harness.Recorder.ConnectionsOpened.Should().Be(1, "duplicate-event recovery must reuse the single leased connection");

        await using (var verifyDb = fixture.CreateContext(tenant))
        {
            var projectedIds = await verifyDb.Set<ActivityEntryRecord>().AsNoTracking()
                .Where(a => a.TenantId == tenant)
                .Select(a => a.EventId)
                .ToListAsync(ct);
            projectedIds.Should().HaveCount(6).And.OnlyHaveUniqueItems();
            projectedIds.Should().BeEquivalentTo(orderedOutbox.Select(o => o.EventId));
        }

        await using var rawConn = await harness.DataSource.OpenConnectionAsync(ct);
        await using var checkCmd = rawConn.CreateCommand();
        checkCmd.CommandText = $"SELECT COALESCE(pg_catalog.current_setting('{TenantIsolationSql.TenantSetting}', true), '')";
        ((string?)await checkCmd.ExecuteScalarAsync(ct)).Should().BeEmpty();
    }

    /// <summary>
    /// Overlapping <see cref="KernelActivityProjector.ProjectAsync"/> and <see cref="KernelActivityProjector.RebuildAsync"/>
    /// passes sharing a <c>Max Pool Size = 2</c> data source collide on <c>23505</c> while both pool slots are leased,
    /// recover on their existing connections without waiting for a third slot, and project every event once.
    /// </summary>
    [Fact(DisplayName = "Projection_ConcurrentProjectAndRebuildPassesRecoverDuplicatesUnderBoundedTwoConnectionPool")]
    [KernelRule("K-EVT-3")]
    public async Task ProjectionConcurrentProjectAndRebuildPassesRecoverDuplicatesUnderBoundedTwoConnectionPool()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;
        var scenario = new KernelProtocolScenario(fixture);
        var (tenant, _) = await scenario.NewStudyAsync(ct);

        for (var i = 0; i < 7; i++)
        {
            fixture.Clock.Advance(TimeSpan.FromSeconds(1));
            var orgId = OrganizationId.New();
            await scenario.OkAsync(
                new RegisterOrganization(
                    tenant,
                    orgId,
                    $"POOL2-{i}-{orgId.Value:N}"[..20],
                    $"Pool2 Org {i}",
                    OrganizationKind.Vendor,
                    KernelProtocolScenario.Key(),
                    KernelProtocolScenario.Reason),
                ct);
        }

        // 10 total events across 3 batches (4 + 4 + 2). Synchronize both passes right before their first INSERT into activity_entries
        // so both hold their leased connections (2/2 pool slots occupied) and collide on UniqueViolation.
        var barrier = new ConcurrentInsertBarrierInterceptor(participants: 2);
        var bgOptions = new KernelBackgroundOptions { ActivityBatchSize = 4 };
        await using var harness = CreateConstrainedPoolHarness(
            bgOptions,
            maxPoolSize: 2,
            poolTimeoutSeconds: 5,
            extraInterceptor: barrier);

        var projectorA = harness.CreateProjector(bgOptions);
        var projectorB = harness.CreateProjector(bgOptions);
        harness.Recorder.Reset();

        var projectTask = Task.Run(() => projectorA.ProjectAsync(tenant, ct), ct);
        var rebuildTask = Task.Run(() => projectorB.RebuildAsync(tenant, ct), ct);

        var results = await Task.WhenAll(projectTask, rebuildTask).WaitAsync(TimeSpan.FromSeconds(15), ct);
        var totalWritten = results.Sum();

        var expectedEvents = await OutboxAsync(tenant, ct);
        expectedEvents.Should().HaveCount(10);
        totalWritten.Should().Be(expectedEvents.Count, "across the two racing passes each event is inserted once");

        await using (var verifyDb = fixture.CreateContext(tenant))
        {
            var entries = await verifyDb.Set<ActivityEntryRecord>().AsNoTracking()
                .Where(a => a.TenantId == tenant)
                .ToListAsync(ct);
            entries.Should().HaveCount(expectedEvents.Count);
            entries.Select(e => e.EventId).Should().OnlyHaveUniqueItems()
                .And.BeEquivalentTo(expectedEvents.Select(o => o.EventId));
        }

        (await projectorA.ProjectAsync(tenant, ct)).Should().Be(0);
    }

    private static async Task<CommandResult<TResponse>> ExecuteScopedSendAsync<TResponse>(
        ServiceProvider provider,
        ICommand<TResponse> command,
        CancellationToken ct)
        where TResponse : notnull
    {
        await using var scope = provider.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IKernelCommandSender>()
            .SendAsync(command, cancellationToken: ct)
            .ConfigureAwait(false);
    }

    private static async Task ExecuteRawSqlAsync(NpgsqlConnection connection, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, connection);
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    private static async Task<int> WaitForActiveConcurrentIndexBuildAsync(string adminConnectionString, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        await using var monitor = new NpgsqlConnection(adminConnectionString);
        await monitor.OpenAsync(ct).ConfigureAwait(false);
        while (sw.Elapsed < TimeSpan.FromSeconds(15))
        {
            await using var cmd = new NpgsqlCommand(
                """
                SELECT p.pid
                FROM pg_stat_progress_create_index AS p
                JOIN pg_class AS c ON c.oid = p.relid
                JOIN pg_namespace AS n ON n.oid = c.relnamespace
                WHERE n.nspname = 'kernel'
                  AND c.relname = 'outbox_messages'
                  AND p.command = 'CREATE INDEX CONCURRENTLY'
                  AND p.phase = 'waiting for old snapshots'
                LIMIT 1;
                """,
                monitor);
            var scalar = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
            if (scalar is int pid)
            {
                return pid;
            }

            await Task.Delay(25, ct).ConfigureAwait(false);
        }

        throw new TimeoutException("Timed out waiting for CREATE INDEX CONCURRENTLY on kernel.outbox_messages to reach snapshot-wait phase.");
    }

    private static async Task<bool?> QueryIndexValidityAsync(string adminConnectionString, string indexName, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT i.indisvalid
            FROM pg_index AS i
            JOIN pg_class AS c ON c.oid = i.indexrelid
            JOIN pg_namespace AS n ON n.oid = c.relnamespace
            WHERE n.nspname = 'kernel' AND c.relname = @indexName;
            """,
            conn);
        cmd.Parameters.AddWithValue("indexName", indexName);
        var result = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false);
        return result is bool valid ? valid : null;
    }

    private static async Task<bool> IsMigrationRecordedAsync(string adminConnectionString, string migrationId, CancellationToken ct)
    {
        await using var conn = new NpgsqlConnection(adminConnectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(
            """SELECT EXISTS (SELECT 1 FROM kernel.__ef_migrations_history WHERE "MigrationId" = @id);""",
            conn);
        cmd.Parameters.AddWithValue("id", migrationId);
        return (bool)(await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
    }

    private KernelActivityProjector Projector() =>
        new(fixture.TenantContexts, new KernelNavigator(new KernelScopeGraph(fixture.TenantContexts)), new KernelBackgroundOptions());

    private ProjectionWireHarness CreateProjectionHarness(KernelBackgroundOptions options) =>
        CreateConstrainedPoolHarness(options, maxPoolSize: null, poolTimeoutSeconds: null, extraInterceptor: null);

    private ProjectionWireHarness CreateConstrainedPoolHarness(
        KernelBackgroundOptions options,
        int? maxPoolSize,
        int? poolTimeoutSeconds,
        IInterceptor? extraInterceptor)
    {
        var recorder = new ProjectionWireRecorder();
        var loggerFactory = new LoggerFactory([recorder]);
        var csb = new NpgsqlConnectionStringBuilder(fixture.ConnectionString!);
        if (maxPoolSize is { } poolCap)
        {
            csb.MaxPoolSize = poolCap;
            csb.MinPoolSize = 0;
        }

        if (poolTimeoutSeconds is { } timeoutSec)
        {
            csb.Timeout = timeoutSec;
        }

        var dataSourceBuilder = new NpgsqlDataSourceBuilder(csb.ConnectionString);
        dataSourceBuilder.UseLoggerFactory(loggerFactory);
        var dataSource = dataSourceBuilder.Build();

        var optionsBuilder = new DbContextOptionsBuilder<KernelDbContext>();
        optionsBuilder.UseNpgsql(
            dataSource,
            npgsql => npgsql.MigrationsHistoryTable(KernelDatabase.MigrationsHistoryTable, KernelDbContext.Schema));
        if (extraInterceptor is not null)
        {
            optionsBuilder.AddInterceptors(new KernelTenantConnectionInterceptor(), recorder, extraInterceptor);
        }
        else
        {
            optionsBuilder.AddInterceptors(new KernelTenantConnectionInterceptor(), recorder);
        }

        var contextFactory = new PooledOptionsContextFactory(optionsBuilder.Options);
        var tenantContexts = new KernelTenantDbContextFactory(contextFactory);
        var navigator = new KernelNavigator(new KernelScopeGraph(tenantContexts));
        var projector = new KernelActivityProjector(tenantContexts, navigator, options);
        return new ProjectionWireHarness(projector, contextFactory, dataSource, recorder, loggerFactory);
    }

    private async Task<EffectivityId> EffectivityIdForAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        return await db.Effectivities.AsNoTracking()
            .Where(e => e.TenantId == tenant && e.StudyId == study)
            .Select(e => e.Id)
            .FirstAsync(ct);
    }

    private async Task<Cadence.Kernel.Standards.StudyStandardsProfileId> StudyStandardsProfileIdForAsync(TenantId tenant, StudyId study, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        return await db.Set<StudyStandardsProfile>().AsNoTracking()
            .Where(p => p.TenantId == tenant && p.StudyId == study)
            .Select(p => p.Id)
            .FirstAsync(ct);
    }

    private static OutboxMessageRecord BuildSyntheticOutboxMessage(
        TenantId tenant,
        string eventType,
        NodeRef subject,
        DateTimeOffset recordedAt)
    {
        var id = Guid.CreateVersion7();
        var eventId = Guid.CreateVersion7();
        using var emptyDoc = JsonDocument.Parse("{}");
        var envelope = new EventEnvelope(
            eventId,
            eventType,
            SchemaVersion: 1,
            tenant,
            OccurredValid: null,
            recordedAt,
            KernelPostgresFixture.ActorId,
            ActivityId: id,
            CorrelationId: id,
            CausationId: null,
            emptyDoc.RootElement.Clone(),
            subject);
        return new OutboxMessageRecord
        {
            Id = id,
            EventId = eventId,
            TenantId = tenant,
            StreamKey = subject.Unversioned().ToString(),
            Type = eventType,
            Envelope = JsonSerializer.Serialize(envelope, JsonSerializerOptions.Web),
            EnqueuedAt = recordedAt,
            DispatchedAt = recordedAt,
            Attempts = 1,
        };
    }

    private Task<ActivityPage> ReadAsync(TenantId tenant, ActivityQuery query, CancellationToken ct, INodeVisibility? visibility = null) =>
        new ActivityStream(new KernelActivityStore(fixture.TenantContexts), visibility ?? new MaskKind(null, MaskReason.NotPermitted), fixture.CurrentActor)
            .ReadAsync(tenant, query, ct);

    private async Task<List<(Guid EventId, string Envelope, DateTimeOffset? DispatchedAt, int Attempts)>> OutboxAsync(TenantId tenant, CancellationToken ct)
    {
        await using var db = fixture.CreateContext(tenant);
        var rows = await db.OutboxMessages.AsNoTracking().Where(o => o.TenantId == tenant).ToListAsync(ct);
        return [.. rows.Select(o => (o.EventId, o.Envelope, o.DispatchedAt, o.Attempts))];
    }

    private sealed class PooledOptionsContextFactory(DbContextOptions<KernelDbContext> options) : IDbContextFactory<KernelDbContext>
    {
        public KernelDbContext CreateDbContext() => new(options);
    }

    private sealed record RecordedDbCommand(string Sql, IReadOnlyDictionary<string, object?> Parameters);

    private sealed class ProjectionWireHarness(
        KernelActivityProjector projector,
        IDbContextFactory<KernelDbContext> contextFactory,
        NpgsqlDataSource dataSource,
        ProjectionWireRecorder recorder,
        LoggerFactory loggerFactory) : IAsyncDisposable
    {
        public KernelActivityProjector Projector { get; } = projector;

        public NpgsqlDataSource DataSource { get; } = dataSource;

        public ProjectionWireRecorder Recorder { get; } = recorder;

        public KernelActivityProjector CreateProjector(KernelBackgroundOptions options)
        {
            var tenantContexts = new KernelTenantDbContextFactory(contextFactory);
            var navigator = new KernelNavigator(new KernelScopeGraph(tenantContexts));
            return new KernelActivityProjector(tenantContexts, navigator, options);
        }

        public async ValueTask DisposeAsync()
        {
            await DataSource.DisposeAsync().ConfigureAwait(false);
            loggerFactory.Dispose();
        }
    }

    private sealed class PreSaveActivityConflictInterceptor(Func<CancellationToken, Task> onBeforeActivityInsert) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (IsActivityInsert(command.CommandText))
            {
                await onBeforeActivityInsert(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (IsActivityInsert(command.CommandText))
            {
                await onBeforeActivityInsert(cancellationToken).ConfigureAwait(false);
            }

            return result;
        }

        private static bool IsActivityInsert(string sql) =>
            sql.Contains("INSERT INTO", StringComparison.OrdinalIgnoreCase)
            && sql.Contains("activity_entries", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ConcurrentInsertBarrierInterceptor(int participants) : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _allArrived = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            await ArriveIfFirstInsertAsync(command.CommandText, cancellationToken).ConfigureAwait(false);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            await ArriveIfFirstInsertAsync(command.CommandText, cancellationToken).ConfigureAwait(false);
            return result;
        }

        private async Task ArriveIfFirstInsertAsync(string sql, CancellationToken cancellationToken)
        {
            if (!sql.Contains("INSERT INTO", StringComparison.OrdinalIgnoreCase)
                || !sql.Contains("activity_entries", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var count = Interlocked.Increment(ref _arrived);
            if (count <= participants)
            {
                if (count == participants)
                {
                    _allArrived.TrySetResult();
                }

                await _allArrived.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private sealed class ProjectionWireRecorder : DbCommandInterceptor, IDbConnectionInterceptor, ILoggerProvider
    {
        private readonly ConcurrentQueue<RecordedDbCommand> _commands = new();
        private readonly ConcurrentQueue<string> _wireCommands = new();
        private int _connectionsOpened;
        private int _connectionsClosed;

        public int ConnectionsOpened => Volatile.Read(ref _connectionsOpened);

        public int SetConfigStatements
        {
            get
            {
                var fromWire = _wireCommands.Count(sql => sql.Contains("pg_catalog.set_config", StringComparison.Ordinal));
                return fromWire > 0 ? fromWire : ConnectionsOpened + Volatile.Read(ref _connectionsClosed);
            }
        }

        public IReadOnlyList<RecordedDbCommand> Commands => [.. _commands];

        public IReadOnlyList<string> SqlCommands => [.. _commands.Select(c => c.Sql)];

        public void Reset()
        {
            _commands.Clear();
            _wireCommands.Clear();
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
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<int> NonQueryExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public override InterceptionResult<object> ScalarExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        {
            Record(command);
            return result;
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        {
            Record(command);
            return ValueTask.FromResult(result);
        }

        public ILogger CreateLogger(string categoryName) =>
            string.Equals(categoryName, "Npgsql.Command", StringComparison.Ordinal)
                ? new WireCommandLogger(_wireCommands)
                : Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

        public void Dispose()
        {
        }

        private void Record(DbCommand command)
        {
            var parameters = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (DbParameter parameter in command.Parameters)
            {
                parameters[parameter.ParameterName] = parameter.Value;
            }

            _commands.Enqueue(new RecordedDbCommand(command.CommandText, parameters));
        }

        private sealed class WireCommandLogger(ConcurrentQueue<string> commands) : ILogger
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

    /// <summary>Masks every version of one object, as D1 requires, and nothing else.</summary>
    private sealed class MaskKind(NodeRef? node, MaskReason reason) : INodeVisibility
    {
        public ValueTask<IReadOnlyDictionary<NodeRef, MaskReason>> MaskAsync(
            TenantId tenant, Actor reader, IReadOnlyCollection<NodeRef> nodes, CancellationToken cancellationToken)
        {
            var masked = nodes.Where(n => node is not null && n.Unversioned() == node.Unversioned()).ToDictionary(n => n, _ => reason);
            return ValueTask.FromResult<IReadOnlyDictionary<NodeRef, MaskReason>>(masked);
        }
    }
}
