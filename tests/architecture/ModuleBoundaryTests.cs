using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

using FluentAssertions;

using Mono.Cecil;

using NetArchTest.Rules;

using Xunit;

namespace Cadence.Architecture.Tests;

public sealed class ModuleBoundaryTests
{
    private const string ProductPrefix = "Cadence.Products.";
    private const string Allocate = "Cadence.Products.Allocate";
    private const string FolioEcrf = "Cadence.Products.Folio.Ecrf";

    // K-XS-2: every product may use the kernel's public abstractions and module SDK, never kernel internals.
    private static readonly HashSet<string> KernelModuleSdk = new(StringComparer.Ordinal)
    {
        "Cadence.Kernel.Abstractions",
        "Cadence.Kernel.Modules",
    };

    // ADR-PLATFORM-20261204-folio-ecrf-kernel-module-boundary: only the relocated kernel eCRF module keeps the durable
    // single-use signature token store and the shared security services it used under apps/execution/module.
    private static readonly Dictionary<string, HashSet<string>> SingleAssemblyAllowlist = new(StringComparer.Ordinal)
    {
        [FolioEcrf] = new(StringComparer.Ordinal) { "Cadence.Database", "Cadence.Security" },
        ["Cadence.Products.Beacon"] = new(StringComparer.Ordinal) { "Cadence.Beacon.Edge.Contracts" },
    };

    private static readonly string[] BeaconPortalForbiddenPrefixes =
    [
        "Cadence.Database",
        "Microsoft.EntityFrameworkCore",
        "Npgsql",
        "MassTransit.EntityFrameworkCore",
        "Cadence.Platform.Host",
        "Cadence.Core.GxP",
        "Cadence.Security",
        "Cadence.Workspace",
        "Cadence.Products.",
    ];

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
    [InlineData("Cadence.Products.Folio", "Cadence.Kernel.Abstractions", true)]
    [InlineData("Cadence.Products.Atlas", "Cadence.Kernel.Modules", true)]
    [InlineData("Cadence.Products.Folio", "Cadence.Kernel.Application", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Kernel.Persistence", false)]
    [InlineData("Cadence.Products.Folio.Ecrf", "Cadence.Kernel.Persistence", false)]
    [InlineData("Cadence.Products.Folio.Ecrf", "Cadence.Database", true)]
    [InlineData("Cadence.Products.Folio.Ecrf", "Cadence.Security", true)]
    [InlineData("Cadence.Products.Folio.Ecrf", "Cadence.Products.Folio.Contracts", true)]
    [InlineData("Cadence.Products.Folio.Ecrf", "Cadence.Products.Allocate", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Database", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Security", false)]
    [InlineData("Cadence.Products.Vigil", "Cadence.Database", false)]
    [InlineData("Cadence.Products.Atlas", "Cadence.Security", false)]
    [InlineData("Cadence.Products.Folio", "Cadence.Products.Folio.Ecrf", false)]
    [InlineData("Cadence.Products.Atlas", "Cadence.Products.Folio.Ecrf", false)]
    [InlineData("Cadence.Workspace.Web", "Cadence.Products.Allocate.Contracts", true)]
    [InlineData("Cadence.Workspace.Web", "Cadence.Products.Allocate.Persistence", false)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Beacon.Edge.Contracts", true)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Kernel.Abstractions", true)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Products.Beacon", false)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Products.Beacon.Contracts", false)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Core.GxP", false)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Database", false)]
    [InlineData("Cadence.Beacon.Portal", "Cadence.Security", false)]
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
                "{0} may only reference Cadence.Core, the kernel module SDK and product contracts among Cadence assemblies (plus its ADR allowlist); rejected: {1}",
                owner, string.Join(", ", forbidden));
            forbidden.Should().BeEmpty("{0} must leave no forbidden assembly references", owner);
        }
    }

    [Fact]
    public void BeaconPortalTransitiveClosure_HasZeroDatabaseStaffOrBlindingAssemblies()
    {
        Assembly portalAssembly = Assembly.Load(new AssemblyName("Cadence.Beacon.Portal"));
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<Assembly>();
        queue.Enqueue(portalAssembly);
        visited.Add(portalAssembly.GetName().Name!);

        while (queue.Count > 0)
        {
            Assembly current = queue.Dequeue();
            foreach (AssemblyName reference in current.GetReferencedAssemblies())
            {
                string name = reference.Name ?? string.Empty;
                if (string.IsNullOrEmpty(name) || !visited.Add(name))
                {
                    continue;
                }

                try
                {
                    queue.Enqueue(Assembly.Load(reference));
                }
                catch
                {
                    // Framework or platform-specific reference not loaded in test context; its name is still checked below.
                }
            }
        }

        visited.Remove("Cadence.Beacon.Portal");

        string[] forbiddenInClosure = visited
            .Where(IsForbiddenForBeaconPortal)
            .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        forbiddenInClosure.Should().BeEmpty(
            "Cadence.Beacon.Portal must remain a DB-free participant edge BFF with zero transitive references to database, staff, GxP, security, or product assemblies");

        // Also inspect Cadence.Beacon.Portal.deps.json when present in its build output to catch NuGet/transitive runtime graph leaks.
        string portalBinDir = Path.Combine(ArchitectureInputs.RepositoryRoot(), "products", "beacon", "portal", "bin");
        if (Directory.Exists(portalBinDir))
        {
            string? depsJsonPath = Directory.EnumerateFiles(portalBinDir, "Cadence.Beacon.Portal.deps.json", SearchOption.AllDirectories)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (depsJsonPath is not null)
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(depsJsonPath));
                var depsLibraries = new List<string>();
                if (doc.RootElement.TryGetProperty("libraries", out JsonElement libraries))
                {
                    foreach (JsonProperty lib in libraries.EnumerateObject())
                    {
                        string libName = lib.Name.Split('/')[0];
                        if (!libName.Equals("Cadence.Beacon.Portal", StringComparison.OrdinalIgnoreCase))
                        {
                            depsLibraries.Add(libName);
                        }
                    }
                }

                string[] forbiddenInDeps = depsLibraries
                    .Where(IsForbiddenForBeaconPortal)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static n => n, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                forbiddenInDeps.Should().BeEmpty(
                    "Cadence.Beacon.Portal.deps.json ({0}) must not contain database, staff, GxP, security, or product libraries",
                    depsJsonPath);
            }
        }
    }

    private static bool IsForbiddenForBeaconPortal(string assemblyName) =>
        BeaconPortalForbiddenPrefixes.Any(prefix =>
            assemblyName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    [Fact]
    public void PlatformHostProgramHasZeroDirectProductModuleReferences()
    {
        string programPath = Path.Combine(
            ArchitectureInputs.RepositoryRoot(),
            "platform",
            "host",
            "Cadence.Platform.Host",
            "Program.cs");
        string source = File.ReadAllText(programPath);

        source.Should().NotContain(
            ProductPrefix,
            "Cadence.Platform.Host/Program.cs must compose product modules via AddCadenceProductModules/ConfigureCadenceProductModules/UseCadenceProductModules/MapCadenceProductModules without per-product references");

        source.Should().NotContain(
            "/internal/v1/beacon",
            "product-specific internal route prefixes belong inside the owning product module via ICadenceProductMiddlewareModule");

        source.Should().NotContain(
            "BeaconInternalEdge",
            "product-specific authentication scheme literals belong inside the owning product module");

        Regex.IsMatch(
                source,
                @"/(?:api|internal)/v1/(?:allocate|assure|atlas|beacon|blueprint|folio|lens|vigil)\b",
                RegexOptions.IgnoreCase)
            .Should().BeFalse(
                "Cadence.Platform.Host/Program.cs must not hardcode product route prefixes");
    }

    private sealed class AllowedAssemblyDependencies(string owner) : ICustomRule
    {
        public bool MeetsRule(TypeDefinition type) =>
            type.Module.AssemblyReferences.All(reference => Allows(reference.Name));

        internal bool Allows(string reference)
        {
            if (owner.Equals("Cadence.Beacon.Portal", StringComparison.Ordinal))
            {
                if (IsForbiddenForBeaconPortal(reference))
                {
                    return false;
                }

                return !reference.StartsWith("Cadence.", StringComparison.Ordinal)
                    || reference.Equals("Cadence.Beacon.Edge.Contracts", StringComparison.Ordinal)
                    || reference.Equals("Cadence.Kernel.Abstractions", StringComparison.Ordinal);
            }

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
                || KernelModuleSdk.Contains(reference)
                || (SingleAssemblyAllowlist.TryGetValue(owner, out var granted) && granted.Contains(reference))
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
