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

        BlueprintStagedCodeSystemVersionDescriptor[]? descriptors =
            JsonSerializer.Deserialize<BlueprintStagedCodeSystemVersionDescriptor[]>(json);
        if (descriptors is null || descriptors.Length == 0)
        {
            return [];
        }

        return [.. descriptors
            .Where(static d => d is not null && d.CodeSystemVersionId != Guid.Empty && d.CodeSystemId != Guid.Empty)
            .OrderBy(static d => d.CodeSystemVersionId)];
    }

    /// <summary>
    /// Ensures every staged code system and code-system version is registered in Core Kernel for <paramref name="tenant"/>.
    /// Returns the deterministically ordered list of registered or verified <see cref="CodeSystemVersionId"/> GUIDs.
    /// </summary>
    public static async Task<IReadOnlyList<Guid>> RegisterAsync(
        TenantId tenant,
        IReadOnlyList<BlueprintStagedCodeSystemVersionDescriptor> stagedVersions,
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
            if (conceptRegistry is not null)
            {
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
                CodeSystemView? existingSystem = conceptRegistry is not null
                    ? await conceptRegistry.FindCodeSystemAsync(tenant, first.SystemUri, cancellationToken).ConfigureAwait(false)
                    : null;
                if (existingSystem is not null && existingSystem.License == licence)
                {
                    resolvedCodeSystemIds[first.SystemUri] = existingSystem.Id;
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

            if (conceptRegistry is not null
                && await TryVerifyExistingVersionAsync(tenant, staged, versionId, licence, conceptRegistry, cancellationToken).ConfigureAwait(false))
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
            CodeSystemEntryData[] entries = [.. staged.Entries.Select(static e => new CodeSystemEntryData(
                e.Code,
                e.Display,
                e.GroupCode,
                e.SubmissionValue,
                e.Definition,
                e.Synonyms))];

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
                if (conceptRegistry is not null
                    && await TryVerifyExistingVersionAsync(tenant, staged, versionId, licence, conceptRegistry, cancellationToken).ConfigureAwait(false))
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

    private static async Task<bool> TryVerifyExistingVersionAsync(
        TenantId tenant,
        BlueprintStagedCodeSystemVersionDescriptor staged,
        CodeSystemVersionId versionId,
        LicenseClass licence,
        IConceptRegistry conceptRegistry,
        CancellationToken cancellationToken)
    {
        CodeSystemVersionView? existingById = await conceptRegistry
            .GetCodeSystemVersionAsync(tenant, versionId, cancellationToken)
            .ConfigureAwait(false);
        if (existingById is not null)
        {
            if (BlueprintTerminologyResolutionSession.MatchesPinnedVersion(
                existingById,
                staged.SystemUri,
                staged.VersionLabel,
                licence,
                staged.Package.Sha256,
                staged.Entries.Count))
            {
                return true;
            }

            throw CreateConflict(
                $"Existing registered code-system version '{versionId}' conflicts with staged terminology '{staged.SystemUri}' version '{staged.VersionLabel}' (expected SHA-256 '{staged.Package.Sha256}', found '{existingById.PackageSha256}').");
        }

        CodeSystemVersionView? existingByKey = await conceptRegistry
            .FindCodeSystemVersionAsync(tenant, staged.SystemUri, staged.VersionLabel, cancellationToken)
            .ConfigureAwait(false);
        if (existingByKey is not null)
        {
            throw CreateConflict(
                $"Code-system '{staged.SystemUri}' version '{staged.VersionLabel}' is already registered under different id '{existingByKey.Id}' (expected '{versionId}').");
        }

        return false;
    }

    private static LicenseClass ParseLicence(string? value) =>
        Enum.TryParse(value, ignoreCase: true, out LicenseClass parsed)
            ? parsed
            : LicenseClass.Open;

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
