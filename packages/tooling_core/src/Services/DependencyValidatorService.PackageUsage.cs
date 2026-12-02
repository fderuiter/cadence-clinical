using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static readonly Dictionary<string, string[]> PreservedTransitiveNugetParents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Microsoft.Extensions.Options"] =
        [
            "Microsoft.Extensions.Configuration.Binder",
            "Microsoft.AspNetCore.Authentication.JwtBearer",
            "Npgsql.EntityFrameworkCore.PostgreSQL",
        ],
        ["Microsoft.Extensions.Options.ConfigurationExtensions"] =
        [
            "Microsoft.AspNetCore.Authentication.JwtBearer",
            "OpenTelemetry.Extensions.Hosting",
        ],
        ["Microsoft.IdentityModel.Protocols.OpenIdConnect"] =
        [
            "Microsoft.AspNetCore.Authentication.JwtBearer",
        ],
        ["SSH.NET"] =
        [
            "Testcontainers.PostgreSql",
        ],
        ["Microsoft.Extensions.AI.Abstractions"] =
        [
            "Microsoft.Extensions.AI",
            "Microsoft.Extensions.AI.OpenAI",
        ],
    };

    private static readonly HashSet<string> OpenApiAndMinimalApiTokens = new(StringComparer.Ordinal)
    {
        "OpenApi",
        "AddOpenApi",
        "MapOpenApi",
        "WithOpenApi",
        "IOpenApiDocumentTransformer",
        "IOpenApiOperationTransformer",
        "IOpenApiSchemaTransformer",
        "OpenApiDocument",
        "MapGet",
        "MapPost",
        "MapPut",
        "MapPatch",
        "MapDelete",
        "MapMethods",
        "MapGroup",
    };

    private static readonly Dictionary<string, string[]> NugetConsumerTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["AWSSDK.S3"] = ["S3", "IAmazonS3", "AmazonS3Client", "AmazonS3Config", "PutObjectRequest", "GetObjectRequest"],
        ["Anthropic"] = ["Anthropic", "AnthropicClient"],
        ["Aspire.Hosting.AppHost"] = ["DistributedApplication", "IDistributedApplicationBuilder"],
        ["Aspire.Hosting.JavaScript"] = ["AddViteApp", "AddNpmApp", "AddJavaScriptApp", "AddNodeApp"],
        ["Aspire.Hosting.PostgreSQL"] = ["AddPostgres", "AddDatabase"],
        ["Aspire.Hosting.Testing"] = ["DistributedApplicationTestingBuilder"],
        ["FluentAssertions"] = ["FluentAssertions", "Should"],
        ["FluentValidation"] = ["FluentValidation", "AbstractValidator", "IValidator", "ValidationException"],
        ["FluentValidation.DependencyInjectionExtensions"] =
        [
            "AddValidatorsFromAssembly",
            "AddValidatorsFromAssemblyContaining",
            "AddValidatorsFromAssemblies",
        ],
        ["Fluid.Core"] = ["Fluid", "FluidParser", "TemplateContext", "IFluidTemplate"],
        ["MassTransit"] =
        [
            "MassTransit",
            "IPublishEndpoint",
            "IConsumer",
            "IBus",
            "ISendEndpointProvider",
            "AddMassTransit",
            "ConsumeContext",
        ],
        ["MassTransit.EntityFrameworkCore"] =
        [
            "AddEntityFrameworkOutbox",
            "UseBusOutbox",
            "AddInboxStateEntity",
            "AddOutboxMessageEntity",
            "AddOutboxStateEntity",
        ],
        ["Microsoft.AspNetCore.Authentication.JwtBearer"] =
        [
            "JwtBearer",
            "AddJwtBearer",
            "JwtBearerDefaults",
            "JwtBearerOptions",
        ],
        ["Microsoft.AspNetCore.Mvc.Testing"] = ["WebApplicationFactory"],
        ["Microsoft.EntityFrameworkCore"] =
        [
            "EntityFrameworkCore",
            "DbContext",
            "DbSet",
            "ModelBuilder",
            "DbContextOptions",
            "AsNoTracking",
        ],
        ["Microsoft.EntityFrameworkCore.Design"] =
        [
            "IDesignTimeDbContextFactory",
            "Migration",
            "Migrations",
            "MigrationBuilder",
        ],
        ["Microsoft.EntityFrameworkCore.InMemory"] = ["UseInMemoryDatabase"],
        ["Microsoft.EntityFrameworkCore.Relational"] =
        [
            "HasColumnName",
            "ToTable",
            "MigrateAsync",
            "ExecuteSqlRawAsync",
            "ExecuteSqlInterpolatedAsync",
            "RelationalEventId",
            "GetDbConnection",
        ],
        ["Microsoft.EntityFrameworkCore.Sqlite"] = ["UseSqlite", "SqliteConnection"],
        ["Microsoft.Extensions.AI"] = ["IChatClient", "ChatMessage", "ChatOptions", "AIFunctionFactory", "ChatClientBuilder"],
        ["Microsoft.Extensions.AI.OpenAI"] = ["AsIChatClient", "OpenAIClient"],
        ["Microsoft.Extensions.Configuration.Binder"] = ["GetValue", "Bind", "ConfigurationBinder"],
        ["Microsoft.Extensions.DependencyInjection.Abstractions"] =
        [
            "IServiceCollection",
            "IServiceProvider",
            "ActivatorUtilities",
            "FromKeyedServices",
            "ServiceLifetime",
            "TryAddSingleton",
            "TryAddScoped",
        ],
        ["Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore"] = ["AddDbContextCheck"],
        ["Microsoft.Extensions.Hosting.Abstractions"] =
        [
            "IHostEnvironment",
            "IHostedService",
            "BackgroundService",
            "IHostApplicationLifetime",
            "IHostBuilder",
        ],
        ["Microsoft.Extensions.Logging.Abstractions"] =
        [
            "ILogger",
            "ILoggerFactory",
            "LoggerMessage",
            "LogLevel",
            "NullLogger",
        ],
        ["Microsoft.Extensions.Options"] =
        [
            "IOptions",
            "IOptionsMonitor",
            "IOptionsSnapshot",
            "OptionsBuilder",
            "Options",
            "AddOptions",
        ],
        ["Microsoft.Extensions.Options.ConfigurationExtensions"] = ["Configure", "BindConfiguration", "Bind"],
        ["Microsoft.IdentityModel.Tokens"] =
        [
            "TokenValidationParameters",
            "SecurityKey",
            "SymmetricSecurityKey",
            "RsaSecurityKey",
            "JsonWebKey",
            "SigningCredentials",
        ],
        ["ModelContextProtocol.AspNetCore"] = ["ModelContextProtocol", "AddMcpServer", "MapMcp"],
        ["NSubstitute"] = ["NSubstitute", "Substitute"],
        ["NetArchTest.Rules"] = ["NetArchTest", "Types"],
        ["Npgsql"] = ["Npgsql", "NpgsqlConnection", "NpgsqlDataSource", "NpgsqlCommand"],
        ["Npgsql.EntityFrameworkCore.PostgreSQL"] =
        [
            "UseNpgsql",
            "NpgsqlModelBuilderExtensions",
            "NpgsqlDbContextOptionsBuilderExtensions",
        ],
        ["OpenTelemetry.Exporter.OpenTelemetryProtocol"] = ["UseOtlpExporter", "AddOtlpExporter", "OtlpExportProtocol"],
        ["OpenTelemetry.Extensions.Hosting"] = ["AddOpenTelemetry", "OpenTelemetryBuilder"],
        ["OpenTelemetry.Instrumentation.AspNetCore"] = ["AddAspNetCoreInstrumentation"],
        ["OpenTelemetry.Instrumentation.Http"] = ["AddHttpClientInstrumentation"],
        ["OpenTelemetry.Instrumentation.Runtime"] = ["AddRuntimeInstrumentation"],
        ["Scalar.AspNetCore"] = ["Scalar", "MapScalarApiReference"],
        ["Spectre.Console"] = ["Spectre", "AnsiConsole"],
        ["System.CommandLine"] = ["CommandLine", "RootCommand", "Command", "Option", "Argument"],
        ["System.IdentityModel.Tokens.Jwt"] = ["JwtSecurityTokenHandler", "JwtSecurityToken", "JwtRegisteredClaimNames"],
        ["System.Security.Cryptography.Pkcs"] = ["SignedCms", "CmsSigner", "ContentInfo"],
        ["Testcontainers.PostgreSql"] = ["PostgreSqlContainer", "PostgreSqlBuilder"],
        ["TngTech.ArchUnitNET.xUnitV3"] = ["ArchUnitNET", "ArchRuleDefinition", "Check"],
        ["Yarp.ReverseProxy"] = ["Yarp", "AddReverseProxy", "MapReverseProxy", "ReverseProxy"],
        ["fo-dicom"] = ["FellowOakDicom", "DicomFile", "DicomDataset", "DicomTag"],
        ["xunit.v3"] = ["Xunit", "Fact", "Theory", "FactAttribute", "TheoryAttribute"],
    };

    private static List<string> DiscoverCsprojFiles(RepoSnapshot snapshot) =>
        snapshot.EnumerateFiles(static rel => rel.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase));

    private static int ValidateDotNetPackageReachabilityAndUsage(
        RepoSnapshot snapshot,
        IReadOnlyList<string> csprojPaths,
        HashSet<string>? pinnedPackageIds)
    {
        int errors = 0;
        var allDirectReferences = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (snapshot.Exists("Directory.Build.props") &&
            TryLoadXmlDocument(snapshot, "Directory.Build.props", out var buildPropsDoc))
        {
            errors += RejectInlineCentralPackageOverrides("Directory.Build.props", buildPropsDoc);
            foreach (var pkgRef in buildPropsDoc.Descendants("PackageReference"))
            {
                string? include = pkgRef.Attribute("Include")?.Value?.Trim();
                if (!string.IsNullOrEmpty(include))
                {
                    allDirectReferences.Add(include);
                }
            }
        }

        var csprojDocs = new List<(string Path, XDocument Doc, List<string> PackageRefs)>(csprojPaths.Count);
        foreach (string csprojPath in csprojPaths)
        {
            if (!TryLoadXmlDocument(snapshot, csprojPath, out var doc))
            {
                errors++;
                continue;
            }

            errors += RejectInlineCentralPackageOverrides(csprojPath, doc);
            var refs = new List<string>();
            foreach (var pkgRef in doc.Descendants("PackageReference"))
            {
                string? include = pkgRef.Attribute("Include")?.Value?.Trim();
                if (!string.IsNullOrEmpty(include))
                {
                    refs.Add(include);
                    allDirectReferences.Add(include);
                }
            }

            csprojDocs.Add((csprojPath, doc, refs));
        }

        if (pinnedPackageIds is { Count: > 0 })
        {
            foreach (string pinId in pinnedPackageIds.Order(StringComparer.Ordinal))
            {
                bool hasDirectConsumer = allDirectReferences.Contains(pinId);
                bool isPreservedTransitive = PreservedTransitiveNugetParents.TryGetValue(pinId, out string[]? parentPackages);

                if (!hasDirectConsumer && !isPreservedTransitive)
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] Directory.Packages.props pins unreferenced NuGet package '{pinId}'; add a <PackageReference> consumer or remove the dead pin.");
                    errors++;
                    continue;
                }

                if (isPreservedTransitive && parentPackages is not null && !parentPackages.Any(allDirectReferences.Contains))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] Directory.Packages.props transitive pin '{pinId}' has no active parent <PackageReference> consumer among [{string.Join(", ", parentPackages)}]; prune the orphaned pin.");
                    errors++;
                }
            }
        }

        var allCsFiles = snapshot.EnumerateFiles(static rel => rel.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
        var csprojDirectories = csprojPaths
            .Select(static p => NormalizeDirectoryPrefix(Path.GetDirectoryName(p)))
            .ToList();

        for (int i = 0; i < csprojDocs.Count; i++)
        {
            var (csprojPath, doc, refs) = csprojDocs[i];
            if (refs.Count == 0)
            {
                continue;
            }

            string ownPrefix = NormalizeDirectoryPrefix(Path.GetDirectoryName(csprojPath));
            var nestedPrefixes = csprojDirectories
                .Where(other => other.Length > ownPrefix.Length && other.StartsWith(ownPrefix, StringComparison.Ordinal))
                .ToList();

            var projectCsFiles = allCsFiles
                .Where(cs => cs.StartsWith(ownPrefix, StringComparison.Ordinal) &&
                             !nestedPrefixes.Any(nested => cs.StartsWith(nested, StringComparison.Ordinal)))
                .ToList();

            var identifiers = new HashSet<string>(StringComparer.Ordinal);
            var strippedSources = new List<string>(projectCsFiles.Count);

            foreach (string csFile in projectCsFiles)
            {
                if (!snapshot.TryReadText(csFile, out string rawCs, out _))
                {
                    continue;
                }

                string stripped = StripCSharpCommentsAndLiterals(rawCs);
                strippedSources.Add(stripped);
                CollectCSharpIdentifiers(stripped, identifiers);
            }

            bool isTestProject = IsDotNetTestProject(doc, refs, identifiers);

            foreach (string pkgId in refs)
            {
                if (!IsNugetPackageReferenceUsed(pkgId, isTestProject, identifiers, strippedSources))
                {
                    Console.WriteLine(
                        $"[DEPENDENCY VIOLATION] {csprojPath} declares unused <PackageReference Include=\"{pkgId}\" />; remove the dead reference or consume its APIs in non-comment C# code.");
                    errors++;
                }
            }
        }

        return errors;
    }

    private static int RejectInlineCentralPackageOverrides(string manifestPath, XDocument doc)
    {
        int errors = 0;
        foreach (var pkgVer in doc.Descendants("PackageVersion"))
        {
            string id = pkgVer.Attribute("Include")?.Value?.Trim() ?? pkgVer.Attribute("Update")?.Value?.Trim() ?? "<unknown>";
            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] {manifestPath} declares inline <PackageVersion Include=\"{id}\" />; move all NuGet version pins to Directory.Packages.props.");
            errors++;
        }

        foreach (var pkgRef in doc.Descendants("PackageReference"))
        {
            if (pkgRef.Attribute("Version") is not null || pkgRef.Attribute("VersionOverride") is not null)
            {
                string id = pkgRef.Attribute("Include")?.Value?.Trim() ?? pkgRef.Attribute("Update")?.Value?.Trim() ?? "<unknown>";
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {manifestPath} declares inline Version/VersionOverride on <PackageReference Include=\"{id}\" />; manage all NuGet versions centrally in Directory.Packages.props.");
                errors++;
            }
        }

        return errors;
    }

    private static string NormalizeDirectoryPrefix(string? directory)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return string.Empty;
        }

        string normalized = directory.Replace('\\', '/').Trim('/');
        return normalized.Length == 0 ? string.Empty : normalized + "/";
    }

    private static bool IsDotNetTestProject(
        XDocument csprojDoc,
        IReadOnlyList<string> packageRefs,
        HashSet<string> identifiers)
    {
        string? isTestProp = csprojDoc.Descendants("IsTestProject").FirstOrDefault()?.Value?.Trim();
        if (string.Equals(isTestProp, "true", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return packageRefs.Any(static r => string.Equals(r, "xunit.v3", StringComparison.OrdinalIgnoreCase)) ||
               identifiers.Contains("Fact") ||
               identifiers.Contains("Theory");
    }

    private static bool IsNugetPackageReferenceUsed(
        string packageId,
        bool isTestProject,
        HashSet<string> identifiers,
        IReadOnlyList<string> strippedSources)
    {
        // Explicit MSBuild analyzer and test-runner package classification rules.
        if (packageId.StartsWith("Microsoft.CodeAnalysis.", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(packageId, "SonarAnalyzer.CSharp", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(packageId, "Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(packageId, "xunit.runner.visualstudio", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(packageId, "coverlet.collector", StringComparison.OrdinalIgnoreCase))
        {
            return isTestProject;
        }

        if (string.Equals(packageId, "Microsoft.AspNetCore.OpenApi", StringComparison.OrdinalIgnoreCase))
        {
            return OpenApiAndMinimalApiTokens.Any(identifiers.Contains);
        }

        if (NugetConsumerTokens.TryGetValue(packageId, out string[]? expectedTokens))
        {
            return expectedTokens.Any(identifiers.Contains);
        }

        // Fallback for general NuGet packages: match 'using <PackageId>' or '<PackageId>.' in stripped C# code.
        foreach (string source in strippedSources)
        {
            if (ContainsCSharpNamespaceReference(source, packageId))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsCSharpNamespaceReference(string strippedSource, string namespaceName)
    {
        int index = 0;
        while ((index = strippedSource.IndexOf(namespaceName, index, StringComparison.Ordinal)) >= 0)
        {
            bool validStart = index == 0 || (!IsIdentifierChar(strippedSource[index - 1]) && strippedSource[index - 1] != '.');
            int after = index + namespaceName.Length;
            bool validEnd = after < strippedSource.Length &&
                            (strippedSource[after] == '.' || strippedSource[after] == ';');
            if (validStart && validEnd)
            {
                return true;
            }

            index += namespaceName.Length;
        }

        return false;
    }

    private static void CollectCSharpIdentifiers(string strippedSource, HashSet<string> identifiers)
    {
        int i = 0;
        int len = strippedSource.Length;
        while (i < len)
        {
            if (IsIdentifierStart(strippedSource[i]))
            {
                int start = i;
                i++;
                while (i < len && IsIdentifierChar(strippedSource[i]))
                {
                    i++;
                }

                identifiers.Add(strippedSource[start..i]);
            }
            else
            {
                i++;
            }
        }
    }

    private static bool IsIdentifierStart(char c) =>
        (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || c == '_';

    private static bool IsIdentifierChar(char c) =>
        IsIdentifierStart(c) || (c >= '0' && c <= '9');
}
