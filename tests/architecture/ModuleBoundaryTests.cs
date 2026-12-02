using FluentAssertions;

using Mono.Cecil;

using NetArchTest.Rules;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed class ModuleBoundaryTests
{
    private const string ProductPrefix = "Cadence.Products.";
    private const string Allocate = "Cadence.Products.Allocate";

    [Theory]
    [InlineData("Cadence.Products.Folio", "Cadence.Core.Abstractions", true)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Folio.Persistence", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Atlas.Contracts", true)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Atlas.Persistence", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Allocate.Contracts", true)]
    [InlineData("Cadence.Products.Atlas", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Products.Atlas", "Cadence.Products.Allocate.Persistence", false)]
    [InlineData("Cadence.Products.Beacon", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Products.Assure", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Products.Blueprint", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Workspace.Web", "Cadence.Products.Allocate.Contracts", true)]
    [InlineData("Cadence.Workspace.Web", "Cadence.Products.Allocate.Persistence", false)]
    public void ReferencePolicyEnforcesProductAndBlindingBoundaries(string owner, string target, bool allowed)
    {
        new AllowedAssemblyDependencies(owner).Allows(target).Should().Be(allowed);
    }

    [Fact]
    public void ProductAssembliesRespectModuleBoundaries()
    {
        foreach (var assembly in ArchitectureInputs.TargetAssemblies)
        {
            string owner = assembly.GetName().Name!;
            var rule = new AllowedAssemblyDependencies(owner);
            var forbidden = assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(reference => !rule.Allows(reference))
                .ToArray();

            var result = Types.InAssembly(assembly).Should().MeetCustomRule(rule).GetResult();
            result.IsSuccessful.Should().BeTrue(
                "{0} may only reference Cadence.Core and product contracts among Cadence assemblies; rejected: {1}",
                owner, string.Join(", ", forbidden));
            forbidden.Should().BeEmpty("{0} must leave no forbidden assembly references", owner);
        }
    }

    private sealed class AllowedAssemblyDependencies(string owner) : ICustomRule
    {
        public bool MeetsRule(TypeDefinition type) =>
            type.Module.AssemblyReferences.All(reference => Allows(reference.Name));

        internal bool Allows(string reference)
        {
            bool allocateInternal = IsInAssemblyFamily(reference, Allocate)
                && !reference.Equals(Allocate + ".Contracts", StringComparison.Ordinal);
            if (IsInAssemblyFamily(owner, "Cadence.Workspace") && allocateInternal)
            {
                return false;
            }

            if (!owner.StartsWith(ProductPrefix, StringComparison.Ordinal) ||
                !reference.StartsWith("Cadence.", StringComparison.Ordinal))
            {
                return true;
            }

            return reference.StartsWith("Cadence.Core.", StringComparison.Ordinal)
                || (reference.StartsWith(ProductPrefix, StringComparison.Ordinal)
                    && reference.Equals(ProductFamily(reference) + ".Contracts", StringComparison.Ordinal));
        }

        private static bool IsInAssemblyFamily(string name, string family) =>
            name.Equals(family, StringComparison.Ordinal) || name.StartsWith(family + ".", StringComparison.Ordinal);

        private static string ProductFamily(string name)
        {
            int end = name.IndexOf('.', ProductPrefix.Length);
            return end < 0 ? name : name[..end];
        }
    }
}
