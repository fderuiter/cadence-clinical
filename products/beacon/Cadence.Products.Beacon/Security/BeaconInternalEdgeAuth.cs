using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Threading;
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

    /// <summary>Maximum allowed request body size in bytes before authentication fails closed.</summary>
    public long MaxBodyBytes { get; set; } = BeaconInternalEdgeProtocol.DefaultMaxBodyBytes;

    /// <summary>Cached UTF-8 bytes of <see cref="InternalKey"/>.</summary>
    public byte[] GetKeyBytes() => _internalKeyBytes;
}

/// <summary>
/// Authenticates internal participant-edge calls from <c>Cadence.Beacon.Portal</c> using <c>BEACON_EDGE_INTERNAL_KEY</c>.
/// Rejects unauthenticated traffic, replayed nonces, oversized payloads, and any request carrying staff gateway credentials.
/// </summary>
public sealed class BeaconInternalEdgeAuthenticationHandler(
    IOptionsMonitor<BeaconInternalEdgeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IConfiguration configuration,
    IClock clock,
    IGxPSingleUseTokenStore singleUseTokenStore) : AuthenticationHandler<BeaconInternalEdgeOptions>(options, logger, encoder)
{
    private const int BufferThresholdBytes = 32 * 1024;
    private const int StreamReadChunkBytes = 16 * 1024;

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

        string? staffGatewaySecret = configuration["GATEWAY_SECRET"] ?? configuration["Security:GatewaySecret"];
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
        string nonceRaw = Request.Headers[BeaconInternalEdgeProtocol.NonceHeader].ToString().Trim();
        string signatureRaw = Request.Headers[BeaconInternalEdgeProtocol.SignatureHeader].ToString().Trim();

        if (!Guid.TryParse(tenantRaw, out Guid tenantGuid) || tenantGuid == Guid.Empty
            || !Guid.TryParse(subjectRaw, out Guid participantGuid) || participantGuid == Guid.Empty)
        {
            return AuthenticateResult.Fail("Missing or invalid forwarded participant identity headers.");
        }

        DateTimeOffset now = clock.UtcNow;
        if (!BeaconInternalEdgeProtocol.IsTimestampWithinSkew(timestampRaw, now, out _)
            || !BeaconInternalEdgeProtocol.IsValidNonce(nonceRaw)
            || string.IsNullOrWhiteSpace(signatureRaw))
        {
            return AuthenticateResult.Fail("Missing, malformed, or expired internal edge authentication headers.");
        }

        if (!BeaconInternalEdgeProtocol.TryDecodeDisplayName(displayNameRaw, out string decodedDisplayName))
        {
            return AuthenticateResult.Fail("Malformed encoded X-Participant-Display-Name header.");
        }

        long maxBodyBytes = Options.MaxBodyBytes > 0
            ? Options.MaxBodyBytes
            : BeaconInternalEdgeProtocol.DefaultMaxBodyBytes;

        if (Request.ContentLength.HasValue && Request.ContentLength.Value > maxBodyBytes)
        {
            return AuthenticateResult.Fail("Internal edge request body exceeds maximum allowed size.");
        }

        (bool bodyOk, string bodySha256Hex) = await TryComputeBoundedBodySha256HexAsync(
            Request,
            maxBodyBytes,
            Context.RequestAborted).ConfigureAwait(false);
        if (!bodyOk)
        {
            return AuthenticateResult.Fail("Internal edge request body exceeds maximum allowed size.");
        }

        string pathAndQuery = (Request.Path.Value ?? string.Empty) + (Request.QueryString.Value ?? string.Empty);
        bool valid = BeaconInternalEdgeProtocol.VerifySignature(
            Options.GetKeyBytes(),
            Request.Method,
            pathAndQuery,
            timestampRaw,
            nonceRaw,
            signatureRaw,
            now,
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

        string nonceKey = BeaconInternalEdgeProtocol.EdgeNonceUsePrefix + nonceRaw;
        DateTimeOffset nonceRetainUntil = now + BeaconInternalEdgeProtocol.EdgeNonceRetention;
        bool nonceFirstUse = await singleUseTokenStore
            .TryRecordFirstUseAsync(nonceKey, nonceRetainUntil, Context.RequestAborted)
            .ConfigureAwait(false);
        if (!nonceFirstUse)
        {
            return AuthenticateResult.Fail("Internal edge request nonce has already been used.");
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

    private static async Task<(bool Ok, string Sha256Hex)> TryComputeBoundedBodySha256HexAsync(
        HttpRequest request,
        long maxBodyBytes,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength == 0 && request.Body.CanSeek && request.Body.Length == 0)
        {
            return (true, BeaconInternalEdgeProtocol.EmptyBodySha256Hex);
        }

        int effectiveThreshold = (int)Math.Min(BufferThresholdBytes, maxBodyBytes);
        request.EnableBuffering(bufferThreshold: effectiveThreshold, bufferLimit: maxBodyBytes);
        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        byte[] buffer = ArrayPool<byte>.Shared.Rent(StreamReadChunkBytes);
        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long totalRead = 0;

        try
        {
            while (true)
            {
                int bytesRead = await request.Body
                    .ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)
                    .ConfigureAwait(false);
                if (bytesRead == 0)
                {
                    break;
                }

                totalRead += bytesRead;
                if (totalRead > maxBodyBytes)
                {
                    return (false, string.Empty);
                }

                hasher.AppendData(buffer, 0, bytesRead);
            }

            if (request.Body.CanSeek)
            {
                request.Body.Position = 0;
            }

            Span<byte> digest = stackalloc byte[SHA256.HashSizeInBytes];
            hasher.GetHashAndReset(digest);
            return (true, Convert.ToHexStringLower(digest));
        }
        catch (InvalidDataException)
        {
            // FileBufferingReadStream throws InvalidDataException when bufferLimit is exceeded.
            return (false, string.Empty);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: false);
        }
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
