using System;

namespace Cadence.Products.Atlas.Startup;

/// <summary>
/// Thrown when a site greenlight certification request references an expected readiness revision
/// that does not match the current persisted and server-verified readiness state.
/// </summary>
public sealed class AtlasGreenlightRevisionConflictException(
    string expectedRevision,
    string? currentRevision,
    string? message = null)
    : Exception(message ?? BuildDefaultMessage(expectedRevision, currentRevision))
{
    public string ExpectedRevision { get; } = expectedRevision;

    public string? CurrentRevision { get; } = currentRevision;

    private static string BuildDefaultMessage(string expectedRevision, string? currentRevision) =>
        string.IsNullOrWhiteSpace(currentRevision)
            ? $"Site greenlight readiness has not been evaluated for expected revision '{expectedRevision}'. Evaluate readiness, review it, and obtain a fresh signature."
            : $"Site greenlight readiness changed since revision '{expectedRevision}' was reviewed (current revision: '{currentRevision}'). Reload the current readiness state, review it, and obtain a fresh signature.";
}
