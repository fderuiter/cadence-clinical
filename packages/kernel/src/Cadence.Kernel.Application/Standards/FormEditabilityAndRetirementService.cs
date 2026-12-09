using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Cadence.Kernel.Commands;
using Cadence.Kernel.Standards;
using Cadence.Kernel.Time;

namespace Cadence.Kernel.Application.Standards;

/// <summary>Lifecycle status of a versioned form release (<c>WORK-FEAT-737</c>).</summary>
public enum FormReleaseLifecycleStatus
{
    Active,
    Inactive,
    Retired,
}

/// <summary>Persisted conditional editability restriction on a form question (<c>WORK-FEAT-727</c>).</summary>
public sealed record QuestionEditabilityRestriction(string QuestionId, string ConditionExpression, string? Description = null);

/// <summary>Effective access evaluation for a question under record authority and editability rules.</summary>
public sealed record QuestionAccessOutcome(bool CanRead, bool CanEdit, bool IsReadOnlyRestricted);

/// <summary>Represents a versioned form definition with question editability restrictions and retirement lifecycle.</summary>
public sealed class ManagedFormVersion
{
    private readonly Dictionary<string, QuestionEditabilityRestriction> _restrictions = new(StringComparer.Ordinal);

    public ManagedFormVersion(
        LibraryItemId id,
        TenantId tenantId,
        string formKey,
        int version,
        string historicalContent,
        FormReleaseLifecycleStatus status)
    {
        Id = id;
        TenantId = tenantId;
        FormKey = formKey;
        Version = version;
        HistoricalContent = historicalContent;
        Status = status;
    }

    public LibraryItemId Id { get; }

    public TenantId TenantId { get; }

    public string FormKey { get; }

    public int Version { get; }

    public string HistoricalContent { get; }

    public FormReleaseLifecycleStatus Status { get; private set; }

    public DateTimeOffset? RetiredAt { get; private set; }

    public string? RetiredBy { get; private set; }

    public DateTimeOffset? RestoredAt { get; private set; }

    public string? RestoredBy { get; private set; }

    public IReadOnlyDictionary<string, QuestionEditabilityRestriction> EditabilityRestrictions => _restrictions;

    internal void SetEditabilityRestriction(QuestionEditabilityRestriction restriction) =>
        _restrictions[restriction.QuestionId] = restriction;

    internal KernelError? Retire(string actorId, DateTimeOffset at)
    {
        if (Status == FormReleaseLifecycleStatus.Active)
        {
            return FormLifecycleErrors.ActiveReleaseCannotBeRetired;
        }

        if (Status == FormReleaseLifecycleStatus.Retired)
        {
            return FormLifecycleErrors.AlreadyRetired;
        }

        Status = FormReleaseLifecycleStatus.Retired;
        RetiredAt = at;
        RetiredBy = actorId;
        return null;
    }

    internal KernelError? RestoreToInactive(string actorId, DateTimeOffset at)
    {
        if (Status != FormReleaseLifecycleStatus.Retired)
        {
            return FormLifecycleErrors.NotRetired;
        }

        Status = FormReleaseLifecycleStatus.Inactive;
        RestoredAt = at;
        RestoredBy = actorId;
        return null;
    }
}

/// <summary>Capabilities for <c>bc-05</c> editability declaration and <c>bc-06</c> retirement management.</summary>
public static class FormLifecycleCapabilities
{
    public const string DeclareEditability = "form.editability.declare";
    public const string ManageRetirement = "form.version.retirement.manage";
    public const string ReadHistoricalContent = "form.version.read_historical";
}

/// <summary>Kernel domain errors for <c>WORK-FEAT-727</c> and <c>WORK-FEAT-737</c>.</summary>
public static class FormLifecycleErrors
{
    public static readonly KernelError Unauthorized =
        new("K.Form.Unauthorized", 403, "Caller lacks authority for the protected form operation.");

    public static readonly KernelError VersionNotFound =
        new("K.Form.VersionNotFound", 404, "The specified form version was not found.");

    public static readonly KernelError ConditionInvalid =
        new("K.Form.EditabilityConditionInvalid", 422, "A nonblank question id and supported read-only condition expression are required.");

    public static readonly KernelError ActiveReleaseCannotBeRetired =
        new("K.Form.ActiveReleaseCannotBeRetired", 409, "An active published release cannot be retired.");

    public static readonly KernelError AlreadyRetired =
        new("K.Form.AlreadyRetired", 409, "The form version is already retired.");

    public static readonly KernelError NotRetired =
        new("K.Form.NotRetired", 409, "Only a retired form version can be restored to inactive status.");
}

/// <summary>Persistence port for versioned form editability and retirement lifecycle.</summary>
public interface IManagedFormVersionStore
{
    Task<ManagedFormVersion?> FindAsync(TenantId tenantId, LibraryItemId formVersionId, CancellationToken ct);

    Task SaveAsync(ManagedFormVersion version, CancellationToken ct);
}

/// <summary>
/// Kernel application service implementing <c>WORK-FEAT-727</c> (conditional question editability)
/// and <c>WORK-FEAT-737</c> (form-version retirement and restore-to-inactive lifecycle).
/// </summary>
public sealed class FormEditabilityAndRetirementService(IManagedFormVersionStore store, IClock clock)
{
    /// <summary>Applies and persists a conditional read-only rule on a selected question (<c>WORK-FEAT-727</c>).</summary>
    public async Task<CommandResult<ManagedFormVersion>> ApplyEditabilityConditionAsync(
        TenantId tenantId,
        LibraryItemId formVersionId,
        string questionId,
        string conditionExpression,
        string? description,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(FormLifecycleCapabilities.DeclareEditability))
        {
            return FormLifecycleErrors.Unauthorized;
        }

        if (string.IsNullOrWhiteSpace(questionId) || string.IsNullOrWhiteSpace(conditionExpression))
        {
            return FormLifecycleErrors.ConditionInvalid;
        }

        var version = await store.FindAsync(tenantId, formVersionId, ct).ConfigureAwait(false);
        if (version is null)
        {
            return FormLifecycleErrors.VersionNotFound;
        }

        version.SetEditabilityRestriction(
            new QuestionEditabilityRestriction(questionId.Trim(), conditionExpression.Trim(), description?.Trim()));
        await store.SaveAsync(version, ct).ConfigureAwait(false);
        return CommandResult<ManagedFormVersion>.Success(version);
    }

    /// <summary>
    /// Evaluates effective access for a question, guaranteeing that a read-only editability restriction NEVER grants
    /// or escalates access when the user lacks underlying record read or write authority (<c>WORK-FEAT-727</c>).
    /// </summary>
    public static QuestionAccessOutcome EvaluateQuestionAccess(
        bool hasRecordReadAuthority,
        bool hasRecordWriteAuthority,
        bool readOnlyConditionEvaluatesTrue)
    {
        if (!hasRecordReadAuthority)
        {
            return new QuestionAccessOutcome(CanRead: false, CanEdit: false, IsReadOnlyRestricted: readOnlyConditionEvaluatesTrue);
        }

        bool canEdit = hasRecordWriteAuthority && !readOnlyConditionEvaluatesTrue;
        return new QuestionAccessOutcome(CanRead: true, CanEdit: canEdit, IsReadOnlyRestricted: readOnlyConditionEvaluatesTrue);
    }

    /// <summary>Retires an inactive form version; rejects retiring an active published release (<c>WORK-FEAT-737</c>).</summary>
    public async Task<CommandResult<ManagedFormVersion>> RetireVersionAsync(
        TenantId tenantId,
        LibraryItemId formVersionId,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(FormLifecycleCapabilities.ManageRetirement))
        {
            return FormLifecycleErrors.Unauthorized;
        }

        var version = await store.FindAsync(tenantId, formVersionId, ct).ConfigureAwait(false);
        if (version is null)
        {
            return FormLifecycleErrors.VersionNotFound;
        }

        if (version.Retire(actorId, clock.UtcNow) is { } error)
        {
            return error;
        }

        await store.SaveAsync(version, ct).ConfigureAwait(false);
        return CommandResult<ManagedFormVersion>.Success(version);
    }

    /// <summary>Restores a retired form version to <see cref="FormReleaseLifecycleStatus.Inactive"/> (<c>WORK-FEAT-737</c>).</summary>
    public async Task<CommandResult<ManagedFormVersion>> RestoreVersionAsync(
        TenantId tenantId,
        LibraryItemId formVersionId,
        string actorId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(FormLifecycleCapabilities.ManageRetirement))
        {
            return FormLifecycleErrors.Unauthorized;
        }

        var version = await store.FindAsync(tenantId, formVersionId, ct).ConfigureAwait(false);
        if (version is null)
        {
            return FormLifecycleErrors.VersionNotFound;
        }

        if (version.RestoreToInactive(actorId, clock.UtcNow) is { } error)
        {
            return error;
        }

        await store.SaveAsync(version, ct).ConfigureAwait(false);
        return CommandResult<ManagedFormVersion>.Success(version);
    }

    /// <summary>Retrieves historical content of an inactive or retired form version for authorized readers (<c>WORK-FEAT-737</c>).</summary>
    public async Task<CommandResult<string>> GetHistoricalContentAsync(
        TenantId tenantId,
        LibraryItemId formVersionId,
        IReadOnlySet<string> callerGrants,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(callerGrants);
        if (!callerGrants.Contains(FormLifecycleCapabilities.ReadHistoricalContent))
        {
            return FormLifecycleErrors.Unauthorized;
        }

        var version = await store.FindAsync(tenantId, formVersionId, ct).ConfigureAwait(false);
        if (version is null)
        {
            return FormLifecycleErrors.VersionNotFound;
        }

        return CommandResult<string>.Success(version.HistoricalContent);
    }
}
