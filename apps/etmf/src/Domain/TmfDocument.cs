using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Cadence.Core.Domain;

namespace Cadence.Apps.Etmf.Domain;

public sealed partial class TmfDocument : AggregateRoot<string>
{
    public const int MaxPathSegmentLength = 255;
    public const string SelfApprovalErrorCode = "ETMF_QC_SELF_APPROVAL";

    public static bool IsValidPathSegment(string? segment) =>
        !string.IsNullOrWhiteSpace(segment)
        && segment.Length <= MaxPathSegmentLength
        && !segment.Any(c => char.IsControl(c) || c is '/' or '\\')
        && segment is not ("." or "..")
        && segment.Trim() is not ("." or "..")
        && !Path.IsPathRooted(segment);

    public static string SanitizePathSegment(string? raw, string fallback)
    {
        EnsureValidPathSegment(fallback, nameof(fallback));

        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        var buffer = new char[trimmed.Length];
        for (int i = 0; i < trimmed.Length; i++)
        {
            char ch = trimmed[i];
            buffer[i] = char.IsControl(ch) || ch is '/' or '\\' ? '_' : ch;
        }

        var sanitized = new string(buffer);
        while (sanitized.Contains("..", StringComparison.Ordinal))
        {
            sanitized = sanitized.Replace("..", "_", StringComparison.Ordinal);
        }

        sanitized = sanitized.Trim('.');
        if (sanitized.Trim('_', ' ').Length == 0)
        {
            return fallback;
        }

        if (sanitized.Length > MaxPathSegmentLength)
        {
            string ext = Path.GetExtension(sanitized);
            if (ext.Length is > 0 and <= 16 && ext.Length < MaxPathSegmentLength)
            {
                int stemLen = MaxPathSegmentLength - ext.Length;
                string stem = sanitized[..stemLen].TrimEnd('.');
                sanitized = stem.Length > 0 ? stem + ext : sanitized[..MaxPathSegmentLength].Trim('.');
            }
            else
            {
                sanitized = sanitized[..MaxPathSegmentLength].Trim('.');
            }
        }

        return IsValidPathSegment(sanitized) ? sanitized : fallback;
    }

    private static void EnsureValidPathSegment(string? segment, string paramName)
    {
        if (!IsValidPathSegment(segment))
        {
            throw new ArgumentException(
                $"'{segment}' is not a valid single path segment: empty values, '/', '\\', control characters, and '.' or '..' segments are not permitted.",
                paramName);
        }
    }

    public string StudyId { get; set; } = string.Empty;
    public string? IdempotencyKey { get; set; }
    public string? SiteId { get; set; }
    public int Zone { get; set; }
    public string Section { get; set; } = string.Empty;
    public string ArtifactType { get; set; } = string.Empty;
    public string Filename { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string MimeType { get; set; } = string.Empty;
    public string Status { get; private set; }
    public string TaxonomyVersion { get; set; } = string.Empty;
    public string ArtifactCode { get; set; } = string.Empty;
    public string? MetadataJson { get; set; }
    public DateTimeOffset? IssueDate { get; set; }
    public DateTimeOffset? ExpirationDate { get; set; }
    public string? DocumentOwnerId { get; set; }
    public string? ProtocolVersionTag { get; set; }
    public int? ProtocolVersionIndex { get; set; }
    public string? ProtocolVersionStatus { get; set; }
    public string? DocumentType { get; set; }
    public string ApprovalStatus { get; private set; }
    public string? SignatureManifestation { get; set; }
    public string? Signer { get; set; }
    public DateTimeOffset? SigningTimestamp { get; set; }
    public bool IsRedacted { get; set; }
    public string? RedactionSourceId { get; set; }
    public string? RedactionManifestJson { get; set; }
    public string? CorrelationKey { get; set; }
    public string? ContentChecksum { get; set; }
    public string? SourceSystem { get; set; }
    public string? SyncStatus { get; set; }
    public string? ObjectKey { get; set; }

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public int TransitionSequence { get; private set; }

    private readonly List<TmfDocumentQcTransition> _transitions = new();

    [System.ComponentModel.DataAnnotations.Schema.NotMapped]
    public IReadOnlyCollection<TmfDocumentQcTransition> Transitions => _transitions.AsReadOnly();

    public TmfDocument() : base(Guid.NewGuid().ToString())
    {
        Status = TmfDocumentLifecycleState.Draft;
        ApprovalStatus = TmfDocumentLifecycleState.Draft;
    }

    public TmfDocument(string id) : base(id)
    {
        Status = TmfDocumentLifecycleState.Draft;
        ApprovalStatus = TmfDocumentLifecycleState.Draft;
    }

    public static bool IsValidTransition(string fromStatus, string toStatus)
    {
        if (string.Equals(fromStatus, toStatus, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return fromStatus.ToUpperInvariant() switch
        {
            TmfDocumentLifecycleState.Draft => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.TechnicalQc => true,
                _ => false
            },
            TmfDocumentLifecycleState.TechnicalQc => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.Approved or TmfDocumentLifecycleState.Rejected => true,
                _ => false
            },
            TmfDocumentLifecycleState.Approved => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.Filed or TmfDocumentLifecycleState.Archived => true,
                _ => false
            },
            TmfDocumentLifecycleState.Filed => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.Archived => true,
                _ => false
            },
            TmfDocumentLifecycleState.Rejected => false,
            TmfDocumentLifecycleState.Archived => false,
            _ => false
        };
    }

    public static IReadOnlyList<string> GetAllowedTransitions(string currentStatus)
    {
        return currentStatus.ToUpperInvariant() switch
        {
            TmfDocumentLifecycleState.Draft => [TmfDocumentLifecycleState.TechnicalQc],
            TmfDocumentLifecycleState.TechnicalQc => [TmfDocumentLifecycleState.Approved, TmfDocumentLifecycleState.Rejected],
            TmfDocumentLifecycleState.Approved => [TmfDocumentLifecycleState.Filed, TmfDocumentLifecycleState.Archived],
            TmfDocumentLifecycleState.Filed => [TmfDocumentLifecycleState.Archived],
            TmfDocumentLifecycleState.Rejected => [],
            TmfDocumentLifecycleState.Archived => [],
            _ => []
        };
    }

    public static bool CanReactivate(string fromStatus, string toStatus)
    {
        return fromStatus.ToUpperInvariant() switch
        {
            TmfDocumentLifecycleState.Rejected => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.Draft or TmfDocumentLifecycleState.TechnicalQc => true,
                _ => false
            },
            TmfDocumentLifecycleState.Archived => toStatus.ToUpperInvariant() switch
            {
                TmfDocumentLifecycleState.Filed or TmfDocumentLifecycleState.Approved or TmfDocumentLifecycleState.Draft => true,
                _ => false
            },
            _ => false
        };
    }

    public TmfDocumentQcTransition TransitionTo(
        string targetStatus,
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        if (string.IsNullOrWhiteSpace(actorId))
        {
            throw new ArgumentException("Actor ID is required for document state transitions.", nameof(actorId));
        }
        if (string.IsNullOrWhiteSpace(actorRole))
        {
            throw new ArgumentException("Actor role is required for document state transitions.", nameof(actorRole));
        }
        if (string.IsNullOrWhiteSpace(reasonForChange) || reasonForChange.Trim().Length < 10)
        {
            throw new ArgumentException("21 CFR Part 11 requires a reason_for_change of at least 10 characters.", nameof(reasonForChange));
        }

        var upperTarget = targetStatus.Trim().ToUpperInvariant();
        var upperCurrent = (string.IsNullOrWhiteSpace(Status) ? TmfDocumentLifecycleState.Draft : Status).ToUpperInvariant();

        if (upperCurrent == TmfDocumentLifecycleState.Rejected || upperCurrent == TmfDocumentLifecycleState.Archived)
        {
            throw new InvalidStateTransitionException(
                $"Document '{Id}' is in terminal state '{upperCurrent}'. Archived or rejected documents cannot transition without an explicit reactivation workflow.");
        }

        if (!IsValidTransition(upperCurrent, upperTarget))
        {
            var allowed = GetAllowedTransitions(upperCurrent);
            var allowedStr = allowed.Count > 0 ? string.Join(", ", allowed) : "None";
            throw new InvalidStateTransitionException(
                $"Invalid document state transition from '{upperCurrent}' to '{upperTarget}'. Allowed transitions from '{upperCurrent}': {allowedStr}.");
        }

        if (string.Equals(upperTarget, TmfDocumentLifecycleState.Approved, StringComparison.Ordinal))
        {
            var canApprove = CanApprove(actorId);
            if (canApprove.IsFailure)
            {
                throw new InvalidStateTransitionException(canApprove.Error!.Description);
            }
        }

        int nextSeq = sequenceNumber > 0 ? sequenceNumber : (TransitionSequence + 1);
        if (nextSeq <= TransitionSequence)
        {
            nextSeq = TransitionSequence + 1;
        }

        var oldStatus = upperCurrent;
        Status = upperTarget;
        ApprovalStatus = MapApprovalStatus(upperTarget);
        ReasonForChange = reasonForChange;
        TransitionSequence = nextSeq;

        var transition = new TmfDocumentQcTransition
        {
            Id = Guid.NewGuid().ToString(),
            DocumentId = Id,
            TransitionSequence = nextSeq,
            FromStatus = oldStatus,
            ToStatus = Status,
            ActorId = actorId,
            ActorRole = actorRole,
            ReasonForChange = reasonForChange,
            Timestamp = timestamp
        };

        _transitions.Add(transition);
        return transition;
    }

    public TmfDocumentQcTransition StageForQc(
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        return TransitionTo(TmfDocumentLifecycleState.TechnicalQc, actorId, actorRole, reasonForChange, timestamp, sequenceNumber);
    }

    public Result<bool> CanApprove(string actorId, string? latestTechnicalQcActorId = null)
    {
        if (string.IsNullOrWhiteSpace(actorId))
        {
            return DomainError.Validation("ACTOR_ID_REQUIRED", "Actor ID is required for document approval.");
        }

        var upperCurrent = (string.IsNullOrWhiteSpace(Status) ? TmfDocumentLifecycleState.Draft : Status).ToUpperInvariant();
        if (!string.Equals(upperCurrent, TmfDocumentLifecycleState.TechnicalQc, StringComparison.Ordinal))
        {
            var allowed = GetAllowedTransitions(upperCurrent);
            var allowedStr = allowed.Count > 0 ? string.Join(", ", allowed) : "None";
            return DomainError.Conflict(
                "INVALID_STATE_TRANSITION",
                $"Cannot approve document '{Id}' with status '{upperCurrent}'. Only documents in 'TECHNICAL_QC' status can be approved. Allowed transitions from '{upperCurrent}': {allowedStr}.");
        }

        var normalizedActor = actorId.Trim();
        if (!string.IsNullOrWhiteSpace(CreatedBy)
            && string.Equals(normalizedActor, CreatedBy.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return DomainError.Forbidden(
                SelfApprovalErrorCode,
                "A Trial Master File document must be approved by an independent reviewer other than the user who uploaded it.");
        }

        var effectiveStagerId = !string.IsNullOrWhiteSpace(latestTechnicalQcActorId)
            ? latestTechnicalQcActorId.Trim()
            : _transitions
                .Where(t => string.Equals(t.ToStatus, TmfDocumentLifecycleState.TechnicalQc, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(t => t.TransitionSequence)
                .Select(t => t.ActorId)
                .FirstOrDefault();

        if (!string.IsNullOrWhiteSpace(effectiveStagerId)
            && string.Equals(normalizedActor, effectiveStagerId.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return DomainError.Forbidden(
                SelfApprovalErrorCode,
                "A Trial Master File document must be approved by an independent reviewer other than the user who staged it for QC.");
        }

        return true;
    }

    public TmfDocumentQcTransition Approve(
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        return TransitionTo(TmfDocumentLifecycleState.Approved, actorId, actorRole, reasonForChange, timestamp, sequenceNumber);
    }

    public TmfDocumentQcTransition Reject(
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        return TransitionTo(TmfDocumentLifecycleState.Rejected, actorId, actorRole, reasonForChange, timestamp, sequenceNumber);
    }

    public TmfDocumentQcTransition File(
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        return TransitionTo(TmfDocumentLifecycleState.Filed, actorId, actorRole, reasonForChange, timestamp, sequenceNumber);
    }

    public TmfDocumentQcTransition Archive(
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        return TransitionTo(TmfDocumentLifecycleState.Archived, actorId, actorRole, reasonForChange, timestamp, sequenceNumber);
    }

    public TmfDocumentQcTransition Reactivate(
        string targetStatus,
        string actorId,
        string actorRole,
        string reasonForChange,
        DateTimeOffset timestamp,
        int sequenceNumber = 0)
    {
        if (string.IsNullOrWhiteSpace(actorId))
        {
            throw new ArgumentException("Actor ID is required for document reactivation.", nameof(actorId));
        }
        if (string.IsNullOrWhiteSpace(actorRole))
        {
            throw new ArgumentException("Actor role is required for document reactivation.", nameof(actorRole));
        }
        if (string.IsNullOrWhiteSpace(reasonForChange) || reasonForChange.Trim().Length < 10)
        {
            throw new ArgumentException("21 CFR Part 11 requires a reason_for_change of at least 10 characters.", nameof(reasonForChange));
        }

        var upperTarget = targetStatus.Trim().ToUpperInvariant();
        var upperCurrent = (string.IsNullOrWhiteSpace(Status) ? TmfDocumentLifecycleState.Draft : Status).ToUpperInvariant();

        if (upperCurrent != TmfDocumentLifecycleState.Rejected && upperCurrent != TmfDocumentLifecycleState.Archived)
        {
            throw new InvalidStateTransitionException(
                $"Cannot reactivate document in state '{upperCurrent}'. Only documents in 'REJECTED' or 'ARCHIVED' states can be reactivated.");
        }

        if (!CanReactivate(upperCurrent, upperTarget))
        {
            throw new InvalidStateTransitionException(
                $"Invalid reactivation target '{upperTarget}' from state '{upperCurrent}'.");
        }

        int nextSeq = sequenceNumber > 0 ? sequenceNumber : (TransitionSequence + 1);
        if (nextSeq <= TransitionSequence)
        {
            nextSeq = TransitionSequence + 1;
        }

        var oldStatus = upperCurrent;
        Status = upperTarget;
        ApprovalStatus = MapApprovalStatus(upperTarget);
        ReasonForChange = reasonForChange;
        TransitionSequence = nextSeq;

        var transition = new TmfDocumentQcTransition
        {
            Id = Guid.NewGuid().ToString(),
            DocumentId = Id,
            TransitionSequence = nextSeq,
            FromStatus = oldStatus,
            ToStatus = Status,
            ActorId = actorId,
            ActorRole = actorRole,
            ReasonForChange = reasonForChange,
            Timestamp = timestamp
        };

        _transitions.Add(transition);
        return transition;
    }

    public void RecordElectronicSignature(string signer, DateTimeOffset signedAt, string manifestation)
    {
        if (string.IsNullOrWhiteSpace(signer))
        {
            throw new ArgumentException("Signer identity is required for 21 CFR Part 11 electronic signature.", nameof(signer));
        }

        if (string.IsNullOrWhiteSpace(manifestation))
        {
            throw new ArgumentException("Signature manifestation is required for 21 CFR Part 11 electronic signature.", nameof(manifestation));
        }

        Signer = signer.Trim();
        SigningTimestamp = signedAt;
        SignatureManifestation = manifestation.Trim();
    }

    public void OverrideTaxonomy(int zone, string section, string artifactType, string artifactCode)
    {
        var upperCurrent = (string.IsNullOrWhiteSpace(Status) ? TmfDocumentLifecycleState.Draft : Status).ToUpperInvariant();
        if (!string.Equals(upperCurrent, TmfDocumentLifecycleState.Draft, StringComparison.Ordinal)
            && !string.Equals(upperCurrent, TmfDocumentLifecycleState.TechnicalQc, StringComparison.Ordinal))
        {
            throw new InvalidStateTransitionException(
                $"Cannot override taxonomy for document '{Id}' in state '{upperCurrent}'. Taxonomy overrides are only permitted in 'DRAFT' or 'TECHNICAL_QC' states.");
        }

        EnsureValidPathSegment(section, nameof(section));
        Zone = zone;
        Section = section;
        ArtifactType = artifactType;
        ArtifactCode = artifactCode;
    }

    private static string MapApprovalStatus(string status) => status.ToUpperInvariant() switch
    {
        TmfDocumentLifecycleState.Draft => TmfDocumentLifecycleState.Draft,
        TmfDocumentLifecycleState.TechnicalQc => TmfDocumentLifecycleState.TechnicalQc,
        TmfDocumentLifecycleState.Approved => TmfDocumentLifecycleState.Approved,
        TmfDocumentLifecycleState.Rejected => TmfDocumentLifecycleState.Rejected,
        TmfDocumentLifecycleState.Filed => TmfDocumentLifecycleState.Approved,
        TmfDocumentLifecycleState.Archived => TmfDocumentLifecycleState.Approved,
        _ => status
    };
}
