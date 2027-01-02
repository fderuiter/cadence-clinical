using System;

namespace Cadence.Products.Atlas.Documents;

/// <summary>
/// Thrown when a client upload request attempts to self-assert approval status or
/// 21 CFR Part 11 signature fields instead of using server-verified sign-off.
/// </summary>
public sealed class AtlasClientSignatureAssertionException(string message) : Exception(message);

/// <summary>
/// Thrown when an essential document upload exceeds the configured maximum payload size.
/// </summary>
public sealed class AtlasDocumentPayloadTooLargeException(long actualBytes, long maxBytes)
    : Exception($"Essential document payload ({actualBytes} bytes) exceeds the maximum allowed size of {maxBytes} bytes.")
{
    public long ActualBytes { get; } = actualBytes;

    public long MaxBytes { get; } = maxBytes;
}

/// <summary>
/// Thrown when an essential document sign-off request references a stale version index.
/// </summary>
public sealed class AtlasDocumentConcurrencyException(long expectedVersionIndex, long actualVersionIndex)
    : Exception($"Essential document version mismatch: expected version {expectedVersionIndex}, current version is {actualVersionIndex}.")
{
    public long ExpectedVersionIndex { get; } = expectedVersionIndex;

    public long ActualVersionIndex { get; } = actualVersionIndex;
}

/// <summary>
/// Thrown when an essential document is not in an eligible lifecycle state for Part 11 sign-off.
/// </summary>
public sealed class AtlasDocumentInvalidStateException(string currentStatus)
    : Exception($"Essential document in status '{currentStatus}' cannot be signed off; only DRAFT or PENDING_QC documents are eligible.")
{
    public string CurrentStatus { get; } = currentStatus;
}

/// <summary>
/// Thrown when the actor who uploaded an essential document attempts to approve/sign off their own upload,
/// violating eTMF QC separation of duties.
/// </summary>
public sealed class AtlasDocumentSelfApprovalForbiddenException(string actorId)
    : Exception($"Actor '{actorId}' cannot sign off an essential document they uploaded; independent QC/approver sign-off is required.")
{
    public string ActorId { get; } = actorId;
}
