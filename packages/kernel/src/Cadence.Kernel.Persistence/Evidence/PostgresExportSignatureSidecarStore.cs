using System;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Exports;
using Cadence.Kernel.Persistence.Background;
using Cadence.Kernel.Persistence.Tenancy;
using Cadence.Kernel.Time;

using Npgsql;

namespace Cadence.Kernel.Persistence.Evidence;

/// <summary>
/// Durable PostgreSQL implementation of <see cref="IExportSignatureSidecarStore"/> backed by
/// <c>kernel.export_signature_sidecars</c> with forced tenant RLS and insert-only immutability (<c>CORE-NFR-710</c>).
/// </summary>
internal sealed class PostgresExportSignatureSidecarStore(
    KernelConnectionString connectionString,
    IClock? clock = null) : IExportSignatureSidecarStore
{
    private readonly IClock _clock = clock ?? SystemClock.Instance;

    private const string InsertSidecarSql = """
        INSERT INTO kernel.export_signature_sidecars
            (id, tenant_id, study_id, artifact_version_id, payload_sha256, content_type, subject_ref,
             generated_at_utc, valid_at_utc, known_at_utc, disclosure, hidden_more_exist,
             key_id, algorithm, envelope_version, signature_base64, created_at_utc)
        VALUES
            (@id, @tenant_id, @study_id, @artifact_version_id, @payload_sha256, @content_type, @subject_ref,
             @generated_at_utc, @valid_at_utc, @known_at_utc, @disclosure, @hidden_more_exist,
             @key_id, @algorithm, @envelope_version, @signature_base64, @created_at_utc)
        ON CONFLICT (tenant_id, study_id, artifact_version_id) DO NOTHING
        """;

    private const string SelectSidecarSql = """
        SELECT payload_sha256, content_type, subject_ref,
               generated_at_utc, valid_at_utc, known_at_utc,
               disclosure, hidden_more_exist,
               key_id, algorithm, envelope_version, signature_base64
        FROM kernel.export_signature_sidecars
        WHERE tenant_id = @tenant_id
          AND study_id = @study_id
          AND artifact_version_id = @artifact_version_id
        LIMIT 1
        """;

    /// <inheritdoc />
    public async Task StoreAsync(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        ProtectedExportSignatureEnvelope envelope,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(envelope);

        DateTimeOffset createdAtUtc = KernelTimestamps.ToStoredPrecision(_clock.UtcNow);
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalTenantAsync(connection, transaction, tenant.Value.ToString("D"), cancellationToken).ConfigureAwait(false);

        await using (var cmd = new NpgsqlCommand(InsertSidecarSql, connection, transaction))
        {
            cmd.Parameters.AddWithValue("id", Guid.CreateVersion7(createdAtUtc));
            cmd.Parameters.AddWithValue("tenant_id", tenant.Value);
            cmd.Parameters.AddWithValue("study_id", studyId.Value);
            cmd.Parameters.AddWithValue("artifact_version_id", versionId.Value);
            cmd.Parameters.AddWithValue("payload_sha256", envelope.PayloadSha256);
            cmd.Parameters.AddWithValue("content_type", envelope.ContentType);
            cmd.Parameters.AddWithValue("subject_ref", envelope.SubjectRef);
            cmd.Parameters.AddWithValue("generated_at_utc", KernelTimestamps.ToStoredPrecision(envelope.GeneratedAtUtc));
            cmd.Parameters.AddWithValue("valid_at_utc", KernelTimestamps.ToStoredPrecision(envelope.ValidAtUtc));
            cmd.Parameters.AddWithValue("known_at_utc", KernelTimestamps.ToStoredPrecision(envelope.KnownAtUtc));
            cmd.Parameters.AddWithValue("disclosure", envelope.Disclosure);
            cmd.Parameters.AddWithValue("hidden_more_exist", envelope.HiddenMoreExist);
            cmd.Parameters.AddWithValue("key_id", envelope.KeyId);
            cmd.Parameters.AddWithValue("algorithm", envelope.Algorithm);
            cmd.Parameters.AddWithValue("envelope_version", envelope.EnvelopeVersion);
            cmd.Parameters.AddWithValue("signature_base64", envelope.SignatureBase64);
            cmd.Parameters.AddWithValue("created_at_utc", createdAtUtc);
            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }

        await SetLocalTenantAsync(connection, transaction, string.Empty, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProtectedExportSignatureEnvelope?> TryGetAsync(
        TenantId tenant,
        StudyId studyId,
        ArtifactVersionId versionId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString.Value);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await SetLocalTenantAsync(connection, transaction, tenant.Value.ToString("D"), cancellationToken).ConfigureAwait(false);

        ProtectedExportSignatureEnvelope? envelope = null;
        await using (var cmd = new NpgsqlCommand(SelectSidecarSql, connection, transaction))
        {
            cmd.Parameters.AddWithValue("tenant_id", tenant.Value);
            cmd.Parameters.AddWithValue("study_id", studyId.Value);
            cmd.Parameters.AddWithValue("artifact_version_id", versionId.Value);

            await using NpgsqlDataReader reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                envelope = new ProtectedExportSignatureEnvelope(
                    PayloadSha256: reader.GetString(0),
                    ContentType: reader.GetString(1),
                    SubjectRef: reader.GetString(2),
                    GeneratedAtUtc: reader.GetFieldValue<DateTimeOffset>(3).ToUniversalTime(),
                    ValidAtUtc: reader.GetFieldValue<DateTimeOffset>(4).ToUniversalTime(),
                    KnownAtUtc: reader.GetFieldValue<DateTimeOffset>(5).ToUniversalTime(),
                    Disclosure: reader.GetString(6),
                    HiddenMoreExist: reader.GetBoolean(7),
                    KeyId: reader.GetString(8),
                    Algorithm: reader.GetString(9),
                    EnvelopeVersion: reader.GetString(10),
                    SignatureBase64: reader.GetString(11));
            }
        }

        await SetLocalTenantAsync(connection, transaction, string.Empty, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return envelope;
    }

    private static async Task SetLocalTenantAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        string value,
        CancellationToken cancellationToken)
    {
        await using var cmd = new NpgsqlCommand("SELECT pg_catalog.set_config(@name, @value, true)", connection, transaction);
        cmd.Parameters.AddWithValue("name", TenantIsolationSql.TenantSetting);
        cmd.Parameters.AddWithValue("value", value);
        await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
