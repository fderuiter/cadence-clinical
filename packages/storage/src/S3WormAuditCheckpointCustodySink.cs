using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

using Amazon.S3;
using Amazon.S3.Model;

using Cadence.Kernel;
using Cadence.Kernel.Evidence;
using Cadence.Kernel.Recovery;
using Cadence.Kernel.Time;
using Cadence.Kernel.Trust;

namespace Cadence.Storage;

/// <summary>
/// Write-once (WORM) independent custody sink publishing signed <see cref="AuditCheckpointEnvelope"/> records to an
/// isolated S3 / S3-compatible bucket with S3 Object Lock retention, SHA-256 integrity checksums, server-side
/// encryption, and <c>IfNoneMatch = "*"</c> overwrite prevention (<c>PLAT-FEAT-703</c> Req 5).
/// </summary>
public sealed class S3WormAuditCheckpointCustodySink : IAuditCheckpointCustodySink
{
    /// <summary>Metadata key storing the lower-case hex SHA-256 of the canonical envelope JSON.</summary>
    public const string Sha256MetadataKey = S3BlobStore.Sha256MetadataKey;

    /// <summary>Metadata key storing the sealed terminal chain digest for idempotent retry verification.</summary>
    public const string FinalDigestMetadataKey = "final-digest";

    private readonly IAmazonS3 _client;
    private readonly AuditCheckpointCustodyOptions _options;
    private readonly IClock _clock;

    /// <summary>Creates an S3 Object Lock WORM custody sink.</summary>
    public S3WormAuditCheckpointCustodySink(
        IAmazonS3 client,
        AuditCheckpointCustodyOptions options,
        IClock clock)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));

        if (string.IsNullOrWhiteSpace(options.BucketName))
        {
            throw new ArgumentException("The custody bucket name is required.", nameof(options));
        }
    }

    /// <inheritdoc />
    public bool IsIndependentDurableCustody => true;

    /// <inheritdoc />
    public string ProviderName => "s3-worm";

    /// <summary>Returns the configured custody options.</summary>
    public AuditCheckpointCustodyOptions Options => _options;

    /// <summary>
    /// Builds the deterministic object key for <paramref name="checkpoint"/> keyed on tenant, chain, and entry count
    /// so retries after a database write failure hit the existing-object (412) idempotency path rather than creating a
    /// duplicate immutable object at the same sequence.
    /// </summary>
    public static string BuildObjectKey(AuditCheckpointEnvelope checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        return $"{checkpoint.TenantId.Value:D}/{checkpoint.ChainId}/{checkpoint.EntryCount:D20}.json";
    }

    /// <summary>Serializes <paramref name="checkpoint"/> into deterministic UTF-8 canonical JSON bytes.</summary>
    public static byte[] SerializeCanonicalEnvelope(AuditCheckpointEnvelope checkpoint)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);
        string raw = new JsonObject
        {
            ["algorithm"] = checkpoint.Algorithm,
            ["chain_id"] = checkpoint.ChainId,
            ["checkpoint_id"] = checkpoint.CheckpointId.ToString("D"),
            ["cutoff_at_utc"] = KernelAuditCanonicalHash.FormatTime(checkpoint.CutoffAtUtc),
            ["entry_count"] = checkpoint.EntryCount,
            ["envelope_version"] = checkpoint.EnvelopeVersion,
            ["final_digest"] = checkpoint.FinalDigest,
            ["key_id"] = checkpoint.KeyId,
            ["sealed_at_utc"] = KernelAuditCanonicalHash.FormatTime(checkpoint.SealedAtUtc),
            ["sealed_by"] = checkpoint.SealedBy,
            ["signature_base64"] = checkpoint.SignatureBase64,
            ["tenant_id"] = checkpoint.TenantId.Value.ToString("D"),
        }.ToJsonString();

        return Encoding.UTF8.GetBytes(ContentHash.Canonicalize(raw));
    }

    /// <inheritdoc />
    public async Task<AuditCheckpointEnvelope> PublishAsync(AuditCheckpointEnvelope checkpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkpoint);

        byte[] payload = SerializeCanonicalEnvelope(checkpoint);
        byte[] hash = SHA256.HashData(payload);
        string sha256Hex = Convert.ToHexStringLower(hash);
        string key = BuildObjectKey(checkpoint);
        DateTime retainUntilUtc = _clock.UtcNow.AddDays(_options.RetentionDays).UtcDateTime;

        using var body = new MemoryStream(payload, writable: false);
        var request = new PutObjectRequest
        {
            BucketName = _options.BucketName,
            Key = key,
            InputStream = body,
            AutoCloseStream = false,
            ContentType = "application/json",
            ChecksumSHA256 = Convert.ToBase64String(hash),
            IfNoneMatch = "*",
            ObjectLockMode = ResolveObjectLockMode(_options.ObjectLockMode),
            ObjectLockRetainUntilDate = retainUntilUtc,
        };

        if (!string.IsNullOrWhiteSpace(_options.ServerSideEncryption))
        {
            request.ServerSideEncryptionMethod = ServerSideEncryptionMethod.FindValue(_options.ServerSideEncryption);
        }

        request.Metadata.Add(Sha256MetadataKey, sha256Hex);
        request.Metadata.Add(FinalDigestMetadataKey, checkpoint.FinalDigest);
        request.Metadata.Add("checkpoint-id", checkpoint.CheckpointId.ToString("D"));
        request.Metadata.Add("chain-id", checkpoint.ChainId);
        request.Metadata.Add("key-id", checkpoint.KeyId);

        try
        {
            await _client.PutObjectAsync(request, cancellationToken).ConfigureAwait(false);
            return checkpoint;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.PreconditionFailed)
        {
            return await VerifyExistingObjectMatchesAsync(key, sha256Hex, checkpoint, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<AuditCheckpointEnvelope> VerifyExistingObjectMatchesAsync(
        string key,
        string expectedSha256Hex,
        AuditCheckpointEnvelope checkpoint,
        CancellationToken cancellationToken)
    {
        GetObjectMetadataResponse metadata = await _client
            .GetObjectMetadataAsync(_options.BucketName, key, cancellationToken)
            .ConfigureAwait(false);

        string? storedHex = metadata.Metadata[Sha256MetadataKey];
        if (!string.IsNullOrWhiteSpace(storedHex)
            && string.Equals(storedHex, expectedSha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            return checkpoint;
        }

        string? storedFinalDigest = metadata.Metadata[FinalDigestMetadataKey];
        if (!string.IsNullOrWhiteSpace(storedFinalDigest))
        {
            string? storedCheckpointId = metadata.Metadata["checkpoint-id"];
            bool checkpointIdMatches = string.IsNullOrWhiteSpace(storedCheckpointId)
                || string.Equals(storedCheckpointId, checkpoint.CheckpointId.ToString("D"), StringComparison.OrdinalIgnoreCase);

            if (!string.Equals(storedFinalDigest, checkpoint.FinalDigest, StringComparison.Ordinal)
                || !checkpointIdMatches)
            {
                throw new StorageIntegrityException(
                    $"Audit checkpoint object '{key}' already exists in custody bucket '{_options.BucketName}' with conflicting final digest '{storedFinalDigest}' (expected '{checkpoint.FinalDigest}').");
            }

            // Metadata confirms the same chain state was already sealed; read the stored object back so the caller
            // persists the exact sealed_at, key_id, and signature held in WORM custody.
            return await ReadAndVerifyExistingEnvelopeAsync(key, expectedSha256Hex, checkpoint, cancellationToken).ConfigureAwait(false);
        }

        if (!string.IsNullOrWhiteSpace(storedHex))
        {
            throw new StorageIntegrityException(
                $"Audit checkpoint object '{key}' already exists in custody bucket '{_options.BucketName}' with conflicting SHA-256 '{storedHex}' (expected '{expectedSha256Hex}').");
        }

        return await ReadAndVerifyExistingEnvelopeAsync(key, expectedSha256Hex, checkpoint, cancellationToken).ConfigureAwait(false);
    }

    private async Task<AuditCheckpointEnvelope> ReadAndVerifyExistingEnvelopeAsync(
        string key,
        string expectedSha256Hex,
        AuditCheckpointEnvelope checkpoint,
        CancellationToken cancellationToken)
    {
        using GetObjectResponse existing = await _client
            .GetObjectAsync(_options.BucketName, key, cancellationToken)
            .ConfigureAwait(false);
        using var buffer = new MemoryStream();
        await existing.ResponseStream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        byte[] existingBytes = buffer.ToArray();
        string actualHex = Convert.ToHexStringLower(SHA256.HashData(existingBytes));
        if (string.Equals(actualHex, expectedSha256Hex, StringComparison.OrdinalIgnoreCase))
        {
            return checkpoint;
        }

        if (TryDeserializeCanonicalEnvelope(existingBytes, out AuditCheckpointEnvelope? existingEnvelope)
            && existingEnvelope is not null
            && EnvelopeBindsSameState(existingEnvelope, checkpoint))
        {
            return existingEnvelope;
        }

        throw new StorageIntegrityException(
            $"Audit checkpoint object '{key}' already exists in custody bucket '{_options.BucketName}' with conflicting content SHA-256 '{actualHex}' (expected '{expectedSha256Hex}').");
    }

    private static bool TryDeserializeCanonicalEnvelope(byte[] existingBytes, out AuditCheckpointEnvelope? envelope)
    {
        envelope = null;
        try
        {
            JsonNode? node = JsonNode.Parse(existingBytes);
            if (node is not JsonObject obj)
            {
                return false;
            }

            if (!Guid.TryParse(obj["checkpoint_id"]?.GetValue<string>(), out Guid checkpointId)
                || !Guid.TryParse(obj["tenant_id"]?.GetValue<string>(), out Guid tenantId)
                || !DateTimeOffset.TryParse(
                    obj["cutoff_at_utc"]?.GetValue<string>(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out DateTimeOffset cutoffAtUtc)
                || !DateTimeOffset.TryParse(
                    obj["sealed_at_utc"]?.GetValue<string>(),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind,
                    out DateTimeOffset sealedAtUtc))
            {
                return false;
            }

            string? chainId = obj["chain_id"]?.GetValue<string>();
            long? entryCount = obj["entry_count"]?.GetValue<long>();
            string? finalDigest = obj["final_digest"]?.GetValue<string>();
            string? sealedBy = obj["sealed_by"]?.GetValue<string>();
            string? keyId = obj["key_id"]?.GetValue<string>();
            string? algorithm = obj["algorithm"]?.GetValue<string>();
            string? envelopeVersion = obj["envelope_version"]?.GetValue<string>();
            string? signatureBase64 = obj["signature_base64"]?.GetValue<string>();

            if (entryCount is null
                || string.IsNullOrWhiteSpace(chainId)
                || string.IsNullOrWhiteSpace(finalDigest)
                || string.IsNullOrWhiteSpace(sealedBy)
                || string.IsNullOrWhiteSpace(keyId)
                || string.IsNullOrWhiteSpace(algorithm)
                || string.IsNullOrWhiteSpace(envelopeVersion)
                || string.IsNullOrWhiteSpace(signatureBase64))
            {
                return false;
            }

            envelope = new AuditCheckpointEnvelope(
                checkpointId,
                new TenantId(tenantId),
                chainId,
                entryCount.Value,
                finalDigest,
                cutoffAtUtc,
                sealedAtUtc,
                sealedBy,
                keyId,
                algorithm,
                envelopeVersion,
                signatureBase64);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool EnvelopeBindsSameState(AuditCheckpointEnvelope existing, AuditCheckpointEnvelope expected) =>
        existing.TenantId == expected.TenantId
        && string.Equals(existing.ChainId, expected.ChainId, StringComparison.Ordinal)
        && existing.EntryCount == expected.EntryCount
        && string.Equals(existing.FinalDigest, expected.FinalDigest, StringComparison.Ordinal)
        && existing.CheckpointId == expected.CheckpointId;

    private static ObjectLockMode ResolveObjectLockMode(string mode) =>
        string.Equals(mode, "Governance", StringComparison.OrdinalIgnoreCase)
            ? ObjectLockMode.Governance
            : ObjectLockMode.Compliance;
}
