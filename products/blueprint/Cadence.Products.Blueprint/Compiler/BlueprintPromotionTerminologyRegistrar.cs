using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Knowledge;
using Cadence.Products.Blueprint.Contracts;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Blueprint.Compiler;

/// <summary>
/// Registers Blueprint-staged <c>CodeSystem</c> and <c>CodeSystemVersion</c> descriptors in Core Kernel through
/// authoritative <see cref="RegisterCodeSystem"/> and <see cref="ImportCodeSystemVersion"/> commands during promotion,
/// verifying idempotency and detecting conflicting terminology definitions fail-closed.
/// </summary>
internal static class BlueprintPromotionTerminologyRegistrar
{
    /// <summary>Deserializes persisted <c>StagedTerminologyJson</c> descriptors from a compilation artifact.</summary>
    public static IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> DeserializeStagedTerminology(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        BlueprintStagedCodeSystemVersionDescriptor[]? descriptors;
        try
        {
            descriptors = JsonSerializer.Deserialize<BlueprintStagedCodeSystemVersionDescriptor[]>(json);
        }
        catch (JsonException ex)
        {
            throw CreateIntegrityMismatch(
                $"Persisted staged terminology JSON is malformed and failed integrity verification: {ex.Message}");
        }

        if (descriptors is null || descriptors.Length == 0)
        {
            return [];
        }

        foreach (BlueprintStagedCodeSystemVersionDescriptor? descriptor in descriptors)
        {
            if (descriptor is null || descriptor.CodeSystemVersionId == Guid.Empty || descriptor.CodeSystemId == Guid.Empty)
            {
                throw CreateIntegrityMismatch(
                    "Persisted staged terminology JSON contains a null or empty-identifier descriptor.");
            }
        }

        return [.. descriptors.OrderBy(static d => d.CodeSystemVersionId)];
    }

    /// <summary>
    /// Ensures every staged code system and code-system version passes SHA-256 content-address integrity verification
    /// and is registered in Core Kernel for <paramref name="tenant"/>.
    /// Returns the deterministically ordered list of registered or verified <see cref="CodeSystemVersionId"/> GUIDs.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> RegisterAsync(
        TenantId tenant,
        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> stagedVersions,
        DateOnly compiledOnUtc,
        string promotionIdempotencyKey,
        string reasonForChange,
        IKernelCommandSender kernelCommands,
        IConceptRegistry? conceptRegistry,
        Func<KernelError?, BlueprintPromotionException> mapKernelError,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stagedVersions);
        ArgumentNullException.ThrowIfNull(kernelCommands);
        ArgumentNullException.ThrowIfNull(mapKernelError);

        if (stagedVersions.Count == 0)
        {
            return [];
        }

        // Verify every staged descriptor's entries, SHA-256 digest, version label suffix, deterministic version ID,
        // release date bound, and licence class BEFORE dispatching any Core Kernel write command (CAD-3348).
        VerifyStagedDescriptors(tenant, stagedVersions, compiledOnUtc);

        if (conceptRegistry is null)
        {
            throw new BlueprintPromotionException(
                "BLUEPRINT.TERMINOLOGY_UNAVAILABLE",
                StatusCodes.Status503ServiceUnavailable,
                "Core Kernel Concept Registry (IConceptRegistry) is not available in this host to verify and register staged terminology.");
        }

        var resolvedCodeSystemIds = new Dictionary<string, CodeSystemId>(StringComparer.Ordinal);
        var distinctSystems = stagedVersions
            .GroupBy(static v => v.SystemUri, StringComparer.Ordinal)
            .OrderBy(static g => g.Key, StringComparer.Ordinal);

        foreach (IGrouping<string, BlueprintStagedCodeSystemVersionDescriptor> group in distinctSystems)
        {
            BlueprintStagedCodeSystemVersionDescriptor first = group.First();
            LicenseClass licence = ParseLicence(first.License);
            if (group.Any(v => ParseLicence(v.License) != licence))
            {
                throw CreateConflict(
                    $"Staged terminology for code system '{first.SystemUri}' contains conflicting licence classifications.");
            }

            CodeSystemId targetCodeSystemId = CodeSystemId.FromGuid(first.CodeSystemId);
            CodeSystemView? existingSystem = await conceptRegistry
                .FindCodeSystemAsync(tenant, first.SystemUri, cancellationToken)
                .ConfigureAwait(false);
            if (existingSystem is not null)
            {
                if (existingSystem.License != licence)
                {
                    throw CreateConflict(
                        $"Registered code system '{first.SystemUri}' has licence '{existingSystem.License}', conflicting with staged licence '{licence}'.");
                }

                resolvedCodeSystemIds[first.SystemUri] = existingSystem.Id;
                continue;
            }

            CommandResult<CodeSystemId> registered = await kernelCommands.SendAsync(
                new RegisterCodeSystem(
                    tenant,
                    targetCodeSystemId,
                    first.SystemUri,
                    string.IsNullOrWhiteSpace(first.SystemName) ? "Protocol Imported Codelists" : first.SystemName.Trim(),
                    string.IsNullOrWhiteSpace(first.Publisher) ? "Cadence Blueprint Compiler" : first.Publisher.Trim(),
                    licence,
                    DeriveSubIdempotencyKey(promotionIdempotencyKey, "codesystem", targetCodeSystemId.Value),
                    reasonForChange),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (registered.IsSuccess)
            {
                resolvedCodeSystemIds[first.SystemUri] = registered.Value;
                continue;
            }

            if (string.Equals(registered.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal))
            {
                CodeSystemView? concurrentSystem = await conceptRegistry
                    .FindCodeSystemAsync(tenant, first.SystemUri, cancellationToken)
                    .ConfigureAwait(false);
                if (concurrentSystem is not null && concurrentSystem.License == licence)
                {
                    resolvedCodeSystemIds[first.SystemUri] = concurrentSystem.Id;
                    continue;
                }

                throw CreateConflict(
                    $"Code system '{first.SystemUri}' already exists in Core Kernel with a conflicting identity or licence class.");
            }

            throw mapKernelError(registered.Error);
        }

        var registeredVersionIds = new List<Guid>(stagedVersions.Count);
        foreach (BlueprintStagedCodeSystemVersionDescriptor staged in stagedVersions.OrderBy(static v => v.CodeSystemVersionId))
        {
            LicenseClass licence = ParseLicence(staged.License);
            CodeSystemVersionId versionId = CodeSystemVersionId.FromGuid(staged.CodeSystemVersionId);
            CodeSystemId codeSystemId = resolvedCodeSystemIds[staged.SystemUri];

            if (await TryVerifyExistingVersionAsync(tenant, staged, versionId, licence, conceptRegistry, cancellationToken).ConfigureAwait(false))
            {
                registeredVersionIds.Add(versionId.Value);
                continue;
            }

            var package = new TerminologyPackage(
                staged.Package.Sha256,
                staged.Package.FileName,
                staged.Package.SourceUri,
                staged.Package.ByteLength,
                staged.Package.Format);
            CodeSystemEntryData[] entries = ToKernelEntries(staged.Entries);

            CommandResult<CodeSystemVersionId> imported = await kernelCommands.SendAsync(
                new ImportCodeSystemVersion(
                    tenant,
                    versionId,
                    codeSystemId,
                    staged.VersionLabel,
                    staged.ReleasedOn,
                    package,
                    entries,
                    DeriveSubIdempotencyKey(promotionIdempotencyKey, "codesystem-version", versionId.Value),
                    reasonForChange),
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (imported.IsSuccess)
            {
                registeredVersionIds.Add(imported.Value.Value);
                continue;
            }

            if (string.Equals(imported.Error?.Code, KernelErrors.AlreadyExists.Code, StringComparison.Ordinal))
            {
                if (await TryVerifyExistingVersionAsync(tenant, staged, versionId, licence, conceptRegistry, cancellationToken).ConfigureAwait(false))
                {
                    registeredVersionIds.Add(versionId.Value);
                    continue;
                }

                throw CreateConflict(
                    $"Code-system version '{versionId}' ('{staged.SystemUri}' version '{staged.VersionLabel}') already exists in Core Kernel with a conflicting definition.");
            }

            throw mapKernelError(imported.Error);
        }

        return registeredVersionIds;
    }

    internal static void VerifyStagedDescriptors(
        TenantId tenant,
        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> stagedVersions,
        DateOnly compiledOnUtc)
    {
        foreach (BlueprintStagedCodeSystemVersionDescriptor staged in stagedVersions)
        {
            if (staged is null
                || staged.CodeSystemVersionId == Guid.Empty
                || staged.CodeSystemId == Guid.Empty
                || string.IsNullOrWhiteSpace(staged.SystemUri)
                || string.IsNullOrWhiteSpace(staged.VersionLabel)
                || staged.Package is null
                || string.IsNullOrWhiteSpace(staged.Package.Sha256)
                || staged.Entries is null
                || staged.Entries.Count == 0)
            {
                throw CreateIntegrityMismatch(
                    "Staged terminology descriptor is missing required identity, package, or entry fields.");
            }

            if (!string.Equals(staged.SystemUri, BlueprintTerminologyResolutionSession.SponsorCodelistSystemUri, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' system URI '{staged.SystemUri}' does not match required sponsor-local URI '{BlueprintTerminologyResolutionSession.SponsorCodelistSystemUri}'.");
            }

            LicenseClass licence = ParseLicence(staged.License);
            if (licence != LicenseClass.Open)
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' licence '{licence}' does not match required sponsor-local licence '{LicenseClass.Open}'.");
            }

            if (!string.Equals(staged.SystemName, BlueprintTerminologyResolutionSession.DefaultSystemName, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' system name '{staged.SystemName}' does not match required '{BlueprintTerminologyResolutionSession.DefaultSystemName}'.");
            }

            if (!string.Equals(staged.Publisher, BlueprintTerminologyResolutionSession.DefaultPublisher, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' publisher '{staged.Publisher}' does not match required '{BlueprintTerminologyResolutionSession.DefaultPublisher}'.");
            }

            if (!string.Equals(staged.Package.SourceUri, staged.SystemUri, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' package source URI '{staged.Package.SourceUri}' does not match system URI '{staged.SystemUri}'.");
            }

            if (!string.Equals(staged.Package.Format, BlueprintTerminologyResolutionSession.CodelistPackageFormat, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' package format '{staged.Package.Format}' does not match required '{BlueprintTerminologyResolutionSession.CodelistPackageFormat}'.");
            }

            if (staged.ReleasedOn > compiledOnUtc)
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' release date '{staged.ReleasedOn:yyyy-MM-dd}' cannot be after build compilation date '{compiledOnUtc:yyyy-MM-dd}'.");
            }

            if (staged.Entries.Any(static e => e is null || string.IsNullOrWhiteSpace(e.Code)))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' contains a null or empty-code entry.");
            }

            CodeSystemEntryData[] entries = ToKernelEntries(staged.Entries);
            byte[] recomputedBytes = BlueprintTerminologyResolutionSession.SerializeTerminologyEntries(entries);
            string recomputedDigest = Convert.ToHexStringLower(SHA256.HashData(recomputedBytes));

            if (!string.Equals(recomputedDigest, staged.Package.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' ('{staged.SystemUri}' version '{staged.VersionLabel}') SHA-256 digest mismatch: recomputed '{recomputedDigest}' does not match recorded '{staged.Package.Sha256}'.");
            }

            if (staged.Package.ByteLength != recomputedBytes.LongLength)
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' byte length mismatch: recomputed {recomputedBytes.LongLength} does not match recorded {staged.Package.ByteLength}.");
            }

            string expectedSuffix = $"-{recomputedDigest[..BlueprintTerminologyResolutionSession.DigestPrefixLength]}";
            if (!staged.VersionLabel.EndsWith(expectedSuffix, StringComparison.Ordinal)
                || staged.VersionLabel.Length <= expectedSuffix.Length)
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' version label '{staged.VersionLabel}' does not end with expected content digest prefix '{expectedSuffix}'.");
            }

            string expectedFileName = $"{staged.VersionLabel[..^expectedSuffix.Length]}.json";
            if (!string.Equals(staged.Package.FileName, expectedFileName, StringComparison.Ordinal))
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' package file name '{staged.Package.FileName}' does not match expected '{expectedFileName}'.");
            }

            Guid expectedVersionId = BlueprintTerminologyResolutionSession.DeriveDeterministicGuid(
                tenant.Value,
                "import-codesystem-version",
                $"{staged.SystemUri}:{staged.VersionLabel}");
            if (staged.CodeSystemVersionId != expectedVersionId)
            {
                throw CreateIntegrityMismatch(
                    $"Staged terminology descriptor '{staged.CodeSystemVersionId:D}' does not match deterministic CodeSystemVersionId '{expectedVersionId:D}' for tenant '{tenant.Value:D}', system '{staged.SystemUri}', version '{staged.VersionLabel}'.");
            }
        }
    }

    private static CodeSystemEntryData[] ToKernelEntries(IReadOnlyList<BlueprintStagedTerminologyEntryDescriptor> entries) =>
        [.. entries.Select(static e => new CodeSystemEntryData(
            e.Code,
            e.Display,
            e.GroupCode,
            e.SubmissionValue,
            e.Definition,
            e.Synonyms))];

    private static async Task<bool> TryVerifyExistingVersionAsync(
        TenantId tenant,
        BlueprintStagedCodeSystemVersionDescriptor staged,
        CodeSystemVersionId versionId,
        LicenseClass licence,
        IConceptRegistry conceptRegistry,
        CancellationToken cancellationToken)
    {
        CodeSystemVersionView? existing = await conceptRegistry
            .GetCodeSystemVersionAsync(tenant, versionId, cancellationToken)
            .ConfigureAwait(false);
        if (existing is null)
        {
            CodeSystemVersionView? existingByKey = await conceptRegistry
                .FindCodeSystemVersionAsync(tenant, staged.SystemUri, staged.VersionLabel, cancellationToken)
                .ConfigureAwait(false);
            if (existingByKey is null)
            {
                return false;
            }

            if (existingByKey.Id != versionId)
            {
                throw CreateConflict(
                    $"Code-system '{staged.SystemUri}' version '{staged.VersionLabel}' is already registered under different id '{existingByKey.Id}' (expected '{versionId}').");
            }

            // Concurrent promotion registered the same deterministic versionId between the ID and key lookups.
            existing = existingByKey;
        }

        if (BlueprintTerminologyResolutionSession.MatchesPinnedVersion(
            existing,
            staged.SystemUri,
            staged.VersionLabel,
            licence,
            staged.Package.Sha256,
            staged.Entries.Count))
        {
            return true;
        }

        throw CreateConflict(
            $"Existing registered code-system version '{versionId}' conflicts with staged terminology '{staged.SystemUri}' version '{staged.VersionLabel}' (expected SHA-256 '{staged.Package.Sha256}', found '{existing.PackageSha256}').");
    }

    private static LicenseClass ParseLicence(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || !Enum.TryParse(value.Trim(), ignoreCase: true, out LicenseClass parsed)
            || !Enum.IsDefined(parsed))
        {
            throw CreateIntegrityMismatch(
                $"Staged terminology descriptor contains an unrecognized licence class '{value ?? "(null)"}'.");
        }

        return parsed;
    }

    private static BlueprintPromotionException CreateIntegrityMismatch(string detail) =>
        new("BLUEPRINT.ARTIFACT_INTEGRITY_MISMATCH", StatusCodes.Status422UnprocessableEntity, detail);

    private static BlueprintPromotionException CreateConflict(string detail) =>
        new("BLUEPRINT.TERMINOLOGY_CONFLICT", StatusCodes.Status409Conflict, detail);

    private static string DeriveSubIdempotencyKey(string rootKey, string scope, Guid resourceId)
    {
        string raw = $"{rootKey}:{scope}:{resourceId:N}";
        if (raw.Length <= 128)
        {
            return raw;
        }

        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));
        return $"bp-{scope}-{hash[..32]}";
    }
}
