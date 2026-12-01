using System;

using Cadence.Database.Temporal;

using NpgsqlTypes;

namespace Cadence.Apps.Knowledge.Domain;

public class TrainingCertificate
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string AssignmentId { get; set; } = string.Empty;
    public string? BatchTransactionId { get; set; }
    public string SignerName { get; set; } = string.Empty;
    public string SignerRole { get; set; } = string.Empty;
    public string Meaning { get; set; } = string.Empty;
    public string Sha256Seal { get; set; } = string.Empty;
    public string EtmfArtifactId { get; set; } = "05.02.04";
    public required DateTimeOffset CreatedAt { get; set; }
}
