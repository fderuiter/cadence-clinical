using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Security.Authentication;

using Microsoft.AspNetCore.Http;

namespace Cadence.Beacon.Portal;

/// <summary>
/// Unambiguous assembly entry-point marker for <c>WebApplicationFactory&lt;BeaconPortalEntryPoint&gt;</c> in multi-host test suites.
/// </summary>
public sealed class BeaconPortalEntryPoint
{
    public const string HostName = "Cadence.Beacon.Portal";

    private BeaconPortalEntryPoint()
    {
    }
}

/// <summary>
/// Validates dedicated participant-edge bearer credentials independently of staff gateway authentication.
/// </summary>
public interface IParticipantTokenValidator
{
    /// <summary>
    /// Validates a participant token and returns a participant-scoped <see cref="GxPCallerContext"/>, or null if invalid or non-participant.
    /// </summary>
    GxPCallerContext? Validate(string rawToken);
}

/// <summary>
/// HMAC-SHA256 participant token issuer and validator dedicated to <c>Cadence.Beacon.Portal</c>.
/// </summary>
public sealed class HmacParticipantTokenValidator(string secret) : IParticipantTokenValidator
{
    private readonly byte[] _secretBytes = Encoding.UTF8.GetBytes(
        string.IsNullOrWhiteSpace(secret)
            ? throw new ArgumentException("Participant token secret must be non-empty.", nameof(secret))
            : secret);

    private sealed record ParticipantTokenPayload(
        string typ,
        string sub,
        Guid tid,
        string[] studies,
        string? name = null);

    public string IssueParticipantToken(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        params string[] assignedStudies) =>
        IssueParticipantToken(tenantKey, participantKey, displayName: null, assignedStudies);

    public string IssueParticipantToken(
        ClinicalTenantId tenantKey,
        ClinicalParticipantId participantKey,
        string? displayName,
        params string[] assignedStudies)
    {
        var payload = new ParticipantTokenPayload(
            "participant",
            participantKey.ToString(),
            tenantKey.Value,
            assignedStudies is { Length: > 0 } ? assignedStudies : ["*"],
            string.IsNullOrWhiteSpace(displayName) ? null : displayName.Trim());
        string payloadJson = JsonSerializer.Serialize(payload);
        string encodedPayload = Convert.ToBase64String(Encoding.UTF8.GetBytes(payloadJson));
        string sig = ComputeSignature(encodedPayload);
        return $"pt.{encodedPayload}.{sig}";
    }

    public GxPCallerContext? Validate(string rawToken)
    {
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return null;
        }

        string[] parts = rawToken.Trim().Split('.', StringSplitOptions.None);
        if (parts.Length != 3 || !string.Equals(parts[0], "pt", StringComparison.Ordinal))
        {
            return null;
        }

        string expectedSig = ComputeSignature(parts[1]);
        byte[] expectedBytes = Encoding.UTF8.GetBytes(expectedSig);
        byte[] actualBytes = Encoding.UTF8.GetBytes(parts[2]);
        if (expectedBytes.Length != actualBytes.Length
            || !CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes))
        {
            return null;
        }

        try
        {
            string json = Encoding.UTF8.GetString(Convert.FromBase64String(parts[1]));
            ParticipantTokenPayload? payload = JsonSerializer.Deserialize<ParticipantTokenPayload>(json);
            if (payload is null
                || !string.Equals(payload.typ, "participant", StringComparison.Ordinal)
                || payload.tid == Guid.Empty
                || !Guid.TryParse(payload.sub, out Guid participantGuid)
                || participantGuid == Guid.Empty)
            {
                return null;
            }

            string subjectId = participantGuid.ToString("D");
            string verifiedDisplayName = string.IsNullOrWhiteSpace(payload.name) ? subjectId : payload.name.Trim();
            return new GxPCallerContext(
                ActorId: subjectId,
                TenantId: new ClinicalTenantId(payload.tid),
                Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
                AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                AssignedStudies: new HashSet<string>(payload.studies ?? [], StringComparer.OrdinalIgnoreCase),
                IsParticipant: true,
                ParticipantSubject: subjectId,
                DisplayName: verifiedDisplayName);
        }
        catch (FormatException)
        {
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private string ComputeSignature(string encodedPayload)
    {
        byte[] mac = HMACSHA256.HashData(_secretBytes, Encoding.UTF8.GetBytes(encodedPayload));
        return Convert.ToHexStringLower(mac);
    }
}

internal sealed class ParticipantPortalScopeGuard : IGxPScopeGuard
{
    internal const string CallerItemKey = "BeaconPortal.ValidatedParticipantCaller";
    private static readonly HashSet<string> EmptySet = new(StringComparer.OrdinalIgnoreCase);

    public GxPCallerContext ResolveCaller(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(CallerItemKey, out object? raw)
            && raw is GxPCallerContext caller
            && caller.IsParticipant)
        {
            return caller;
        }

        return new GxPCallerContext(
            string.Empty,
            new ClinicalTenantId(Guid.Empty),
            EmptySet,
            EmptySet,
            EmptySet,
            false,
            null);
    }

    public bool CanAccessStudy(GxPCallerContext caller, string studyCode) =>
        caller.IsParticipant
        && !caller.TenantId.IsEmpty
        && (caller.AssignedStudies.Contains("*") || caller.AssignedStudies.Contains(studyCode));

    public bool CanAccessSite(GxPCallerContext caller, string siteCode) => false;

    public bool CanAccessParticipant(GxPCallerContext caller, string participantSubject) =>
        caller.IsParticipant
        && !caller.TenantId.IsEmpty
        && string.Equals(caller.ParticipantSubject, participantSubject, StringComparison.OrdinalIgnoreCase);
}

internal sealed class ParticipantPortalPerimeterMiddleware(
    RequestDelegate next,
    IParticipantTokenValidator tokenValidator)
{
    private static readonly string[] ForbiddenStaffPrefixes =
    [
        "/api/v1/beacon",
        "/api/v1/core",
        "/api/v1/allocate",
        "/api/v1/atlas",
        "/api/v1/folio",
        "/api/v1/blueprint",
        "/api/v1/assure",
    ];

    public async Task InvokeAsync(HttpContext context)
    {
        string path = context.Request.Path.Value ?? string.Empty;

        if (path.Equals("/healthz/live", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/healthz/ready", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/status", StringComparison.OrdinalIgnoreCase))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        foreach (string staffPrefix in ForbiddenStaffPrefixes)
        {
            if (path.StartsWith(staffPrefix, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    title = "Forbidden",
                    status = StatusCodes.Status403Forbidden,
                    detail = "Staff and blinding routes are physically isolated from Cadence.Beacon.Portal.",
                }).ConfigureAwait(false);
                return;
            }
        }

        if (!path.StartsWith("/api/v1/participant", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        string? token = ExtractBearerToken(context.Request);
        if (string.IsNullOrWhiteSpace(token))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        GxPCallerContext? validated = tokenValidator.Validate(token);
        if (validated is null || !validated.IsParticipant)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                title = "Forbidden",
                status = StatusCodes.Status403Forbidden,
                detail = "A valid participant-scoped credential is required on Cadence.Beacon.Portal.",
            }).ConfigureAwait(false);
            return;
        }

        context.Items[ParticipantPortalScopeGuard.CallerItemKey] = validated;
        context.User = BuildParticipantPrincipal(validated);
        await next(context).ConfigureAwait(false);
    }

    private static ClaimsPrincipal BuildParticipantPrincipal(GxPCallerContext caller)
    {
        string displayName = string.IsNullOrWhiteSpace(caller.DisplayName) ? caller.ActorId : caller.DisplayName.Trim();
        var claims = new List<Claim>
        {
            new(CadenceClaimTypes.Subject, caller.ActorId),
            new(ClaimTypes.NameIdentifier, caller.ActorId),
            new(CadenceClaimTypes.TenantId, caller.TenantId.Value.ToString("D")),
            new(ClaimTypes.Name, displayName),
            new(SigTokenClaims.Username, displayName),
        };
        foreach (string role in caller.Roles)
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var identity = new ClaimsIdentity(claims, "BeaconParticipantBearer", CadenceClaimTypes.Subject, ClaimTypes.Role);
        return new ClaimsPrincipal(identity);
    }

    private static string? ExtractBearerToken(HttpRequest request)
    {
        string authHeader = request.Headers.Authorization.ToString();
        if (authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return authHeader["Bearer ".Length..].Trim();
        }

        string headerToken = request.Headers["X-Participant-Token"].ToString();
        return string.IsNullOrWhiteSpace(headerToken) ? null : headerToken.Trim();
    }
}
