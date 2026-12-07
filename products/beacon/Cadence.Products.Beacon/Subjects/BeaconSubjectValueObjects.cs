using System;

using Cadence.Core.GxP.Identity;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>Validated clinical study code value object for Beacon subject records.</summary>
public readonly record struct BeaconStudyCode
{
    public string Value { get; }

    public BeaconStudyCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Study code cannot be empty or whitespace.", nameof(value));
        }

        if (value.Length > 255)
        {
            throw new ArgumentException("Study code cannot exceed 255 characters.", nameof(value));
        }

        Value = value;
    }

    public override string ToString() => Value;
}

/// <summary>Validated clinical site code value object for Beacon subject records.</summary>
public readonly record struct BeaconSiteCode
{
    public string Value { get; }

    public BeaconSiteCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Site code cannot be empty or whitespace when provided.", nameof(value));
        }

        if (value.Length > 255)
        {
            throw new ArgumentException("Site code cannot exceed 255 characters.", nameof(value));
        }

        Value = value;
    }

    public override string ToString() => Value;
}

/// <summary>Validated study-local participant subject code value object.</summary>
public readonly record struct BeaconSubjectCode
{
    public string Value { get; }

    public BeaconSubjectCode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Subject code cannot be empty or whitespace.", nameof(value));
        }

        if (value.Length > 255)
        {
            throw new ArgumentException("Subject code cannot exceed 255 characters.", nameof(value));
        }

        Value = value;
    }

    public override string ToString() => Value;
}

/// <summary>Surrogate primary key for <see cref="ClinicalSubject"/> mapping to Kernel <see cref="ClinicalParticipantId"/>.</summary>
public readonly record struct BeaconSubjectId(Guid Value)
{
    public static BeaconSubjectId New() => new(Guid.CreateVersion7());

    public ClinicalParticipantId AsParticipantId() => new(Value);

    public override string ToString() => Value.ToString("D");
}

/// <summary>Surrogate primary key for <see cref="SubjectConsent"/>.</summary>
public readonly record struct SubjectConsentId(Guid Value)
{
    public static SubjectConsentId New() => new(Guid.CreateVersion7());

    public override string ToString() => Value.ToString("D");
}

/// <summary>Embedded reference to the consented protocol version (<c>protocol_version</c> ComplexType).</summary>
public sealed record ProtocolVersionRef(BeaconStudyCode StudyCode, string VersionTag, int VersionIndex);
