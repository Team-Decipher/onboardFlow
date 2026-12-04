using FluentValidation;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Validators;

public sealed class ReturnForCorrectionRequestValidator : AbstractValidator<ReturnForCorrectionRequestDto>
{
    public ReturnForCorrectionRequestValidator()
    {
        RuleFor(x => x.Reason)
            .Must(reason => !string.IsNullOrWhiteSpace(reason))
            .WithMessage("A return-for-correction reason is required.")
            .MaximumLength(2000)
            .WithMessage("Reason cannot exceed 2000 characters.");
    }
}
