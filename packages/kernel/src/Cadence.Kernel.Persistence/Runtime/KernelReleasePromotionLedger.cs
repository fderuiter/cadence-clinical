using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Runtime;
using Cadence.Kernel.Time;

using Microsoft.EntityFrameworkCore;

namespace Cadence.Kernel.Persistence.Runtime;

/// <summary>
/// Deterministic SemVer compatibility envelope validator governing version overlap and rollback readability
/// (<c>CORE-FEAT-757</c>, <c>CORE-NFR-707</c>).
/// </summary>
public sealed class VersionOverlapEnvelopeValidator : IVersionOverlapEnvelopeValidator
{
    /// <summary>Shared stateless instance.</summary>
    public static VersionOverlapEnvelopeValidator Instance { get; } = new();

    /// <inheritdoc />
    public CompatibilityValidationResult ValidateOverlap(OverlapValidationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Envelope);

        if (!TryParseSemVer(request.PredecessorVersion, out SemVer predecessor)
            || !TryParseSemVer(request.CandidateVersion, out SemVer candidate)
            || !TryParseSemVer(request.Envelope.MinCompatibleReaderVersion, out SemVer minReader)
            || !TryParseSemVer(request.Envelope.MaxWriterVersion, out SemVer maxWriter))
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.InvalidSemVer",
                Reason: "Overlap validation requires valid semantic versions for predecessor, candidate, min_compatible_reader_version, and max_writer_version.");
        }

        if (minReader > maxWriter)
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.InvalidEnvelopeRange",
                Reason: $"Compatibility envelope is inverted: min_compatible_reader_version ({minReader}) exceeds max_writer_version ({maxWriter}).");
        }

        if (string.IsNullOrWhiteSpace(request.ActiveStateFormat)
            || !string.Equals(
                request.ActiveStateFormat.Trim(),
                request.Envelope.AcceptedStateFormat?.Trim(),
                StringComparison.Ordinal))
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.StateFormatMismatch",
                Reason: $"Active state format '{request.ActiveStateFormat}' does not match envelope accepted_state_format '{request.Envelope.AcceptedStateFormat}'.");
        }

        if (predecessor < minReader)
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.PredecessorBelowReaderFloor",
                Reason: $"Predecessor version {predecessor} is below min_compatible_reader_version {minReader}; concurrent overlap is blocked.");
        }

        if (candidate > maxWriter)
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.CandidateAboveWriterCeiling",
                Reason: $"Candidate version {candidate} exceeds max_writer_version {maxWriter}; concurrent overlap is blocked.");
        }

        if (candidate < minReader)
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.CandidateBelowReaderFloor",
                Reason: $"Candidate version {candidate} is below min_compatible_reader_version {minReader}; concurrent overlap is blocked.");
        }

        return new CompatibilityValidationResult(
            IsCompatible: true,
            Code: "K.Release.OverlapCompatible",
            Reason: $"Overlap between predecessor {predecessor} and candidate {candidate} is within [{minReader}, {maxWriter}] for format '{request.Envelope.AcceptedStateFormat}'.");
    }

    /// <inheritdoc />
    public CompatibilityValidationResult ValidateRollbackReadability(RollbackReadabilityRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.ActiveEnvelope);

        if (!TryParseSemVer(request.TargetRollbackVersion, out SemVer targetVersion)
            || !TryParseSemVer(request.ActiveEnvelope.MinCompatibleReaderVersion, out SemVer minReader))
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.InvalidSemVer",
                Reason: "Rollback validation requires valid semantic versions for target_rollback_version and min_compatible_reader_version.");
        }

        if (string.IsNullOrWhiteSpace(request.CurrentAcceptedStateFormat)
            || !string.Equals(
                request.CurrentAcceptedStateFormat.Trim(),
                request.ActiveEnvelope.AcceptedStateFormat?.Trim(),
                StringComparison.Ordinal))
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.RollbackStateFormatIncompatible",
                Reason: $"Rollback blocked: current accepted state format '{request.CurrentAcceptedStateFormat}' is incompatible with active envelope format '{request.ActiveEnvelope.AcceptedStateFormat}'.");
        }

        if (targetVersion < minReader)
        {
            return new CompatibilityValidationResult(
                IsCompatible: false,
                Code: "K.Release.RollbackReaderIncompatible",
                Reason: $"Rollback blocked: predecessor {targetVersion} cannot read state accepted under envelope min_compatible_reader_version {minReader} (format '{request.CurrentAcceptedStateFormat}').");
        }

        return new CompatibilityValidationResult(
            IsCompatible: true,
            Code: "K.Release.RollbackReadable",
            Reason: $"Rollback to {targetVersion} is readable under min_compatible_reader_version {minReader} for state format '{request.CurrentAcceptedStateFormat}'.");
    }

    internal static bool TryParseSemVer(string? raw, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('v') || trimmed.StartsWith('V'))
        {
            trimmed = trimmed[1..];
        }

        int suffixIndex = trimmed.IndexOfAny(['-', '+']);
        string core = suffixIndex >= 0 ? trimmed[..suffixIndex] : trimmed;
        string[] parts = core.Split('.');
        if (parts.Length != 3)
        {
            return false;
        }

        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int minor)
            || !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out int patch))
        {
            return false;
        }

        version = new SemVer(major, minor, patch);
        return true;
    }

    internal readonly record struct SemVer(int Major, int Minor, int Patch) : IComparable<SemVer>
    {
        public int CompareTo(SemVer other)
        {
            int c = Major.CompareTo(other.Major);
            if (c != 0)
            {
                return c;
            }

            c = Minor.CompareTo(other.Minor);
            return c != 0 ? c : Patch.CompareTo(other.Patch);
        }

        public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
        public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
        public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;
        public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;

        public override string ToString() => $"{Major}.{Minor}.{Patch}";
    }
}

/// <summary>
/// PostgreSQL-backed <see cref="IReleasePromotionLedger"/> binding digest-pinned container images, target configuration
/// revision digests, and compatibility envelopes, and blocking promotion on any post-qualification drift (<c>CORE-FEAT-756</c>).
/// </summary>
internal sealed partial class KernelReleasePromotionLedger(
    KernelTenantDbContextFactory contextFactory,
    IClock clock) : IReleasePromotionLedger
{
    private const string StatusPromoted = "Promoted";
    private const string StatusRejectedDrift = "RejectedDrift";

    public async Task<ReleasePromotionResult> PromoteAsync(
        TenantId tenantId,
        ReleasePromotionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Qualification);
        ArgumentNullException.ThrowIfNull(request.Envelope);
        if (tenantId.IsEmpty)
        {
            throw new ArgumentException("TenantId is required.", nameof(tenantId));
        }

        (bool valid, string code, string reason) = ValidateQualificationBinding(request);
        string status = valid ? StatusPromoted : StatusRejectedDrift;

        var entity = new ReleasePromotionEntityRecord
        {
            PromotionId = Guid.NewGuid(),
            TenantId = tenantId,
            ReleaseTag = request.ReleaseTag.Trim(),
            ImageDigestSha256 = request.ImageDigestSha256.Trim(),
            ConfigRevisionId = request.ConfigRevisionId.Trim(),
            ConfigRevisionSha256 = request.ConfigRevisionSha256.Trim(),
            TargetEnvironment = request.TargetEnvironment.Trim(),
            MinCompatibleReaderVersion = request.Envelope.MinCompatibleReaderVersion.Trim(),
            MaxWriterVersion = request.Envelope.MaxWriterVersion.Trim(),
            AcceptedStateFormat = request.Envelope.AcceptedStateFormat.Trim(),
            QualificationId = request.Qualification.QualificationId.Trim(),
            Status = status,
            ActorId = string.IsNullOrWhiteSpace(request.PromotedBy) ? "unknown" : request.PromotedBy.Trim(),
            Reason = reason,
            RecordedAtUtc = clock.UtcNow,
        };

        await using KernelDbContext db = contextFactory.Create(tenantId);
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO kernel.release_promotions (
                promotion_id, tenant_id, release_tag, image_digest_sha256, config_revision_id,
                config_revision_sha256, target_environment, min_compatible_reader_version, max_writer_version,
                accepted_state_format, qualification_id, status, actor_id, reason, recorded_at_utc)
            VALUES (
                {entity.PromotionId}, {entity.TenantId.Value}, {entity.ReleaseTag}, {entity.ImageDigestSha256}, {entity.ConfigRevisionId},
                {entity.ConfigRevisionSha256}, {entity.TargetEnvironment}, {entity.MinCompatibleReaderVersion}, {entity.MaxWriterVersion},
                {entity.AcceptedStateFormat}, {entity.QualificationId}, {entity.Status}, {entity.ActorId}, {entity.Reason}, {entity.RecordedAtUtc})
            """,
            cancellationToken).ConfigureAwait(false);

        return new ReleasePromotionResult(valid, code, reason, Map(entity));
    }

    public async Task<ReleasePromotionRecord?> GetActiveReleaseAsync(
        TenantId tenantId,
        string targetEnvironment,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetEnvironment);
        await using KernelDbContext db = contextFactory.Create(tenantId);
        var entity = await db.ReleasePromotions.AsNoTracking()
            .Where(r => r.TenantId == tenantId
                && r.TargetEnvironment == targetEnvironment.Trim()
                && r.Status == StatusPromoted)
            .OrderByDescending(r => r.RecordedAtUtc)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return entity is null ? null : Map(entity);
    }

    public async Task<IReadOnlyList<ReleasePromotionRecord>> ListHistoryAsync(
        TenantId tenantId,
        string targetEnvironment,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(targetEnvironment);
        await using KernelDbContext db = contextFactory.Create(tenantId);
        var rows = await db.ReleasePromotions.AsNoTracking()
            .Where(r => r.TenantId == tenantId && r.TargetEnvironment == targetEnvironment.Trim())
            .OrderByDescending(r => r.RecordedAtUtc)
            .Take(200)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows.Select(Map).ToList();
    }

    private static (bool Valid, string Code, string Reason) ValidateQualificationBinding(ReleasePromotionRequest request)
    {
        ReleaseQualificationEvidence qual = request.Qualification;

        string requestedDigest = (request.ImageDigestSha256 ?? string.Empty).Trim();
        if (!Sha256DigestRegex().IsMatch(requestedDigest))
        {
            return (false, "K.Release.ImageDigestNotPinned", "Release image must be pinned by an immutable sha256 digest.");
        }

        if (!string.Equals(requestedDigest, qual.ImageDigestSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (false, "K.Release.ImageDriftDetected", "Release image digest changed after qualification; fresh qualification is required.");
        }

        if (!string.Equals(request.ConfigRevisionId.Trim(), qual.ConfigRevisionId.Trim(), StringComparison.Ordinal)
            || !string.Equals(request.ConfigRevisionSha256.Trim(), qual.ConfigRevisionSha256.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (false, "K.Release.ConfigDriftDetected", "Target configuration revision or digest changed after qualification; fresh qualification is required.");
        }

        if (!string.Equals(request.TargetEnvironment.Trim(), qual.TargetEnvironment.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return (false, "K.Release.EnvironmentMismatch", "Qualification decision does not apply to the requested target environment.");
        }

        if (request.Envelope != qual.Envelope)
        {
            return (false, "K.Release.EnvelopeDriftDetected", "Compatibility envelope changed after qualification; fresh qualification is required.");
        }

        return (
            true,
            "K.Release.Promoted",
            $"Pinned release '{request.ReleaseTag}' ({request.ImageDigestSha256}) bound to config '{request.ConfigRevisionId}' promoted with qualification '{qual.QualificationId}'.");
    }

    private static ReleasePromotionRecord Map(ReleasePromotionEntityRecord e) =>
        new(
            e.PromotionId,
            e.TenantId,
            e.ReleaseTag,
            e.ImageDigestSha256,
            e.ConfigRevisionId,
            e.ConfigRevisionSha256,
            e.TargetEnvironment,
            e.MinCompatibleReaderVersion,
            e.MaxWriterVersion,
            e.AcceptedStateFormat,
            e.QualificationId,
            e.Status,
            e.ActorId,
            e.Reason,
            e.RecordedAtUtc);

    [GeneratedRegex(@"^sha256:[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha256DigestRegex();
}
