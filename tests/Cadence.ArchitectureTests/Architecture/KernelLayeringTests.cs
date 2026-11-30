using System;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Text.Json.Serialization;

using Cadence.Kernel;
using Cadence.Kernel.Api;
using Cadence.Kernel.Application;
using Cadence.Kernel.Domain.Entities;
using Cadence.Kernel.Persistence;
using Cadence.Kernel.Serialization;
using Cadence.Testing;

using FluentAssertions;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// Enforces the dependency direction between the five kernel assemblies (spec §2.4, #4772):
/// Abstractions → Domain → Application → Persistence → Api, with Abstractions, Domain and Application free of EF Core,
/// ASP.NET Core, Npgsql and rendering. Application reaches the module SDK, which carries EF Core for module contexts
/// (ADR-2600), but must not use it: persistence stays behind its ports.
/// </summary>
public class KernelLayeringTests
{
    private static readonly string[] InfrastructurePrefixes =
    [
        "Microsoft.EntityFrameworkCore",
        "Microsoft.AspNetCore",
        "Npgsql",
    ];

    private static readonly string[] BaselineEntityIdFullNames =
    [
        "Cadence.Kernel.ArtifactId",
        "Cadence.Kernel.ArtifactVersionId",
        "Cadence.Kernel.AssertionId",
        "Cadence.Kernel.AttestationId",
        "Cadence.Kernel.CodeSystemId",
        "Cadence.Kernel.CodeSystemVersionId",
        "Cadence.Kernel.CollectionInstanceId",
        "Cadence.Kernel.ConceptId",
        "Cadence.Kernel.ConceptMappingId",
        "Cadence.Kernel.EffectivityId",
        "Cadence.Kernel.EnrollmentId",
        "Cadence.Kernel.FormQueryId",
        "Cadence.Kernel.FormVersionSnapshotId",
        "Cadence.Kernel.GrantId",
        "Cadence.Kernel.ObservationId",
        "Cadence.Kernel.OrganizationId",
        "Cadence.Kernel.ParticipantId",
        "Cadence.Kernel.PersonId",
        "Cadence.Kernel.ProductEntitlementId",
        "Cadence.Kernel.ProposalId",
        "Cadence.Kernel.ProtocolElementId",
        "Cadence.Kernel.ProtocolVersionId",
        "Cadence.Kernel.QualificationId",
        "Cadence.Kernel.QualificationRequirementId",
        "Cadence.Kernel.RoleId",
        "Cadence.Kernel.SiteId",
        "Cadence.Kernel.Standards.LibraryItemId",
        "Cadence.Kernel.Standards.StandardVersionId",
        "Cadence.Kernel.Standards.StudyStandardsProfileId",
        "Cadence.Kernel.StudyId",
        "Cadence.Kernel.StudySiteId",
        "Cadence.Kernel.SubscriptionId",
        "Cadence.Kernel.TaskConfigurationId",
        "Cadence.Kernel.TenantId",
        "Cadence.Kernel.TenantMembershipId",
        "Cadence.Kernel.Validation.ValidationFindingId",
        "Cadence.Kernel.Validation.ValidationRunId",
        "Cadence.Kernel.WorkQueueDefinitionId",
    ];

    private static readonly Assembly Abstractions = typeof(Cadence.Kernel.StudyId).Assembly;
    private static readonly Assembly Domain = typeof(Study).Assembly;
    private static readonly Assembly Application = typeof(KernelApplicationAssembly).Assembly;
    private static readonly Assembly Persistence = typeof(KernelPersistenceServiceCollectionExtensions).Assembly;
    private static readonly Assembly Api = typeof(KernelApiEndpointRouteBuilderExtensions).Assembly;
    private static readonly Assembly Modules = typeof(Cadence.Kernel.Modules.IKernelUnitOfWork).Assembly;

    /// <summary>
    /// Validates that Kernel.Abstractions, Kernel.Domain and Kernel.Application reference no EF Core, ASP.NET Core or
    /// Npgsql assembly.
    /// </summary>
    [Theory(DisplayName = "Kernel_DomainAndAbstractions_AreFreeOfInfrastructure")]
    [InlineData("Cadence.Kernel.Abstractions")]
    [InlineData("Cadence.Kernel.Domain")]
    [InlineData("Cadence.Kernel.Application")]
    [Trait("Category", "Architecture")]
    public void KernelDomainAndAbstractionsAreFreeOfInfrastructure(string assemblyName)
    {
        var assembly = new[] { Abstractions, Domain, Application }.Single(a => a.GetName().Name == assemblyName);

        References(assembly)
            .Where(r => InfrastructurePrefixes.Any(p => r.StartsWith(p, StringComparison.Ordinal)))
            .Should().BeEmpty($"{assemblyName} must stay pure (spec §2.4)");
    }

    /// <summary>
    /// Validates that no kernel assembly references the rendering package (rendering is a kernel non-goal, §0.2).
    /// </summary>
    [Fact(DisplayName = "Kernel_Assemblies_DoNotReferenceTemplating")]
    [Trait("Category", "Architecture")]
    public void KernelAssembliesDoNotReferenceTemplating()
    {
        foreach (var assembly in new[] { Abstractions, Domain, Application, Persistence, Api })
        {
            References(assembly).Should().NotContain(r => r.StartsWith("Cadence.Templating", StringComparison.Ordinal)
                    || r.StartsWith("Fluid", StringComparison.Ordinal),
                $"{assembly.GetName().Name} must not carry rendering");
        }
    }

    /// <summary>
    /// Validates the kernel dependency direction: inner layers never reference outer ones.
    /// </summary>
    [Fact(DisplayName = "Kernel_Layers_DependInwardOnly")]
    [Trait("Category", "Architecture")]
    public void KernelLayersDependInwardOnly()
    {
        References(Abstractions).Should().NotContain(r => r.StartsWith("Cadence.", StringComparison.Ordinal),
            "Abstractions is the innermost kernel layer");
        References(Domain).Should().NotContain(
            ["Cadence.Kernel.Application", "Cadence.Kernel.Persistence", "Cadence.Kernel.Api"]);
        References(Application).Should().NotContain(["Cadence.Kernel.Persistence", "Cadence.Kernel.Api"]);
        References(Persistence).Should().NotContain("Cadence.Kernel.Api");
        References(Modules).Should().NotContain(
            ["Cadence.Kernel.Domain", "Cadence.Kernel.Application", "Cadence.Kernel.Persistence", "Cadence.Kernel.Api"],
            "the module SDK is what modules reference instead of the kernel's inner layers (ADR-2600)");
    }

    /// <summary>
    /// Guards the public converter API surface in Cadence.Kernel.Abstractions: closed generic converter attributes on every
    /// exported IEntityId&lt;TSelf&gt; struct alongside public forwarding compatibility converter subclasses for all 38 baseline IDs.
    /// </summary>
    [Fact(DisplayName = "Kernel_Abstractions_PreservesEntityIdConverterPublicApiSurface")]
    [Trait("Category", "Architecture")]
    public void KernelAbstractionsPreservesEntityIdConverterPublicApiSurface()
    {
        typeof(EntityIdTypeConverter<>).IsPublic.Should().BeTrue();
        typeof(EntityIdTypeConverter<>).IsAbstract.Should().BeFalse("EntityIdTypeConverter<TId> must be concrete for closed generic TypeConverterAttribute usage");
        typeof(EntityIdJsonConverter<>).IsPublic.Should().BeTrue();
        typeof(EntityIdJsonConverter<>).IsAbstract.Should().BeFalse();
        typeof(EntityIdOperations).IsPublic.Should().BeTrue();
        (typeof(EntityIdOperations).IsAbstract && typeof(EntityIdOperations).IsSealed).Should().BeTrue();

        var entityIdTypes = Abstractions.GetExportedTypes()
            .Where(t => t.IsValueType && t.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEntityId<>)))
            .ToDictionary(t => t.FullName!, StringComparer.Ordinal);

        entityIdTypes.Keys.Should().Contain(BaselineEntityIdFullNames,
            "all 38 baseline strongly-typed entity identifiers must remain exported from Cadence.Kernel.Abstractions");

        foreach (var (fullName, idType) in entityIdTypes)
        {
            var expectedTypeConverter = typeof(EntityIdTypeConverter<>).MakeGenericType(idType);
            var expectedJsonConverter = typeof(EntityIdJsonConverter<>).MakeGenericType(idType);

            var typeConverterAttr = idType.GetCustomAttribute<TypeConverterAttribute>(inherit: false);
            typeConverterAttr.Should().NotBeNull($"{fullName} must declare [TypeConverter]");
            Type.GetType(typeConverterAttr!.ConverterTypeName, throwOnError: true)
                .Should().Be(expectedTypeConverter, $"{fullName} must use closed generic EntityIdTypeConverter<{idType.Name}>");

            var jsonConverterAttr = idType.GetCustomAttribute<JsonConverterAttribute>(inherit: false);
            jsonConverterAttr.Should().NotBeNull($"{fullName} must declare [JsonConverter]");
            jsonConverterAttr!.ConverterType
                .Should().Be(expectedJsonConverter, $"{fullName} must use closed generic EntityIdJsonConverter<{idType.Name}>");
        }

        foreach (var fullName in BaselineEntityIdFullNames)
        {
            var idType = entityIdTypes[fullName];
            AssertCompatibilityConverter(
                $"{fullName}TypeConverter",
                typeof(EntityIdTypeConverter<>).MakeGenericType(idType));
            AssertCompatibilityConverter(
                $"{fullName}JsonConverter",
                typeof(EntityIdJsonConverter<>).MakeGenericType(idType));
        }
    }

    private static void AssertCompatibilityConverter(string converterFullName, Type expectedBaseType)
    {
        var converterType = Abstractions.GetType(converterFullName, throwOnError: false);
        converterType.Should().NotBeNull($"{converterFullName} must remain part of the Cadence.Kernel.Abstractions public API");
        converterType!.IsPublic.Should().BeTrue($"{converterFullName} must remain public");
        converterType.IsSealed.Should().BeTrue($"{converterFullName} should be sealed");
        converterType.IsAbstract.Should().BeFalse();
        converterType.BaseType.Should().Be(expectedBaseType, $"{converterFullName} must forward to {expectedBaseType.Name}");
        converterType.GetConstructor(Type.EmptyTypes).Should().NotBeNull($"{converterFullName} must expose a public parameterless constructor");
    }

    private static string[] References(Assembly assembly) =>
        [.. assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty)];
}
