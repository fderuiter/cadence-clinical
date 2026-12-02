using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;

using Cadence.ToolingCore.Primitives;
using Cadence.Topology;

namespace Cadence.ToolingCore.Services;

public static partial class DevEnvironmentValidatorService
{
    public sealed record ServicePortMapping(
        string RawServiceName,
        string CanonicalName,
        int Port,
        string RelativeFilePath,
        int LineNumber,
        string Schema = ""
    );

    private static readonly string[] RequiredExecutionOptionCKeys =
    [
        "ConnectionStrings__cadence",
        "GATEWAY_SECRET",
        "AUDIT_LOG_SECRET_KEY",
        "DemographicsEncryption__KeyBase64",
        "RANDOMIZATION_ALLOCATION_KEY",
        "CGT_BARCODE_HMAC_KEY",
    ];

    [GeneratedRegex(@"[\s\-]+")]
    private static partial Regex ServiceSeparatorRegex();

    [GeneratedRegex(@"\b(?:5173|7687|8017|8019)\b")]
    private static partial Regex RetiredPortRegex();

    [GeneratedRegex(@"^(?i)(?:Aspire(?:\.|$)|Testcontainers(?:\.|$)|SSH\.NET$)", RegexOptions.CultureInvariant)]
    private static partial Regex ForbiddenOrchestrationPackageRegex();

    public static int ValidateDevEnvironment(string? repoRoot = null)
    {
        repoRoot ??= WorkspacePrimitives.FindRepoRoot();
        Console.WriteLine("Validating local dev environment documentation against service configurations...");

        string docPath = Path.Combine(repoRoot, "docs", "LOCAL_DEV_ENVIRONMENT.md");
        string gatewayPath = Path.Combine(repoRoot, "apps", "gateway", "src", "Program.cs");
        string orchestratorPath = Path.Combine(repoRoot, "packages", "tooling_core", "src", "Services", "LocalDevOrchestrator.cs");

        if (!File.Exists(docPath))
        {
            Console.WriteLine($"[ERROR] Dev environment documentation file not found: {docPath}");
            return 1;
        }

        if (!File.Exists(gatewayPath))
        {
            Console.WriteLine($"[ERROR] Gateway Program.cs file not found: {gatewayPath}");
            return 1;
        }

        if (!File.Exists(orchestratorPath))
        {
            Console.WriteLine($"[ERROR] LocalDevOrchestrator.cs file not found: {orchestratorPath}");
            return 1;
        }

        var docMappings = ParseDocMappings(docPath, repoRoot);
        var gatewayMappings = ParseGatewayMappings(gatewayPath, repoRoot);
        var orchestratorMappings = ParseOrchestratorMappings(orchestratorPath, repoRoot);
        var viteMappings = ParseViteMappings(repoRoot);

        bool hasError = !ValidateOrchestrationDependencyGuardrails(repoRoot);
        string relativeDocPath = Path.GetRelativePath(repoRoot, docPath);

        // Check 1: Mismatches/missing between docs and gateway
        foreach (var (canonical, gatewayInfo) in gatewayMappings)
        {
            if (!docMappings.TryGetValue(canonical, out var docInfo))
            {
                Console.WriteLine($"[ERROR] Service '{gatewayInfo.RawServiceName}' defined in {gatewayInfo.RelativeFilePath}:{gatewayInfo.LineNumber} (port {gatewayInfo.Port}) is missing from {relativeDocPath}.");
                hasError = true;
            }
            else if (docInfo.Port != gatewayInfo.Port)
            {
                Console.WriteLine($"[ERROR] Dev environment documentation drift detected between {docInfo.RelativeFilePath} and {gatewayInfo.RelativeFilePath}:");
                Console.WriteLine($"  - Service '{canonical}':");
                Console.WriteLine($"      {docInfo.RelativeFilePath}:{docInfo.LineNumber} specifies port {docInfo.Port} (expected)");
                Console.WriteLine($"      {gatewayInfo.RelativeFilePath}:{gatewayInfo.LineNumber} specifies port {gatewayInfo.Port} (actual)");
                hasError = true;
            }
        }

        // Check 2: Mismatches/missing between docs and LocalDevOrchestrator
        foreach (var (canonical, orchestratorInfo) in orchestratorMappings)
        {
            if (!docMappings.TryGetValue(canonical, out var docInfo))
            {
                Console.WriteLine($"[ERROR] Service '{orchestratorInfo.RawServiceName}' defined in {orchestratorInfo.RelativeFilePath}:{orchestratorInfo.LineNumber} (port {orchestratorInfo.Port}) is missing from {relativeDocPath}.");
                hasError = true;
            }
            else if (docInfo.Port != orchestratorInfo.Port)
            {
                Console.WriteLine($"[ERROR] Dev environment documentation drift detected between {docInfo.RelativeFilePath} and {orchestratorInfo.RelativeFilePath}:");
                Console.WriteLine($"  - Service '{canonical}':");
                Console.WriteLine($"      {docInfo.RelativeFilePath}:{docInfo.LineNumber} specifies port {docInfo.Port} (expected)");
                Console.WriteLine($"      {orchestratorInfo.RelativeFilePath}:{orchestratorInfo.LineNumber} specifies port {orchestratorInfo.Port} (actual)");
                hasError = true;
            }
        }

        // Check 3: Mismatches/missing between docs (and LocalDevOrchestrator when present) and Vite frontend configs
        foreach (var (canonical, viteInfo) in viteMappings)
        {
            if (!docMappings.TryGetValue(canonical, out var docInfo))
            {
                Console.WriteLine($"[ERROR] Frontend app '{viteInfo.RawServiceName}' defined in {viteInfo.RelativeFilePath}:{viteInfo.LineNumber} (port {viteInfo.Port}) is missing from {relativeDocPath}.");
                hasError = true;
            }
            else if (docInfo.Port != viteInfo.Port)
            {
                Console.WriteLine($"[ERROR] Dev environment documentation drift detected between {docInfo.RelativeFilePath} and {viteInfo.RelativeFilePath}:");
                Console.WriteLine($"  - Service '{canonical}':");
                Console.WriteLine($"      {docInfo.RelativeFilePath}:{docInfo.LineNumber} specifies port {docInfo.Port} (expected)");
                Console.WriteLine($"      {viteInfo.RelativeFilePath}:{viteInfo.LineNumber} specifies port {viteInfo.Port} (actual)");
                hasError = true;
            }

            if (orchestratorMappings.TryGetValue(canonical, out var orchestratorInfo) && orchestratorInfo.Port != viteInfo.Port)
            {
                Console.WriteLine($"[ERROR] Vite frontend port drift detected between {orchestratorInfo.RelativeFilePath} and {viteInfo.RelativeFilePath}:");
                Console.WriteLine($"  - Service '{canonical}':");
                Console.WriteLine($"      {orchestratorInfo.RelativeFilePath}:{orchestratorInfo.LineNumber} specifies port {orchestratorInfo.Port}");
                Console.WriteLine($"      {viteInfo.RelativeFilePath}:{viteInfo.LineNumber} specifies port {viteInfo.Port}");
                hasError = true;
            }
        }

        // Check 4: Full ServiceTopology, schema, profile, and standalone startup validation when ServiceTopology is present
        if (File.Exists(Path.Combine(repoRoot, "packages", "topology", "src", "ServiceTopology.cs")))
        {
            hasError |= !ValidateAgainstTopology(repoRoot, docPath, relativeDocPath, docMappings);
        }

        if (hasError)
        {
            Console.WriteLine("❌ Local development environment documentation validation failed.");
            return 1;
        }

        Console.WriteLine("✔ Local development environment documentation and service configurations are synchronized.");
        return 0;
    }

    public static string NormalizeServiceName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;
        string lower = name.Trim().ToLowerInvariant();

        if (lower.EndsWith("_service_url", StringComparison.Ordinal))
        {
            lower = lower[..^"_service_url".Length];
        }

        if (lower.Contains("gateway", StringComparison.Ordinal)) return "gateway";
        if (lower.Contains("kernel", StringComparison.Ordinal)) return "kernel";
        if (lower.Contains("keycloak", StringComparison.Ordinal)) return "keycloak";

        int paren = lower.IndexOf('(');
        if (paren >= 0) lower = lower[..paren].Trim();

        return ServiceSeparatorRegex().Replace(lower, "_").Trim('_');
    }

    private static bool ValidateAgainstTopology(
        string repoRoot,
        string docPath,
        string relativeDocPath,
        Dictionary<string, ServicePortMapping> docMappings)
    {
        bool ok = true;
        string docContent = File.ReadAllText(docPath);
        var topology = CodeMetadataCatalog.GetTopology(repoRoot);
        var dbModules = CodeMetadataCatalog.GetDatabaseModules(repoRoot);

        var retiredMatch = RetiredPortRegex().Match(docContent);
        if (retiredMatch.Success)
        {
            Console.WriteLine($"[ERROR] {relativeDocPath} references retired port '{retiredMatch.Value}'.");
            ok = false;
        }

        CheckExpectedPortAndSchema(docMappings, "gateway", topology.GatewayPort, "none", relativeDocPath, ref ok);
        CheckExpectedPortAndSchema(docMappings, "postgresql", topology.PostgresPort, "`cadence` (database)", relativeDocPath, ref ok);
        CheckExpectedPortAndSchema(docMappings, "keycloak", topology.KeycloakPort, "(own store)", relativeDocPath, ref ok);
        CheckExpectedPortAndSchema(docMappings, "web", topology.WebPort, "none", relativeDocPath, ref ok);
        CheckExpectedPortAndSchema(docMappings, "subject_portal", topology.SubjectPortalPort, "none", relativeDocPath, ref ok);

        string expectedKernelSchemas = ResolveExpectedKernelSchemas(dbModules);
        foreach (var svc in topology.Services)
        {
            string canonical = NormalizeServiceName(svc.Name);
            string expectedSchema = ResolveExpectedServiceSchema(svc, dbModules, expectedKernelSchemas);
            CheckExpectedPortAndSchema(docMappings, canonical, svc.Port, expectedSchema, relativeDocPath, ref ok);
        }

        foreach (string coreHost in topology.CoreBackendHosts)
        {
            if (!docContent.Contains($"`{coreHost}`", StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] {relativeDocPath} does not document core backend host '{coreHost}'.");
                ok = false;
            }
        }

        foreach (string requiredKey in RequiredExecutionOptionCKeys)
        {
            if (!docContent.Contains(requiredKey, StringComparison.Ordinal))
            {
                Console.WriteLine($"[ERROR] {relativeDocPath} Option C standalone startup instructions omit required key '{requiredKey}'.");
                ok = false;
            }
        }

        return ok;
    }

    private static bool ValidateOrchestrationDependencyGuardrails(string repoRoot)
    {
        bool ok = true;

        string retiredAppHostCsproj = Path.Combine(repoRoot, "apps", "apphost", "src", "Cadence.AppHost.csproj");
        string retiredAppHostProgram = Path.Combine(repoRoot, "apps", "apphost", "src", "Program.cs");
        if (File.Exists(retiredAppHostCsproj) || File.Exists(retiredAppHostProgram))
        {
            Console.WriteLine("[ERROR] Retired apps/apphost project must not exist; local orchestration runs through 'cadence dev' (CADDEP003).");
            ok = false;
        }

        var msBuildProps = new Dictionary<string, string>(StringComparer.Ordinal);
        string buildPropsPath = Path.Combine(repoRoot, "Directory.Build.props");
        if (File.Exists(buildPropsPath))
        {
            try
            {
                var buildPropsDoc = XDocument.Load(buildPropsPath);
                foreach (var prop in buildPropsDoc.Root?.Elements("PropertyGroup").SelectMany(pg => pg.Elements()) ?? [])
                {
                    if (prop.Attribute("Condition") is null)
                    {
                        msBuildProps[prop.Name.LocalName] = prop.Value.Trim();
                    }

                    if (string.Equals(prop.Name.LocalName, "AspireHostingVersion", StringComparison.Ordinal))
                    {
                        Console.WriteLine("[ERROR] Directory.Build.props must not define retired <AspireHostingVersion> (CADDEP003).");
                        ok = false;
                    }
                }

                foreach (var pkgRef in buildPropsDoc.Descendants("PackageReference"))
                {
                    string id = pkgRef.Attribute("Include")?.Value?.Trim() ?? string.Empty;
                    if (ForbiddenOrchestrationPackageRegex().IsMatch(id))
                    {
                        Console.WriteLine($"[ERROR] Directory.Build.props references forbidden package '{id}' (CADDEP003).");
                        ok = false;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Failed to parse Directory.Build.props: {ex.Message}");
                ok = false;
            }
        }

        string packagesPropsPath = Path.Combine(repoRoot, "Directory.Packages.props");
        if (File.Exists(packagesPropsPath))
        {
            try
            {
                var packagesDoc = XDocument.Load(packagesPropsPath);
                foreach (var pkg in packagesDoc.Descendants("PackageVersion"))
                {
                    string id = pkg.Attribute("Include")?.Value?.Trim() ?? string.Empty;
                    string rawVersion = pkg.Attribute("Version")?.Value?.Trim() ?? string.Empty;
                    if (ForbiddenOrchestrationPackageRegex().IsMatch(id))
                    {
                        Console.WriteLine($"[ERROR] Directory.Packages.props pins forbidden package '{id}' (CADDEP003).");
                        ok = false;
                    }

                    if (string.Equals(id, "FluentAssertions", StringComparison.OrdinalIgnoreCase))
                    {
                        string resolved = rawVersion;
                        if (rawVersion.StartsWith("$(", StringComparison.Ordinal)
                            && rawVersion.EndsWith(')')
                            && msBuildProps.TryGetValue(rawVersion[2..^1], out string? propVal))
                        {
                            resolved = propVal;
                        }

                        int sep = resolved.AsSpan().IndexOfAny('.', '-');
                        string majorToken = sep >= 0 ? resolved[..sep] : resolved;
                        if (int.TryParse(majorToken, NumberStyles.None, CultureInfo.InvariantCulture, out int major) && major >= 8)
                        {
                            Console.WriteLine(
                                $"[ERROR] Directory.Packages.props pins FluentAssertions '{resolved}'; must stay < 8.0.0 on Apache-2.0 7.x (ADR-2524, CADDEP005).");
                            ok = false;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ERROR] Failed to parse Directory.Packages.props: {ex.Message}");
                ok = false;
            }
        }

        return ok;
    }

    private static void CheckExpectedPortAndSchema(
        Dictionary<string, ServicePortMapping> docMappings,
        string canonical,
        int expectedPort,
        string expectedSchema,
        string relativeDocPath,
        ref bool ok)
    {
        if (!docMappings.TryGetValue(canonical, out var docInfo))
        {
            Console.WriteLine($"[ERROR] Expected entry '{canonical}' (port {expectedPort}) is missing from {relativeDocPath}.");
            ok = false;
            return;
        }

        if (docInfo.Port != expectedPort)
        {
            Console.WriteLine($"[ERROR] {relativeDocPath}:{docInfo.LineNumber} specifies port {docInfo.Port} for '{canonical}', expected {expectedPort}.");
            ok = false;
        }

        if (expectedSchema.Length > 0 && !string.Equals(docInfo.Schema, expectedSchema, StringComparison.Ordinal))
        {
            Console.WriteLine($"[ERROR] {relativeDocPath}:{docInfo.LineNumber} specifies schema '{docInfo.Schema}' for '{canonical}', expected '{expectedSchema}'.");
            ok = false;
        }
    }

    private static string ResolveExpectedKernelSchemas(IReadOnlyList<CodeMetadataCatalog.DatabaseModuleSchema> dbModules)
    {
        string[] schemas = dbModules
            .Where(m => string.Equals(m.Host, "kernel", StringComparison.Ordinal))
            .Select(m => m.Schema)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(s => s switch
            {
                "kernel" => 0,
                "intelligence" => 1,
                "execution" => 2,
                _ => 3,
            })
            .ThenBy(s => s, StringComparer.Ordinal)
            .Select(s => $"`{s}`")
            .ToArray();
        return schemas.Length > 0 ? string.Join(", ", schemas) : "`kernel`, `intelligence`, `execution`";
    }

    private static string ResolveExpectedServiceSchema(
        CadenceService svc,
        IReadOnlyList<CodeMetadataCatalog.DatabaseModuleSchema> dbModules,
        string expectedKernelSchemas)
    {
        if (!svc.Database)
        {
            return "none";
        }

        if (string.Equals(svc.Name, "kernel", StringComparison.Ordinal))
        {
            return expectedKernelSchemas;
        }

        var module = dbModules.FirstOrDefault(m => string.Equals(m.Module, svc.Name, StringComparison.Ordinal));
        string schema = module?.Schema ?? (string.Equals(svc.Name, "execution", StringComparison.Ordinal) ? "edc" : svc.Name);
        return $"`{schema}`";
    }
}
