namespace Cadence.Products.Blueprint.Compiler;

/// <summary>The refusal Blueprint gives when a study does not accept amendment writes.</summary>
internal static class BlueprintStudyWriteLock
{
    public const string ErrorCode = "BLUEPRINT.STUDY_LOCKED";

    public const string Message =
        "The study does not accept changes: it is frozen or locked, is not registered, or its lock state could not be confirmed.";
}
