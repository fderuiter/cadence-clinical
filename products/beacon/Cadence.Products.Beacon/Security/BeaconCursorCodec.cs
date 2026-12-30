using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Microsoft.AspNetCore.Http;

namespace Cadence.Products.Beacon.Security;

/// <summary>
/// Thrown when a pagination cursor passed to a Beacon list query is malformed or invalid.
/// </summary>
public sealed class BeaconInvalidCursorException(string message) : ArgumentException(message);

/// <summary>
/// Opaque URL-safe Base64 keyset cursor codec and pagination header helper for Beacon ePRO and offline-receipt lists.
/// Encodes only UTC timestamp ticks and opaque record UUIDs (zero PHI/PII).
/// </summary>
internal static class BeaconCursorCodec
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
    public const string NextCursorHeader = "X-Next-Cursor";
    public const string HasMoreHeader = "X-Has-More";

    private const int PayloadByteLength = 24;

    public static int ClampLimit(int? limit) => Math.Clamp(limit ?? DefaultLimit, 1, MaxLimit);

    public static string Encode(DateTimeOffset timestampUtc, Guid recordId) =>
        Encode(timestampUtc.UtcTicks, recordId);

    public static string Encode(DateTime timestampUtc, Guid recordId) =>
        Encode(timestampUtc.Kind == DateTimeKind.Utc ? timestampUtc.Ticks : timestampUtc.ToUniversalTime().Ticks, recordId);

    public static string Encode(long timestampUtcTicks, Guid recordId)
    {
        Span<byte> buffer = stackalloc byte[PayloadByteLength];
        BinaryPrimitives.WriteInt64BigEndian(buffer[..8], timestampUtcTicks);
        recordId.TryWriteBytes(buffer[8..], bigEndian: true, out _);

        return Convert.ToBase64String(buffer)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    public static bool TryDecode(string? cursor, out long timestampUtcTicks, out Guid recordId)
    {
        timestampUtcTicks = 0;
        recordId = Guid.Empty;

        if (string.IsNullOrWhiteSpace(cursor))
        {
            return false;
        }

        string normalized = cursor.Trim().Replace('-', '+').Replace('_', '/');
        int mod4 = normalized.Length % 4;
        if (mod4 == 1)
        {
            return false;
        }

        if (mod4 > 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - mod4), '=');
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length != PayloadByteLength)
        {
            return false;
        }

        long ticks = BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(0, 8));
        if (ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        var id = new Guid(bytes.AsSpan(8, 16), bigEndian: true);
        if (id == Guid.Empty)
        {
            return false;
        }

        timestampUtcTicks = ticks;
        recordId = id;
        return true;
    }

    public static void ApplyPaginationHeaders(HttpResponse response, string? nextCursor, bool hasMore)
    {
        ArgumentNullException.ThrowIfNull(response);
        response.Headers[HasMoreHeader] = hasMore ? "true" : "false";
        if (!string.IsNullOrEmpty(nextCursor))
        {
            response.Headers[NextCursorHeader] = nextCursor;
        }
    }

    public static IResult InvalidCursorProblem() =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "BEACON.INVALID_CURSOR",
            detail: "The pagination cursor query parameter is malformed.",
            extensions: new Dictionary<string, object?> { ["error"] = "BEACON.INVALID_CURSOR" });
}
