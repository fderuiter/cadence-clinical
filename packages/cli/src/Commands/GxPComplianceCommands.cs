using System;
using System.CommandLine;
using System.Text.Json;

using Cadence.Cli.Services;
using Cadence.Cli.Services.Compliance;

using Spectre.Console;

namespace Cadence.Cli.Commands;

/// <summary>
/// CLI subcommands under <c>cadence gxp compliance</c> for offline pre-deployment regulatory applicability
/// verification (<c>CORE-NFR-701</c>, <c>CORE-AMB-713</c>).
/// </summary>
public static class GxPComplianceCommands
{
    /// <summary>Configures <c>cadence gxp compliance verify</c>.</summary>
    public static void ConfigureVerify(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var matrixOption = new Option<string?>("--matrix")
        {
            Description = "Optional path to regulatory-applicability-matrix.json (defaults to docs/compliance/regulatory-applicability-matrix.json).",
        };
        var jsonOption = new Option<bool>("--json")
        {
            Description = "Emit machine-readable JSON output.",
        };

        command.Options.Add(matrixOption);
        command.Options.Add(jsonOption);

        command.SetAction(parseResult =>
        {
            string? matrixPath = parseResult.GetValue(matrixOption);
            bool asJson = parseResult.GetValue(jsonOption);
            string repoRoot = QualityGateOrchestrator.FindRepoRoot();

            ComplianceMatrixVerificationResult result = CliComplianceMatrixVerifier.Verify(repoRoot, matrixPath);

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(
                    result,
                    CliComplianceJsonContext.Default.ComplianceMatrixVerificationResult));
            }
            else if (result.Verified)
            {
                AnsiConsole.MarkupLine(
                    $"[green]PASS[/] Regulatory applicability matrix verified: {result.FrameworksChecked} frameworks, {result.ControlsChecked} controls ({Markup.Escape(result.MatrixPath)}).");
            }
            else
            {
                AnsiConsole.MarkupLine(
                    $"[red]FAIL[/] Regulatory applicability matrix verification failed ({result.Errors.Count} error(s)):");
                foreach (string error in result.Errors)
                {
                    AnsiConsole.MarkupLine($"  - {Markup.Escape(error)}");
                }
            }

            return result.Verified ? 0 : 1;
        });
    }

    /// <summary>Configures <c>cadence gxp compliance verify-asvs</c> (<c>PLAT-NFR-701</c>, <c>CORE-NFR-702</c>).</summary>
    public static void ConfigureVerifyAsvs(Command command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var matrixOption = new Option<string?>("--matrix")
        {
            Description = "Optional path to asvs-control-matrix.json (defaults to docs/compliance/asvs-control-matrix.json).",
        };
        var jsonOption = new Option<bool>("--json")
        {
            Description = "Emit machine-readable JSON output.",
        };

        command.Options.Add(matrixOption);
        command.Options.Add(jsonOption);

        command.SetAction(parseResult =>
        {
            string? matrixPath = parseResult.GetValue(matrixOption);
            bool asJson = parseResult.GetValue(jsonOption);
            string repoRoot = QualityGateOrchestrator.FindRepoRoot();

            AsvsMatrixVerificationResult result = CliAsvsMatrixVerifier.Verify(repoRoot, matrixPath);

            if (asJson)
            {
                Console.WriteLine(JsonSerializer.Serialize(
                    result,
                    CliAsvsJsonContext.Default.AsvsMatrixVerificationResult));
            }
            else if (result.Verified)
            {
                AnsiConsole.MarkupLine(
                    $"[green]PASS[/] OWASP ASVS 5.0.0 control matrix verified: {result.ChaptersChecked} chapters, {result.ControlsChecked} controls, {result.ExclusionsChecked} exclusions ({Markup.Escape(result.MatrixPath)}).");
            }
            else
            {
                AnsiConsole.MarkupLine(
                    $"[red]FAIL[/] OWASP ASVS 5.0.0 control matrix verification failed ({result.Errors.Count} error(s)):");
                foreach (string error in result.Errors)
                {
                    AnsiConsole.MarkupLine($"  - {Markup.Escape(error)}");
                }
            }

            return result.Verified ? 0 : 1;
        });
    }
}
