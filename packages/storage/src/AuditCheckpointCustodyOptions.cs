using System;

namespace Cadence.Storage;

/// <summary>
/// Configuration for <see cref="S3WormAuditCheckpointCustodySink"/> (<c>PLAT-FEAT-703</c> Req 5).
/// Bound from the <c>AuditCheckpointCustody</c> section and <c>CADENCE_AUDIT_CHECKPOINT_CUSTODY_*</c> environment variables.
/// </summary>
public sealed record AuditCheckpointCustodyOptions
{
    /// <summary>Configuration section name (<c>AuditCheckpointCustody</c>).</summary>
    public const string SectionName = "AuditCheckpointCustody";

    /// <summary>Custody provider (<c>s3</c>, <c>minio</c>, or <c>logging</c> in Development/Testing).</summary>
    public const string ProviderEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_PROVIDER";

    /// <summary>Dedicated S3/MinIO bucket storing immutable WORM audit checkpoint envelopes.</summary>
    public const string BucketNameEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_BUCKET";

    /// <summary>AWS region for the custody bucket (default <c>us-east-1</c>).</summary>
    public const string RegionEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_REGION";

    /// <summary>Optional S3-compatible endpoint URL (e.g., MinIO); empty for Amazon S3.</summary>
    public const string ServiceUrlEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_SERVICE_URL";

    /// <summary>Optional path-style addressing override; defaults to true when <see cref="ServiceUrl"/> is set.</summary>
    public const string ForcePathStyleEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_FORCE_PATH_STYLE";

    /// <summary>Server-side encryption algorithm for custody objects (default <c>AES256</c>).</summary>
    public const string ServerSideEncryptionEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_SSE";

    /// <summary>S3 Object Lock retention mode (<c>Compliance</c> default in production, or <c>Governance</c>).</summary>
    public const string ObjectLockModeEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_OBJECT_LOCK_MODE";

    /// <summary>S3 Object Lock retention duration in days (minimum 365 outside Development/Testing; default 3650).</summary>
    public const string RetentionDaysEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_RETENTION_DAYS";

    /// <summary>Optional explicit AWS access key ID for the isolated custody bucket.</summary>
    public const string AccessKeyIdEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_ACCESS_KEY_ID";

    /// <summary>Optional explicit AWS secret access key for the isolated custody bucket.</summary>
    public const string SecretAccessKeyEnvironmentVariable = "CADENCE_AUDIT_CHECKPOINT_CUSTODY_SECRET_ACCESS_KEY"; // pragma: allowlist secret

    /// <summary>Minimum allowed Object Lock retention duration (days) outside Development and Testing.</summary>
    public const int MinimumProductionRetentionDays = 365;

    /// <summary>Default Object Lock retention duration (days — 10 years).</summary>
    public const int DefaultRetentionDays = 3650;

    /// <summary>Custody provider (<c>s3</c> or <c>minio</c>).</summary>
    public string? Provider { get; init; }

    /// <summary>Dedicated S3/MinIO bucket name for audit checkpoints.</summary>
    public string BucketName { get; init; } = string.Empty;

    /// <summary>AWS region (default <c>us-east-1</c>).</summary>
    public string Region { get; init; } = "us-east-1";

    /// <summary>Optional S3-compatible endpoint URL (required for <c>minio</c>).</summary>
    public string? ServiceUrl { get; init; }

    /// <summary>Optional path-style addressing flag.</summary>
    public bool? ForcePathStyle { get; init; }

    /// <summary>Server-side encryption method (default <c>AES256</c>).</summary>
    public string? ServerSideEncryption { get; init; } = "AES256";

    /// <summary>S3 Object Lock mode (<c>Compliance</c> or <c>Governance</c>).</summary>
    public string ObjectLockMode { get; init; } = "Compliance";

    /// <summary>Object Lock retention period in days.</summary>
    public int RetentionDays { get; init; } = DefaultRetentionDays;

    /// <summary>Optional AWS access key ID.</summary>
    public string? AccessKeyId { get; init; }

    /// <summary>Optional AWS secret access key.</summary>
    public string? SecretAccessKey { get; init; }

    /// <summary>Converts these custody options into <see cref="S3StorageOptions"/> for S3 client construction.</summary>
    public S3StorageOptions ToS3StorageOptions() => new()
    {
        BucketName = BucketName,
        Region = Region,
        ServiceUrl = ServiceUrl,
        ForcePathStyle = ForcePathStyle,
        ServerSideEncryption = ServerSideEncryption,
        AccessKeyId = AccessKeyId,
        SecretAccessKey = SecretAccessKey,
    };

    /// <summary>Validates custody options and throws <see cref="InvalidOperationException"/> when incomplete or insecure.</summary>
    public void Validate(bool requireProductionMinimums)
    {
        string normalizedProvider = (Provider ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedProvider is not ("s3" or "minio"))
        {
            throw new InvalidOperationException(
                $"Audit checkpoint custody provider '{Provider}' is invalid. Configure {ProviderEnvironmentVariable} as 's3' or 'minio'.");
        }

        if (string.IsNullOrWhiteSpace(BucketName))
        {
            throw new InvalidOperationException(
                $"Audit checkpoint custody bucket name is required. Configure {BucketNameEnvironmentVariable}.");
        }

        if (string.IsNullOrWhiteSpace(Region))
        {
            throw new InvalidOperationException(
                $"Audit checkpoint custody region is required. Configure {RegionEnvironmentVariable}.");
        }

        if (normalizedProvider == "minio" && string.IsNullOrWhiteSpace(ServiceUrl))
        {
            throw new InvalidOperationException(
                $"Audit checkpoint custody provider 'minio' requires {ServiceUrlEnvironmentVariable}.");
        }

        if (string.IsNullOrEmpty(AccessKeyId) != string.IsNullOrEmpty(SecretAccessKey))
        {
            throw new InvalidOperationException(
                $"{AccessKeyIdEnvironmentVariable} and {SecretAccessKeyEnvironmentVariable} must be set together or not at all.");
        }

        if (!string.Equals(ObjectLockMode, "Compliance", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(ObjectLockMode, "Governance", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Unsupported S3 Object Lock mode '{ObjectLockMode}'. Configure {ObjectLockModeEnvironmentVariable} as 'Compliance' or 'Governance'.");
        }

        int minRetention = requireProductionMinimums ? MinimumProductionRetentionDays : 1;
        if (RetentionDays < minRetention)
        {
            throw new InvalidOperationException(
                $"Audit checkpoint custody retention ({RetentionDays} days) must be at least {minRetention} days. Configure {RetentionDaysEnvironmentVariable}.");
        }
    }
}
