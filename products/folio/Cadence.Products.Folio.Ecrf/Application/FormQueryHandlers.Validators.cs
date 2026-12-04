using System;

using Cadence.Kernel.Evidence;
using Cadence.Products.Folio.Ecrf.Domain;

using FluentValidation;

namespace Cadence.Products.Folio.Ecrf.Application;

/// <summary>Checks the shape of <see cref="RaiseFormQuery"/>.</summary>
internal sealed class RaiseFormQueryValidator : AbstractValidator<RaiseFormQuery>
{
    public RaiseFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.FormId).Must(id => !id.IsEmpty).WithMessage("Name the form.");
        RuleFor(c => c.EnrollmentId).Must(id => !id.IsEmpty).WithMessage("Name the form's enrollment.");
        RuleFor(c => c.ObservationId).Must(id => !id.IsEmpty).WithMessage("Name the value's observation.");
        RuleFor(c => c.Revision).GreaterThanOrEqualTo(1).WithMessage("Name the revision queried, from 1.");
        RuleFor(c => c.Text).Must(FormQuery.IsText).WithMessage($"Write the query, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Origin).IsInEnum().WithMessage("Choose a valid query origin.");
        RuleFor(c => c.OwnerRole).IsInEnum().WithMessage("Choose a valid owner role.");
        RuleFor(c => c.Priority).IsInEnum().WithMessage("Choose a valid priority.");
        RuleFor(c => c.Assignee).Must(a => a is null || a.Trim().Length <= FormQuery.AssigneeMaxLength)
            .WithMessage($"Assignee may be at most {FormQuery.AssigneeMaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="AnswerFormQuery"/>.</summary>
internal sealed class AnswerFormQueryValidator : AbstractValidator<AnswerFormQuery>
{
    public AnswerFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.Text).Must(FormQuery.IsText).WithMessage($"Write the answer, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Assignee).Must(a => a is null || a.Trim().Length <= FormQuery.AssigneeMaxLength)
            .WithMessage($"Assignee may be at most {FormQuery.AssigneeMaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="AutoAnswerFormQuery"/>.</summary>
internal sealed class AutoAnswerFormQueryValidator : AbstractValidator<AutoAnswerFormQuery>
{
    public AutoAnswerFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.EnrollmentId).Must(id => !id.IsEmpty).WithMessage("Name the enrollment.");
        RuleFor(c => c.ObservationId).Must(id => !id.IsEmpty).WithMessage("Name the observation.");
        RuleFor(c => c.NewRevision).GreaterThanOrEqualTo(2).WithMessage("Edited observation revision must be at least 2.");
        RuleFor(c => c.AnsweredBy).NotEmpty().WithMessage("Name the user who edited the queried value.");
    }
}

/// <summary>Checks the shape of <see cref="ReopenFormQuery"/>.</summary>
internal sealed class ReopenFormQueryValidator : AbstractValidator<ReopenFormQuery>
{
    public ReopenFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.Text).Must(FormQuery.IsText).WithMessage($"Say why the query is reopened, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Assignee).Must(a => a is null || a.Trim().Length <= FormQuery.AssigneeMaxLength)
            .WithMessage($"Assignee may be at most {FormQuery.AssigneeMaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="ReassignFormQuery"/>.</summary>
internal sealed class ReassignFormQueryValidator : AbstractValidator<ReassignFormQuery>
{
    public ReassignFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.EnrollmentId).Must(id => !id.IsEmpty).WithMessage("Name the enrollment.");
        RuleFor(c => c.ReasonForChange).Must(FormQuery.IsText)
            .WithMessage($"Say why the query is reassigned, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Assignee).Must(a => a is null || a.Trim().Length <= FormQuery.AssigneeMaxLength)
            .WithMessage($"Assignee may be at most {FormQuery.AssigneeMaxLength} characters.");
        RuleFor(c => c.OwnerRole).Must(r => r is null || Enum.IsDefined(r.Value))
            .WithMessage("Choose a valid owner role.");
        RuleFor(c => c.Text).Must(t => t is null || FormQuery.IsText(t))
            .WithMessage($"Reassignment note may be at most {AssertionText.MaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="CloseFormQuery"/>.</summary>
internal sealed class CloseFormQueryValidator : AbstractValidator<CloseFormQuery>
{
    public CloseFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.ReasonForChange).Must(FormQuery.IsText).WithMessage($"Say why the query is closed, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Text).Must(t => t is null || FormQuery.IsText(t))
            .WithMessage($"Closing note may be at most {AssertionText.MaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="CancelFormQuery"/>.</summary>
internal sealed class CancelFormQueryValidator : AbstractValidator<CancelFormQuery>
{
    public CancelFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.ReasonForChange).Must(FormQuery.IsText).WithMessage($"Say why the query is cancelled, at most {AssertionText.MaxLength} characters.");
        RuleFor(c => c.Text).Must(t => t is null || FormQuery.IsText(t))
            .WithMessage($"Cancellation note may be at most {AssertionText.MaxLength} characters.");
    }
}

/// <summary>Checks the shape of <see cref="EscalateFormQuery"/>.</summary>
internal sealed class EscalateFormQueryValidator : AbstractValidator<EscalateFormQuery>
{
    public EscalateFormQueryValidator()
    {
        RuleFor(c => c.QueryId).Must(id => !id.IsEmpty).WithMessage("Name the query.");
        RuleFor(c => c.EnrollmentId).Must(id => !id.IsEmpty).WithMessage("Name the enrollment.");
    }
}

/// <summary>Checks the shape of <see cref="GenerateFormQueryAgingDigest"/>.</summary>
internal sealed class GenerateFormQueryAgingDigestValidator : AbstractValidator<GenerateFormQueryAgingDigest>
{
    public GenerateFormQueryAgingDigestValidator()
    {
        RuleFor(c => c.DigestId).NotEqual(Guid.Empty).WithMessage("Name the digest.");
        RuleFor(c => c.StudyId).Must(id => !id.IsEmpty).WithMessage("Name the study.");
        RuleFor(c => c.RecipientRole).NotEmpty().MaximumLength(64);
        RuleFor(c => c.StudyCode).NotEmpty().MaximumLength(128);
    }
}
