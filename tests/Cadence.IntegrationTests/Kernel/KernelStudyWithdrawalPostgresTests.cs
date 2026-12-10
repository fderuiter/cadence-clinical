using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.Search;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Persistence.Execution;
using Cadence.Kernel.Persistence.Protocol;
using Cadence.Kernel.Persistence.Search;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.References;
using Cadence.Kernel.Search;
using Cadence.Kernel.Trust;
using Cadence.Testing;
using Cadence.TestSupport.Kernel.Protocol;

using FluentAssertions;

using Microsoft.EntityFrameworkCore;

using Xunit;

namespace Cadence.IntegrationTests.Kernel;

/// <summary>
/// Live PostgreSQL integration tests for <c>CORE-FEAT-706</c> (Withdraw a study):
/// <list type="bullet">
/// <item>Signed study withdrawal with Part 11 <c>Withdrawn</c> attestation and legal-hold retention metadata via <c>IClock</c>.</item>
/// <item>Exclusion of withdrawn studies from ordinary discovery (<see cref="KernelStudyDirectory.ListStudiesAsync(TenantId, CancellationToken)"/>)
/// and exclusion of withdrawn studies and withdrawn protocol versions from <see cref="KernelSearchStore"/> full-text search.</item>
/// <item>Authorized custodian retrieval of retained study and protocol version history under retention policy.</item>
/// <item>Zero disclosure and zero unauthorized mutation for callers outside permitted scope or tenant RLS.</item>
/// </list>
/// </summary>
[Trait("Category", "Integration")]
public sealed class KernelStudyWithdrawalPostgresTests(KernelPostgresFixture fixture)
    : IClassFixture<KernelPostgresFixture>, IDisposable
{
    private readonly KernelProtocolScenario _scenario = new(fixture);

    public void Dispose()
    {
        if (fixture.ConnectionString is not null)
        {
            fixture.CurrentActor.Actor = Actor.Person(KernelPostgresFixture.ActorId);
            fixture.Authorizer.Policy = null;
        }
    }

    [Fact(DisplayName = "CoreFeat706_SignedStudyWithdrawal_ExcludesDiscoveryAndSearch_PreservesCustodianRetention_AndDeniesUnauthorized")]
    public async Task SignedStudyWithdrawalExcludesDiscoveryAndSearchPreservesCustodianRetentionAndDeniesUnauthorized()
    {
        fixture.SkipIfUnavailable();
        var ct = TestContext.Current.CancellationToken;

        // Verify EF Core 11 model snapshot matches migrations with zero pending changes.
        await using (var adminDb = fixture.CreateAdminContext())
        {
            adminDb.Database.HasPendingModelChanges().Should().BeFalse("EF Core model snapshot must match migrations with zero pending changes");
        }

        var (tenant, studyA) = await _scenario.NewStudyAsync(ct);
        var sponsorId = (await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == studyA, ct)).SponsorId;
        var studyB = StudyId.New();
        await _scenario.OkAsync(
            new RegisterStudy(tenant, studyB, sponsorId, "ACTIVE-706", "Active Comparator Cardiology Trial", "Phase 3", KernelProtocolScenario.Key(), "Register active study"),
            ct);

        // Seed an approved protocol version on studyA, an approved protocol version on studyB,
        // and a withdrawn protocol version on an active studyC.
        var studyC = StudyId.New();
        await _scenario.OkAsync(
            new RegisterStudy(tenant, studyC, sponsorId, "ACTIVE-WITHDRAWN-PV", "Active Trial With Withdrawn Revision", "Phase 2", KernelProtocolScenario.Key(), "Register active studyC"),
            ct);
        var (approvedOnA, _) = await _scenario.ApprovedAsync(tenant, studyA, ct);
        var (approvedOnB, _) = await _scenario.ApprovedAsync(tenant, studyB, ct);
        var inReviewOnC = await _scenario.InReviewAsync(tenant, studyC, ct);
        var withdrawV1Attest = await _scenario.OkAsync(
            _scenario.AttestCommand(tenant, AttestationMeaning.Withdrawn, KernelProtocolScenario.Target(inReviewOnC)),
            ct);
        await _scenario.OkAsync(
            new WithdrawProtocolVersion(tenant, inReviewOnC.ProtocolVersionId, withdrawV1Attest, KernelProtocolScenario.Key(), "Withdraw obsolete draft revision"),
            ct);

        var directory = new KernelStudyDirectory(fixture.TenantContexts);
        var search = new KernelSearch(new KernelSearchStore(fixture.TenantContexts), new PermitProbe());
        var protocolReader = new KernelProtocolVersionReader(fixture.TenantContexts);

        // Pre-withdrawal: both studies appear in ordinary discovery and search; withdrawn protocol version is already excluded from search.
        var beforeList = await directory.ListStudiesAsync(tenant, ct);
        beforeList.Select(s => s.StudyId).Should().Contain([studyA, studyB]);

        var protocolHitsBefore = await search.SearchAsync(tenant, new SearchRequest("Protocol", [NodeKinds.ProtocolVersion], Limit: SearchRequest.MaxLimit), ct);
        protocolHitsBefore.Select(h => h.Ref.Id).Should().Contain(approvedOnA.ProtocolVersionId.Value);
        protocolHitsBefore.Select(h => h.Ref.Id).Should().Contain(approvedOnB.ProtocolVersionId.Value);
        protocolHitsBefore.Select(h => h.Ref.Id).Should().NotContain(inReviewOnC.ProtocolVersionId.Value, "withdrawn protocol versions must be excluded from full-text search");

        // Unauthorized caller attempting WithdrawStudy is denied with zero mutation.
        var studyRowBefore = await fixture.CreateContext(tenant).Studies.AsNoTracking().SingleAsync(s => s.Id == studyA, ct);
        var studyAttestId = await _scenario.OkAsync(
            new Attest(
                tenant,
                AttestationId.New(),
                AttestationMeaning.Withdrawn,
                studyRowBefore.SignableTarget,
                fixture.Clock.UtcNow,
                "step_up",
                KernelProtocolScenario.Key(),
                "Sign study withdrawal",
                Scope: NodeRef.For(studyA)),
            ct);

        fixture.Authorizer.Policy = (_, _) => AuthorizationDecision.Deny("Caller lacks protocol.withdraw");
        var denied = await fixture.Sender.SendAsync(
            new WithdrawStudy(tenant, studyA, studyAttestId, KernelProtocolScenario.Key(), "Unauthorized attempt"),
            cancellationToken: ct);
        denied.IsSuccess.Should().BeFalse();
        denied.Error!.Code.Should().Be(KernelErrors.AuthorizationDenied.Code);
        (await directory.FindStudyAsync(tenant, studyA, ct))!.IsActive.Should().BeTrue("denied withdrawal must leave study active");

        // Authorized records custodian withdraws studyA under legal-hold retention.
        fixture.Authorizer.Policy = null;
        var retentionUntil = fixture.Clock.UtcNow.AddYears(25);
        var withdrawn = await _scenario.OkAsync(
            new WithdrawStudy(
                tenant,
                studyA,
                studyAttestId,
                KernelProtocolScenario.Key(),
                "Sponsor regulatory withdrawal",
                LegalHoldActive: true,
                RetentionPolicy: "FDA-21CFR312-25Y",
                RetentionUntil: retentionUntil),
            ct);

        withdrawn.Status.Should().Be(StudyStatus.Withdrawn);
        withdrawn.IsActive.Should().BeFalse();
        withdrawn.LegalHoldActive.Should().BeTrue();
        withdrawn.RetentionPolicy.Should().Be("FDA-21CFR312-25Y");
        withdrawn.WithdrawalAttestationId.Should().Be(studyAttestId);
        withdrawn.WithdrawnAt.Should().Be(Cadence.Kernel.Time.KernelTimestamps.ToStoredPrecision(fixture.Clock.UtcNow));

        // Assertion 1 & 3: Ordinary discovery and full-text search exclude studyA and its protocol versions, while studyB stays visible.
        var ordinaryList = await directory.ListStudiesAsync(tenant, ct);
        ordinaryList.Select(s => s.StudyId).Should().NotContain(studyA);
        ordinaryList.Select(s => s.StudyId).Should().Contain(studyB);

        var studySearchAfter = await search.SearchAsync(tenant, new SearchRequest(studyRowBefore.StudyCode, [NodeKinds.Study]), ct);
        studySearchAfter.Should().BeEmpty("withdrawn study must be excluded from full-text search");

        var activeSearchAfter = await search.SearchAsync(tenant, new SearchRequest("ACTIVE-706", [NodeKinds.Study]), ct);
        activeSearchAfter.Should().ContainSingle(h => h.Ref.Id == studyB.Value);

        var protocolHitsAfter = await search.SearchAsync(tenant, new SearchRequest("Protocol", [NodeKinds.ProtocolVersion], Limit: SearchRequest.MaxLimit), ct);
        protocolHitsAfter.Select(h => h.Ref.Id).Should().NotContain(approvedOnA.ProtocolVersionId.Value, "protocol versions of a withdrawn study must be excluded from ordinary search");
        protocolHitsAfter.Select(h => h.Ref.Id).Should().Contain(approvedOnB.ProtocolVersionId.Value);

        // Assertion 2: Authorized custodian retrieves retained study + protocol history under retention policy.
        var custodianList = await directory.ListStudiesAsync(tenant, includeWithdrawn: true, ct);
        var retainedStudy = custodianList.Single(s => s.StudyId == studyA);
        retainedStudy.IsActive.Should().BeFalse();
        retainedStudy.Status.Should().Be(StudyStatus.Withdrawn);
        retainedStudy.LegalHoldActive.Should().BeTrue();
        retainedStudy.RetentionPolicy.Should().Be("FDA-21CFR312-25Y");
        retainedStudy.WithdrawalAttestationId.Should().Be(studyAttestId);
        retainedStudy.WithdrawalReason.Should().Be("Sponsor regulatory withdrawal");

        var retainedVersions = await protocolReader.ListForStudyAsync(tenant, studyA, ct);
        retainedVersions.Should().ContainSingle(v => v.Id == approvedOnA.ProtocolVersionId);

        // Assertion 4: Cross-tenant isolation (forced PostgreSQL RLS) reveals zero records or identifiers.
        var otherTenant = TenantId.New();
        await _scenario.OkAsync(new ProvisionTenant(otherTenant, $"T{otherTenant.Value:N}"[..20], "Other tenant", KernelProtocolScenario.Key(), "Isolation test"), ct);
        (await directory.ListStudiesAsync(otherTenant, includeWithdrawn: true, ct)).Should().BeEmpty();
        (await directory.FindStudyAsync(otherTenant, studyA, ct)).Should().BeNull();
        (await search.SearchAsync(otherTenant, new SearchRequest("ACTIVE-706", [NodeKinds.Study]), ct)).Should().BeEmpty();

        await using var db = fixture.CreateContext(tenant);
        var events = await db.DomainEvents.AsNoTracking().Where(e => e.TenantId == tenant).Select(e => e.Type).ToListAsync(ct);
        events.Should().Contain("StudyWithdrawn");
    }

    private sealed class PermitProbe : IAuthorizationProbe
    {
        public ValueTask<AuthorizationDecision> CanIAsync(TenantId tenant, Capability capability, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult(AuthorizationDecision.Permit("Test probe"));

        public ValueTask<IReadOnlyList<CommandAvailability>> GetCommandsAsync(TenantId tenant, NodeRef resource, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<CommandAvailability>>([]);
    }
}
