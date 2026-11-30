using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Cadence.ToolingCore.Services;

public static partial class DependencyValidatorService
{
    private static readonly HashSet<string> IgnoredDotNetDirectoryNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin",
        "obj",
        "node_modules",
        ".git",
        ".claude",
        ".venv",
        "venv",
        "dist",
    };

    private static readonly HashSet<string> ExplicitBuildAndRunnerNugetPackages = new(StringComparer.OrdinalIgnoreCase)
    {
        "SonarAnalyzer.CSharp",
        "Microsoft.NET.Test.Sdk",
        "xunit.runner.visualstudio",
        "coverlet.collector",
        "Aspire.Hosting.AppHost",
    };

    /// <summary>
    /// Explicit transitive cohort overrides preserved in <c>Directory.Packages.props</c> under
    /// <c>CentralPackageTransitivePinningEnabled=true</c> (ADR-2527) mapped to their active parent
    /// <c>&lt;PackageReference&gt;</c> consumers.
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, string[]> PreservedTransitiveNugetPinParents =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Microsoft.Extensions.Options"] =
            [
                "OpenTelemetry.Extensions.Hosting",
                "Microsoft.Extensions.Options.ConfigurationExtensions",
                "Microsoft.AspNetCore.Authentication.JwtBearer",
                "MassTransit",
            ],
            ["Microsoft.Extensions.Options.ConfigurationExtensions"] =
            [
                "OpenTelemetry.Extensions.Hosting",
                "Microsoft.AspNetCore.Authentication.JwtBearer",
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
                "ModelContextProtocol.AspNetCore",
            ],
        };

    private static readonly Dictionary<string, string[]> KnownNugetSymbolTokens =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Anthropic"] = ["Anthropic"],
            ["Anthropic.Aws"] = ["Anthropic.Aws"],
            ["Anthropic.Bedrock"] = ["Anthropic.Bedrock"],
            ["Anthropic.Foundry"] = ["Anthropic.Foundry"],
            ["Anthropic.Vertex"] = ["Anthropic.Vertex"],
            ["Aspire.Hosting.JavaScript"] = ["Aspire.Hosting.JavaScript", "ViteAppResource", "AddViteApp", "AddJavaScriptApp", "AddNpmApp", "AddPnpmApp"],
            ["Aspire.Hosting.PostgreSQL"] = ["AddPostgres", "AddDatabase"],
            ["Aspire.Hosting.Testing"] = ["DistributedApplicationTestingBuilder", "Aspire.Hosting.Testing"],
            ["Aspire.Npgsql.EntityFrameworkCore.PostgreSQL"] = ["AddNpgsqlDbContext", "EnrichNpgsqlDbContext"],
            ["Aspire.StackExchange.Redis"] = ["AddRedisClient", "StackExchange.Redis"],
            ["AWSSDK.S3"] = ["Amazon.S3", "IAmazonS3", "AmazonS3Client"],
            ["CsvHelper"] = ["CsvHelper", "CsvReader", "CsvWriter"],
            ["FluentAssertions"] = ["FluentAssertions", "Should"],
            ["FluentValidation"] = ["FluentValidation", "AbstractValidator", "IValidator", "ValidationResult"],
            ["FluentValidation.DependencyInjectionExtensions"] = ["AddValidatorsFromAssemblyContaining", "AddValidatorsFromAssembly"],
            ["Fluid.Core"] = ["Fluid", "FluidParser", "TemplateContext"],
            ["fo-dicom"] = ["FellowOakDicom"],
            ["MassTransit"] = ["MassTransit", "IBus", "IPublishEndpoint", "IConsumer", "AddMassTransit"],
            ["MassTransit.EntityFrameworkCore"] = ["AddEntityFrameworkOutbox", "InboxState", "OutboxMessage", "OutboxState"],
            ["MassTransit.RabbitMQ"] = ["UsingRabbitMq", "RabbitMqTransport"],
            ["Microsoft.AspNetCore.Authentication.JwtBearer"] = ["JwtBearerDefaults", "AddJwtBearer", "JwtBearerEvents", "JwtBearerOptions"],
            ["Microsoft.AspNetCore.Mvc.Testing"] = ["WebApplicationFactory", "AspNetCore.Mvc.Testing"],
            ["Microsoft.AspNetCore.OpenApi"] =
            [
                "AddOpenApi",
                "MapOpenApi",
                "WithOpenApi",
                "IOpenApiDocumentTransformer",
                "IOpenApiOperationTransformer",
                "IOpenApiSchemaTransformer",
                "MapGet",
                "MapPost",
                "MapPut",
                "MapDelete",
                "MapPatch",
                "MapMethods",
                "MapGroup",
            ],
            ["Microsoft.AspNetCore.TestHost"] = ["TestServer", "UseTestHost", "ConfigureTestServices", "AspNetCore.TestHost"],
            ["Microsoft.Data.Sqlite"] = ["Microsoft.Data.Sqlite", "SqliteConnection"],
            ["Microsoft.EntityFrameworkCore"] = ["EntityFrameworkCore", "DbContext", "DbSet", "ModelBuilder"],
            ["Microsoft.EntityFrameworkCore.Design"] = ["DbContext", "Migration", "DesignTimeDbContextFactory"],
            ["Microsoft.EntityFrameworkCore.InMemory"] = ["UseInMemoryDatabase", "InMemoryDbContextOptionsExtensions", "EntityFrameworkCore.InMemory"],
            ["Microsoft.EntityFrameworkCore.Relational"] = ["EntityFrameworkCore", "FromSqlRaw", "ExecuteSqlRaw", "MigrationBuilder", "RelationalDatabaseFacadeExtensions"],
            ["Microsoft.EntityFrameworkCore.Sqlite"] = ["UseSqlite", "SqliteConnection", "EntityFrameworkCore.Sqlite"],
            ["Microsoft.Extensions.AI"] = ["Microsoft.Extensions.AI", "IChatClient", "IEmbeddingGenerator"],
            ["Microsoft.Extensions.AI.OpenAI"] = ["AsIChatClient", "AsIEmbeddingGenerator", "OpenAI"],
            ["Microsoft.Extensions.Configuration.Abstractions"] = ["IConfiguration", "Microsoft.Extensions.Configuration"],
            ["Microsoft.Extensions.Configuration.Binder"] = ["BindConfiguration", "Get<", "GetValue<", "ConfigurationBinder"],
            ["Microsoft.Extensions.DependencyInjection.Abstractions"] = ["IServiceCollection", "IServiceProvider", "Microsoft.Extensions.DependencyInjection"],
            ["Microsoft.Extensions.Diagnostics.HealthChecks"] = ["HealthCheckResult", "IHealthCheck", "AddHealthChecks", "Diagnostics.HealthChecks"],
            ["Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore"] = ["AddDbContextCheck"],
            ["Microsoft.Extensions.Hosting"] = ["Microsoft.Extensions.Hosting", "IHost", "BackgroundService", "IHostedService"],
            ["Microsoft.Extensions.Hosting.Abstractions"] = ["IHostEnvironment", "IHostedService", "BackgroundService", "IHostApplicationLifetime", "Microsoft.Extensions.Hosting"],
            ["Microsoft.Extensions.Http.Resilience"] = ["AddStandardResilienceHandler", "Http.Resilience"],
            ["Microsoft.Extensions.Logging.Abstractions"] = ["ILogger", "LoggerMessage", "Microsoft.Extensions.Logging"],
            ["Microsoft.Extensions.Options"] = ["Microsoft.Extensions.Options", "IOptions", "IOptionsMonitor", "IOptionsSnapshot", "AddOptions", "Configure<"],
            ["Microsoft.Extensions.Options.ConfigurationExtensions"] = ["BindConfiguration", ".Bind(", "Configure<"],
            ["Microsoft.IdentityModel.Tokens"] =
            [
                "SecurityKey",
                "SymmetricSecurityKey",
                "RsaSecurityKey",
                "ECDsaSecurityKey",
                "SigningCredentials",
                "TokenValidationParameters",
                "SecurityAlgorithms",
                "SecurityToken",
                "Base64UrlEncoder",
                "JsonWebKey",
                "Microsoft.IdentityModel.Tokens",
            ],
            ["ModelContextProtocol.AspNetCore"] = ["ModelContextProtocol", "MapMcp", "AddMcpServer"],
            ["Npgsql"] = ["Npgsql", "NpgsqlConnection", "NpgsqlDataSource", "NpgsqlException", "PostgresException"],
            ["Npgsql.EntityFrameworkCore.PostgreSQL"] = ["UseNpgsql", "NpgsqlDbContextOptionsBuilderExtensions", "NpgsqlRetryingExecutionStrategy", "NpgsqlModelBuilderExtensions"],
            ["NSubstitute"] = ["NSubstitute", "Substitute."],
            ["OpenTelemetry.Exporter.OpenTelemetryProtocol"] = ["UseOtlpExporter", "AddOtlpExporter"],
            ["OpenTelemetry.Extensions.Hosting"] = ["AddOpenTelemetry", "OpenTelemetry"],
            ["OpenTelemetry.Instrumentation.AspNetCore"] = ["AddAspNetCoreInstrumentation"],
            ["OpenTelemetry.Instrumentation.Http"] = ["AddHttpClientInstrumentation"],
            ["OpenTelemetry.Instrumentation.Runtime"] = ["AddRuntimeInstrumentation"],
            ["QuestPDF"] = ["QuestPDF"],
            ["ReverseMarkdown"] = ["ReverseMarkdown"],
            ["Scalar.AspNetCore"] = ["Scalar", "MapScalarApiReference"],
            ["Spectre.Console"] = ["Spectre.Console", "AnsiConsole"],
            ["StackExchange.Redis"] = ["StackExchange.Redis", "IConnectionMultiplexer", "IDatabase"],
            ["System.CommandLine"] = ["System.CommandLine", "RootCommand", "Command", "Option"],
            ["System.IdentityModel.Tokens.Jwt"] = ["JwtSecurityToken", "JwtSecurityTokenHandler", "JwtRegisteredClaimNames", "IdentityModel.Tokens.Jwt"],
            ["System.IO.Hashing"] = ["System.IO.Hashing", "XxHash", "Crc32", "Crc64"],
            ["System.Security.Cryptography.Pkcs"] = ["System.Security.Cryptography.Pkcs", "SignedCms", "CmsSigner"],
            ["Testcontainers.Keycloak"] = ["KeycloakContainer", "KeycloakBuilder", "Testcontainers.Keycloak"],
            ["Testcontainers.PostgreSql"] = ["PostgreSqlContainer", "PostgreSqlBuilder", "Testcontainers.PostgreSql"],
            ["Testcontainers.RabbitMq"] = ["RabbitMqContainer", "RabbitMqBuilder", "Testcontainers.RabbitMq"],
            ["TngTech.ArchUnitNET"] = ["ArchUnitNET"],
            ["TngTech.ArchUnitNET.xUnitV3"] = ["ArchRuleExtensions", "ArchUnitNET.xUnitV3"],
            ["UglyToad.PdfPig"] = ["UglyToad.PdfPig", "PdfDocument"],
            ["xunit.v3"] = ["Xunit", "[Fact", "[Theory"],
            ["xunit.v3.extensibility.core"] = ["Xunit"],
            ["YamlDotNet"] = ["YamlDotNet"],
            ["Yarp.ReverseProxy"] = ["Yarp", "AddReverseProxy", "MapReverseProxy"],
        };

    private static int ValidateDotNetPackageReachabilityAndUsage(
        RepoSnapshot snapshot,
        HashSet<string>? declaredPackageVersions)
    {
        var csprojPaths = DiscoverCsprojPaths(snapshot);
        if (csprojPaths.Count == 0)
        {
            return 0;
        }

        int errors = 0;
        var allReferencedPackages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (snapshot.Exists("Directory.Build.props") &&
            TryLoadXmlDocument(snapshot, "Directory.Build.props", out var buildPropsDoc))
        {
            foreach (string pkgId in ExtractPackageReferenceIds(buildPropsDoc))
            {
                allReferencedPackages.Add(pkgId);
            }
        }

        var csprojDirSet = new HashSet<string>(
            csprojPaths.Select(GetRelativeDirectory),
            StringComparer.OrdinalIgnoreCase);
        var csFilesByProjectDir = GroupCSharpFilesByOwningProjectDir(snapshot, csprojDirSet);

        foreach (string csprojPath in csprojPaths)
        {
            if (!TryLoadXmlDocument(snapshot, csprojPath, out var csprojDoc))
            {
                errors++;
                continue;
            }

            var projectRefs = ExtractPackageReferenceIds(csprojDoc);
            foreach (string pkgId in projectRefs)
            {
                allReferencedPackages.Add(pkgId);
            }

            string projectDir = GetRelativeDirectory(csprojPath);
            csFilesByProjectDir.TryGetValue(projectDir, out var projectCsFiles);
            errors += ValidateSingleCsprojPackageUsage(snapshot, csprojPath, projectRefs, projectCsFiles);
        }

        if (declaredPackageVersions is not null)
        {
            errors += ValidateNugetPinReachability(declaredPackageVersions, allReferencedPackages);
        }

        return errors;
    }

    private static int ValidateNugetPinReachability(
        HashSet<string> declaredPackageVersions,
        HashSet<string> allReferencedPackages)
    {
        int errors = 0;

        foreach (var (transitivePin, parentPackages) in PreservedTransitiveNugetPinParents.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (!declaredPackageVersions.Contains(transitivePin))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] Directory.Packages.props is missing required transitive cohort pin '{transitivePin}' (ADR-2527); restore <PackageVersion Include=\"{transitivePin}\" />.");
                errors++;
                continue;
            }

            bool hasActiveConsumer = allReferencedPackages.Contains(transitivePin) ||
                                     parentPackages.Any(allReferencedPackages.Contains);
            if (!hasActiveConsumer)
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] Preserved transitive pin '{transitivePin}' in Directory.Packages.props has zero active parent <PackageReference> consumers (expected one of [{string.Join(", ", parentPackages)}]); remove or update the transitive pin rule.");
                errors++;
            }
        }

        foreach (string pinId in declaredPackageVersions.Order(StringComparer.Ordinal))
        {
            if (allReferencedPackages.Contains(pinId) || PreservedTransitiveNugetPinParents.ContainsKey(pinId))
            {
                continue;
            }

            Console.WriteLine(
                $"[DEPENDENCY VIOLATION] Directory.Packages.props declares zero-consumer <PackageVersion Include=\"{pinId}\" />; remove the dead pin or reference it from a .csproj.");
            errors++;
        }

        return errors;
    }

    private static int ValidateSingleCsprojPackageUsage(
        RepoSnapshot snapshot,
        string csprojPath,
        IReadOnlyList<string> packageRefs,
        List<string>? projectCsFiles)
    {
        if (packageRefs.Count == 0)
        {
            return 0;
        }

        var builder = new StringBuilder();
        if (projectCsFiles is not null)
        {
            foreach (string csRelPath in projectCsFiles)
            {
                if (snapshot.TryReadText(csRelPath, out string csText, out _))
                {
                    builder.AppendLine(StripCSharpComments(csText));
                }
            }
        }

        string nonCommentCorpus = builder.ToString();
        int errors = 0;

        foreach (string pkgId in packageRefs)
        {
            if (IsClassifiedBuildOrRunnerNugetPackage(pkgId))
            {
                continue;
            }

            if (!IsNugetPackageConsumedInCorpus(pkgId, nonCommentCorpus))
            {
                Console.WriteLine(
                    $"[DEPENDENCY VIOLATION] {csprojPath} declares unused <PackageReference Include=\"{pkgId}\" />; remove the reference from {csprojPath} or consume its API in non-comment C# source.");
                errors++;
            }
        }

        return errors;
    }

    private static bool IsClassifiedBuildOrRunnerNugetPackage(string packageId) =>
        ExplicitBuildAndRunnerNugetPackages.Contains(packageId) ||
        packageId.StartsWith("Microsoft.CodeAnalysis.", StringComparison.OrdinalIgnoreCase);

    private static bool IsNugetPackageConsumedInCorpus(string packageId, string nonCommentCorpus)
    {
        if (nonCommentCorpus.Length == 0)
        {
            return false;
        }

        if (KnownNugetSymbolTokens.TryGetValue(packageId, out string[]? tokens))
        {
            foreach (string token in tokens)
            {
                if (ContainsSymbolToken(nonCommentCorpus, token))
                {
                    return true;
                }
            }

            return false;
        }

        return ContainsSymbolToken(nonCommentCorpus, packageId);
    }

    private static bool ContainsSymbolToken(string corpus, string token)
    {
        int start = 0;
        bool checkLeadingBoundary = IsIdentifierChar(token[0]);
        bool checkTrailingBoundary = IsIdentifierChar(token[^1]);

        while (start < corpus.Length)
        {
            int idx = corpus.IndexOf(token, start, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            bool leadingOk = !checkLeadingBoundary || idx == 0 || !IsIdentifierChar(corpus[idx - 1]);
            int afterIdx = idx + token.Length;
            bool trailingOk = !checkTrailingBoundary || afterIdx >= corpus.Length || !IsIdentifierChar(corpus[afterIdx]);
            if (leadingOk && trailingOk)
            {
                return true;
            }

            start = idx + 1;
        }

        return false;
    }

    private static bool IsIdentifierChar(char ch) => char.IsLetterOrDigit(ch) || ch == '_';

    private static List<string> ExtractPackageReferenceIds(XDocument doc) =>
        [.. doc.Descendants("PackageReference")
            .Select(e => e.Attribute("Include")?.Value?.Trim() ?? string.Empty)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];

    private static List<string> DiscoverCsprojPaths(RepoSnapshot snapshot)
    {
        if (snapshot.Reader is { HasAuthoritativeIndex: true })
        {
            return [.. snapshot.Reader.Paths
                .Where(p => p.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) && !HasIgnoredSegment(p, IgnoredDotNetDirectoryNames))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)];
        }

        var results = new List<string>();
        CollectFilesByExtension(snapshot.RepoRoot, snapshot.RepoRoot, ".csproj", IgnoredDotNetDirectoryNames, results);
        results.Sort(StringComparer.Ordinal);
        return results;
    }

    private static Dictionary<string, List<string>> GroupCSharpFilesByOwningProjectDir(
        RepoSnapshot snapshot,
        HashSet<string> csprojDirs)
    {
        List<string> allCsFiles;
        if (snapshot.Reader is { HasAuthoritativeIndex: true })
        {
            allCsFiles = [.. snapshot.Reader.Paths
                .Where(p => p.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && !HasIgnoredSegment(p, IgnoredDotNetDirectoryNames))
                .Order(StringComparer.Ordinal)];
        }
        else
        {
            allCsFiles = [];
            CollectFilesByExtension(snapshot.RepoRoot, snapshot.RepoRoot, ".cs", IgnoredDotNetDirectoryNames, allCsFiles);
            allCsFiles.Sort(StringComparer.Ordinal);
        }

        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (string csFile in allCsFiles)
        {
            string? ownerDir = ResolveNearestOwningProjectDir(GetRelativeDirectory(csFile), csprojDirs);
            if (ownerDir is null)
            {
                continue;
            }

            if (!grouped.TryGetValue(ownerDir, out var list))
            {
                list = [];
                grouped[ownerDir] = list;
            }

            list.Add(csFile);
        }

        return grouped;
    }

    private static string? ResolveNearestOwningProjectDir(string currentDir, HashSet<string> csprojDirs)
    {
        string probe = currentDir;
        while (true)
        {
            if (csprojDirs.Contains(probe))
            {
                return probe;
            }

            if (probe.Length == 0)
            {
                return null;
            }

            int slash = probe.LastIndexOf('/');
            probe = slash < 0 ? string.Empty : probe[..slash];
        }
    }

    private static string GetRelativeDirectory(string relativePath)
    {
        int slash = relativePath.LastIndexOf('/');
        return slash < 0 ? string.Empty : relativePath[..slash];
    }
}
