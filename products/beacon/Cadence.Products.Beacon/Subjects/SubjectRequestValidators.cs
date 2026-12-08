using Cadence.Products.Beacon.Contracts;

using FluentValidation;

namespace Cadence.Products.Beacon.Subjects;

/// <summary>Validates <see cref="SubjectCreateRequest"/> shape prior to handler execution.</summary>
public sealed class SubjectCreateRequestValidator : AbstractValidator<SubjectCreateRequest>
{
    public SubjectCreateRequestValidator()
    {
        RuleFor(x => x.SubjectCode)
            .NotEmpty()
            .MaximumLength(255)
            .OverridePropertyName("SubjectCode");

        RuleFor(x => x.StudyKey)
            .NotEmpty()
            .MaximumLength(255)
            .OverridePropertyName("StudyKey");

        RuleFor(x => x.SiteKey)
            .MaximumLength(255)
            .When(x => x.SiteKey is not null)
            .OverridePropertyName("SiteKey");
    }
}

/// <summary>Validates <see cref="SubjectConsentRequest"/> shape prior to handler execution.</summary>
public sealed class SubjectConsentRequestValidator : AbstractValidator<SubjectConsentRequest>
{
    public SubjectConsentRequestValidator()
    {
        RuleFor(x => x.ProtocolVersion)
            .NotNull();

        RuleFor(x => x.ProtocolVersion.StudyKey)
            .NotEmpty()
            .MaximumLength(255)
            .When(x => x.ProtocolVersion is not null);

        RuleFor(x => x.ProtocolVersion.VersionTag)
            .NotEmpty()
            .MaximumLength(255)
            .When(x => x.ProtocolVersion is not null);
    }
}

/// <summary>Validates <see cref="SubjectSiteAssignmentRequest"/> shape prior to handler execution.</summary>
public sealed class SubjectSiteAssignmentRequestValidator : AbstractValidator<SubjectSiteAssignmentRequest>
{
    public SubjectSiteAssignmentRequestValidator()
    {
        RuleFor(x => x.SiteKey)
            .NotEmpty()
            .MaximumLength(255)
            .OverridePropertyName("site_id");
    }
}

/// <summary>Validates <see cref="SubjectStateUpdateRequest"/> ensuring either status or state is non-whitespace.</summary>
public sealed class SubjectStateUpdateRequestValidator : AbstractValidator<SubjectStateUpdateRequest>
{
    public SubjectStateUpdateRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.Status) || !string.IsNullOrWhiteSpace(x.State))
            .WithMessage("Either status or state must be provided.")
            .WithErrorCode("MISSING_TARGET_STATE");
    }
}

/// <summary>Validates <see cref="SubjectReconsentRequest"/> shape prior to signature check and execution.</summary>
public sealed class SubjectReconsentRequestValidator : AbstractValidator<SubjectReconsentRequest>
{
    public SubjectReconsentRequestValidator()
    {
        RuleFor(x => x.SubjectKey).NotEmpty().MaximumLength(255);
        RuleFor(x => x.StudyKey).NotEmpty().MaximumLength(255);
        RuleFor(x => x.ProtocolVersion).NotEmpty().MaximumLength(255);
        RuleFor(x => x.VersionIndex).GreaterThanOrEqualTo(1);
    }
}
