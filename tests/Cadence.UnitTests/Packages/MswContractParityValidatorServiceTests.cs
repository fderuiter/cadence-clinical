using System;
using System.IO;

using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

public sealed class MswContractParityValidatorServiceTests : IDisposable
{
    private readonly string _tempRoot;

    public MswContractParityValidatorServiceTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"cadence-msw-parity-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempRoot))
        {
            Directory.Delete(_tempRoot, recursive: true);
        }
    }

    [Fact]
    public void ValidateMswParity_PassesForActualRepository()
    {
        string repoRoot = FindRepoRoot();
        MswContractParityValidatorService.ValidateMswParity(repoRoot).Should().Be(0);
    }

    [Fact]
    public void ValidateMswParity_PassesForValidSyntheticRepository()
    {
        SeedValidFixture();
        MswContractParityValidatorService.ValidateMswParity(_tempRoot).Should().Be(0);
    }

    [Fact]
    public void ValidateMswParity_FailsWhenUnmountedRouteIsNotQuarantined()
    {
        SeedValidFixture();
        Write("apps/web/src/mocks/handlers/extra.js",
            "export const extra = [http.get('/api/v1/phantom/unmounted', () => ({}))];\n");

        MswContractParityValidatorService.ValidateMswParity(_tempRoot).Should().Be(1);
    }

    [Fact]
    public void ValidateMswParity_FailsWhenSignedContractEndpointIsMissingFromMockGateway()
    {
        SeedValidFixture();
        Write("packages/ui/mockGateway.js", "export const SIGNED_ENDPOINT_CONTRACTS = [];\n");

        MswContractParityValidatorService.ValidateMswParity(_tempRoot).Should().Be(1);
    }

    [Fact]
    public void ValidateMswParity_FailsWhenSyntheticReasonFallbackIsReintroduced()
    {
        SeedValidFixture();
        Write("apps/web/src/mocks/handlers/shared.js",
            "export function decodeReasonHeader(req) { return req.headers.get('X-Change-Reason') || 'Recorded in demo session'; }\n");

        MswContractParityValidatorService.ValidateMswParity(_tempRoot).Should().Be(1);
    }

    [Fact]
    public void ValidateMswParity_FailsWhenPreHandlerGuardIsMountedAfterSpecificHandlers()
    {
        SeedValidFixture();
        Write("apps/web/src/mocks/handlers.js",
            "export function createHandlers() { return [...specificHandlers, createPreHandlerGatewayGuard()]; }\n");

        MswContractParityValidatorService.ValidateMswParity(_tempRoot).Should().Be(1);
    }

    private void SeedValidFixture()
    {
        Write("docs/openapi/kernel_openapi.json",
            "{\"paths\":{\"/api/v1/kernel/studies\":{\"get\":{}},\"/api/v1/kernel/locks\":{\"post\":{}}}}\n");
        Write("docs/SDLC/Signature_Token_Cryptographic_Contract.md",
            "<!-- signed-endpoints:begin -->\n| `POST /api/v1/kernel/locks` | Lock |\n<!-- signed-endpoints:end -->\n");
        Write("packages/ui/mockGateway.js",
            "export const SIGNED_ENDPOINT_CONTRACTS = [{ method: \"POST\", path: \"/api/v1/kernel/locks\" }];\n");
        Write("apps/web/src/mocks/demo-only-routes.json",
            "{\"routes\":[{\"method\":\"GET\",\"path\":\"/api/v1/demo/only\",\"screen\":\"DEMO_ONLY\",\"reason\":\"demo\"}]}\n");
        Write("apps/web/src/mocks/handlers.js",
            "export function createHandlers(options) { return [createPreHandlerGatewayGuard(options), ...specificHandlers]; }\n");
        Write("apps/web/src/mocks/handlers/kernel.js",
            "export const h = [http.get('/api/v1/kernel/studies', () => ({})), http.post('/api/v1/kernel/locks', () => ({})), http.get('/api/v1/demo/only', () => ({}))];\n");
        Write("apps/web/src/mocks/handlers/shared.js",
            "export function decodeReasonHeader(req) { return req.headers.get('X-Change-Reason') || ''; }\n");
        Write("apps/subject-portal/src/mocks/handlers.js",
            "export const handlers = [preHandlerGuard, ...actionHandlers, ...demoHandlers];\n");
    }

    private void Write(string relativePath, string content)
    {
        string fullPath = Path.Combine(_tempRoot, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content);
    }

    private static string FindRepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Cadence.slnx")))
            {
                return dir;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        throw new InvalidOperationException("Could not locate Cadence.slnx from test base directory.");
    }
}
