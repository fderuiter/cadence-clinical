using System;
using System.CommandLine;

using Cadence.Cli.Services.Exports;

namespace Cadence.Cli.Commands;

/// <summary>
/// Native AOT <c>cadence gxp export</c> command group configuration (<c>CORE-NFR-710</c>):
/// DB-free offline cryptographic verification of protected clinical exports and ZIP archives.
/// </summary>
public static class GxPExportCommands
{
    public static void ConfigureVerify(Command command)
    {
        var file = new Option<string>("--file")
        {
            Description = "Path to the protected export ZIP archive or detached export payload file",
            Required = true,
        };
        var publicKey = new Option<string>("--public-key")
        {
            Description = "Path to the SubjectPublicKeyInfo ECDSA P-256 public key PEM file",
            Required = true,
        };
        var signature = new Option<string?>("--signature")
        {
            Description = "Optional Base64 ECDSA-P256-SHA256 signature override for detached single-file exports",
        };
        var metadata = new Option<string?>("--metadata")
        {
            Description = "Optional JSON metadata envelope file for detached single-file exports (omit for signed ZIP archives)",
        };
        var json = new Option<bool>("--json")
        {
            Description = "Emit structured JSON verification result to stdout",
        };

        command.Options.Add(file);
        command.Options.Add(publicKey);
        command.Options.Add(signature);
        command.Options.Add(metadata);
        command.Options.Add(json);

        command.SetAction(result => CliExportVerifier.Execute(
            result.GetValue(file)!,
            result.GetValue(publicKey)!,
            result.GetValue(signature),
            result.GetValue(metadata),
            result.GetValue(json),
            Console.Out,
            Console.Error));
    }
}
