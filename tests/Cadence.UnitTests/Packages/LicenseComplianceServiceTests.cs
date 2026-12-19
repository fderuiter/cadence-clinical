using System;
using System.IO;
using System.Linq;

using Cadence.Kernel.Time;
using Cadence.ToolingCore.Services;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Unit tests for <see cref="LicenseComplianceService"/> covering compound SPDX expression evaluation,
/// policy schema and expiry checks, NuGet/pnpm dependency scanning, scope invariants, and the
/// <c>FluentAssertions &lt; 8.0.0</c> version-bound guard.
/// </summary>
public sealed class LicenseComplianceServiceTests : IDisposable
{
    private static readonly string[] StandardAllowlist =
    [
        "MIT",
        "Apache-2.0",
        "BSD-2-Clause",
        "BSD-3-Clause",
        "ISC",
        "CC0-1.0",
    ];

    private static readonly string[] StandardDenylist =
    [
        "GPL-*",
        "AGPL-*",
        "SSPL-*",
        "BUSL-*",
        "Proprietary",
        "Commercial",
    ];

    private readonly string _root = Path.Combine(Path.GetTempPath(), $"license-compliance-test-{Guid.NewGuid():N}");

    public LicenseComplianceServiceTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private sealed class FixedClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private void Write(string relativePath, string content)
    {
        string full = Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    private void WriteValidPolicy(string exemptionsJson = "[]")
    {
        Write("docs/SDLC/license_policy.json", $$"""
            {
              "schema_version": "1.0.0",
              "allowlist": ["MIT", "Apache-2.0", "BSD-2-Clause", "BSD-3-Clause", "ISC", "CC0-1.0"],
              "denylist": ["GPL-*", "AGPL-*", "SSPL-*", "BUSL-*", "Proprietary", "Commercial"],
              "exemptions": {{exemptionsJson}}
            }
            """);
    }

    [Theory]
    [InlineData("MIT", true)]
    [InlineData("Apache-2.0", true)]
    [InlineData("(MIT OR CC0-1.0)", true)]
    [InlineData("(MIT OR GPL-3.0-only)", true)]
    [InlineData("(MIT AND Apache-2.0)", true)]
    [InlineData("MIT AND GPL-3.0-only", false)]
    [InlineData("GPL-3.0-only", false)]
    [InlineData("AGPL-3.0-or-later", false)]
    [InlineData("Commercial", false)]
    [InlineData("Apache-2.0 WITH LLVM-exception", false)]
    [InlineData("(MIT OR Apache-2.0", false)]
    [InlineData("", false)]
    public void EvaluateSpdxExpression_EvaluatesCompoundBooleanExpressionsFailClosed(string expression, bool expectedAllowed)
    {
        var result = LicenseComplianceService.EvaluateSpdxExpression(expression, StandardAllowlist, StandardDenylist);
        result.IsAllowed.Should().Be(expectedAllowed, $"expression '{expression}' -> {result.Reason}");
    }

    [Fact]
    public void ValidateLicenses_FailsClosedOnExpiredExemption()
    {
        WriteValidPolicy("""
            [
              {
                "package_id": "SonarAnalyzer.CSharp",
                "ecosystem": "nuget",
                "version_constraint": "10.6.0.109712",
                "spdx_expression": "LGPL-3.0-only",
                "scope": "build-time-only",
                "justification": "Build-time static analyzer with PrivateAssets=all.",
                "approved_by": "@fderuiter",
                "review_due_utc": "2026-01-01T00:00:00Z"
              }
            ]
            """);

        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "an expired exemption review_due_utc must fail closed");
    }

    [Fact]
    public void ValidateLicenses_NuGet_AllowsPermissiveAndRejectsGplOrCommercialOrMissing()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();

        string nugetCache = Path.Combine(_root, "nuget-cache");
        string escapedCache = nugetCache.Replace("\\", "\\\\");
        Write("apps/demo/obj/project.assets.json", $$"""
            {
              "packageFolders": { "{{escapedCache}}": {} },
              "libraries": {
                "GoodLib/1.0.0": { "type": "package", "path": "goodlib/1.0.0" }
              }
            }
            """);
        Write("nuget-cache/goodlib/1.0.0/goodlib.nuspec",
            """<package><metadata><id>GoodLib</id><version>1.0.0</version><license type="expression">MIT</license></metadata></package>""");

        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "allowlisted MIT NuGet package should pass");

        // Commercial package must fail closed.
        Write("nuget-cache/goodlib/1.0.0/goodlib.nuspec",
            """<package><metadata><id>GoodLib</id><version>1.0.0</version><license type="expression">Commercial</license></metadata></package>""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "Commercial NuGet package must fail closed");

        // GPL package must fail closed.
        Write("nuget-cache/goodlib/1.0.0/goodlib.nuspec",
            """<package><metadata><id>GoodLib</id><version>1.0.0</version><license type="expression">GPL-3.0-only</license></metadata></package>""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "GPL-3.0-only NuGet package must fail closed");

        // Missing license element must fail closed.
        Write("nuget-cache/goodlib/1.0.0/goodlib.nuspec",
            """<package><metadata><id>GoodLib</id><version>1.0.0</version></metadata></package>""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "NuGet package without SPDX metadata must fail closed");
    }

    [Fact]
    public void ValidateLicenses_NuGet_FailsClosedWhenAProjectAssetsFileIsUnreadable()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();

        string nugetCache = Path.Combine(_root, "nuget-cache");
        string escapedCache = nugetCache.Replace("\\", "\\\\");
        Write("apps/demo/obj/project.assets.json", $$"""
            {
              "packageFolders": { "{{escapedCache}}": {} },
              "libraries": {
                "GoodLib/1.0.0": { "type": "package", "path": "goodlib/1.0.0" }
              }
            }
            """);
        Write("nuget-cache/goodlib/1.0.0/goodlib.nuspec",
            """<package><metadata><id>GoodLib</id><version>1.0.0</version><license type="expression">MIT</license></metadata></package>""");

        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "the readable project's MIT package passes on its own");

        // A second project's restore graph is truncated, so its packages were never checked.
        Write("apps/other/obj/project.assets.json", "{");

        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "an unreadable project.assets.json must fail the gate instead of skipping that project");
    }

    [Fact]
    public void ValidateLicenses_NuGet_RejectsCommercialLicenseFileWithAppendedPermissiveNotices()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();

        string nugetCache = Path.Combine(_root, "nuget-cache");
        string escapedCache = nugetCache.Replace("\\", "\\\\");
        Write("apps/demo/obj/project.assets.json", $$"""
            {
              "packageFolders": { "{{escapedCache}}": {} },
              "libraries": {
                "VendorLib/8.0.0": { "type": "package", "path": "vendorlib/8.0.0" }
              }
            }
            """);
        Write("nuget-cache/vendorlib/8.0.0/vendorlib.nuspec",
            """<package><metadata><id>VendorLib</id><version>8.0.0</version><license type="file">LICENSE.txt</license></metadata></package>""");

        // A plain MIT license file is classified as MIT and passes.
        Write("nuget-cache/vendorlib/8.0.0/LICENSE.txt", """
            MIT License

            Permission is hereby granted, free of charge, to any person obtaining a copy of this software.

            THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.
            """);
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "a plain MIT license file is permissive");

        // A commercial license with an appended MIT third-party notice must not read as MIT.
        Write("nuget-cache/vendorlib/8.0.0/LICENSE.txt", """
            Vendor Commercial License Agreement

            This software is licensed under a commercial license. Use requires a paid subscription.

            Third-party notices:

            Permission is hereby granted, free of charge, to any person obtaining a copy of this software.

            THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.
            """);
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "a commercial license file with appended MIT notices must fail closed");
    }

    [Fact]
    public void ValidateLicenses_NuGet_EnforcesBuildTimeOnlyPrivateAssetsInvariant()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy("""
            [
              {
                "package_id": "SonarAnalyzer.CSharp",
                "ecosystem": "nuget",
                "version_constraint": "10.6.0.109712",
                "spdx_expression": "LGPL-3.0-only",
                "scope": "build-time-only",
                "justification": "Static analyzer excluded from runtime outputs via PrivateAssets=all.",
                "approved_by": "@fderuiter",
                "review_due_utc": "2027-06-30T00:00:00Z"
              }
            ]
            """);

        string nugetCache = Path.Combine(_root, "nuget-cache");
        string escapedCache = nugetCache.Replace("\\", "\\\\");
        Write("apps/demo/obj/project.assets.json", $$"""
            {
              "packageFolders": { "{{escapedCache}}": {} },
              "libraries": {
                "SonarAnalyzer.CSharp/10.6.0.109712": { "type": "package", "path": "sonaranalyzer.csharp/10.6.0.109712" }
              }
            }
            """);
        Write("nuget-cache/sonaranalyzer.csharp/10.6.0.109712/sonaranalyzer.csharp.nuspec",
            """<package><metadata><id>SonarAnalyzer.CSharp</id><version>10.6.0.109712</version><license type="expression">LGPL-3.0-only</license></metadata></package>""");

        // Missing PrivateAssets="all" fails closed.
        Write("Directory.Build.props", """
            <Project><ItemGroup><PackageReference Include="SonarAnalyzer.CSharp" /></ItemGroup></Project>
            """);
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "build-time-only exemption without PrivateAssets=\"all\" must fail closed");

        // Adding PrivateAssets="all" passes.
        Write("Directory.Build.props", """
            <Project><ItemGroup><PackageReference Include="SonarAnalyzer.CSharp"><PrivateAssets>all</PrivateAssets></PackageReference></ItemGroup></Project>
            """);
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "build-time-only exemption with PrivateAssets=\"all\" should pass");
    }

    [Fact]
    public void ValidateLicenses_Pnpm_ValidatesLockfileAndNodeModulesFailClosed()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();
        Write("pnpm-lock.yaml", """
            lockfileVersion: '9.0'
            packages:
              good-pkg@1.0.0:
                resolution: {integrity: sha512-abc}
            """);

        // Missing node_modules fails closed.
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "missing node_modules must fail closed");

        // Allowlisted compound SPDX passes.
        Write("node_modules/good-pkg/package.json", """{ "name": "good-pkg", "version": "1.0.0", "license": "(MIT OR CC0-1.0)" }""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "allowlisted compound SPDX pnpm package should pass");

        // Disallowed GPL fails closed.
        Write("node_modules/good-pkg/package.json", """{ "name": "good-pkg", "version": "1.0.0", "license": "GPL-3.0-only" }""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "GPL-3.0-only pnpm package must fail closed");

        // Missing license field fails closed.
        Write("node_modules/good-pkg/package.json", """{ "name": "good-pkg", "version": "1.0.0" }""");
        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "pnpm package missing license field must fail closed");
    }

    [Fact]
    public void ValidateLicenses_PreCommitQuickMode_SkipsEcosystemScansOnUnrelatedFiles()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();
        Write("pnpm-lock.yaml", "lockfileVersion: '9.0'\npackages:\n  pkg@1.0.0:\n    resolution: {}\n");

        LicenseComplianceService.ValidateLicenses(
            _root,
            targetFiles: ["docs/README.md"],
            preCommit: true,
            clock: clock)
            .Should().Be(0, "valid policy with unrelated staged files skips ecosystem scans in pre-commit quick mode");
    }

    [Fact]
    public void ValidateLicenses_PnpmForeignPlatformOptionalPackage_IsSkippedWhileUnconstrainedMissingFailsClosed()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 19, 0, 0, 0, TimeSpan.Zero));
        WriteValidPolicy();
        Write("pnpm-lock.yaml", """
            lockfileVersion: '9.0'
            packages:
              good-pkg@1.0.0:
                resolution: {integrity: sha512-abc}
              foreign-only@1.0.0:
                resolution: {integrity: sha512-def}
                os: [plan9]
            """);
        Write("node_modules/good-pkg/package.json", """{ "name": "good-pkg", "version": "1.0.0", "license": "MIT" }""");

        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(0, "foreign-platform optional pnpm package excluded on current host should be skipped");

        Write("pnpm-lock.yaml", """
            lockfileVersion: '9.0'
            packages:
              good-pkg@1.0.0:
                resolution: {integrity: sha512-abc}
              missing-unconstrained@1.0.0:
                resolution: {integrity: sha512-ghi}
            """);

        LicenseComplianceService.ValidateLicenses(_root, clock: clock)
            .Should().Be(1, "unconstrained pnpm package missing from node_modules must fail closed");
    }
}
