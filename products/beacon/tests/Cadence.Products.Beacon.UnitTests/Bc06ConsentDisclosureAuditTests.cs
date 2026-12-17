using System;
using System.Collections.Generic;

using Cadence.Core.GxP.Audit;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Modules;
using Cadence.Core.GxP.Time;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.Products.Beacon.UnitTests;

/// <summary>
/// BC-06 Phase 3 verification (CORE-FEAT-785, CORE-AMB-731):
/// Consent-governed disclosure decision auditing (both permitted and policy-denied outcomes)
/// backed by Merkle audit chaining and zero-leak retrieval masking for unrelated/unauthorized callers.
/// </summary>
[Trait("Category", "Unit")]
public sealed class Bc06ConsentDisclosureAuditTests
{
    private sealed class FixedGxPClock(DateTimeOffset now) : IGxPClock
    {
        public DateTimeOffset UtcNow { get; set; } = now;
    }

    [Fact]
    public void RecordDecision_CapturesPermittedAndPolicyDeniedDisclosuresInMerkleChain()
    {
        var clock = new FixedGxPClock(new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();

        using ServiceProvider provider = services.BuildServiceProvider();
        var auditService = provider.GetRequiredService<IConsentDisclosureAuditService>();

        var tenant = ClinicalTenantId.New();
        var studyKey = Guid.CreateVersion7();
        var siteKey = Guid.CreateVersion7();
        var participantKey = Guid.CreateVersion7();

        ConsentDisclosureAuditRecord permitted = auditService.RecordDecision(new ConsentDisclosureEvaluationRequest(
            TenantId: tenant,
            StudyKey: studyKey,
            SiteKey: siteKey,
            ParticipantKey: participantKey,
            ActorId: "user:crc-01",
            RecipientId: "org:central-lab",
            Outcome: ConsentDisclosureOutcome.Permitted,
            PolicyContext: new ConsentDisclosurePolicyContext(
                PolicyId: "POL-CONSENT-01",
                PolicyVersion: "2.0",
                PurposeOfUse: "ClinicalTrialSafetyMonitoring",
                ConsentDirectiveId: "DIR-1001",
                DataCategories: ["LabResults", "Demographics"]),
            ReasonForChange: "Routine safety lab disclosure under active consent",
            DelegatedClientId: "client:beacon-staff"));

        clock.UtcNow = clock.UtcNow.AddMinutes(5);

        ConsentDisclosureAuditRecord denied = auditService.RecordDecision(new ConsentDisclosureEvaluationRequest(
            TenantId: tenant,
            StudyKey: studyKey,
            SiteKey: siteKey,
            ParticipantKey: participantKey,
            ActorId: "user:crc-01",
            RecipientId: "org:third-party-biobank",
            Outcome: ConsentDisclosureOutcome.Denied,
            PolicyContext: new ConsentDisclosurePolicyContext(
                PolicyId: "POL-CONSENT-01",
                PolicyVersion: "2.0",
                PurposeOfUse: "SecondaryGenomicResearch",
                ConsentDirectiveId: "DIR-1001",
                DataCategories: ["Genomics"],
                DenialCode: "CONSENT.OPT_OUT_SECONDARY_RESEARCH"),
            ReasonForChange: "Participant opted out of secondary genomic disclosure"));

        permitted.Outcome.Should().Be(ConsentDisclosureOutcome.Permitted);
        permitted.PolicyContext.PolicyId.Should().Be("POL-CONSENT-01");
        permitted.DelegatedClientId.Should().Be("client:beacon-staff");
        permitted.BlockHash.Should().NotBeNullOrWhiteSpace();

        denied.Outcome.Should().Be(ConsentDisclosureOutcome.Denied);
        denied.PolicyContext.DenialCode.Should().Be("CONSENT.OPT_OUT_SECONDARY_RESEARCH");
        denied.PredecessorHash.Should().Be(permitted.BlockHash, "consecutive decisions must form an immutable Merkle hash chain");

        GxPAuditVerificationResult integrity = auditService.VerifyIntegrity(tenant);
        integrity.IsValid.Should().BeTrue();
        integrity.VerifiedCount.Should().Be(2);
    }

    [Fact]
    public void QueryDecisions_MasksProtectedDecisionsForUnauthorizedOrUnrelatedCallers_WithoutLeakingCountsOrIds()
    {
        var clock = new FixedGxPClock(new DateTimeOffset(2026, 12, 9, 14, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();

        using ServiceProvider provider = services.BuildServiceProvider();
        var auditService = provider.GetRequiredService<IConsentDisclosureAuditService>();

        var tenantA = ClinicalTenantId.New();
        var tenantB = ClinicalTenantId.New();
        var study1 = Guid.CreateVersion7();
        var study2 = Guid.CreateVersion7();
        var site1 = Guid.CreateVersion7();
        var site2 = Guid.CreateVersion7();
        var participant1 = Guid.CreateVersion7();

        auditService.RecordDecision(new ConsentDisclosureEvaluationRequest(
            TenantId: tenantA,
            StudyKey: study1,
            SiteKey: site1,
            ParticipantKey: participant1,
            ActorId: "user:pi-site1",
            RecipientId: "org:sponsor-safety",
            Outcome: ConsentDisclosureOutcome.Denied,
            PolicyContext: new ConsentDisclosurePolicyContext(
                PolicyId: "POL-PRIVACY-09",
                PolicyVersion: "1.3",
                PurposeOfUse: "ExternalRegistry",
                DenialCode: "CONSENT.WITHDRAWN"),
            ReasonForChange: "Disclosure denied due to withdrawn consent"));

        // 1. Authorized study+site caller observes the decision
        var authorized = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenantA,
            CallerActorId: "user:pi-site1",
            HasGovernanceAuditPrivilege: false,
            StudyKey: study1,
            AuthorizedStudyKeys: new HashSet<Guid> { study1 },
            AuthorizedSiteKeys: new HashSet<Guid> { site1 }));

        authorized.Masked.Should().BeFalse();
        authorized.Items.Should().HaveCount(1);
        authorized.Items[0].PolicyContext.DenialCode.Should().Be("CONSENT.WITHDRAWN");

        // 2. Governance auditor observes the decision within the same tenant
        var auditor = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenantA,
            CallerActorId: "user:qa-auditor",
            HasGovernanceAuditPrivilege: true,
            StudyKey: study1));

        auditor.Masked.Should().BeFalse();
        auditor.Items.Should().HaveCount(1);

        // 3. Unrelated study caller receives zero records and zero leak
        var wrongStudy = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenantA,
            CallerActorId: "user:pi-study2",
            HasGovernanceAuditPrivilege: false,
            StudyKey: study1,
            AuthorizedStudyKeys: new HashSet<Guid> { study2 }));

        wrongStudy.Items.Should().BeEmpty();
        wrongStudy.Masked.Should().BeTrue();

        // 4. Unrelated site caller within the same study receives zero records
        var wrongSite = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenantA,
            CallerActorId: "user:crc-site2",
            HasGovernanceAuditPrivilege: false,
            StudyKey: study1,
            AuthorizedStudyKeys: new HashSet<Guid> { study1 },
            AuthorizedSiteKeys: new HashSet<Guid> { site2 }));

        wrongSite.Items.Should().BeEmpty();
        wrongSite.Masked.Should().BeTrue();

        // 5. Cross-tenant caller (even with governance privilege) receives zero records
        var crossTenant = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenantB,
            CallerActorId: "user:qa-tenantB",
            HasGovernanceAuditPrivilege: true,
            StudyKey: study1));

        crossTenant.Items.Should().BeEmpty();
    }

    [Fact]
    public void QueryDecisions_FailsClosedWhenAuthorizedSiteKeysOmitted_UnlessSiteScopeUnrestricted()
    {
        var clock = new FixedGxPClock(new DateTimeOffset(2026, 12, 17, 10, 0, 0, TimeSpan.Zero));
        var services = new ServiceCollection();
        services.AddSingleton<IGxPClock>(clock);
        services.AddCadenceCoreGxP();

        using ServiceProvider provider = services.BuildServiceProvider();
        var auditService = provider.GetRequiredService<IConsentDisclosureAuditService>();

        var tenant = ClinicalTenantId.New();
        var study = Guid.CreateVersion7();
        var siteA = Guid.CreateVersion7();
        var siteB = Guid.CreateVersion7();

        auditService.RecordDecision(new ConsentDisclosureEvaluationRequest(
            TenantId: tenant,
            StudyKey: study,
            SiteKey: siteA,
            ParticipantKey: Guid.CreateVersion7(),
            ActorId: "user:crc-a",
            RecipientId: "org:central-lab",
            Outcome: ConsentDisclosureOutcome.Permitted,
            PolicyContext: new ConsentDisclosurePolicyContext("POL-01", "1.0", "SafetyMonitoring", "DIR-A"),
            ReasonForChange: "Site A disclosure"));

        auditService.RecordDecision(new ConsentDisclosureEvaluationRequest(
            TenantId: tenant,
            StudyKey: study,
            SiteKey: siteB,
            ParticipantKey: Guid.CreateVersion7(),
            ActorId: "user:crc-b",
            RecipientId: "org:central-lab",
            Outcome: ConsentDisclosureOutcome.Permitted,
            PolicyContext: new ConsentDisclosurePolicyContext("POL-01", "1.0", "SafetyMonitoring", "DIR-B"),
            ReasonForChange: "Site B disclosure"));

        // Default SiteScopeUnrestricted = false with AuthorizedSiteKeys = null must fail closed (mask all rows)
        ConsentDisclosureAuditQueryResult omittedSites = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenant,
            CallerActorId: "user:crc-a",
            HasGovernanceAuditPrivilege: false,
            StudyKey: study,
            AuthorizedStudyKeys: new HashSet<Guid> { study },
            AuthorizedSiteKeys: null));

        omittedSites.Items.Should().BeEmpty();
        omittedSites.Masked.Should().BeTrue();

        // Explicit SiteScopeUnrestricted = true allows study-wide all-site staff to read all sites in study
        ConsentDisclosureAuditQueryResult unrestricted = auditService.QueryDecisions(new ConsentDisclosureAuditQuery(
            TenantId: tenant,
            CallerActorId: "user:study-lead",
            HasGovernanceAuditPrivilege: false,
            StudyKey: study,
            AuthorizedStudyKeys: new HashSet<Guid> { study },
            AuthorizedSiteKeys: null,
            SiteScopeUnrestricted: true));

        unrestricted.Items.Should().HaveCount(2);
        unrestricted.Masked.Should().BeFalse();
    }
}
