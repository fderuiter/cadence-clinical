using System;

namespace Cadence.Apps.Interop.Domain;

public class EhrEndpointRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString();
    public string StudyId { get; set; } = string.Empty;
    public string? SiteId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string SystemType { get; set; } = "SMART_FHIR_GENERIC";
    public string FhirBaseUrl { get; set; } = string.Empty;
    public string TokenUrl { get; set; } = string.Empty;
    public string ClientId { get; set; } = string.Empty;
    public string? PublicKeyJwksUrl { get; set; }

    /// <summary>
    /// Names the tenant-scoped server-side private key that signs this endpoint's SMART client assertions
    /// (configuration <c>SmartSigningKeys:&lt;tenantId&gt;:&lt;ref&gt;</c>); the key itself is never stored here (#5436).
    /// </summary>
    public string? SigningKeyRef { get; set; }

    /// <summary>The <c>kid</c> the EHR knows the key by, published in this client's JWKS.</summary>
    public string? SigningKeyId { get; set; }

    public string ScopesJson { get; set; } = "[]";
    public int PollingIntervalSec { get; set; } = 300;
    public bool IsActive { get; set; } = true;
    public DateTimeOffset? LastPolledAt { get; set; }
    public required DateTimeOffset CreatedAt { get; set; }
    public required string CreatedBy { get; set; }
    public string ReasonForChange { get; set; } = "Hospital EHR endpoint configuration";
    public int VersionIndex { get; set; } = 1;
}
