using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Application.Authorization;
using Cadence.Kernel.Application.Knowledge.Terminology;
using Cadence.Kernel.Authorization;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Kernel.Modules;
using Cadence.Kernel.References;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Cadence.Kernel.Api;

/// <summary>
/// Audited CDISC Controlled Terminology package import and lookup endpoints (<c>CORE-FEAT-719</c>, <c>CAD-3356</c>).
/// Every import runs through <see cref="TerminologyPackageLoader"/> and <see cref="IKernelCommandSender"/> in a single
/// audited transaction under the <c>code_system.import_version</c> capability.
/// </summary>
public static class KernelTerminologyEndpoints
{
    /// <summary>Maximum accepted multipart payload size (32 MiB) for CDISC CT package uploads.</summary>
    public const long MaxTerminologyPayloadBytes = 32L * 1024L * 1024L;

    private static readonly FormOptions MultipartLimits = new()
    {
        MultipartBodyLengthLimit = MaxTerminologyPayloadBytes,
        ValueLengthLimit = 64 * 1024,
    };

    /// <summary>Maps tenant-scoped CDISC Controlled Terminology import and discovery routes.</summary>
    public static RouteGroupBuilder MapKernelTerminology(this RouteGroupBuilder kernel)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        var group = kernel.MapGroup("/terminology").AddEndpointFilter<KernelTenantFilter>();

        group.MapGet("/formats", ListAdmittedFormats)
            .WithName("KernelListAdmittedTerminologyFormats")
            .WithSummary("Lists the terminology package file formats admitted by Cadence Core (CORE-FEAT-719).")
            .Produces<IReadOnlyList<KernelAdmittedTerminologyFormatResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/cdisc-ct/packages/{package}/versions/{version}", GetCdiscCtPackageVersionAsync)
            .WithName("KernelGetCdiscCtPackageVersion")
            .WithSummary("Reads one pinned CDISC Controlled Terminology package version in the caller's tenant.")
            .Produces<KernelCdiscCtPackageVersionResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/cdisc-ct/packages", ImportCdiscCtPackageAsync)
            .WithName("KernelImportCdiscCtPackage")
            .WithSummary("Loads a CDISC Controlled Terminology package into the caller's tenant through TerminologyPackageLoader in one audited transaction (code_system.import_version; requires file, package, version, and expected_sha256).")
            .WithDescription("Accepts multipart/form-data with required 'file', 'package', 'version', and 'expected_sha256' fields (plus X-Change-Reason), validates the uploaded file against expected_sha256, and commits code-system registration (when absent) and version import in one audited transaction.")
            .Accepts<KernelImportCdiscCtPackageRequest>("multipart/form-data")
            .WithMetadata(new TerminologyImportRequestSizeLimitMetadata(MaxTerminologyPayloadBytes))
            .Produces<KernelCdiscCtPackageImportResponse>(StatusCodes.Status200OK)
            .Produces<KernelCdiscCtPackageImportResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesKernelErrors(
            [
                .. KernelErrors.CommandPipeline,
                KernelErrors.AlreadyExists,
                IdentityErrors.TenantUnknown,
                KnowledgeErrors.CodeSystemUnknown,
                KnowledgeErrors.CodeSystemUriInvalid,
                KnowledgeErrors.LicenseMismatch,
                KnowledgeErrors.VersionRequired,
                KnowledgeErrors.PackageInvalid,
                KnowledgeErrors.PackageChecksumMismatch,
                KnowledgeErrors.EntriesInvalid,
                KnowledgeErrors.DuplicateEntry,
            ]);

        return kernel;
    }

    internal static Ok<IReadOnlyList<KernelAdmittedTerminologyFormatResponse>> ListAdmittedFormats() =>
        TypedResults.Ok<IReadOnlyList<KernelAdmittedTerminologyFormatResponse>>(
            [.. TerminologyAdmittedFormats.All.Select(KernelAdmittedTerminologyFormatResponse.From)]);

    internal static async Task<Results<Ok<KernelCdiscCtPackageVersionResponse>, ProblemHttpResult>> GetCdiscCtPackageVersionAsync(
        string package,
        string version,
        HttpContext context,
        IConceptRegistry concepts,
        CancellationToken cancellationToken)
    {
        if (!TryResolveCdiscCtUri(package, out var normalizedPackage, out var codeSystemUri))
        {
            return KernelProblems.BadRequest(
                "Invalid CDISC CT package",
                $"'{package}' is not a valid CDISC CT package identifier (expected lowercase package type ending in 'ct', such as 'sdtmct').");
        }

        if (string.IsNullOrWhiteSpace(version))
        {
            return KernelErrorEndpoints.Problem(KnowledgeErrors.VersionRequired);
        }

        var tenant = KernelRequestTenant.Get(context);
        var found = await concepts.FindCodeSystemVersionAsync(tenant, codeSystemUri, version.Trim(), cancellationToken).ConfigureAwait(false);
        if (found is null)
        {
            return TypedResults.Problem(
                title: "Not found",
                detail: $"CDISC CT package '{normalizedPackage}' version '{version.Trim()}' is not registered in your tenant.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return TypedResults.Ok(new KernelCdiscCtPackageVersionResponse(
            normalizedPackage,
            found.CodeSystemUri,
            found.CodeSystemId.Value,
            found.Id.Value,
            found.Version,
            found.ReleasedOn,
            found.License.ToString(),
            found.PackageSha256,
            found.EntryCount));
    }

    internal static async Task<Results<Created<KernelCdiscCtPackageImportResponse>, Ok<KernelCdiscCtPackageImportResponse>, ProblemHttpResult>> ImportCdiscCtPackageAsync(
        HttpContext context,
        IConceptRegistry concepts,
        IKernelCommandSender sender,
        IAuthorizationProbe authorizationProbe,
        IKernelChangeReason changeReason,
        CancellationToken cancellationToken)
    {
        if (context.Request.ContentLength is > MaxTerminologyPayloadBytes)
        {
            return PayloadTooLargeProblem();
        }

        var reason = (changeReason.Read(context) ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(reason))
        {
            return KernelErrorEndpoints.Problem(KernelErrors.ReasonForChangeRequired);
        }

        if (!context.Request.HasFormContentType)
        {
            return KernelProblems.BadRequest(
                "Unsupported content type",
                "CDISC CT package uploads require multipart/form-data with 'file', 'package', 'version', and 'expected_sha256' fields.");
        }

        IFormCollection form;
        try
        {
            var formFeature = new FormFeature(context.Request, MultipartLimits);
            form = await formFeature.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (InvalidDataException ex)
        {
            return ex.Message.Contains("length limit", StringComparison.OrdinalIgnoreCase)
                ? PayloadTooLargeProblem()
                : KernelProblems.BadRequest("Invalid multipart payload", ex.Message);
        }

        var rawPackage = form["package"].ToString().Trim();
        if (!TryResolveCdiscCtUri(rawPackage, out var package, out var codeSystemUri))
        {
            return KernelProblems.BadRequest(
                "Invalid CDISC CT package",
                $"'{rawPackage}' is not a valid CDISC CT package identifier (expected lowercase package type ending in 'ct', such as 'sdtmct').");
        }

        var version = form["version"].ToString().Trim();
        if (string.IsNullOrWhiteSpace(version) || version.Length > 64)
        {
            return KernelErrorEndpoints.Problem(KnowledgeErrors.VersionRequired.WithMessage(
                "A code-system version label (1-64 characters, for example '2024-09-27') is required."));
        }

        if (!TryResolveReleasedOn(form["released_on"].ToString().Trim(), version, out var releasedOn))
        {
            return KernelProblems.BadRequest(
                "Invalid release date",
                "Specify 'released_on' in ISO format (yyyy-MM-dd), or use an ISO release date as 'version'.");
        }

        var rawFormat = form["format"].ToString().Trim();
        var format = string.IsNullOrEmpty(rawFormat) ? TerminologyAdmittedFormats.NciEvsTsv : rawFormat;
        if (!TerminologyAdmittedFormats.IsAdmittedForCdiscCt(format))
        {
            var admitted = string.Join(", ", TerminologyAdmittedFormats.CdiscCt.Select(static f => f.Format));
            return KernelErrorEndpoints.Problem(KnowledgeErrors.PackageInvalid.WithMessage(
                $"Format '{format}' is not admitted for CDISC CT imports. Admitted format(s): {admitted}."));
        }

        var expectedSha256 = form["expected_sha256"].ToString().Trim();
        if (string.IsNullOrWhiteSpace(expectedSha256))
        {
            return KernelProblems.BadRequest(
                "Expected SHA-256 required",
                "Specify the expected SHA-256 hex digest of the uploaded terminology file in the 'expected_sha256' form field.");
        }

        var uploadedFile = form.Files.GetFile("file");
        if (uploadedFile is null || uploadedFile.Length == 0)
        {
            return KernelProblems.BadRequest("Terminology file required", "Attach a non-empty CDISC CT TSV file in the 'file' form field.");
        }

        if (uploadedFile.Length > MaxTerminologyPayloadBytes)
        {
            return PayloadTooLargeProblem();
        }

        var tenant = KernelRequestTenant.Get(context);
        var existingSystem = await concepts.FindCodeSystemAsync(tenant, codeSystemUri, cancellationToken).ConfigureAwait(false);
        var authTarget = existingSystem is not null ? NodeRef.For(existingSystem.Id) : NodeRef.For(tenant);
        var importCapability = new Capability("code_system.import_version", VerbClass.Execute);
        var preAuth = await authorizationProbe.CanIAsync(tenant, importCapability, authTarget, cancellationToken).ConfigureAwait(false);
        if (!preAuth.Permitted)
        {
            return KernelErrorEndpoints.Problem(
                string.IsNullOrWhiteSpace(preAuth.Reason)
                    ? KernelErrors.AuthorizationDenied
                    : KernelErrors.AuthorizationDenied.WithMessage(preAuth.Reason));
        }

        byte[] content;
        using (var buffer = new MemoryStream((int)Math.Min(uploadedFile.Length, MaxTerminologyPayloadBytes)))
        {
            await uploadedFile.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
            content = buffer.ToArray();
        }

        var actualSha256 = Convert.ToHexStringLower(SHA256.HashData(content));

        var rawFileName = form["file_name"].ToString().Trim();
        string fileName;
        if (!string.IsNullOrEmpty(rawFileName))
        {
            fileName = Path.GetFileName(rawFileName);
        }
        else if (!string.IsNullOrWhiteSpace(uploadedFile.FileName))
        {
            fileName = Path.GetFileName(uploadedFile.FileName.Trim());
        }
        else
        {
            fileName = $"{package}-{version}.tsv";
        }
        if (fileName.Length > 255)
        {
            fileName = fileName[..255];
        }

        var rawSourceUri = form["source_uri"].ToString().Trim();
        var baseSourceUri = string.IsNullOrEmpty(rawSourceUri) ? codeSystemUri : rawSourceUri;
        var sourceUri = EnsurePackageProvenanceUri(baseSourceUri, package);

        var rawWorkbookSha = form["source_workbook_sha256"].ToString().Trim();
        var sourceWorkbookSha256 = string.IsNullOrEmpty(rawWorkbookSha) ? null : rawWorkbookSha.ToLowerInvariant();

        var codeSystemId = existingSystem?.Id ?? CodeSystemId.FromGuid(DeriveGuid(tenant, "code-system", codeSystemUri));
        var versionId = CodeSystemVersionId.FromGuid(DeriveGuid(tenant, "code-system-version", $"{codeSystemId}:{version}:{actualSha256}"));
        var autoRegister = new CodeSystemRegistration(
            codeSystemUri,
            $"CDISC {package.ToUpperInvariant()} Controlled Terminology",
            "CDISC",
            LicenseClass.Open);

        var release = new TerminologyRelease(
            tenant,
            codeSystemId,
            versionId,
            version,
            releasedOn,
            fileName,
            sourceUri,
            expectedSha256,
            reason,
            sourceWorkbookSha256,
            autoRegister);

        var loader = new TerminologyPackageLoader(sender);
        var result = await loader.LoadAsync(release, content, new CdiscControlledTerminologyParser(package), cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            var loaded = await concepts.GetCodeSystemVersionAsync(tenant, result.Value, cancellationToken).ConfigureAwait(false);
            var response = new KernelCdiscCtPackageImportResponse(
                package,
                codeSystemUri,
                codeSystemId.Value,
                result.Value.Value,
                version,
                releasedOn,
                fileName,
                TerminologyAdmittedFormats.NciEvsTsv,
                actualSha256,
                sourceWorkbookSha256,
                sourceUri,
                content.LongLength,
                loaded?.EntryCount ?? 0,
                result.Replayed);

            if (result.Replayed)
            {
                return TypedResults.Ok(response);
            }

            var location = $"{KernelApiEndpointRouteBuilderExtensions.RoutePrefix}/terminology/cdisc-ct/packages/{Uri.EscapeDataString(package)}/versions/{Uri.EscapeDataString(version)}";
            return TypedResults.Created(location, response);
        }

        if (string.Equals(result.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal)
            || string.Equals(result.Error?.Code, KernelErrors.IdempotencyConflict.Code, StringComparison.Ordinal))
        {
            var existingVersion = await concepts.FindCodeSystemVersionAsync(tenant, codeSystemUri, version, cancellationToken).ConfigureAwait(false);
            if (existingVersion is not null)
            {
                if (string.Equals(existingVersion.PackageSha256, actualSha256, StringComparison.OrdinalIgnoreCase))
                {
                    return TypedResults.Ok(new KernelCdiscCtPackageImportResponse(
                        package,
                        existingVersion.CodeSystemUri,
                        existingVersion.CodeSystemId.Value,
                        existingVersion.Id.Value,
                        existingVersion.Version,
                        existingVersion.ReleasedOn,
                        fileName,
                        TerminologyAdmittedFormats.NciEvsTsv,
                        existingVersion.PackageSha256,
                        sourceWorkbookSha256,
                        sourceUri,
                        content.LongLength,
                        existingVersion.EntryCount,
                        Replayed: true));
                }

                return KernelErrorEndpoints.Problem(KernelErrors.AlreadyExists.WithMessage(
                    $"CDISC CT package '{package}' version '{version}' already exists with SHA-256 {existingVersion.PackageSha256} and cannot be replaced with different content ({actualSha256})."));
            }
        }

        return KernelErrorEndpoints.Problem(result.Error!);
    }

    private static bool TryResolveCdiscCtUri(string rawPackage, out string normalizedPackage, out string codeSystemUri)
    {
        normalizedPackage = rawPackage.Trim().ToLowerInvariant();
        try
        {
            codeSystemUri = KnownCodeSystems.CdiscCt(normalizedPackage);
            return true;
        }
        catch (ArgumentException)
        {
            codeSystemUri = string.Empty;
            return false;
        }
    }

    private static bool TryResolveReleasedOn(string rawReleasedOn, string version, out DateOnly releasedOn)
    {
        if (!string.IsNullOrEmpty(rawReleasedOn))
        {
            return DateOnly.TryParseExact(rawReleasedOn, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out releasedOn);
        }

        return DateOnly.TryParseExact(version, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out releasedOn);
    }

    private static string EnsurePackageProvenanceUri(string baseSourceUri, string package)
    {
        if (baseSourceUri.Contains(package, StringComparison.OrdinalIgnoreCase))
        {
            return baseSourceUri;
        }

        var separator = baseSourceUri.Contains('#', StringComparison.Ordinal) ? "&" : "#";
        return $"{baseSourceUri}{separator}package={package}";
    }

    private static Guid DeriveGuid(TenantId tenant, string kind, string key)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes($"cadence:terminology:{tenant.Value:D}:{kind}:{key}"), hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16]);
    }

    private static ProblemHttpResult PayloadTooLargeProblem() =>
        TypedResults.Problem(
            title: "Payload too large",
            detail: $"Terminology package uploads may not exceed {MaxTerminologyPayloadBytes} bytes.",
            statusCode: StatusCodes.Status413PayloadTooLarge);

    private sealed class TerminologyImportRequestSizeLimitMetadata(long maxRequestBodySize) : IRequestSizeLimitMetadata
    {
        public long? MaxRequestBodySize => maxRequestBodySize;
    }
}

/// <summary>Multipart form-data request contract for importing a CDISC Controlled Terminology package (<c>CORE-FEAT-719</c>).</summary>
/// <param name="File">Non-empty CDISC CT TSV file uploaded in the <c>file</c> multipart form field.</param>
/// <param name="Package">CDISC CT package identifier (for example <c>sdtmct</c>, <c>cdashct</c>, <c>adamct</c>).</param>
/// <param name="Version">Release version label (1-64 characters, for example <c>2024-09-27</c>).</param>
/// <param name="ExpectedSha256">Required expected SHA-256 hexadecimal digest of the uploaded TSV file.</param>
/// <param name="ReleasedOn">Optional ISO release date (<c>yyyy-MM-dd</c>); defaults to <paramref name="Version"/> when it is an ISO date.</param>
/// <param name="Format">Optional admitted terminology format identifier (defaults to <c>nci-evs-tsv</c>).</param>
/// <param name="SourceWorkbookSha256">Optional 64-character hex SHA-256 digest of the source CDISC CT Excel workbook.</param>
/// <param name="SourceUri">Optional provenance URI for the terminology package.</param>
/// <param name="FileName">Optional override for the recorded source file name.</param>
public sealed record KernelImportCdiscCtPackageRequest(
    IFormFile File,
    string Package,
    string Version,
    string ExpectedSha256,
    string? ReleasedOn = null,
    string? Format = null,
    string? SourceWorkbookSha256 = null,
    string? SourceUri = null,
    string? FileName = null);

/// <summary>Response DTO describing an admitted terminology package format (<c>CORE-FEAT-719</c>).</summary>
public sealed record KernelAdmittedTerminologyFormatResponse(
    string Format,
    string MediaType,
    IReadOnlyList<string> FileExtensions,
    string ApplicableSystems,
    string Description)
{
    internal static KernelAdmittedTerminologyFormatResponse From(TerminologyAdmittedFormat format) =>
        new(format.Format, format.MediaType, format.FileExtensions, format.ApplicableSystems, format.Description);
}

/// <summary>Response DTO returned when looking up a pinned CDISC CT package version in the caller's tenant.</summary>
public sealed record KernelCdiscCtPackageVersionResponse(
    string Package,
    string CodeSystemUri,
    Guid CodeSystemId,
    Guid CodeSystemVersionId,
    string Version,
    DateOnly ReleasedOn,
    string License,
    string PackageSha256,
    int EntryCount);

/// <summary>Response DTO returned after loading or idempotently replaying a CDISC CT package import.</summary>
public sealed record KernelCdiscCtPackageImportResponse(
    string Package,
    string CodeSystemUri,
    Guid CodeSystemId,
    Guid CodeSystemVersionId,
    string Version,
    DateOnly ReleasedOn,
    string FileName,
    string Format,
    string PackageSha256,
    string? SourceWorkbookSha256,
    string SourceUri,
    long ByteLength,
    int EntryCount,
    bool Replayed);
