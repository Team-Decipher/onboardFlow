using FluentValidation;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Validators;

public sealed class RejectApprovalStepRequestValidator : AbstractValidator<RejectApprovalStepRequestDto>
{
    public RejectApprovalStepRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => !string.IsNullOrWhiteSpace(x.ResolveReason()))
            .WithMessage("A rejection reason is required. Empty or whitespace-only reasons are refused.");

        RuleFor(x => x.Reason)
            .MaximumLength(2000)
            .When(x => x.Reason is not null)
            .WithMessage("Rejection reason cannot exceed 2000 characters.");

        RuleFor(x => x.Comment)
            .MaximumLength(2000)
            .When(x => x.Comment is not null)
            .WithMessage("Comment cannot exceed 2000 characters.");

        RuleFor(x => x.RejectionComment)
            .MaximumLength(2000)
            .When(x => x.RejectionComment is not null)
            .WithMessage("Rejection comment cannot exceed 2000 characters.");
    }
}
