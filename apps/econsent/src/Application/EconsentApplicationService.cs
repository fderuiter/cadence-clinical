using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Apps.Econsent.Domain;
using Cadence.Apps.Econsent.Endpoints;
using Cadence.Apps.Econsent.Infrastructure.Consumers;
using Cadence.Apps.Econsent.Infrastructure.Persistence;
using Cadence.Contracts;
using Cadence.Kernel.Time;
using Cadence.Security.Authentication;
using Cadence.Security.Rbac;

using MassTransit;

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Cadence.Apps.Econsent.Application;

public interface IEconsentApplicationService
{
    Task<IResult> ProcessCaptureConsentAsync(
        string templateId,
        int versionIndex,
        CaptureConsentRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken);

    Task<IResult> ProcessPublishTemplateAsync(
        string templateId,
        int versionIndex,
        PublishTemplateRequest? request,
        HttpContext httpContext,
        CancellationToken cancellationToken);
}

public sealed partial class EconsentApplicationService(
    EconsentDbContext dbContext,
    IEconsentUnitOfWork unitOfWork,
    IPublishEndpoint publishEndpoint,
    IOptions<BiometricLivenessOptions> livenessOptions,
    ISigTokenUseStore sigTokenUseStore,
    IClock clock) : IEconsentApplicationService
{
    private static readonly HashSet<string> InvestigatorCallerRoles = new(StringComparer.OrdinalIgnoreCase)
    {
        RoleNormalization.ROLE_INVESTIGATOR,
        RoleNormalization.ROLE_PRINCIPAL_INVESTIGATOR,
        RoleNormalization.ROLE_LEAD_INVESTIGATOR,
        RoleNormalization.ROLE_AUTHORIZED_ER_PHYSICIAN,
    };

    public async Task<IResult> ProcessCaptureConsentAsync(
        string templateId,
        int versionIndex,
        CaptureConsentRequest request,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(livenessOptions);
        ArgumentNullException.ThrowIfNull(sigTokenUseStore);

        if (request is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["request"] = ["Request body is required."]
            });
        }

        if (ClinicalScopeGuard.RequireTenant(httpContext, out string callerTenantId) is { } tenantDenied)
        {
            return tenantDenied;
        }

        if (ClinicalScopeGuard.RequireAnyStudyAndSiteScope(httpContext) is { } callerScopeDenied)
        {
            return callerScopeDenied;
        }

        if (!string.IsNullOrWhiteSpace(request.StudyId)
            && ClinicalScopeGuard.RequireStudy(httpContext, request.StudyId) is { } studyDenied)
        {
            return studyDenied;
        }

        if (!string.IsNullOrWhiteSpace(request.SiteId)
            && ClinicalScopeGuard.RequireSite(httpContext, request.SiteId) is { } siteDenied)
        {
            return siteDenied;
        }

        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.SubjectPseudonym))
        {
            errors["subject_pseudonym"] = ["SubjectPseudonym is required."];
        }

        if (string.IsNullOrWhiteSpace(request.StudyId))
        {
            errors["study_id"] = ["StudyId is required."];
        }

        if (string.IsNullOrWhiteSpace(request.SiteId))
        {
            errors["site_id"] = ["SiteId is required."];
        }

        if (string.IsNullOrWhiteSpace(request.DigestSha256))
        {
            errors["digest_sha256"] = ["DigestSha256 is required."];
        }

        if (string.IsNullOrWhiteSpace(request.SignatureData))
        {
            errors["signature_data"] = ["SignatureData is required."];
        }

        if (!TryResolveConsentSignerRole(request.SignerRole, out string signerRole))
        {
            errors["signer_role"] = ["SignerRole must be one of: Subject, LAR, Witness, Investigator."];
        }

        DateTimeOffset now = clock.UtcNow;
        byte[] livenessSecret = livenessOptions.Value.DecodeKey();

        BiometricLivenessTokenData? livenessData = null;
        if (string.IsNullOrWhiteSpace(request.LivenessToken))
        {
            errors["liveness_token"] = ["Valid liveness token is required."];
        }
        else if (!BiometricLivenessTokenService.VerifyToken(
            request.LivenessToken,
            request.SubjectPseudonym,
            out livenessData,
            secret: livenessSecret,
            now: now,
            expectedTenantId: callerTenantId,
            expectedStudyId: request.StudyId,
            expectedSiteId: request.SiteId))
        {
            errors["liveness_token"] = ["Liveness token is invalid, expired, or out of scope."];
        }

        if (errors.Count > 0)
        {
            return TypedResults.ValidationProblem(errors);
        }

        if (ClinicalScopeGuard.RequireStudyAndSite(httpContext, request.StudyId, request.SiteId) is { } denied)
        {
            return denied;
        }

        var principal = ClinicalScopeGuard.ResolvePrincipal(httpContext);
        var normalizedCallerRoles = RoleNormalization.GetNormalizedRoles(
            (principal?.Roles ?? []).Concat(principal?.RawRoles ?? []));

        if (string.Equals(signerRole, "Investigator", StringComparison.Ordinal)
            && !normalizedCallerRoles.Any(InvestigatorCallerRoles.Contains))
        {
            return ClinicalScopeGuard.Forbidden("Only an investigator may capture an Investigator consent signature.");
        }

        string requestedStudyId = request.StudyId!.Trim();
        var template = await dbContext.ConsentTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(
                t => t.TemplateId == templateId && t.VersionIndex == versionIndex,
                cancellationToken);

        if (template is not null
            && (!ClinicalScopeGuard.CanAccessStudy(httpContext, template.StudyId)
                || !string.Equals(template.StudyId.Trim(), requestedStudyId, StringComparison.Ordinal)))
        {
            return ClinicalScopeGuard.OutsideStudy();
        }

        var coveringLock = await FindCoveringActiveLockAsync(
            requestedStudyId,
            request.SiteId!,
            request.SubjectPseudonym!,
            cancellationToken);
        if (coveringLock is not null)
        {
            return LockedScopeProblem(coveringLock, "capture participant consent");
        }

        if (template is null)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["template_id"] = [$"Consent template '{templateId}' version {versionIndex} does not exist."]
            });
        }

        if (!template.IsPublished)
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["template_id"] = [$"Consent template '{templateId}' version {versionIndex} is not published."]
            });
        }

        DateTimeOffset retainUntil = DateTimeOffset.FromUnixTimeSeconds(livenessData!.ExpiresAtUnix) + BiometricLivenessTokenService.ClockSkew;
        string useStoreKey = $"{BiometricLivenessTokenService.UseStoreKeyPrefix}{livenessData.Jti}";
        if (!await sigTokenUseStore.TryRecordFirstUseAsync(useStoreKey, retainUntil, cancellationToken))
        {
            return TypedResults.ValidationProblem(new Dictionary<string, string[]>
            {
                ["liveness_token"] = ["Liveness token has already been used."]
            });
        }

        // The participant or representative signs; the record is attributed to the signed-in staff member who captured it.
        string capturedBy = CallerScope.RequiredUserId(httpContext, "An admitted eConsent request has no signed caller.");

        string subjectPseudonym = request.SubjectPseudonym!;
        string studyId = template.StudyId.Trim();
        string siteId = request.SiteId!;
        string digestHash = request.DigestSha256!;
        string signatureData = request.SignatureData!;
        string livenessToken = request.LivenessToken!;
        string livenessTokenHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(livenessToken)));

        string signerName = ResolveConsentSignerName(signerRole, request.SignerName, subjectPseudonym, capturedBy, httpContext);
        string actorRole = ResolveVerifiedActorRole(normalizedCallerRoles);

        string meaning;
        if (!string.IsNullOrWhiteSpace(request.Meaning))
        {
            meaning = request.Meaning;
        }
        else if (!string.IsNullOrWhiteSpace(request.SigningReason))
        {
            meaning = request.SigningReason;
        }
        else
        {
            meaning = "I agree to participate";
        }

        string protocolVersion;
        if (!string.IsNullOrWhiteSpace(request.ProtocolVersion))
        {
            protocolVersion = request.ProtocolVersion;
        }
        else if (!string.IsNullOrWhiteSpace(template.ProtocolVersion))
        {
            protocolVersion = template.ProtocolVersion;
        }
        else
        {
            protocolVersion = "v1.0";
        }

        var bindingSha256 = ConsentSignatureBinding.Compute(digestHash, signatureData, livenessTokenHash);

        var manifestData = new
        {
            signer_name = signerName,
            signer_role = signerRole,
            meaning = meaning,
            digest = digestHash
        };
        string signatureManifestJson = JsonSerializer.Serialize(manifestData);

        var consentRecord = new SubjectConsent
        {
            Id = Guid.NewGuid().ToString(),
            SubjectPseudonym = subjectPseudonym,
            StudyId = studyId,
            SiteId = siteId,
            TemplateId = templateId,
            VersionIndex = versionIndex,
            ProtocolVersion = protocolVersion,
            SourceContentIdentity = digestHash,
            Status = "ACTIVE",
            ServerTimestamp = now,
            DeviceTimestamp = request.DeviceTimestamp ?? now,
            CreatedAt = now,
            CreatedBy = capturedBy,
            ReasonForChange = meaning,
            SignatureManifestJson = signatureManifestJson
        };

        var signatureRecord = new ConsentSignature
        {
            Id = Guid.NewGuid().ToString(),
            TemplateId = templateId,
            VersionIndex = versionIndex,
            SubjectPseudonym = subjectPseudonym,
            Role = signerRole.ToUpperInvariant(),
            SignerName = signerName,
            SignerEmail = request.SignerEmail,
            Meaning = meaning,
            SignedAt = now,
            DigestSha256 = digestHash,
            SignatureBindingSha256 = bindingSha256,
            CreatedBy = capturedBy,
            ReasonForChange = meaning
        };

        var livenessRecord = new BiometricLivenessVerification
        {
            Id = Guid.NewGuid().ToString(),
            ConsentId = consentRecord.Id,
            SubjectPseudonym = subjectPseudonym,
            LivenessToken = livenessToken,
            LivenessTokenHash = livenessTokenHash,
            AntiSpoofScore = livenessData?.AntiSpoofScore ?? 0.98m,
            IsLive = livenessData?.IsLive ?? true,
            Status = "VERIFIED",
            VerifiedAt = livenessData is not null ? DateTimeOffset.FromUnixTimeSeconds(livenessData.IssuedAtUnix) : now,
            CreatedAt = now,
            CreatedBy = capturedBy,
            ReasonForChange = "Facial liveness verification completed"
        };

        var auditRecord = new ConsentAuditLog
        {
            Id = Guid.NewGuid().ToString(),
            Timestamp = now,
            ActorId = capturedBy,
            ActorRole = actorRole,
            Action = "BIOMETRIC_LIVENESS_VERIFIED",
            DocumentId = consentRecord.Id,
            Details = $"Biometric liveness verified with anti-spoof score {livenessRecord.AntiSpoofScore} for subject {subjectPseudonym}",
            ReasonForChange = "Liveness verification for consent capture",
            TenantId = principal?.TenantId ?? CallerScope.TenantId(httpContext) ?? string.Empty,
            Sha256Digest = livenessTokenHash
        };

        dbContext.SubjectConsents.Add(consentRecord);
        dbContext.ConsentSignatures.Add(signatureRecord);
        dbContext.BiometricLivenessVerifications.Add(livenessRecord);
        dbContext.ConsentAuditLogs.Add(auditRecord);
        await unitOfWork.PersistAuditedChangesAsync(cancellationToken);

        var response = new CaptureConsentResponse(
            Id: consentRecord.Id,
            TemplateId: templateId,
            VersionIndex: versionIndex,
            SubjectPseudonym: subjectPseudonym,
            SignerName: signerName,
            SignerRole: signerRole,
            Meaning: meaning,
            ServerTimestamp: now,
            Status: "ACTIVE",
            Sha256Hash: digestHash);

        return TypedResults.Ok(response);
    }

    private static bool TryResolveConsentSignerRole(string? rawSignerRole, out string signerRole)
    {
        if (string.IsNullOrWhiteSpace(rawSignerRole))
        {
            signerRole = "Subject";
            return true;
        }

        switch (rawSignerRole.Trim().ToUpperInvariant())
        {
            case "SUBJECT":
                signerRole = "Subject";
                return true;
            case "LAR":
                signerRole = "LAR";
                return true;
            case "WITNESS":
                signerRole = "Witness";
                return true;
            case "INVESTIGATOR":
                signerRole = "Investigator";
                return true;
            default:
                signerRole = string.Empty;
                return false;
        }
    }

    private static string ResolveConsentSignerName(
        string signerRole,
        string? requestedSignerName,
        string subjectPseudonym,
        string capturedBy,
        HttpContext httpContext)
    {
        if (string.Equals(signerRole, "Investigator", StringComparison.Ordinal))
        {
            string? verifiedSigUsername = httpContext.VerifiedSigToken()?.Claims
                .FirstOrDefault(c => string.Equals(c.Type, SigTokenClaims.Username, StringComparison.Ordinal))
                ?.Value;
            if (!string.IsNullOrWhiteSpace(verifiedSigUsername))
            {
                return verifiedSigUsername.Trim();
            }

            return capturedBy;
        }

        if (!string.IsNullOrWhiteSpace(requestedSignerName))
        {
            return requestedSignerName;
        }

        return subjectPseudonym;
    }

    private static string ResolveVerifiedActorRole(IReadOnlyList<string> normalizedCallerRoles)
    {
        string joined = string.Join(',', normalizedCallerRoles);
        if (string.IsNullOrWhiteSpace(joined))
        {
            return "unknown";
        }

        return joined.Length <= 255 ? joined : joined[..255];
    }
}
