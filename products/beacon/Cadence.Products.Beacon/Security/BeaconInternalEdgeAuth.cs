using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

using Cadence.Beacon.Edge.Contracts;
using Cadence.Core.GxP.Identity;
using Cadence.Core.GxP.Security;
using Cadence.Kernel.Time;

using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cadence.Products.Beacon.Security;

/// <summary>Constants for the internal Beacon participant edge authentication scheme.</summary>
public static class BeaconInternalEdgeDefaults
{
    /// <summary>Dedicated authentication scheme name for <c>/internal/v1/beacon/participant/*</c>.</summary>
    public const string Scheme = "BeaconInternalEdge";

    internal const string CallerItemKey = "BeaconInternalEdge.ValidatedParticipantCaller";
    internal const string VerifiedSigTokenIdItemKey = "BeaconInternalEdge.VerifiedSigTokenId";
}

/// <summary>
/// Options for validating requests arriving from <c>Cadence.Beacon.Portal</c> on <c>/internal/v1/beacon/participant/*</c>.
/// </summary>
public sealed class BeaconInternalEdgeOptions : AuthenticationSchemeOptions
{
    private string? _internalKey;
    private byte[] _internalKeyBytes = [];

    /// <summary>Dedicated non-staff mutual secret (<c>BEACON_EDGE_INTERNAL_KEY</c>).</summary>
    public string? InternalKey
    {
        get => _internalKey;
        set
        {
            _internalKey = value;
            _internalKeyBytes = string.IsNullOrWhiteSpace(value) ? [] : Encoding.UTF8.GetBytes(value.Trim());
        }
    }

    /// <summary>Cached UTF-8 bytes of <see cref="InternalKey"/>.</summary>
    public byte[] GetKeyBytes() => _internalKeyBytes;
}

/// <summary>
/// Authenticates internal participant-edge calls from <c>Cadence.Beacon.Portal</c> using <c>BEACON_EDGE_INTERNAL_KEY</c>.
/// Rejects unauthenticated traffic and any request carrying staff gateway credentials.
/// </summary>
public sealed class BeaconInternalEdgeAuthenticationHandler(
    IOptionsMonitor<BeaconInternalEdgeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration,
    IClock clock) : AuthenticationHandler<BeaconInternalEdgeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        // Strictly reject any request carrying staff gateway signature headers on the internal participant channel.
        if (Request.Headers.ContainsKey("X-Gateway-Signature")
            || Request.Headers.ContainsKey("X-Gateway-Timestamp"))
        {
            return AuthenticateResult.Fail("Staff gateway credentials are forbidden on internal participant routes.");
        }

        string? configuredKey = Options.InternalKey;
        if (string.IsNullOrWhiteSpace(configuredKey)
            || configuredKey.Trim().Length < BeaconInternalEdgeProtocol.MinimumKeyLength)
        {
            return AuthenticateResult.Fail("BEACON_EDGE_INTERNAL_KEY is not configured.");
        }

        string? staffGatewaySecret = configuration["GATEWAY_SECRET"];
        if (!string.IsNullOrWhiteSpace(staffGatewaySecret)
            && string.Equals(configuredKey.Trim(), staffGatewaySecret.Trim(), StringComparison.Ordinal))
        {
            return AuthenticateResult.Fail("BEACON_EDGE_INTERNAL_KEY must be cryptographically distinct from GATEWAY_SECRET.");
        }

        string tenantRaw = Request.Headers[BeaconInternalEdgeProtocol.TenantIdHeader].ToString().Trim();
        string subjectRaw = Request.Headers[BeaconInternalEdgeProtocol.SubjectHeader].ToString().Trim();
        string studiesRaw = Request.Headers[BeaconInternalEdgeProtocol.StudiesHeader].ToString().Trim();
        string displayNameRaw = Request.Headers[BeaconInternalEdgeProtocol.DisplayNameHeader].ToString().Trim();
        string verifiedSigTokenId = Request.Headers[BeaconInternalEdgeProtocol.VerifiedSigTokenIdHeader].ToString().Trim();
        string timestampRaw = Request.Headers[BeaconInternalEdgeProtocol.TimestampHeader].ToString().Trim();
        string signatureRaw = Request.Headers[BeaconInternalEdgeProtocol.SignatureHeader].ToString().Trim();

        if (!Guid.TryParse(tenantRaw, out Guid tenantGuid) || tenantGuid == Guid.Empty
            || !Guid.TryParse(subjectRaw, out Guid participantGuid) || participantGuid == Guid.Empty)
        {
            return AuthenticateResult.Fail("Missing or invalid forwarded participant identity headers.");
        }

        Request.EnableBuffering();
        using var bodyBuffer = new MemoryStream();
        if (Request.Body.CanSeek)
        {
            Request.Body.Position = 0;
        }

        await Request.Body.CopyToAsync(bodyBuffer, Context.RequestAborted).ConfigureAwait(false);
        Request.Body.Position = 0;
        string bodySha256Hex = BeaconInternalEdgeProtocol.ComputeBodySha256Hex(
            bodyBuffer.TryGetBuffer(out ArraySegment<byte> segment)
                ? segment.AsSpan()
                : bodyBuffer.ToArray());

        string path = Request.Path.Value ?? string.Empty;
        bool valid = BeaconInternalEdgeProtocol.VerifySignature(
            Options.GetKeyBytes(),
            Request.Method,
            path,
            timestampRaw,
            signatureRaw,
            clock.UtcNow,
            tenantRaw,
            subjectRaw,
            studiesRaw,
            displayNameRaw,
            verifiedSigTokenId,
            bodySha256Hex);

        if (!valid)
        {
            return AuthenticateResult.Fail("Invalid or expired internal edge HMAC signature.");
        }

        if (!BeaconInternalEdgeProtocol.TryDecodeDisplayName(displayNameRaw, out string decodedDisplayName))
        {
            return AuthenticateResult.Fail("Malformed encoded X-Participant-Display-Name header.");
        }

        string subjectId = participantGuid.ToString("D");
        string resolvedDisplayName = string.IsNullOrWhiteSpace(decodedDisplayName) ? subjectId : decodedDisplayName;
        string[] studies = string.IsNullOrWhiteSpace(studiesRaw)
            ? []
            : [.. studiesRaw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(static s => !string.Equals(s, "*", StringComparison.Ordinal))
                .Distinct(StringComparer.OrdinalIgnoreCase)];

        var caller = new GxPCallerContext(
            ActorId: subjectId,
            TenantId: new ClinicalTenantId(tenantGuid),
            Roles: new HashSet<string>(["participant"], StringComparer.OrdinalIgnoreCase),
            AssignedSites: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            AssignedStudies: new HashSet<string>(studies, StringComparer.OrdinalIgnoreCase),
            IsParticipant: true,
            ParticipantSubject: subjectId,
            DisplayName: resolvedDisplayName);

        Context.Items[BeaconInternalEdgeDefaults.CallerItemKey] = caller;
        if (!string.IsNullOrWhiteSpace(verifiedSigTokenId))
        {
            Context.Items[BeaconInternalEdgeDefaults.VerifiedSigTokenIdItemKey] = verifiedSigTokenId;
        }

        var claims = new List<Claim>
        {
            new("sub", subjectId),
            new(ClaimTypes.NameIdentifier, subjectId),
            new("tenant_id", tenantGuid.ToString("D")),
            new(ClaimTypes.Name, resolvedDisplayName),
            new(ClaimTypes.Role, "participant"),
        };
        foreach (string study in studies)
        {
            claims.Add(new Claim("study_ids", study));
        }

        var identity = new ClaimsIdentity(claims, BeaconInternalEdgeDefaults.Scheme, "sub", ClaimTypes.Role);
        var principal = new ClaimsPrincipal(identity);
        return AuthenticateResult.Success(new AuthenticationTicket(principal, BeaconInternalEdgeDefaults.Scheme));
    }
}

/// <summary>Helper for resolving the authenticated internal-edge participant caller.</summary>
internal static class BeaconInternalEdgeContext
{
    public static GxPCallerContext? ResolveCaller(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(BeaconInternalEdgeDefaults.CallerItemKey, out object? raw)
            && raw is GxPCallerContext caller
            && caller.IsParticipant
            && !caller.TenantId.IsEmpty)
        {
            return caller;
        }

        return null;
    }

    public static string? ResolveVerifiedSigTokenId(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(BeaconInternalEdgeDefaults.VerifiedSigTokenIdItemKey, out object? raw)
            && raw is string tokenId
            && !string.IsNullOrWhiteSpace(tokenId))
        {
            return tokenId.Trim();
        }

        return null;
    }
}
