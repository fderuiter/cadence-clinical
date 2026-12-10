using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

using Cadence.Cli.Services;
using Cadence.ToolingCore.Security;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Verifies <see cref="SecretScanner"/> inspects frontend <c>.vue</c> templates and <c>scripts/</c> (including
/// <c>scripts/build-docs.js</c>) for private keys, cloud credentials, API tokens, and hardcoded compliance secrets.
/// </summary>
public sealed class SecretScannerTests : IDisposable
{
    private static readonly string OpenSshKeyHeader = "-----BEGIN " + "OPENSSH PRIVATE KEY-----";
    private static readonly string AwsAccessKey = "AKIA" + "IOSFODNN7EXAMPLE";
    private static readonly string GcpEndpointSample = "AIza" + new string('B', 35);
    private static readonly string GitHubPat = "ghp_" + "0123456789abcdefghijklmnopqrstuvwxyz";
    private static readonly string SlackBotToken = "xoxb-" + "123456789012-abcdefghijkl";
    private static readonly string StripeLiveKey = "sk_live_" + "0123456789abcdefghijklmnop";
    private static readonly string AuditKeyAssignment = "process.env.AUDIT_LOG_SECRET_KEY = " + "\"hardcoded_super_secret_audit_key_val\";";

    private readonly string _dir = Directory.CreateTempSubdirectory("cadence-secret-scan-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ScanFiles_InspectsVueTemplatesAndBuildDocsScript()
    {
        string vuePath = Write("apps/web/src/components/Leak.vue", $"<template><div>{GcpEndpointSample}</div></template>\n");
        string scriptPath = Write("scripts/build-docs.js", $"{AuditKeyAssignment}\n");

        var findings = SecretScanner.ScanFiles(_dir, [vuePath, scriptPath]);

        findings.Should().Contain(f => f.FilePath == "apps/web/src/components/Leak.vue" && f.PatternName == "GCP API Key");
        findings.Should().Contain(f => f.FilePath == "scripts/build-docs.js" && f.PatternName == "Hardcoded Compliance Secret");
    }

    [Fact]
    public void ScanFiles_DetectsKeyHeadersCloudKeysAndServiceTokens_EvenWithExampleInLine()
    {
        string config = Write(
            "apps/gateway/src/Secrets.ts",
            string.Join('\n',
                $"const ssh = \"{OpenSshKeyHeader}\"; // example",
                $"const aws = \"{AwsAccessKey}\";",
                $"const gh = \"{GitHubPat}\";",
                $"const slack = \"{SlackBotToken}\";",
                $"const stripe = \"{StripeLiveKey}\";"));

        var findings = SecretScanner.ScanFiles(_dir, [config]);

        findings.Should().HaveCount(5);
        findings.Select(f => f.PatternName).Should().BeEquivalentTo(
            "Private Key Header",
            "AWS Access Key ID",
            "GitHub Token",
            "Slack Token",
            "Stripe Live Secret Key");
    }

    [Fact]
    public void ScanFiles_HonorsExplicitPragmaAllowlistInSourceOnly()
    {
        string allowed = Write("config/dev.env", $"const token = \"{GitHubPat}\"; // pragma: allowlist secret\n");

        SecretScanner.ScanFiles(_dir, [allowed]).Should().BeEmpty();
    }

    [Fact]
    public void ScanFiles_MatchesAll32BaselinedFindingsAcross13RepositoryFiles_AndFiltersZeroUnbaselined()
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();

        Cadence.ToolingCore.Services.SecretsBaselineCleanerService.TryLoadShardedBaseline(
                repoRoot,
                reader: null,
                out var baseline)
            .Should().BeTrue();

        baseline.Should().HaveCount(13, "sharded baseline tracks 13 repository files");
        baseline.Values.Sum(entries => entries.Count).Should().Be(32, "sharded baseline tracks 32 secret hashes");

        string[] fullPaths = baseline.Keys
            .Select(rel => Path.Combine(repoRoot, rel.Replace('/', Path.DirectorySeparatorChar)))
            .ToArray();

        var findings = SecretScanner.ScanFiles(repoRoot, fullPaths);
        var detectedEntries = findings
            .Select(f => (f.FilePath, Entry: new Cadence.ToolingCore.Services.BaselinedSecretEntry(f.EffectiveBaselineType, f.HashedSecret)))
            .Distinct()
            .ToList();

        var expectedEntries = baseline
            .SelectMany(kvp => kvp.Value.Select(entry => (FilePath: kvp.Key, Entry: entry)))
            .ToList();

        detectedEntries.Should().BeEquivalentTo(
            expectedEntries,
            "SecretScanner must detect every baselined finding across all 13 files with identical detector type and SHA-1 hash");
        Cadence.ToolingCore.Services.SecretsBaselineCleanerService.FilterUnbaselinedFindings(findings, baseline)
            .Should().BeEmpty();
    }

    [Fact]
    public void ScanFiles_DetectsHighEntropyHexAndBase64KeywordsJwtsAndBasicAuth_WhileFilteringHeuristicsAndScanningTestsAndFixtures()
    {
        string highEntropyHex = string.Concat("9f86d08188", "4c7d659a2f", "eaa0c55ad0", "15a3bf4f1b", "2b0b822cd1", "5d6c15b0f00a08");
        string lowEntropyHex = "00000000000000000000000000000000";
        string highEntropyBase64 = string.Concat("k9QmV2xP7r", "T4wZ8nL1cF", "6jH3sD5gY0", "bA+pE/uI==");
        string lowEntropyBase64 = "AAAAAAAAAAAAAAAAAAAAAAAAAAAA";
        string validJwt = string.Concat("eyJhbGciOiJIUzI1NiIs", "InR5cCI6IkpXVCJ9.eyJ", "zdWIiOiIxMjM0NTY3ODk", "wIiwibmFtZSI6IkFsaWN", "lIn0.SflKxwRJSMeKKF2", "QT4fwpMeJf36POk6yJV_adQssw5c");
        string basicAuthUri = "postgresql://svc_user:" + "Sup3rS3cretDbPass!@db.example.internal:5432/clinical";

        string testFile = Write(
            "apps/web/tests/auth_fixture.test.js",
            string.Join('\n',
                $"const hexLeak = \"{highEntropyHex}\";",
                $"const hexSafe = \"{lowEntropyHex}\";",
                $"const b64Leak = \"{highEntropyBase64}\";",
                $"const b64Safe = \"{lowEntropyBase64}\";",
                $"const apiSecret = \"my-unbaselined-test-secret\";",
                $"const jwt = \"{validJwt}\";",
                $"const conn = \"{basicAuthUri}\";",
                "const uuid = \"8d1c4f0e-2f8b-4c39-9a51-0c6d7c1b2a10\";",
                "const dollarVar = \"$SECRET_FROM_ENV_VAR_REFERENCE\";",
                "const templated = \"${VAULT_RUNTIME_SECRET_TOKEN}\";",
                "const sequential = \"0123456789abcdef0123456789abcdef\";",
                "const record_id = \"a9b8c7d6e5f40123456789fedcba9876\";",
                "const computed = computeDigest(\"9f86d081884c7d659a2feaa0c55ad015\");",
                "const adrRef = \"ADR-SECURITY-20261209-deferred-sig-token-enlistment-and-keyed-hmac-receipts\";") + "\n");

        string fixtureFile = Write(
            "docs/fixtures/sample_payload.json",
            $"{{ \"password\": \"fixture_secret_value_99\" }}\n");

        var findings = SecretScanner.ScanFiles(_dir, [testFile, fixtureFile]);

        findings.Should().Contain(f =>
            f.FilePath == "apps/web/tests/auth_fixture.test.js" &&
            f.EffectiveBaselineType == "Hex High Entropy String" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex(highEntropyHex));
        findings.Should().Contain(f =>
            f.FilePath == "apps/web/tests/auth_fixture.test.js" &&
            f.EffectiveBaselineType == "Base64 High Entropy String" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex(highEntropyBase64));
        findings.Should().Contain(f =>
            f.FilePath == "apps/web/tests/auth_fixture.test.js" &&
            f.EffectiveBaselineType == "Secret Keyword" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex("my-unbaselined-test-secret"));
        findings.Should().Contain(f =>
            f.FilePath == "apps/web/tests/auth_fixture.test.js" &&
            f.EffectiveBaselineType == "JSON Web Token" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex(validJwt));
        findings.Should().Contain(f =>
            f.FilePath == "apps/web/tests/auth_fixture.test.js" &&
            f.EffectiveBaselineType == "Basic Auth Credentials" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex("Sup3rS3cretDbPass!"));
        findings.Should().Contain(f =>
            f.FilePath == "docs/fixtures/sample_payload.json" &&
            f.EffectiveBaselineType == "Secret Keyword" &&
            f.HashedSecret == SecretScanner.ComputeSha1Hex("fixture_secret_value_99"));

        findings.Should().HaveCount(6, "low-entropy strings and heuristic non-secrets (UUID, $-prefix, template, sequential, id key, assigned call) must be filtered");

        Cadence.ToolingCore.Services.SecretsBaselineCleanerService.CanonicalExcludePattern
            .Should().NotContain("uv\\.lock");
        Cadence.ToolingCore.Services.SecretsBaselineCleanerService.IsExcludedFile("uv.lock")
            .Should().BeFalse();

        // SecurityAuditorService blocks unbaselined entropy strings until baselined in the owning shard.
        Write(Cadence.ToolingCore.Services.SecretsBaselineCleanerService.ConfigFile, "{ \"version\": \"1.5.0\", \"plugins_used\": [], \"filters_used\": [] }\n");
        string entropyOnly = Write("packages/demo/src/Token.ts", $"export const blob = \"{highEntropyBase64}\";\n");
        Cadence.ToolingCore.Services.SecurityAuditorService.AuditSecurity([entropyOnly], _dir).Should().Be(1);

        Write(
            "baselines/secrets/packages/demo.secrets.baseline.json",
            $$"""
            {
              "results": {
                "packages/demo/src/Token.ts": [
                  {
                    "hashed_secret": "{{SecretScanner.ComputeSha1Hex(highEntropyBase64)}}",
                    "type": "Base64 High Entropy String"
                  }
                ]
              }
            }
            """ + "\n");
        Cadence.ToolingCore.Services.SecurityAuditorService.AuditSecurity([entropyOnly], _dir).Should().Be(0);
    }

    [Fact]
    public void BuildDocs_IsolatesComplianceSecretsToRtmEnv_AndPassesCleanAllowlistToVitePress()
    {
        string repoRoot = QualityGateOrchestrator.FindRepoRoot();
        string script = $$"""
            const mod = require('./scripts/build-docs.js');
            const dirtyEnv = {
              PATH: '/usr/bin',
              HOME: '/tmp',
              VITEPRESS_BASE: '/cadence-clinical/',
              ['AUDIT_LOG_' + 'SECRET_KEY']: 'ephemeral_test_value_1',
              ['GATEWAY_' + 'SECRET_KEY']: 'ephemeral_test_value_3',
              ['AWS_SECRET_' + 'ACCESS_KEY']: 'ephemeral_test_value_4',
              ['GITHUB_' + 'TOKEN']: '{{GitHubPat}}'
            };
            const rtmEnv = mod.buildRtmEnv({ PATH: '/usr/bin' });
            const vpEnv = mod.buildVitePressEnv(dirtyEnv);
            console.log(JSON.stringify({
              hasProcessAudit: Boolean(process.env['AUDIT_LOG_' + 'SECRET_KEY']),
              rtmHasEphemeralKeys: rtmEnv.AUDIT_LOG_SECRET_KEY?.length === 64 && rtmEnv.GATEWAY_SECRET_KEY?.length === 64 && rtmEnv.INBOUND_EMAIL_HMAC_SECRET === undefined,
              vpKeys: Object.keys(vpEnv).sort()
            }));
            """;

        var psi = new ProcessStartInfo("node")
        {
            WorkingDirectory = repoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(script);
        psi.Environment.Remove("AUDIT_LOG_SECRET_KEY");
        psi.Environment.Remove("GATEWAY_SECRET_KEY");

        using var process = Process.Start(psi)!;
        string stdout = process.StandardOutput.ReadToEnd().Trim();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        process.ExitCode.Should().Be(0, stderr);
        stdout.Should().Contain("\"hasProcessAudit\":false");
        stdout.Should().Contain("\"rtmHasEphemeralKeys\":true");
        stdout.Should().NotContain("AUDIT_LOG_SECRET_KEY");
        stdout.Should().NotContain("GATEWAY_SECRET_KEY");
        stdout.Should().NotContain("AWS_SECRET_ACCESS_KEY");
        stdout.Should().NotContain("GITHUB_TOKEN");
        stdout.Should().Contain("\"VITEPRESS_BASE\"");
    }

    private string Write(string relativePath, string content)
    {
        string path = Path.Combine(_dir, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }
}
