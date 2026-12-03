using System;
using System.Security.Cryptography;
using System.Text.Json;

using Cadence.Core.GxP.Identity;
using Cadence.Products.Vigil.Contracts;

namespace Cadence.Products.Vigil.CecAdjudication;

/// <summary>Binds a chair determination to its exact tenant, dossier, revision, verified signer and signing intent.</summary>
public static class CecDecision
{
    /// <summary>Creates the blinded evidence projection and its deterministic binding digest.</summary>
    public static CecDetermination Sign(
        ClinicalTenantId tenant,
        Guid dossier,
        ChairAdjudication decision,
        string verifiedSignerId,
        DateTimeOffset signedAtUtc)
    {
        ArgumentNullException.ThrowIfNull(decision);
        ArgumentException.ThrowIfNullOrWhiteSpace(verifiedSignerId);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(new // deid-ignore: JSON API name, not a device serial
        {
            tenant,
            dossier,
            revision = checked(decision.ExpectedVersionIndex + 1),
            decision.FinalClassification,
            decision.FinalSubtype,
            decision.FinalOnsetDate,
            decision.Rationale,
            decision.SigningIntent,
            verifiedSignerId,
            signedAtUtc,
        });
        return new CecDetermination(
            decision.FinalClassification, decision.FinalSubtype, decision.FinalOnsetDate,
            decision.Rationale, verifiedSignerId, decision.SigningIntent, signedAtUtc,
            $"sha256:{Convert.ToHexStringLower(SHA256.HashData(payload))}");
    }
}
