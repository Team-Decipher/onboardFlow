using FluentValidation;
using OnboardFlow.Api.Modules.Approvals.DTOs;

namespace OnboardFlow.Api.Modules.Approvals.Validators;

public sealed class RejectDocumentRequestValidator : AbstractValidator<RejectDocumentRequestDto>
{
    public RejectDocumentRequestValidator()
    {
        RuleFor(x => x.RejectionComment)
            .Must(comment => !string.IsNullOrWhiteSpace(comment))
            .WithMessage("A rejection comment is required. Empty or whitespace-only comments are refused.")
            .MaximumLength(2000)
            .WithMessage("Rejection comment cannot exceed 2000 characters.");
    }
}
