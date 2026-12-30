using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Assure.Persistence;

namespace Cadence.Products.Assure.Quality;

/// <summary>
/// Deterministic grounding helpers for Assure regulatory inspection binders:
/// computes persisted IQ/OQ/PQ/RTM readiness status, CSA manifest JSON, and RFC 4122 UUIDv5 identifiers for pinned-cut assemblies.
/// </summary>
internal static class AssureBinderGrounding
{
    private static readonly Guid BinderUuidNamespace = Guid.Parse("7d53a1e4-4c6b-5b89-9b42-9c31a6e0f102");

    public static string BuildCsaManifestJson(
        string binderCode,
        string resolvedStudyCode,
        string iqOqPqRtmStatus,
        int ctqCount,
        int capaCount,
        int openCapaCount,
        IReadOnlyList<AssureReleaseDisposition> dispositions,
        string lockCertRef,
        string? lockCertSha256,
        string? lockRef,
        string[] casebookDigests,
        string merkleRoot,
        int merkleProofCount,
        long latestSeal,
        DateTimeOffset? pinnedCutAtUtc) =>
        JsonSerializer.Serialize(new
        {
            standard = "GAMP 5 CSA / 21 CFR Part 11 / ICH E6(R3) / ALCOA+",
            binder_code = binderCode,
            study_code = resolvedStudyCode,
            iq_oq_pq_rtm_status = iqOqPqRtmStatus,
            ctq_count = ctqCount,
            capa_count = capaCount,
            open_capa_count = openCapaCount,
            release_disposition_count = dispositions.Count,
            release_approved = dispositions.Any(static d => d.ReleaseApproved),
            lock_certificate_ref = lockCertRef,
            lock_certificate_sha256 = lockCertSha256,
            lock_ref = lockRef,
            casebook_count = casebookDigests.Length,
            casebook_digests = casebookDigests,
            merkle_root_sha256 = merkleRoot,
            merkle_proof_count = merkleProofCount,
            latest_kernel_seal_sequence = latestSeal,
            pinned_cut_at_utc = pinnedCutAtUtc,
        });

    public static string ComputeIqOqPqRtmStatus(
        bool chainValid,
        bool isLocked,
        int openCapas,
        IReadOnlyList<AssureReleaseDisposition> dispositions)
    {
        if (!chainValid)
        {
            return "AUDIT_CHAIN_INVALID";
        }

        if (openCapas > 0)
        {
            return "BLOCKED_OPEN_CAPA";
        }

        if (dispositions.Any(static d => d.ReleaseApproved))
        {
            return isLocked ? "VERIFIED_RELEASED_LOCKED" : "VERIFIED_RELEASED";
        }

        if (dispositions.Any(static d => string.Equals(d.DispositionStatus, "HoldForReassessment", StringComparison.OrdinalIgnoreCase)))
        {
            return "HOLD_FOR_REASSESSMENT";
        }

        if (dispositions.Any(static d => string.Equals(d.DispositionStatus, "PendingEvidence", StringComparison.OrdinalIgnoreCase)))
        {
            return "PENDING_EVIDENCE";
        }

        return isLocked ? "LOCKED_PENDING_DISPOSITION" : "IN_PROGRESS";
    }

    public static (Guid BinderId, string BinderCode) DeriveDeterministicIdentity(
        ClinicalTenantId tenantKey,
        ClinicalStudyId studyKey,
        string resolvedStudyCode,
        DateTimeOffset pinnedCutUtc,
        string merkleRoot,
        string lockCertRef,
        IReadOnlyList<string> casebookDigests)
    {
        string canonicalSeed = string.Join(
            '|',
            tenantKey.Value.ToString("D"),
            studyKey.Value.ToString("D"),
            resolvedStudyCode,
            pinnedCutUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            merkleRoot,
            lockCertRef,
            string.Join(',', casebookDigests));

        Guid binderId = CreateUuidV5(BinderUuidNamespace, canonicalSeed);
        string hashPrefix = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonicalSeed)))[..8];
        return (binderId, $"ASSU-BND-PIN-{hashPrefix}");
    }

    private static Guid CreateUuidV5(Guid namespaceId, string name)
    {
        byte[] nsBytes = namespaceId.ToByteArray();
        SwapGuidByteOrder(nsBytes);
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        byte[] input = new byte[nsBytes.Length + nameBytes.Length];
        Buffer.BlockCopy(nsBytes, 0, input, 0, nsBytes.Length);
        Buffer.BlockCopy(nameBytes, 0, input, nsBytes.Length, nameBytes.Length);

        byte[] hash = SHA1.HashData(input);
        byte[] guidBytes = new byte[16];
        Buffer.BlockCopy(hash, 0, guidBytes, 0, 16);

        guidBytes[6] = (byte)((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte)((guidBytes[8] & 0x3F) | 0x80);
        SwapGuidByteOrder(guidBytes);
        return new Guid(guidBytes);
    }

    private static void SwapGuidByteOrder(byte[] guid)
    {
        (guid[0], guid[3]) = (guid[3], guid[0]);
        (guid[1], guid[2]) = (guid[2], guid[1]);
        (guid[4], guid[5]) = (guid[5], guid[4]);
        (guid[6], guid[7]) = (guid[7], guid[6]);
    }
}
