using Cadence.Products.Atlas.Contracts;

using FluentValidation;

namespace Cadence.Products.Atlas.Compliance;

/// <summary>Validates <see cref="EtmfCompletenessWebhookPayload"/> before scope and lock guards run. @req:PRD-SUB-001</summary>
public sealed class EtmfCompletenessWebhookPayloadValidator : AbstractValidator<EtmfCompletenessWebhookPayload>
{
    public EtmfCompletenessWebhookPayloadValidator()
    {
        RuleFor(x => x.StudyKey).NotEmpty().WithName("study_key");
        RuleFor(x => x.Milestone).NotEmpty().WithName("milestone");
    }
}

/// <summary>Validates <see cref="EtmfCompletenessBatchWebhookPayload"/> before scope and lock guards run. @req:PRD-SUB-001</summary>
public sealed class EtmfCompletenessBatchWebhookPayloadValidator : AbstractValidator<EtmfCompletenessBatchWebhookPayload>
{
    public EtmfCompletenessBatchWebhookPayloadValidator()
    {
        RuleFor(x => x.StudyKey.Value).NotEmpty().MaximumLength(255).WithName("study_key");
        RuleFor(x => x.Milestone).NotEmpty().MaximumLength(255).WithName("milestone");
        RuleFor(x => x.Sites).NotNull();
        RuleForEach(x => x.Sites).ChildRules(site =>
        {
            site.RuleFor(s => s.SiteKey.Value).NotEmpty().MaximumLength(255).WithName("site_key");
        });
    }
}
