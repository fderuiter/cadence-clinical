using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Host;
using Cadence.Kernel.Host.Onboarding;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Tenancy;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Testing;
using Cadence.Testing.Time;

using FluentAssertions;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Xunit;

namespace Cadence.UnitTests.Core;

/// <summary>
/// Regression tests closing P1 b0cae243: default trial entitlements, founder lock.apply grant segregation,
/// local demo subscription provisioning, and modular product-family route mappings.
/// </summary>
[Trait("Category", "Unit")]
public sealed class TrialOnboardingEntitlementsTests
{
    private static readonly DateTimeOffset T0 = FakeClock.DefaultStart;

    [Fact]
    [KernelRule("K-SCOPE-1")]
    [KernelRule("K-AUTH-1")]
    public async Task TrialOnboarding_DefaultsToCompleteTier_AndGrantsFounderTrialDataManagerWithLockApply()
    {
        var ct = TestContext.Current.CancellationToken;
        const string subjectId = "99999999-1111-4444-8888-cccccccccccc";
        var sender = new RecordingOnboardingSender();
        var entitlements = new StaticEntitlementReader(new TenantEntitlementSnapshot(
            TenantId.New(),
            SubscriptionId: null,
            CommercialTier.Complete,
            SubscriptionStatus.Trialing,
            StartedAt: T0,
            TrialEndsAt: T0.AddDays(30),
            IsReadOnly: false,
            ProductFamilies: CommercialCatalog.FamiliesForTier(CommercialTier.Complete)));

        await using var provider = new ServiceCollection()
            .AddLogging()
            .AddScoped<ServiceActorScope>()
            .AddScoped<IKernelCommandSender>(_ => sender)
            .BuildServiceProvider();

        var service = new TrialOnboardingService(
            new EmptyTenantDirectory(),
            new EmptyStudyDirectory(),
            new NoForeignBindingProbe(),
            entitlements,
            provider.GetRequiredService<IServiceScopeFactory>(),
            new NoOpKeycloakClient(),
            new FakeClock(T0),
            provider.GetRequiredService<ILogger<TrialOnboardingService>>());

        var result = await service.BootstrapAsync(
            Actor.Person(subjectId),
            new TrialOnboardingInput("Apex Clinical Research", "US"),
            ct);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);

        var subscriptionCmd = sender.Commands.OfType<ProvisionSubscription>().Should().ContainSingle().Subject;
        subscriptionCmd.Tier.Should().Be(CommercialTier.Complete);
        subscriptionCmd.Status.Should().Be(SubscriptionStatus.Trialing);

        var definedRoles = sender.Commands.OfType<DefineRole>().ToDictionary(r => r.Code, r => r.Capabilities);
        definedRoles["SPONSOR_ADMIN"].Should().NotContain("lock.apply");
        definedRoles["TRIAL_DATA_MANAGER"].Should().Contain("lock.apply");

        var founderDmGrant = sender.Commands.OfType<IssueGrant>()
            .SingleOrDefault(g => g.Grantee == Actor.Person(subjectId)
                && g.IdempotencyKey.EndsWith(":grant:trial-data-manager", StringComparison.Ordinal));
        founderDmGrant.Should().NotBeNull("trial founder must hold TRIAL_DATA_MANAGER for lock.apply without breaking SPONSOR_ADMIN segregation");
    }

    [Fact]
    [KernelRule("K-SCOPE-1")]
    public void DevelopmentDemoData_IncludesSubscriptionProvisionCapability()
    {
        DevelopmentDemoData.SeederCapabilities.Should().Contain("subscription.provision");
    }

    [Theory]
    [InlineData("/api/v1/core/modules", null)]
    [InlineData("/api/v1/core/audit/verify", null)]
    [InlineData("/api/v1/blueprint/protocols", ProductFamily.Blueprint)]
    [InlineData("/api/v1/atlas/sites", ProductFamily.Orbit)]
    [InlineData("/api/v1/beacon/consents", ProductFamily.Engage)]
    [InlineData("/api/v1/participant/tasks", ProductFamily.Engage)]
    [InlineData("/api/v1/assure/capa", ProductFamily.Assure)]
    [KernelRule("K-SCOPE-1")]
    public void ProductFamilyGuardMiddleware_MapsModularPlatformRoutesToCanonicalFamilies(
        string path,
        ProductFamily? expectedFamily)
    {
        var families = ProductFamilyGuardMiddleware.ResolveRequiredFamilies(path, "GET");
        if (expectedFamily is null)
        {
            families.Should().BeNull();
        }
        else
        {
            families.Should().ContainSingle().Which.Should().Be(expectedFamily.Value);
        }
    }

    private sealed class EmptyTenantDirectory : ITenantDirectory
    {
        public Task<TenantId?> FindActiveByCodeAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult<TenantId?>(null);
    }

    private sealed class EmptyStudyDirectory : IStudyDirectory
    {
        public Task<IReadOnlyList<StudyDirectoryEntry>> ListStudiesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudyDirectoryEntry>>([]);

        public Task<StudyDirectoryEntry?> FindStudyAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<StudyDirectoryEntry?> FindStudyByCodeAsync(TenantId tenant, string studyCode, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudyDirectoryEntry?>(null);

        public Task<IReadOnlyList<OrganizationDirectoryEntry>> ListOrganizationsAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<OrganizationDirectoryEntry>>([]);

        public Task<OrganizationDirectoryEntry?> FindOrganizationAsync(TenantId tenant, OrganizationId organizationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<OrganizationDirectoryEntry?> FindOrganizationByCodeAsync(TenantId tenant, string code, CancellationToken cancellationToken = default) =>
            Task.FromResult<OrganizationDirectoryEntry?>(null);

        public Task<IReadOnlyList<SiteDirectoryEntry>> ListSitesAsync(TenantId tenant, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SiteDirectoryEntry>>([]);

        public Task<SiteDirectoryEntry?> FindSiteAsync(TenantId tenant, SiteId siteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<SiteDirectoryEntry?> FindSiteByCodeAsync(
            TenantId tenant,
            string siteCode,
            OrganizationId? institutionId = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<SiteDirectoryEntry?>(null);

        public Task<IReadOnlyList<StudySiteDirectoryEntry>> ListStudySitesAsync(TenantId tenant, StudyId studyId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<StudySiteDirectoryEntry>>([]);

        public Task<StudySiteDirectoryEntry?> FindStudySiteAsync(TenantId tenant, StudySiteId studySiteId, CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);

        public Task<StudySiteDirectoryEntry?> FindStudySiteBySiteAsync(
            TenantId tenant,
            StudyId studyId,
            SiteId siteId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<StudySiteDirectoryEntry?>(null);
    }

    private sealed class NoForeignBindingProbe : ISubjectTenantBindingProbe
    {
        public Task<bool> HasForeignBindingAsync(string subjectId, PersonId derivedPersonId, TenantId excludedTenantId, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class StaticEntitlementReader(TenantEntitlementSnapshot snapshot) : ITenantEntitlementReader
    {
        public Task<TenantEntitlementSnapshot> GetEntitlementsAsync(
            TenantId tenantId,
            DateTimeOffset asOf,
            CancellationToken cancellationToken,
            DateTimeOffset? knownAt = null) =>
            Task.FromResult(snapshot);
    }

    private sealed class NoOpKeycloakClient : IKeycloakOnboardingClient
    {
        public Task AssignTrialWorkspaceAsync(
            string subjectId,
            string tenantCode,
            IReadOnlyList<string> realmRoles,
            IReadOnlyList<string> siteCodes,
            IReadOnlyList<string> studyCodes,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;

        public Task GrantStudyScopeAsync(
            Actor caller,
            TenantId tenantId,
            string? tenantCode,
            string studyCode,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class RecordingOnboardingSender : IKernelCommandSender
    {
        public List<ICommand> Commands { get; } = [];

        public Task<CommandResult<TResult>> SendAsync<TResult>(
            ICommand<TResult> command,
            CommandMetadata? metadata = null,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command);
            object outcome = command switch
            {
                ProvisionTenant pt => pt.TenantId,
                DefineRole dr => new RoleState(dr.RoleId, dr.Code, dr.Name, dr.Capabilities),
                IssueGrant ig => new GrantState(ig.GrantId, ig.Grantee, ig.Capability, ig.RoleId, ig.Scope, null, ig.WithGrantOption, ig.ValidFrom, ig.ValidTo, false),
                RegisterOrganization ro => ro.OrganizationId,
                RegisterSite rs => rs.SiteId,
                RegisterPerson rp => rp.PersonId,
                RegisterTenantMembership rtm => rtm.TenantMembershipId,
                ProvisionSubscription ps => ps.SubscriptionId,
                DefineWorkQueue dwq => new WorkQueueDefinitionState(dwq.WorkQueueDefinitionId, dwq.Code, 1, dwq.Title, dwq.Capability, dwq.VerbClass, dwq.Source),
                DefineQualificationRequirement dqr => new QualificationRequirementState(dqr.RequirementId, dqr.Capability, dqr.QualificationCode, dqr.ProtocolVersionId, dqr.Scope, dqr.ValidFrom, dqr.ValidTo, false),
                RegisterArtifact ra => new ArtifactState(ra.ArtifactId, ra.Kind, ra.StudyId, ra.Title, ra.ArtifactVersionId, 1, ra.Content.ContentHash),
                RecordQualification rq => new QualificationState(rq.QualificationId, rq.Holder, rq.Kind, rq.Code, rq.ProtocolVersionId, rq.Evidence, rq.ValidFrom, rq.ValidTo, false),
                _ => throw new NotSupportedException($"Unexpected onboarding command {command.GetType().Name}."),
            };

            return Task.FromResult(CommandResult<TResult>.Success((TResult)outcome));
        }
    }
}
