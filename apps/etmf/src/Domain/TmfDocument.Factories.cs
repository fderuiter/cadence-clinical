using System;

namespace Cadence.Apps.Etmf.Domain;

public sealed partial class TmfDocument
{
    public static TmfDocument CreateDraft(
        string id,
        string studyId,
        string filename,
        string createdBy,
        DateTime createdAt,
        string reasonForChange,
        string? siteId = null,
        int zone = 1,
        string section = "01.01",
        string artifactCode = "01.01.01",
        string artifactType = "Clinical Trial Protocol",
        string content = "",
        string mimeType = "application/pdf",
        string taxonomyVersion = "v3.2.0-complete",
        string? metadataJson = null,
        long versionIndex = 1,
        string? objectKey = null,
        string? contentChecksum = null)
    {
        EnsureValidPathSegment(filename, nameof(filename));
        EnsureValidPathSegment(section, nameof(section));

        return new TmfDocument(id)
        {
            StudyId = studyId,
            SiteId = siteId,
            Zone = zone,
            Section = section,
            ArtifactCode = artifactCode,
            ArtifactType = artifactType,
            Filename = filename,
            Content = content,
            MimeType = mimeType,
            TaxonomyVersion = taxonomyVersion,
            MetadataJson = metadataJson,
            ObjectKey = objectKey,
            ContentChecksum = contentChecksum,
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            ReasonForChange = reasonForChange,
            VersionIndex = versionIndex
        };
    }

    public static TmfDocument CreateForTechnicalQc(
        string id,
        string studyId,
        string filename,
        string createdBy,
        string actorRole,
        DateTimeOffset timestamp,
        string reasonForChange,
        string? siteId = null,
        int zone = 1,
        string section = "01.01",
        string artifactCode = "01.01.01",
        string artifactType = "Clinical Trial Protocol",
        string content = "",
        string mimeType = "application/pdf",
        string taxonomyVersion = "v3.2.0-complete",
        string? metadataJson = null,
        long versionIndex = 1,
        string? objectKey = null,
        string? contentChecksum = null)
    {
        EnsureValidPathSegment(filename, nameof(filename));
        EnsureValidPathSegment(section, nameof(section));

        var doc = new TmfDocument(id)
        {
            StudyId = studyId,
            SiteId = siteId,
            Zone = zone,
            Section = section,
            ArtifactCode = artifactCode,
            ArtifactType = artifactType,
            Filename = filename,
            Content = content,
            MimeType = mimeType,
            TaxonomyVersion = taxonomyVersion,
            MetadataJson = metadataJson,
            ObjectKey = objectKey,
            ContentChecksum = contentChecksum,
            CreatedAt = timestamp.UtcDateTime,
            CreatedBy = createdBy,
            ReasonForChange = reasonForChange,
            VersionIndex = versionIndex,
            Status = TmfDocumentLifecycleState.TechnicalQc,
            ApprovalStatus = TmfDocumentLifecycleState.TechnicalQc,
            TransitionSequence = 1
        };

        var transition = new TmfDocumentQcTransition
        {
            Id = Guid.NewGuid().ToString(),
            DocumentId = id,
            TransitionSequence = 1,
            FromStatus = TmfDocumentLifecycleState.Draft,
            ToStatus = TmfDocumentLifecycleState.TechnicalQc,
            ActorId = createdBy,
            ActorRole = actorRole,
            ReasonForChange = reasonForChange,
            Timestamp = timestamp
        };
        doc._transitions.Add(transition);

        return doc;
    }

    public static TmfDocument CreateApproved(
        string id,
        string studyId,
        string filename,
        string createdBy,
        DateTime createdAt,
        string reasonForChange,
        string? siteId = null,
        int zone = 1,
        string section = "01.01",
        string artifactCode = "01.01.01",
        string artifactType = "Clinical Trial Protocol",
        string content = "",
        string mimeType = "application/pdf",
        string taxonomyVersion = "v3.2.0-complete",
        string? metadataJson = null,
        int? protocolVersionIndex = null,
        long versionIndex = 1)
    {
        EnsureValidPathSegment(filename, nameof(filename));
        EnsureValidPathSegment(section, nameof(section));

        return new TmfDocument(id)
        {
            StudyId = studyId,
            SiteId = siteId,
            Zone = zone,
            Section = section,
            ArtifactCode = artifactCode,
            ArtifactType = artifactType,
            Filename = filename,
            Content = content,
            MimeType = mimeType,
            TaxonomyVersion = taxonomyVersion,
            MetadataJson = metadataJson,
            ProtocolVersionIndex = protocolVersionIndex,
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            ReasonForChange = reasonForChange,
            VersionIndex = versionIndex,
            Status = TmfDocumentLifecycleState.Approved,
            ApprovalStatus = TmfDocumentLifecycleState.Approved,
            TransitionSequence = 1
        };
    }

    public static TmfDocument CreateFiled(
        string id,
        string studyId,
        string filename,
        string createdBy,
        DateTime createdAt,
        string reasonForChange,
        string? siteId = null,
        int zone = 1,
        string section = "01.01",
        string artifactCode = "01.01.01",
        string artifactType = "Clinical Trial Protocol",
        string content = "",
        string mimeType = "application/pdf",
        string taxonomyVersion = "v3.2.0-complete",
        string? objectKey = null,
        string? idempotencyKey = null,
        string? correlationKey = null,
        string? sourceSystem = null,
        string? syncStatus = null,
        DateTimeOffset? signingTimestamp = null,
        string? protocolVersionTag = null,
        int? protocolVersionIndex = null,
        long versionIndex = 1)
    {
        EnsureValidPathSegment(filename, nameof(filename));
        EnsureValidPathSegment(section, nameof(section));

        return new TmfDocument(id)
        {
            StudyId = studyId,
            SiteId = siteId,
            Zone = zone,
            Section = section,
            ArtifactCode = artifactCode,
            ArtifactType = artifactType,
            Filename = filename,
            Content = content,
            MimeType = mimeType,
            TaxonomyVersion = taxonomyVersion,
            ObjectKey = objectKey,
            IdempotencyKey = idempotencyKey,
            CorrelationKey = correlationKey,
            SourceSystem = sourceSystem,
            SyncStatus = syncStatus,
            SigningTimestamp = signingTimestamp,
            ProtocolVersionTag = protocolVersionTag,
            ProtocolVersionIndex = protocolVersionIndex,
            CreatedAt = createdAt,
            CreatedBy = createdBy,
            ReasonForChange = reasonForChange,
            VersionIndex = versionIndex,
            Status = TmfDocumentLifecycleState.Filed,
            ApprovalStatus = TmfDocumentLifecycleState.Approved,
            TransitionSequence = 1
        };
    }
}
