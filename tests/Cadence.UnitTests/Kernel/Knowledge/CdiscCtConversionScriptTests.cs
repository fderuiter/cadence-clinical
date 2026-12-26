using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Application.Knowledge.Terminology;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.TestSupport.Kernel.Knowledge;

using FluentAssertions;

using NSubstitute;

using Xunit;

namespace Cadence.UnitTests.Kernel.Knowledge;

/// <summary>
/// Reproducibility and admitted-format verification for the CDISC CT workbook conversion script and
/// <see cref="TerminologyPackageLoader"/> (<c>CAD-3356</c>, <c>CORE-FEAT-719</c>).
/// </summary>
[Trait("Category", "Unit")]
public sealed class CdiscCtConversionScriptTests
{
    private const int ExpectedRowCount = 43_977;
    private const long ExpectedByteLength = 12_713_740L;
    private const string ExpectedTsvSha256 = "4d8953d90674dc5ca72580c46ab179871a30c152312ce3329ce75cd23938c1b5"; // pragma: allowlist secret
    private const string ExpectedWorkbookSha256 = "358580eb99b33bba6910046ccd33a46a650ec134b92e29515f9821b65d93230a"; // pragma: allowlist secret

    /// <summary>
    /// Running <c>scripts/convert-cdisc-ct-xlsx-to-tsv.mjs</c> on the repository's shipped
    /// <c>docs/CDISC/Library/Terminology/SDTM_CT_2024-09-27.xlsx</c> reproduces the exact row count, byte length,
    /// SHA-256 digest, and parses cleanly through <see cref="CdiscControlledTerminologyParser"/>.
    /// </summary>
    [Fact(DisplayName = "CdiscCtConversionScript_ReproducesExactRowCountByteLengthAndSha256")]
    public async Task ConversionScriptReproducesExactRowCountByteLengthAndSha256()
    {
        var ct = TestContext.Current.CancellationToken;
        var repoRoot = FindRepoRoot();
        var scriptPath = Path.Combine(repoRoot, "scripts", "convert-cdisc-ct-xlsx-to-tsv.mjs");
        var workbookPath = Path.Combine(repoRoot, "docs", "CDISC", "Library", "Terminology", "SDTM_CT_2024-09-27.xlsx");

        File.Exists(scriptPath).Should().BeTrue($"expected conversion script at {scriptPath}");
        File.Exists(workbookPath).Should().BeTrue($"expected shipped workbook at {workbookPath}");

        var workbookBytes = await File.ReadAllBytesAsync(workbookPath, ct);
        Convert.ToHexStringLower(SHA256.HashData(workbookBytes)).Should().Be(ExpectedWorkbookSha256);

        var outputPath = Path.Combine(Path.GetTempPath(), $"sdtm_ct_2024_09_27_{Guid.NewGuid():N}.tsv");
        try
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "node",
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                },
            };
            process.StartInfo.ArgumentList.Add(scriptPath);
            process.StartInfo.ArgumentList.Add(workbookPath);
            process.StartInfo.ArgumentList.Add(outputPath);
            process.StartInfo.ArgumentList.Add("--json");

            process.Start();
            var stdout = await process.StandardOutput.ReadToEndAsync(ct);
            var stderr = await process.StandardError.ReadToEndAsync(ct);
            await process.WaitForExitAsync(ct);

            process.ExitCode.Should().Be(0, $"conversion script failed: {stderr}\n{stdout}");

            var tsvBytes = await File.ReadAllBytesAsync(outputPath, ct);
            tsvBytes.LongLength.Should().Be(ExpectedByteLength);
            Convert.ToHexStringLower(SHA256.HashData(tsvBytes)).Should().Be(ExpectedTsvSha256);

            var rowCount = 0;
            foreach (var b in tsvBytes)
            {
                if (b == (byte)'\n')
                {
                    rowCount++;
                }
            }

            rowCount.Should().Be(ExpectedRowCount);

            using var stream = new MemoryStream(tsvBytes, writable: false);
            var parsed = new CdiscControlledTerminologyParser("sdtmct").Parse(stream);
            parsed.Should().HaveCount(ExpectedRowCount - 1);
        }
        finally
        {
            if (File.Exists(outputPath))
            {
                File.Delete(outputPath);
            }
        }
    }

    /// <summary>Admitted formats catalog explicitly includes <c>nci-evs-tsv</c> and rejects unknown formats.</summary>
    [Fact(DisplayName = "TerminologyAdmittedFormats_ExplicitlyRecordsNciEvsTsv")]
    public void AdmittedFormatsExplicitlyRecordNciEvsTsv()
    {
        TerminologyAdmittedFormats.CdiscCt.Should().ContainSingle(f => f.Format == TerminologyAdmittedFormats.NciEvsTsv);
        TerminologyAdmittedFormats.IsAdmittedForCdiscCt("nci-evs-tsv").Should().BeTrue();
        TerminologyAdmittedFormats.IsAdmittedForCdiscCt("NCI-EVS-TSV").Should().BeTrue();
        TerminologyAdmittedFormats.IsAdmittedForCdiscCt("xlsx").Should().BeFalse();
        TerminologyAdmittedFormats.IsAdmittedForCdiscCt("json").Should().BeFalse();
    }

    /// <summary>
    /// <see cref="TerminologyPackageLoader"/> validates <c>SourceWorkbookSha256</c>, rejects malformed digests, and
    /// records the normalized digest in <see cref="TerminologyPackage.SourceUri"/> alongside the TSV SHA-256.
    /// </summary>
    [Fact(DisplayName = "TerminologyPackageLoader_RecordsSourceWorkbookSha256AndRejectsInvalidDigest")]
    public async Task LoaderRecordsSourceWorkbookSha256AndRejectsInvalidDigest()
    {
        var ct = TestContext.Current.CancellationToken;
        var sender = Substitute.For<IKernelCommandSender>();
        ImportCodeSystemVersion? sent = null;
        sender.SendAsync(Arg.Do<ICommand<CodeSystemVersionId>>(c => sent = (ImportCodeSystemVersion)c), Arg.Any<CommandMetadata?>(), Arg.Any<CancellationToken>())
            .Returns(ci => CommandResult<CodeSystemVersionId>.Success(((ImportCodeSystemVersion)ci[0]).CodeSystemVersionId));

        var tsvSha = TerminologyFixtures.Sha256(TerminologyFixtures.CdiscCt);
        var loader = new TerminologyPackageLoader(sender);

        var invalid = await loader.LoadAsync(
            new TerminologyRelease(
                TenantId.New(),
                CodeSystemId.New(),
                CodeSystemVersionId.New(),
                "2024-09-27",
                new DateOnly(2024, 9, 27),
                "SDTM_CT_2024-09-27.tsv",
                KnownCodeSystems.SdtmCt,
                tsvSha,
                "Adopt SDTM CT",
                SourceWorkbookSha256: "not-a-sha256"),
            TerminologyFixtures.CdiscCt,
            new CdiscControlledTerminologyParser("sdtmct"),
            ct);

        invalid.IsSuccess.Should().BeFalse();
        invalid.Error!.Code.Should().Be(KnowledgeErrors.PackageInvalid.Code);

        var valid = await loader.LoadAsync(
            new TerminologyRelease(
                TenantId.New(),
                CodeSystemId.New(),
                CodeSystemVersionId.New(),
                "2024-09-27",
                new DateOnly(2024, 9, 27),
                "SDTM_CT_2024-09-27.tsv",
                KnownCodeSystems.SdtmCt,
                tsvSha,
                "Adopt SDTM CT",
                SourceWorkbookSha256: ExpectedWorkbookSha256.ToUpperInvariant(),
                AutoRegisterCodeSystem: new CodeSystemRegistration(KnownCodeSystems.SdtmCt, "CDISC SDTMCT", "CDISC", LicenseClass.Open)),
            TerminologyFixtures.CdiscCt,
            new CdiscControlledTerminologyParser("sdtmct"),
            ct);

        valid.IsSuccess.Should().BeTrue();
        sent.Should().NotBeNull();
        sent!.Package.Sha256.Should().Be(tsvSha);
        sent.Package.SourceUri.Should().Contain($"source-workbook-sha256={ExpectedWorkbookSha256}");
        sent.AutoRegisterCodeSystem.Should().NotBeNull();
    }

    private static string FindRepoRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);
        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Cadence.slnx")))
            {
                return current.FullName;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing Cadence.slnx.");
    }
}
