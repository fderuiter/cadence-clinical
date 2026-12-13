using System;
using System.Text.Json;

using Cadence.Kernel;
using Cadence.Kernel.Commands;
using Cadence.Kernel.Identity;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for patient identity command PII hygiene, serialization contracts, and error semantics
/// (<c>WORK-FEAT-739..742</c>).
/// </summary>
public sealed class PatientIdentityCommandTests
{
    [Fact]
    public void RegisterPatient_SerializationAndToString_NeverLeakDirectIdentifiers()
    {
        var tenant = TenantId.New();
        var participant = ParticipantId.New();
        var typeId = Guid.CreateVersion7();
        const string sensitiveGivenName = "FlorenceNightingaleSensitive";
        const string sensitiveMrn = "MRN-9988776655";

        var command = new RegisterPatient(
            tenant,
            participant,
            new IdentityDetails
            {
                GivenName = sensitiveGivenName,
                FamilyName = "SensitiveFamily",
                Email = "florence.sensitive@hospital.test",
            },
            [new PatientIdentifierInput(typeId, sensitiveMrn, null, IsPreferred: true)],
            IdempotencyKey: "reg-001",
            ReasonForChange: "Initial intake");

        var json = JsonSerializer.Serialize(command);
        json.Should().NotContain(sensitiveGivenName);
        json.Should().NotContain(sensitiveMrn);
        json.Should().NotContain("florence.sensitive@hospital.test");

        var formatted = command.ToString();
        formatted.Should().NotContain(sensitiveGivenName);
        formatted.Should().NotContain(sensitiveMrn);
    }

    [Fact]
    public void PatientIdentifierInput_ToString_AndJsonSerialization_OmitRawValue()
    {
        var input = new PatientIdentifierInput(
            Guid.CreateVersion7(),
            "SSN-123-45-6789",
            Guid.CreateVersion7(),
            IsPreferred: true);

        input.ToString().Should().NotContain("SSN-123-45-6789");
        JsonSerializer.Serialize(input).Should().NotContain("SSN-123-45-6789");
    }

    [Fact]
    public void PatientIdentityCapabilities_ExposeExpectedTokens()
    {
        PatientIdentityCapabilities.ConfigureIdentifierType.Should().Be("patient.identifier_type.configure");
        PatientIdentityCapabilities.RegisterPatient.Should().Be("patient.register");
        PatientIdentityCapabilities.ManageIdentifier.Should().Be("patient.identifier.manage");
        PatientIdentityCapabilities.WithdrawIdentifier.Should().Be("patient.identifier.withdraw");
        PatientIdentityCapabilities.ConsolidatePatients.Should().Be("patient.consolidate");
        PatientIdentityCapabilities.SearchPatients.Should().Be("patient.search");
        PatientIdentityCapabilities.RevealPersonName.Should().Be("identity.person.reveal");
    }
}
