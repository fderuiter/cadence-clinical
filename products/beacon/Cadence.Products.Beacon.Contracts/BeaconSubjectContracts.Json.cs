using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Cadence.Products.Beacon.Contracts;

internal static class BeaconWireJsonHelpers
{
    internal static string? ReadOptionalString(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop))
            {
                return prop.ValueKind == JsonValueKind.Null ? null : prop.GetString();
            }
        }

        return null;
    }

    internal static bool ReadBool(JsonElement root, bool defaultValue, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                return prop.GetBoolean();
            }
        }

        return defaultValue;
    }

    internal static int ReadInt(JsonElement root, int defaultValue, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.TryGetInt32(out int val))
            {
                return val;
            }
        }

        return defaultValue;
    }

    internal static long ReadLong(JsonElement root, long defaultValue, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.TryGetInt64(out long val))
            {
                return val;
            }
        }

        return defaultValue;
    }

    internal static Guid? ReadOptionalGuid(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String && prop.TryGetGuid(out Guid g))
            {
                return g;
            }
        }

        return null;
    }

    internal static DateTimeOffset? ReadOptionalDateTimeOffset(JsonElement root, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind == JsonValueKind.String && prop.TryGetDateTimeOffset(out DateTimeOffset dto))
            {
                return dto;
            }
        }

        return null;
    }

    internal static T? ReadChild<T>(JsonElement root, JsonSerializerOptions options, params string[] names)
    {
        foreach (string name in names)
        {
            if (root.TryGetProperty(name, out JsonElement prop) && prop.ValueKind != JsonValueKind.Null)
            {
                return JsonSerializer.Deserialize<T>(prop.GetRawText(), options);
            }
        }

        return default;
    }

    internal static void WriteOptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }
}

/// <summary>JSON converter for <see cref="ProtocolVersionPayload"/> accepting <c>study_key</c> and <c>study_id</c>.</summary>
public sealed class ProtocolVersionPayloadJsonConverter : JsonConverter<ProtocolVersionPayload>
{
    /// <inheritdoc />
    public override ProtocolVersionPayload Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string versionTag = BeaconWireJsonHelpers.ReadOptionalString(root, "version_tag", "versionTag", "VersionTag") ?? string.Empty;
        int versionIndex = BeaconWireJsonHelpers.ReadInt(root, 0, "version_index", "versionIndex", "VersionIndex");
        return new ProtocolVersionPayload(studyKey, versionTag, versionIndex);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, ProtocolVersionPayload value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("study_id", value.StudyKey);
        writer.WriteString("version_tag", value.VersionTag);
        writer.WriteNumber("version_index", value.VersionIndex);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectCreateRequest"/>.</summary>
public sealed class SubjectCreateRequestJsonConverter : JsonConverter<SubjectCreateRequest>
{
    /// <inheritdoc />
    public override SubjectCreateRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string? subjectCode = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_code", "subjectCode", "SubjectCode", "subject_key", "subjectKey", "subject_id", "subjectId");
        string? studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId");
        string? siteKey = BeaconWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        bool icfSigned = BeaconWireJsonHelpers.ReadBool(root, false, "icf_signed", "icfSigned", "IcfSigned");
        DateTimeOffset? icfSignedDate = BeaconWireJsonHelpers.ReadOptionalDateTimeOffset(root, "icf_signed_date", "icfSignedDate", "IcfSignedDate");
        var pv = BeaconWireJsonHelpers.ReadChild<ProtocolVersionPayload>(root, options, "protocol_version", "protocolVersion", "ProtocolVersion");
        var demographics = BeaconWireJsonHelpers.ReadChild<DemographicsPayload>(root, options, "demographics", "Demographics");
        var stratFactors = BeaconWireJsonHelpers.ReadChild<IReadOnlyDictionary<string, object?>>(root, options, "strat_factors", "stratFactors", "StratFactors");
        string? changeReason = BeaconWireJsonHelpers.ReadOptionalString(root, "change_reason", "changeReason", "ChangeReason");
        return new SubjectCreateRequest(subjectCode, studyKey, siteKey, demographics, stratFactors, icfSigned, icfSignedDate, pv, changeReason);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectCreateRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        BeaconWireJsonHelpers.WriteOptionalString(writer, "subject_code", value.SubjectCode);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "study_id", value.StudyKey);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "site_id", value.SiteKey);
        writer.WriteBoolean("icf_signed", value.IcfSigned);
        if (value.IcfSignedDate is { } signedAt)
        {
            writer.WriteString("icf_signed_date", signedAt);
        }
        else
        {
            writer.WriteNull("icf_signed_date");
        }

        writer.WritePropertyName("protocol_version");
        JsonSerializer.Serialize(writer, value.ProtocolVersion, options);
        writer.WritePropertyName("demographics");
        JsonSerializer.Serialize(writer, value.Demographics, options);
        writer.WritePropertyName("strat_factors");
        JsonSerializer.Serialize(writer, value.StratFactors, options);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "change_reason", value.ChangeReason);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectSiteAssignmentRequest"/>.</summary>
public sealed class SubjectSiteAssignmentRequestJsonConverter : JsonConverter<SubjectSiteAssignmentRequest>
{
    /// <inheritdoc />
    public override SubjectSiteAssignmentRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        string? siteKey = BeaconWireJsonHelpers.ReadOptionalString(doc.RootElement, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        return new SubjectSiteAssignmentRequest(siteKey);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectSiteAssignmentRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        BeaconWireJsonHelpers.WriteOptionalString(writer, "site_id", value.SiteKey);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectReconsentRequest"/>.</summary>
public sealed class SubjectReconsentRequestJsonConverter : JsonConverter<SubjectReconsentRequest>
{
    /// <inheritdoc />
    public override SubjectReconsentRequest Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string subjectKey = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_key", "subjectKey", "SubjectKey", "subject_id", "subjectId", "SubjectId") ?? string.Empty;
        string studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string protocolVersion = BeaconWireJsonHelpers.ReadOptionalString(root, "protocol_version", "protocolVersion", "ProtocolVersion") ?? string.Empty;
        int versionIndex = BeaconWireJsonHelpers.ReadInt(root, 2, "version_index", "versionIndex", "VersionIndex");
        bool icfSigned = BeaconWireJsonHelpers.ReadBool(root, true, "icf_signed", "icfSigned", "IcfSigned");
        string sigType = BeaconWireJsonHelpers.ReadOptionalString(root, "signature_type", "signatureType", "SignatureType") ?? "ECONSENT";
        return new SubjectReconsentRequest(subjectKey, studyKey, protocolVersion, versionIndex, icfSigned, sigType);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectReconsentRequest value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("subject_id", value.SubjectKey);
        writer.WriteString("study_id", value.StudyKey);
        writer.WriteString("protocol_version", value.ProtocolVersion);
        writer.WriteNumber("version_index", value.VersionIndex);
        writer.WriteBoolean("icf_signed", value.IcfSigned);
        writer.WriteString("signature_type", value.SignatureType);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectConsentResponse"/>.</summary>
public sealed class SubjectConsentResponseJsonConverter : JsonConverter<SubjectConsentResponse>
{
    /// <inheritdoc />
    public override SubjectConsentResponse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        Guid id = BeaconWireJsonHelpers.ReadOptionalGuid(root, "id", "Id") ?? Guid.Empty;
        string subjectKey = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_key", "subjectKey", "SubjectKey", "subject_id", "subjectId", "SubjectId") ?? string.Empty;
        ProtocolVersionPayload pv = BeaconWireJsonHelpers.ReadChild<ProtocolVersionPayload>(root, options, "protocol_version", "protocolVersion", "ProtocolVersion")
            ?? new ProtocolVersionPayload(string.Empty, string.Empty, 0);
        bool icfSigned = BeaconWireJsonHelpers.ReadBool(root, false, "icf_signed", "icfSigned", "IcfSigned");
        DateTimeOffset? icfSignedDate = BeaconWireJsonHelpers.ReadOptionalDateTimeOffset(root, "icf_signed_date", "icfSignedDate", "IcfSignedDate");
        bool requiresReconsent = BeaconWireJsonHelpers.ReadBool(root, false, "requires_reconsent", "requiresReconsent", "RequiresReconsent");
        bool isPaperOverride = BeaconWireJsonHelpers.ReadBool(root, false, "is_paper_override", "isPaperOverride", "IsPaperOverride");
        long version = BeaconWireJsonHelpers.ReadLong(root, 0, "version", "Version");
        return new SubjectConsentResponse(id, subjectKey, pv, icfSigned, icfSignedDate, requiresReconsent, isPaperOverride, version);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectConsentResponse value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("subject_id", value.SubjectKey);
        writer.WritePropertyName("protocol_version");
        JsonSerializer.Serialize(writer, value.ProtocolVersion, options);
        writer.WriteBoolean("icf_signed", value.IcfSigned);
        if (value.IcfSignedDate is { } signedAt)
        {
            writer.WriteString("icf_signed_date", signedAt);
        }
        else
        {
            writer.WriteNull("icf_signed_date");
        }

        writer.WriteBoolean("requires_reconsent", value.RequiresReconsent);
        writer.WriteBoolean("is_paper_override", value.IsPaperOverride);
        writer.WriteNumber("version", value.Version);
        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectResponse"/>.</summary>
public sealed class SubjectResponseJsonConverter : JsonConverter<SubjectResponse>
{
    /// <inheritdoc />
    public override SubjectResponse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        Guid id = BeaconWireJsonHelpers.ReadOptionalGuid(root, "id", "Id") ?? Guid.Empty;
        string subjectKey = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_key", "subjectKey", "SubjectKey", "subject_id", "subjectId", "SubjectId") ?? string.Empty;
        string studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string? siteKey = BeaconWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        int enrollmentIndex = BeaconWireJsonHelpers.ReadInt(root, 0, "enrollment_index", "enrollmentIndex", "EnrollmentIndex");
        string status = BeaconWireJsonHelpers.ReadOptionalString(root, "status", "Status") ?? string.Empty;
        var demographics = BeaconWireJsonHelpers.ReadChild<IReadOnlyDictionary<string, object?>>(root, options, "demographics", "Demographics");
        var stratFactors = BeaconWireJsonHelpers.ReadChild<IReadOnlyDictionary<string, object?>>(root, options, "strat_factors", "stratFactors", "StratFactors")
            ?? new Dictionary<string, object?>();
        long version = BeaconWireJsonHelpers.ReadLong(root, 0, "version", "Version");
        Guid? kernelEnrollmentId = BeaconWireJsonHelpers.ReadOptionalGuid(root, "kernel_enrollment_id", "kernelEnrollmentId", "KernelEnrollmentId");
        return new SubjectResponse(id, subjectKey, studyKey, siteKey, enrollmentIndex, status, demographics, stratFactors, version, kernelEnrollmentId);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectResponse value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("subject_id", value.SubjectKey);
        writer.WriteString("study_id", value.StudyKey);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "site_id", value.SiteKey);
        writer.WriteNumber("enrollment_index", value.EnrollmentIndex);
        writer.WriteString("status", value.Status);
        writer.WritePropertyName("demographics");
        JsonSerializer.Serialize(writer, value.Demographics, options);
        writer.WritePropertyName("strat_factors");
        JsonSerializer.Serialize(writer, value.StratFactors, options);
        writer.WriteNumber("version", value.Version);
        if (value.KernelEnrollmentId is { } enrollmentId)
        {
            writer.WriteString("kernel_enrollment_id", enrollmentId);
        }
        else
        {
            writer.WriteNull("kernel_enrollment_id");
        }

        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="SubjectDetailResponse"/>.</summary>
public sealed class SubjectDetailResponseJsonConverter : JsonConverter<SubjectDetailResponse>
{
    /// <inheritdoc />
    public override SubjectDetailResponse Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        Guid id = BeaconWireJsonHelpers.ReadOptionalGuid(root, "id", "Id") ?? Guid.Empty;
        string subjectKey = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_key", "subjectKey", "SubjectKey", "subject_id", "subjectId", "SubjectId") ?? string.Empty;
        string studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string? siteKey = BeaconWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        int enrollmentIndex = BeaconWireJsonHelpers.ReadInt(root, 0, "enrollment_index", "enrollmentIndex", "EnrollmentIndex");
        string status = BeaconWireJsonHelpers.ReadOptionalString(root, "status", "Status") ?? string.Empty;
        var demographics = BeaconWireJsonHelpers.ReadChild<IReadOnlyDictionary<string, object?>>(root, options, "demographics", "Demographics");
        var stratFactors = BeaconWireJsonHelpers.ReadChild<IReadOnlyDictionary<string, object?>>(root, options, "strat_factors", "stratFactors", "StratFactors")
            ?? new Dictionary<string, object?>();
        long version = BeaconWireJsonHelpers.ReadLong(root, 0, "version", "Version");
        string? arm = BeaconWireJsonHelpers.ReadOptionalString(root, "arm", "Arm");
        Guid? kernelEnrollmentId = BeaconWireJsonHelpers.ReadOptionalGuid(root, "kernel_enrollment_id", "kernelEnrollmentId", "KernelEnrollmentId");
        var consents = BeaconWireJsonHelpers.ReadChild<IReadOnlyList<SubjectConsentResponse>>(root, options, "consents", "Consents");
        return new SubjectDetailResponse(id, subjectKey, studyKey, siteKey, enrollmentIndex, status, demographics, stratFactors, version, arm, kernelEnrollmentId, consents);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, SubjectDetailResponse value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("id", value.Id);
        writer.WriteString("subject_id", value.SubjectKey);
        writer.WriteString("study_id", value.StudyKey);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "site_id", value.SiteKey);
        writer.WriteNumber("enrollment_index", value.EnrollmentIndex);
        writer.WriteString("status", value.Status);
        writer.WritePropertyName("demographics");
        JsonSerializer.Serialize(writer, value.Demographics, options);
        writer.WritePropertyName("strat_factors");
        JsonSerializer.Serialize(writer, value.StratFactors, options);
        writer.WriteNumber("version", value.Version);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "arm", value.Arm);
        if (value.KernelEnrollmentId is { } enrollmentId)
        {
            writer.WriteString("kernel_enrollment_id", enrollmentId);
        }
        else
        {
            writer.WriteNull("kernel_enrollment_id");
        }

        if (value.Consents is null)
        {
            writer.WriteNull("consents");
        }
        else
        {
            writer.WritePropertyName("consents");
            JsonSerializer.Serialize(writer, value.Consents, options);
        }

        writer.WriteEndObject();
    }
}

/// <summary>JSON converter for <see cref="EConsentCompletedEvent"/>.</summary>
public sealed class EConsentCompletedEventJsonConverter : JsonConverter<EConsentCompletedEvent>
{
    /// <inheritdoc />
    public override EConsentCompletedEvent Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        using JsonDocument doc = JsonDocument.ParseValue(ref reader);
        JsonElement root = doc.RootElement;
        string subjectKey = BeaconWireJsonHelpers.ReadOptionalString(root, "subject_key", "subjectKey", "SubjectKey", "subject_id", "subjectId", "SubjectId") ?? string.Empty;
        string studyKey = BeaconWireJsonHelpers.ReadOptionalString(root, "study_key", "studyKey", "StudyKey", "study_id", "studyId", "StudyId") ?? string.Empty;
        string? siteKey = BeaconWireJsonHelpers.ReadOptionalString(root, "site_key", "siteKey", "SiteKey", "site_id", "siteId", "SiteId");
        string versionTag = BeaconWireJsonHelpers.ReadOptionalString(root, "version_tag", "versionTag", "VersionTag") ?? string.Empty;
        int versionIndex = BeaconWireJsonHelpers.ReadInt(root, 0, "version_index", "versionIndex", "VersionIndex");
        DateTimeOffset? signedAt = BeaconWireJsonHelpers.ReadOptionalDateTimeOffset(root, "signed_at", "signedAt", "SignedAt");
        return new EConsentCompletedEvent(subjectKey, studyKey, siteKey, versionTag, versionIndex, signedAt);
    }

    /// <inheritdoc />
    public override void Write(Utf8JsonWriter writer, EConsentCompletedEvent value, JsonSerializerOptions options)
    {
        writer.WriteStartObject();
        writer.WriteString("subject_id", value.SubjectKey);
        writer.WriteString("study_id", value.StudyKey);
        BeaconWireJsonHelpers.WriteOptionalString(writer, "site_id", value.SiteKey);
        writer.WriteString("version_tag", value.VersionTag);
        writer.WriteNumber("version_index", value.VersionIndex);
        if (value.SignedAt is { } signedAt)
        {
            writer.WriteString("signed_at", signedAt);
        }
        else
        {
            writer.WriteNull("signed_at");
        }

        writer.WriteEndObject();
    }
}
