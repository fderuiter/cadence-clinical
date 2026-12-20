using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Blueprint.Contracts;
using Cadence.Products.Blueprint.Persistence;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Products.Blueprint.Compiler;

public sealed partial class BlueprintCompilerService
{
    /// <inheritdoc />
    public async Task<BlueprintCompilationDetail?> GetCompilationAsync(
        ClinicalTenantId tenantKey,
        Guid buildId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (tenantKey.IsEmpty || buildId == Guid.Empty)
        {
            return null;
        }

        BlueprintProtocolBuild? build = await _db.ProtocolBuilds
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (build is null)
        {
            return null;
        }

        BlueprintCompilationArtifactRecord? artifact = await _db.CompilationArtifacts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantKey && a.BuildId == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (artifact is null)
        {
            return null;
        }

        return new BlueprintCompilationDetail(
            BuildId: build.Id,
            TenantKey: build.TenantId,
            StudyKey: build.StudyKey,
            ProtocolVersion: build.ProtocolVersion,
            BuildFingerprint: build.BuildFingerprint,
            ScheduleOfActivitiesCount: build.ScheduleOfActivitiesCount,
            EditCheckCount: build.EditCheckCount,
            AuditBlockHash: build.AuditBlockHash,
            CompiledAtUtc: build.CompiledAtUtc,
            CompiledFormId: build.CompiledFormId,
            CompiledFormHash: build.CompiledFormHash,
            KernelProtocolVersionId: build.KernelProtocolVersionId,
            KernelProtocolVersionNumber: build.KernelProtocolVersionNumber,
            PromotedAtUtc: build.PromotedAtUtc,
            PromotedBy: build.PromotedBy,
            PromotionSignatureTokenId: build.PromotionSignatureTokenId,
            PromotionAuditBlockHash: build.PromotionAuditBlockHash,
            CanonicalUsdmJson: artifact.CanonicalUsdmJson,
            OpenRosaXml: artifact.OpenRosaXml,
            DdfIrJson: artifact.DdfIrJson,
            OdmXml: artifact.OdmXml,
            ImportNotes: DeserializeStringList(artifact.ImportNotesJson),
            ArtifactChecksums: new BlueprintArtifactChecksums(
                build.CanonicalUsdmSha256,
                build.OpenRosaSha256,
                build.DdfIrSha256,
                build.OdmXmlSha256));
    }

    /// <inheritdoc />
    public async Task<BlueprintArtifactDownload?> GetCompilationArtifactAsync(
        ClinicalTenantId tenantKey,
        Guid buildId,
        string artifactType,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedType = NormalizeArtifactType(artifactType);
        if (tenantKey.IsEmpty || buildId == Guid.Empty)
        {
            return null;
        }

        BlueprintProtocolBuild? build = await _db.ProtocolBuilds
            .AsNoTracking()
            .FirstOrDefaultAsync(b => b.TenantId == tenantKey && b.Id == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (build is null)
        {
            return null;
        }

        BlueprintCompilationArtifactRecord? artifact = await _db.CompilationArtifacts
            .AsNoTracking()
            .FirstOrDefaultAsync(a => a.TenantId == tenantKey && a.BuildId == buildId, cancellationToken)
            .ConfigureAwait(false);
        if (artifact is null)
        {
            return null;
        }

        (string? content, string? storedSha256, string contentType, string extension) = normalizedType switch
        {
            "usdm" => (artifact.CanonicalUsdmJson, build.CanonicalUsdmSha256, "application/json; charset=utf-8", "json"),
            "openrosa" => (artifact.OpenRosaXml, build.OpenRosaSha256, "application/xml; charset=utf-8", "xml"),
            "ddf-ir" => (artifact.DdfIrJson, build.DdfIrSha256, "application/json; charset=utf-8", "json"),
            "odm" => (artifact.OdmXml, build.OdmXmlSha256, "application/xml; charset=utf-8", "xml"),
            _ => throw new ArgumentException($"Unsupported artifact type '{artifactType}'. Expected one of: usdm, openrosa, ddf-ir, odm.", nameof(artifactType)),
        };

        if (string.IsNullOrEmpty(content))
        {
            return null;
        }

        string sha256 = string.IsNullOrWhiteSpace(storedSha256)
            ? BlueprintDesignCompilationPipeline.ComputeSha256Hex(content)
            : storedSha256;
        string safeVersion = SanitizeFileNameSegment(build.ProtocolVersion);
        string fileName = $"{build.StudyKey.Value:D}-{safeVersion}-{normalizedType}.{extension}";
        return new BlueprintArtifactDownload(normalizedType, contentType, fileName, sha256, content);
    }

    private static string NormalizeArtifactType(string artifactType)
    {
        if (string.IsNullOrWhiteSpace(artifactType))
        {
            throw new ArgumentException("Artifact type is required. Expected one of: usdm, openrosa, ddf-ir, odm.", nameof(artifactType));
        }

        string normalized = artifactType.Trim().ToLowerInvariant();
        return normalized is "usdm" or "openrosa" or "ddf-ir" or "odm"
            ? normalized
            : throw new ArgumentException($"Unsupported artifact type '{artifactType}'. Expected one of: usdm, openrosa, ddf-ir, odm.", nameof(artifactType));
    }

    private static string SanitizeFileNameSegment(string value)
    {
        char[] chars = [.. value.Trim().Select(static c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_')];
        return chars.Length == 0 ? "version" : new string(chars);
    }
}
