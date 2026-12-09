using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

using Spectre.Console;

namespace Cadence.ToolingCore.Services;

/// <summary>
/// Static parity gate validating that:
/// 1. Every <c>/api/v1/*</c> MSW handler route matches a committed <c>docs/openapi/*_openapi.json</c> operation
///    or is explicitly quarantined in <c>apps/web/src/mocks/demo-only-routes.json</c>.
/// 2. Every signed endpoint in <c>docs/SDLC/Signature_Token_Cryptographic_Contract.md</c> is enforced in
///    <c>packages/ui/mockGateway.js</c> (<c>SIGNED_ENDPOINT_CONTRACTS</c>).
/// 3. Both <c>apps/web/src/mocks/handlers.js</c> and <c>apps/subject-portal/src/mocks/handlers.js</c> mount the
///    fail-closed pre-handler gateway guard before route-specific handlers.
/// 4. <c>apps/web/src/mocks/handlers/shared.js</c> does not inject a synthetic fallback reason in
///    <c>decodeReasonHeader</c>.
/// </summary>
public static partial class MswContractParityValidatorService
{
    private static readonly HashSet<string> HttpMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "GET", "POST", "PUT", "PATCH", "DELETE",
    };

    [GeneratedRegex(@"http\.(get|post|put|patch|delete)\s*\(\s*[""'](?:\*)?(/api/v1/[^""']+)[""']", RegexOptions.CultureInvariant)]
    private static partial Regex MswRouteRegex();

    [GeneratedRegex(@"`(GET|POST|PUT|PATCH|DELETE)\s+(/api/v1/[^`\s]+)`", RegexOptions.CultureInvariant)]
    private static partial Regex SignedContractEndpointRegex();

    [GeneratedRegex(@"method\s*:\s*""(GET|POST|PUT|PATCH|DELETE)""\s*,\s*path\s*:\s*""(/api/v1/[^""]+)""", RegexOptions.CultureInvariant)]
    private static partial Regex MockGatewayContractRegex();

    /// <summary>
    /// Runs the MSW-to-OpenAPI and signature-contract parity check against <paramref name="repoRoot"/>.
    /// Returns 0 on success, 1 on failure.
    /// </summary>
    public static int ValidateMswParity(string repoRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repoRoot);

        var errors = new List<string>();

        ValidateOpenApiAndQuarantineParity(repoRoot, errors);
        ValidateSignedContractParity(repoRoot, errors);
        ValidateFailClosedBoundaryAndReasonHeader(repoRoot, errors);

        if (errors.Count > 0)
        {
            AnsiConsole.MarkupLine("[red]MSW contract parity check failed:[/]");
            foreach (string error in errors)
            {
                AnsiConsole.WriteLine($"  - {error}");
            }

            return 1;
        }

        return 0;
    }

    private static void ValidateOpenApiAndQuarantineParity(string repoRoot, List<string> errors)
    {
        string openapiDir = Path.Combine(repoRoot, "docs", "openapi");
        if (!Directory.Exists(openapiDir))
        {
            errors.Add("Missing docs/openapi directory.");
            return;
        }

        var openapiRoutes = LoadOpenApiRoutes(openapiDir);
        if (openapiRoutes.Count == 0)
        {
            errors.Add("No OpenAPI routes found in docs/openapi/*_openapi.json.");
            return;
        }

        string quarantinePath = Path.Combine(repoRoot, "apps", "web", "src", "mocks", "demo-only-routes.json");
        var quarantinedRoutes = LoadQuarantinedRoutes(quarantinePath, errors);

        var mswFiles = CollectMswHandlerFiles(repoRoot);
        var observedMswRoutes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (string file in mswFiles)
        {
            string source = File.ReadAllText(file);
            string relPath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            foreach (Match match in MswRouteRegex().Matches(source))
            {
                string method = match.Groups[1].Value.ToUpperInvariant();
                string routePath = match.Groups[2].Value;
                string key = $"{method} {routePath}";
                observedMswRoutes.Add(key);

                if (MatchesOpenApi(method, routePath, openapiRoutes))
                {
                    continue;
                }

                if (!quarantinedRoutes.Contains(key))
                {
                    errors.Add($"Unmounted MSW route '{key}' in {relPath} is missing from docs/openapi and not quarantined in apps/web/src/mocks/demo-only-routes.json.");
                }
            }
        }

        foreach (string quarantinedKey in quarantinedRoutes)
        {
            if (!observedMswRoutes.Contains(quarantinedKey))
            {
                errors.Add($"Stale quarantine entry '{quarantinedKey}' in apps/web/src/mocks/demo-only-routes.json no longer exists in MSW handlers.");
            }
        }
    }

    private static void ValidateSignedContractParity(string repoRoot, List<string> errors)
    {
        string contractPath = Path.Combine(repoRoot, "docs", "SDLC", "Signature_Token_Cryptographic_Contract.md");
        string mockGatewayPath = Path.Combine(repoRoot, "packages", "ui", "mockGateway.js");

        if (!File.Exists(contractPath))
        {
            errors.Add("Missing docs/SDLC/Signature_Token_Cryptographic_Contract.md.");
            return;
        }

        if (!File.Exists(mockGatewayPath))
        {
            errors.Add("Missing packages/ui/mockGateway.js.");
            return;
        }

        string contractText = File.ReadAllText(contractPath);
        int beginIdx = contractText.IndexOf("<!-- signed-endpoints:begin", StringComparison.Ordinal);
        int endIdx = contractText.IndexOf("<!-- signed-endpoints:end -->", StringComparison.Ordinal);
        if (beginIdx < 0 || endIdx <= beginIdx)
        {
            errors.Add("Could not locate signed-endpoints table markers in docs/SDLC/Signature_Token_Cryptographic_Contract.md.");
            return;
        }

        string section = contractText[beginIdx..endIdx];
        var requiredSigned = new List<(string Method, string Path)>();
        foreach (Match match in SignedContractEndpointRegex().Matches(section))
        {
            requiredSigned.Add((match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value));
        }

        string mockGatewaySource = File.ReadAllText(mockGatewayPath);
        var enforced = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in MockGatewayContractRegex().Matches(mockGatewaySource))
        {
            string normalized = NormalizeTemplateKey(match.Groups[1].Value.ToUpperInvariant(), match.Groups[2].Value);
            enforced.Add(normalized);
        }

        foreach (var (method, routePath) in requiredSigned)
        {
            string key = NormalizeTemplateKey(method, routePath);
            if (!enforced.Contains(key))
            {
                errors.Add($"Signed endpoint '{method} {routePath}' from Signature_Token_Cryptographic_Contract.md is not enforced in packages/ui/mockGateway.js SIGNED_ENDPOINT_CONTRACTS.");
            }
        }
    }

    private static void ValidateFailClosedBoundaryAndReasonHeader(string repoRoot, List<string> errors)
    {
        string webHandlersPath = Path.Combine(repoRoot, "apps", "web", "src", "mocks", "handlers.js");
        if (File.Exists(webHandlersPath))
        {
            string src = File.ReadAllText(webHandlersPath);
            int guardIdx = src.IndexOf("createPreHandlerGatewayGuard(options)", StringComparison.Ordinal);
            int specificIdx = src.IndexOf("...specificHandlers", StringComparison.Ordinal);
            if (guardIdx < 0 || specificIdx < 0 || guardIdx > specificIdx)
            {
                errors.Add("apps/web/src/mocks/handlers.js must mount createPreHandlerGatewayGuard(options) before ...specificHandlers.");
            }
        }

        string portalHandlersPath = Path.Combine(repoRoot, "apps", "subject-portal", "src", "mocks", "handlers.js");
        if (File.Exists(portalHandlersPath))
        {
            string src = File.ReadAllText(portalHandlersPath);
            int guardIdx = src.IndexOf("preHandlerGuard", StringComparison.Ordinal);
            int returnIdx = src.IndexOf("[preHandlerGuard, ...actionHandlers", StringComparison.Ordinal);
            if (guardIdx < 0 || returnIdx < 0)
            {
                errors.Add("apps/subject-portal/src/mocks/handlers.js must mount preHandlerGuard before ...actionHandlers and ...demoHandlers.");
            }
        }

        string sharedHandlersPath = Path.Combine(repoRoot, "apps", "web", "src", "mocks", "handlers", "shared.js");
        if (File.Exists(sharedHandlersPath))
        {
            string src = File.ReadAllText(sharedHandlersPath);
            if (src.Contains("Recorded in demo session", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add("apps/web/src/mocks/handlers/shared.js must not inject the synthetic 'Recorded in demo session' fallback in decodeReasonHeader.");
            }
        }
    }

    private static List<(string Method, string[] Segments)> LoadOpenApiRoutes(string openapiDir)
    {
        var routes = new List<(string Method, string[] Segments)>();
        foreach (string file in Directory.EnumerateFiles(openapiDir, "*_openapi.json"))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (!doc.RootElement.TryGetProperty("paths", out var paths) || paths.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var pathProp in paths.EnumerateObject())
            {
                if (pathProp.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                string[] segs = NormalizeSegments(pathProp.Name);
                foreach (var methodProp in pathProp.Value.EnumerateObject())
                {
                    if (HttpMethods.Contains(methodProp.Name))
                    {
                        routes.Add((methodProp.Name.ToUpperInvariant(), segs));
                    }
                }
            }
        }

        return routes;
    }

    private static HashSet<string> LoadQuarantinedRoutes(string quarantinePath, List<string> errors)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(quarantinePath))
        {
            errors.Add("Missing apps/web/src/mocks/demo-only-routes.json quarantine manifest.");
            return result;
        }

        using var doc = JsonDocument.Parse(File.ReadAllText(quarantinePath));
        if (!doc.RootElement.TryGetProperty("routes", out var routesProp) || routesProp.ValueKind != JsonValueKind.Array)
        {
            errors.Add("apps/web/src/mocks/demo-only-routes.json must contain a 'routes' array.");
            return result;
        }

        foreach (var item in routesProp.EnumerateArray())
        {
            string method = item.TryGetProperty("method", out var m) ? m.GetString()?.ToUpperInvariant() ?? "" : "";
            string path = item.TryGetProperty("path", out var p) ? p.GetString() ?? "" : "";
            string screen = item.TryGetProperty("screen", out var s) ? s.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(method) || string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(screen))
            {
                errors.Add("Every entry in apps/web/src/mocks/demo-only-routes.json must define non-empty 'method', 'path', and 'screen'.");
                continue;
            }

            result.Add($"{method} {path}");
        }

        return result;
    }

    private static List<string> CollectMswHandlerFiles(string repoRoot)
    {
        var files = new List<string>();
        string webHandlersDir = Path.Combine(repoRoot, "apps", "web", "src", "mocks", "handlers");
        if (Directory.Exists(webHandlersDir))
        {
            files.AddRange(Directory.EnumerateFiles(webHandlersDir, "*.js").OrderBy(f => f, StringComparer.Ordinal));
        }

        string portalHandlers = Path.Combine(repoRoot, "apps", "subject-portal", "src", "mocks", "handlers.js");
        if (File.Exists(portalHandlers))
        {
            files.Add(portalHandlers);
        }

        string portalDemoHandlers = Path.Combine(repoRoot, "apps", "subject-portal", "src", "mocks", "demoHandlers.js");
        if (File.Exists(portalDemoHandlers))
        {
            files.Add(portalDemoHandlers);
        }

        return files;
    }

    private static bool MatchesOpenApi(string method, string mswPath, List<(string Method, string[] Segments)> openapiRoutes)
    {
        string[] mswSegs = NormalizeSegments(mswPath);
        foreach (var (oaMethod, oaSegs) in openapiRoutes)
        {
            if (!string.Equals(oaMethod, method, StringComparison.OrdinalIgnoreCase) || oaSegs.Length != mswSegs.Length)
            {
                continue;
            }

            bool allMatch = true;
            for (int i = 0; i < oaSegs.Length; i++)
            {
                string os = oaSegs[i];
                string ms = mswSegs[i];
                if ((os.StartsWith('{') && os.EndsWith('}')) || ms.StartsWith(':'))
                {
                    continue;
                }

                if (!string.Equals(os, ms, StringComparison.OrdinalIgnoreCase))
                {
                    allMatch = false;
                    break;
                }
            }

            if (allMatch)
            {
                return true;
            }
        }

        return false;
    }

    private static string[] NormalizeSegments(string routePath) =>
        routePath.Trim().Trim('/').ToLowerInvariant().Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static string NormalizeTemplateKey(string method, string routePath)
    {
        string[] segs = NormalizeSegments(routePath);
        for (int i = 0; i < segs.Length; i++)
        {
            if (segs[i].StartsWith('{') && segs[i].EndsWith('}'))
            {
                segs[i] = "{}";
            }
        }

        return $"{method.ToUpperInvariant()} /{string.Join('/', segs)}";
    }
}
