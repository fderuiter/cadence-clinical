using System;
using System.Collections.Generic;
using System.Linq;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application.Commands;
using Cadence.Kernel.Application.WorkQueues;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Execution;
using Cadence.Kernel.Lineage;
using Cadence.Kernel.Modules;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Protocol;
using Cadence.Kernel.Tenancy;
using Cadence.Products.Folio.Ecrf;

using Microsoft.Extensions.DependencyInjection;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Proves before/after behavioral equivalence of Phase 1 Step 5 decoupling: declarative product-family policy
/// resolution for every <see cref="ICommand"/>, self-registering command/persistence DI descriptors, and
/// bounded-context <see cref="IKernelEndpointSlice"/> registration across all 8 Kernel OpenAPI documents.
/// </summary>
public sealed class KernelDecouplingEquivalenceTests
{
    private static readonly ProductFamily[] BlueprintFamilies = [ProductFamily.Blueprint];
    private static readonly ProductFamily[] CaptureFamilies = [ProductFamily.Capture];
    private static readonly ProductFamily[] StudySetupFamilies =
    [
        ProductFamily.Blueprint,
        ProductFamily.Capture,
        ProductFamily.Orbit,
    ];

    private sealed record UnknownTestCommand(TenantId TenantId, string IdempotencyKey, string ReasonForChange) : ICommand<Guid>;

    [Fact]
    public void PolicyCatalog_MatchesPreRefactorOracle_ForEveryKernelStandardsAndFolioCommand()
    {
        var catalog = KernelCommandPolicyCatalog.Default;

        var allCommands = typeof(ICommand).Assembly.GetTypes()
            .Concat(typeof(FolioEcrfModule).Assembly.GetTypes())
            .Where(t => !t.IsAbstract && !t.IsInterface && typeof(ICommand).IsAssignableFrom(t))
            .OrderBy(t => t.FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(allCommands);

        foreach (var commandType in allCommands)
        {
            var expected = PreRefactorOracle(commandType);
            var actual = catalog.ResolveRequiredFamilies(commandType);
            Assert.Equal(expected, actual);
        }

        // Unknown / unannotated commands fall back to AnyEntitledCommandFamilies.
        Assert.Equal(
            KernelCommandPolicyCatalog.AnyEntitledCommandFamilies,
            catalog.ResolveRequiredFamilies(typeof(UnknownTestCommand)));
    }

    [Fact]
    public void AddKernelCommandPipeline_SelfRegistersAllSlicesGuardsResolversAndHandlers()
    {
        var services = new ServiceCollection();
        services.AddKernelCommandPipeline();

        Assert.Contains(services, d => d.ServiceType == typeof(IKernelCommandSender));
        Assert.Contains(services, d => d.ServiceType == typeof(KernelCommandPolicyCatalog));

        var scopingRules = services.Where(d => d.ServiceType == typeof(ISubscriptionScopingRule)).ToArray();
        Assert.Equal(6, scopingRules.Length);

        var hashProviders = services.Where(d => d.ServiceType == typeof(ILegacyRequestHashProvider)).ToArray();
        Assert.Single(hashProviders);

        var targetResolvers = services.Where(d => d.ServiceType == typeof(ICommandTargetResolver)).ToArray();
        Assert.Single(targetResolvers);

        // Verify representative handlers from the self-registering command slices are registered.
        Type[] expectedHandledCommands =
        [
            typeof(ProvisionTenant),
            typeof(DefineConcept),
            typeof(CreateProtocolDraft),
            typeof(Attest),
            typeof(RegisterStudy),
            typeof(RegisterParticipant),
            typeof(RecordObservation),
            typeof(ExportStudySnapshot),
        ];

        var registeredCommandTypes = services
            .Where(d => d.ServiceType.IsGenericType
                && d.ServiceType.GetGenericTypeDefinition() == typeof(ICommandHandler<,>))
            .Select(d => d.ServiceType.GetGenericArguments()[0])
            .ToHashSet();

        foreach (var commandType in expectedHandledCommands)
        {
            Assert.Contains(commandType, registeredCommandTypes);
        }
    }

    [Fact]
    public void AddKernelPersistence_SelfRegistersAllSlicesParticipantsMultiAggregateRulesAndErrorClassifiers()
    {
        var services = new ServiceCollection();
        services.AddKernelPersistence("Host=localhost;Database=cadence;Username=cadence_app;Password=test");

        Assert.Contains(services, d => d.ServiceType == typeof(IKernelUnitOfWorkFactory));
        Assert.Contains(services, d => d.ServiceType == typeof(IStudyDirectory));
        Assert.Contains(services, d => d.ServiceType == typeof(IProtocolVersionReader));
        Assert.Contains(services, d => d.ServiceType == typeof(IObservationRecords));
        Assert.Contains(services, d => d.ServiceType == typeof(ITenantEntitlementReader));
        Assert.Contains(services, d => d.ServiceType == typeof(IKernelLineage));

        Assert.Equal(8, services.Count(d => d.ServiceType == typeof(IWorkItemSource)));

        var participantServiceType = typeof(KernelDbContext).Assembly.GetType("Cadence.Kernel.Persistence.Commands.IKernelTransactionCommitParticipant");
        var ruleServiceType = typeof(KernelDbContext).Assembly.GetType("Cadence.Kernel.Persistence.Commands.IKernelMultiAggregateRule");
        var classifierServiceType = typeof(KernelDbContext).Assembly.GetType("Cadence.Kernel.Persistence.Commands.IKernelSqlErrorClassifier");

        Assert.NotNull(participantServiceType);
        Assert.NotNull(ruleServiceType);
        Assert.NotNull(classifierServiceType);

        Assert.Equal(6, services.Count(d => d.ServiceType == participantServiceType));
        Assert.Equal(5, services.Count(d => d.ServiceType == ruleServiceType));
        Assert.Equal(1, services.Count(d => d.ServiceType == classifierServiceType));
    }

    [Fact]
    public void AddKernelApiEndpointSlices_CoversAllEightKernelOpenApiDocuments_InDeterministicOrder()
    {
        var services = new ServiceCollection();
        services.AddKernelApiEndpointSlices();

        using var provider = services.BuildServiceProvider();
        var slices = provider.GetServices<IKernelEndpointSlice>()
            .OrderBy(s => s.Order)
            .ThenBy(s => s.GetType().FullName, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(13, slices.Length);

        var expectedDocuments = new[]
        {
            KernelOpenApiDocuments.Core,
            KernelOpenApiDocuments.Governance,
            KernelOpenApiDocuments.Observations,
            KernelOpenApiDocuments.Locks,
            KernelOpenApiDocuments.Proposals,
            KernelOpenApiDocuments.Validation,
            KernelOpenApiDocuments.Trust,
            KernelOpenApiDocuments.Identity,
        };

        var actualDocuments = slices.Select(s => s.OpenApiDocument).Distinct(StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedDocuments, actualDocuments);
    }

    private static IReadOnlyList<ProductFamily>? PreRefactorOracle(Type commandType)
    {
        if (commandType == typeof(SwitchTrialTier)
            || commandType == typeof(GrantProductEntitlement)
            || commandType == typeof(RevokeProductEntitlement))
        {
            return null;
        }

        if (commandType == typeof(CreateProtocolDraft)
            || commandType == typeof(ReviseProtocolDraft)
            || commandType == typeof(SubmitProtocolVersionForReview)
            || commandType == typeof(ReturnProtocolVersionToDraft)
            || commandType == typeof(ApproveProtocolVersion)
            || commandType == typeof(WithdrawProtocolVersion)
            || commandType == typeof(ForkProtocolVersion)
            || commandType == typeof(ImportProtocolDraft)
            || commandType == typeof(SaveSimulationReport)
            || commandType == typeof(RegisterCodeSystem)
            || commandType == typeof(ImportCodeSystemVersion)
            || commandType == typeof(DefineConcept)
            || commandType == typeof(ReviseConcept)
            || commandType == typeof(DeprecateConcept)
            || commandType == typeof(MapConcept)
            || commandType == typeof(ReviewConceptMapping))
        {
            return BlueprintFamilies;
        }

        if (commandType == typeof(RegisterParticipant)
            || commandType == typeof(ScreenParticipant)
            || commandType == typeof(ChangeEnrollmentStatus)
            || commandType == typeof(WithdrawParticipant)
            || commandType == typeof(OpenCollectionInstance)
            || commandType == typeof(RecordCollectedValues)
            || commandType == typeof(RecordUnaskedCollectionItem)
            || commandType == typeof(RecordObservation)
            || commandType == typeof(CorrectObservation)
            || commandType == typeof(VerifyObservation)
            || commandType == typeof(RaiseQuery)
            || commandType == typeof(AnswerQuery)
            || commandType == typeof(RetractAssertion)
            || commandType == typeof(RecordPersonIdentity)
            || commandType == typeof(RecordSiteLocalIdentity)
            || commandType == typeof(LinkParticipantToPerson))
        {
            return CaptureFamilies;
        }

        if (commandType == typeof(RegisterStudy)
            || commandType == typeof(RegisterStudyWithInitialProtocol)
            || commandType == typeof(WithdrawStudy)
            || commandType == typeof(RegisterSite)
            || commandType == typeof(LinkSiteToStudy)
            || commandType == typeof(DeclareEffectivity)
            || commandType == typeof(ChangeEffectivityStatus)
            || commandType == typeof(ActivateStudySite)
            || commandType == typeof(SetSiteTimeZone)
            || commandType == typeof(SetStudySiteTimeZone))
        {
            return StudySetupFamilies;
        }

        string ns = commandType.Namespace ?? string.Empty;
        if (ns.StartsWith("Cadence.Kernel.Standards", StringComparison.Ordinal))
        {
            return BlueprintFamilies;
        }

        if (ns.StartsWith("Cadence.Products.Folio.Ecrf", StringComparison.Ordinal))
        {
            return CaptureFamilies;
        }

        return KernelCommandPolicyCatalog.AnyEntitledCommandFamilies;
    }
}
