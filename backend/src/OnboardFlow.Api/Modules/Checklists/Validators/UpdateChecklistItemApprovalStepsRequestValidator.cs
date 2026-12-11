using System;
using System.Linq;
using FluentValidation;
using FluentValidation.Results;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Checklists.DTOs;

namespace OnboardFlow.Api.Modules.Checklists.Validators;

public sealed class UpdateChecklistItemApprovalStepsRequestValidator : AbstractValidator<UpdateChecklistItemApprovalStepsRequestDto>
{
    public UpdateChecklistItemApprovalStepsRequestValidator(AppDbContext context)
    {
        RuleFor(x => x.Steps)
            .NotNull().WithMessage("Approval steps are required.")
            .NotEmpty().WithMessage("At least one approval step is required.");

        RuleFor(x => x.Steps)
            .Must(steps =>
            {
                if (steps is null || steps.Count == 0)
                {
                    return true;
                }

                var orders = steps.Select(s => s.SequenceOrder).ToList();
                if (orders.Distinct().Count() != orders.Count)
                {
                    return false;
                }

                return orders.OrderBy(o => o).SequenceEqual(Enumerable.Range(1, orders.Count));
            })
            .WithMessage("SequenceOrder values must be strictly sequential starting at 1 with no duplicates or gaps.");

        RuleForEach(x => x.Steps).ChildRules(step =>
        {
            step.RuleFor(s => s.SequenceOrder)
                .GreaterThanOrEqualTo(1)
                .WithMessage("SequenceOrder must be at least 1.");

            step.RuleFor(s => s.StepName)
                .Must(name => !string.IsNullOrWhiteSpace(name))
                .WithMessage("StepName is required.")
                .MaximumLength(150)
                .WithMessage("StepName cannot exceed 150 characters.");

            step.RuleFor(s => s.DueInDays)
                .GreaterThanOrEqualTo(1)
                .WithMessage("DueInDays must be at least 1.");

            step.RuleFor(s => s.ReviewerId)
                .NotEqual(Guid.Empty)
                .WithMessage("ReviewerId is required.");
        });

        RuleFor(x => x.Steps)
            .CustomAsync(async (steps, validationContext, ct) =>
            {
                if (steps is null || steps.Count == 0)
                {
                    return;
                }

                var reviewerIds = steps
                    .Select(s => s.ReviewerId)
                    .Where(id => id != Guid.Empty)
                    .Distinct()
                    .ToList();

                if (reviewerIds.Count == 0)
                {
                    return;
                }

                var users = await context.Users
                    .AsNoTracking()
                    .Where(u => reviewerIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id, ct);

                for (var i = 0; i < steps.Count; i++)
                {
                    var reviewerId = steps[i].ReviewerId;
                    if (reviewerId == Guid.Empty)
                    {
                        continue;
                    }

                    if (!users.TryGetValue(reviewerId, out var user))
                    {
                        validationContext.AddFailure(new ValidationFailure(
                            $"Steps[{i}].ReviewerId",
                            $"Reviewer with ID '{reviewerId}' does not exist."));
                        continue;
                    }

                    if (!user.IsActive)
                    {
                        validationContext.AddFailure(new ValidationFailure(
                            $"Steps[{i}].ReviewerId",
                            $"User '{user.FullName}' is inactive and cannot be assigned to an approval step."));
                        continue;
                    }

                    if (!string.Equals(user.Role, AppRoles.Reviewer, StringComparison.Ordinal))
                    {
                        validationContext.AddFailure(new ValidationFailure(
                            $"Steps[{i}].ReviewerId",
                            $"User '{user.FullName}' must have the '{AppRoles.Reviewer}' role to be assigned to an approval step."));
                    }
                }
            });
    }
}
