using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

using Cadence.Templating;

using FluentAssertions;

using Fluid;

using Mono.Cecil;

using Xunit;

namespace Cadence.ArchitectureTests.Architecture;

/// <summary>
/// ADR-TOOLING-20261228-let-dependabot-updates-run-to-completion: a Liquid template can read every public member of its
/// model, so the templates themselves are the boundary. Only the code listed here may parse one, and it reads the text
/// from the resources embedded in the module. A template that a study, a sponsor or a user supplies needs its own model
/// with only the data it may show, and a decision that changes this test.
/// </summary>
public class TemplateSourceBoundaryTests
{
    private const string Renderer = "Cadence.Templating.FluidTemplateRenderer";
    private const string VigilExport = "Cadence.Products.Vigil.E2bExport.VigilE2BExport";

    /// <summary>Validates that exactly the known types parse templates.</summary>
    [Fact(DisplayName = "LiquidTemplates_AreParsed_OnlyByTheKnownRenderers")]
    [Trait("Category", "Architecture")]
    public void LiquidTemplatesAreParsedOnlyByTheKnownRenderers() =>
        ProductionAssemblies()
            .SelectMany(path => Scan(path, IsTemplateParse))
            .Distinct()
            .Should().BeEquivalentTo([Renderer, VigilExport], "a new way to load a template needs a review of the data it can read");

    /// <summary>Validates that those types read embedded resources and no file, network or directory source.</summary>
    [Fact(DisplayName = "LiquidTemplates_AreRead_OnlyFromEmbeddedResources")]
    [Trait("Category", "Architecture")]
    public void LiquidTemplatesAreReadOnlyFromEmbeddedResources()
    {
        string[] assemblies = ProductionAssemblies();
        string[] parsers = [Renderer, VigilExport];

        assemblies.SelectMany(path => Scan(path, IsEmbeddedResourceRead)).Should().Contain(parsers);
        assemblies.SelectMany(path => Scan(path, IsOutsideSource)).Intersect(parsers)
            .Should().BeEmpty("templates ship with the module that renders them");
    }

    /// <summary>The same scan finds a type that parses template text from a file, so it is not vacuous.</summary>
    [Fact(DisplayName = "LiquidTemplateScan_Bites_WhenATypeParsesAFile")]
    [Trait("Category", "Architecture")]
    public void ScanBitesWhenATypeParsesAFile()
    {
        string self = typeof(TemplateSourceBoundaryTests).Assembly.Location;

        Scan(self, IsTemplateParse).Should().Contain(typeof(FileTemplateFixture).FullName);
        Scan(self, IsOutsideSource).Should().Contain(typeof(FileTemplateFixture).FullName);
    }

    private static string[] ProductionAssemblies()
    {
        string[] paths = [.. Directory.GetFiles(AppContext.BaseDirectory, "Cadence.*.dll")
            .Where(path => !Path.GetFileName(path).Contains("Test", StringComparison.OrdinalIgnoreCase))];
        paths.Should().Contain(path => path.EndsWith("Cadence.Products.Vigil.dll", StringComparison.Ordinal))
            .And.Contain(typeof(FluidTemplateRenderer).Assembly.Location);
        return paths;
    }

    // The outermost types whose methods, async state machines and lambdas included, call a matching member.
    private static string[] Scan(string assemblyPath, Func<MethodReference, bool> matches)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);
        return [.. module.GetTypes()
            .Where(type => type.Methods.Any(method => method.HasBody
                && method.Body.Instructions.Any(i => i.Operand is MethodReference target && matches(target))))
            .Select(OuterType)
            .Distinct()];
    }

    private static bool IsTemplateParse(MethodReference target) =>
        target.DeclaringType.Namespace == nameof(Fluid) && target.Name is ("Parse" or "TryParse");

    private static bool IsEmbeddedResourceRead(MethodReference target) =>
        target.Name == nameof(Assembly.GetManifestResourceStream);

    private static bool IsOutsideSource(MethodReference target) =>
        target.DeclaringType.FullName is "System.IO.File" or "System.IO.FileInfo" or "System.IO.FileStream" or "System.IO.Directory"
        || target.DeclaringType.Namespace.StartsWith("System.Net.", StringComparison.Ordinal);

    private static string OuterType(TypeDefinition type)
    {
        while (type.DeclaringType is not null)
        {
            type = type.DeclaringType;
        }

        return type.FullName;
    }
}

/// <summary>Parses a template from disk, which production code must never do.</summary>
internal static class FileTemplateFixture
{
    internal static IFluidTemplate Load(string path) => new FluidParser().Parse(File.ReadAllText(path));
}
