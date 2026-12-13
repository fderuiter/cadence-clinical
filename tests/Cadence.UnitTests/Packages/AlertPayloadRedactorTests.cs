using System;
using System.Collections.Generic;

using Cadence.Telemetry;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Packages;

/// <summary>
/// Unit tests for <see cref="AllowlistAlertPayloadRedactor"/> verifying strict allowlisting and PHI/secret scrubbing
/// on operational alert payloads (<c>CORE-FEAT-758</c>).
/// </summary>
public sealed class AlertPayloadRedactorTests
{
    private readonly AllowlistAlertPayloadRedactor _redactor = new();
    private static readonly DateTimeOffset FixedTimestamp = new(2026, 12, 12, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Redact_PreservesAllowlistedOperationalFields_AndStripsNonAllowlistedPhiAndSecretAttributes()
    {
        var input = new AlertPayloadInput(
            AlertId: "alert-001",
            CorrelationId: "corr-2026-12-12-abcdef01",
            ServiceName: "cadence-platform-host",
            OperationFamily: "ClinicalWrites",
            Severity: "Critical",
            Category: "readiness.degraded",
            Summary: "Kernel write operations degraded due to validation check failure.",
            OccurredAtUtc: FixedTimestamp,
            Attributes: new Dictionary<string, string?>
            {
                ["host_name"] = "cadence-platform-host",
                ["operation_family"] = "ClinicalWrites",
                ["dependency_name"] = "kernel-validation",
                ["subject_name"] = "Jane Doe",
                ["patient_dob"] = "1984-05-12",
                ["authorization"] = "Bearer super-secret-token-value",
                ["database_password"] = "hunter2",
            });

        RedactedAlertPayload result = _redactor.Redact(input);

        result.AlertId.Should().Be("alert-001");
        result.Severity.Should().Be("Critical");
        result.CorrelationId.Should().Be("corr-2026-12-12-abcdef01");
        result.SafeAttributes.Should().ContainKeys("host_name", "operation_family", "dependency_name");
        result.SafeAttributes.Should().NotContainKeys("subject_name", "patient_dob", "authorization", "database_password");
        result.StrippedAttributeCount.Should().Be(4);
    }

    [Fact]
    public void Redact_ScrubsSecretsTokensConnectionStringsEmailsAndSsnsFromSummaryAndAllowedAttributes()
    {
        // Assemble a verifiably synthetic 3-segment JWT-shaped token at runtime (no real credentials or static token literal).
        string syntheticJwt = string.Join(
            '.',
            "eyJ" + "syntheticHeader0001",
            "syntheticPayload0001",
            "syntheticSignature01");
        string syntheticApiKey = "sk_" + "test_synthetic_0123456789";

        var input = new AlertPayloadInput(
            AlertId: "alert-002",
            CorrelationId: "Bearer secret-in-corr",
            ServiceName: "cadence-platform-host",
            OperationFamily: "ConfigurationActivation",
            Severity: "Critical",
            Category: "config.rejected",
            Summary: $"Failed for jane.doe@clinic.org SSN 123-45-6789 using Bearer {syntheticJwt} and Password=MySecretPass!; Host=db.internal; patient_name=JohnSmith api_key={syntheticApiKey}",
            OccurredAtUtc: FixedTimestamp,
            Attributes: new Dictionary<string, string?>
            {
                ["error_code"] = "K.Config.SecretUnreachable",
                ["host_name"] = "Host=prod-db;Password=supersecret",
            });

        RedactedAlertPayload result = _redactor.Redact(input);

        result.CorrelationId.Should().NotContain("secret-in-corr");
        result.SafeSummary.Should().NotContain("jane.doe@clinic.org");
        result.SafeSummary.Should().NotContain("123-45-6789");
        result.SafeSummary.Should().NotContain("syntheticHeader0001");
        result.SafeSummary.Should().NotContain("syntheticPayload0001");
        result.SafeSummary.Should().NotContain("MySecretPass");
        result.SafeSummary.Should().NotContain("JohnSmith");
        result.SafeSummary.Should().NotContain(syntheticApiKey);
        result.SafeSummary.Should().Contain("[REDACTED]");
        result.SafeAttributes["host_name"].Should().NotContain("supersecret");
    }
}
