using System;
using System.Collections.Generic;
using System.Linq;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Checklists.DTOs;

namespace OnboardFlow.Api.Modules.Checklists.Services;

public static class ChecklistApprovalStepMapper
{
    public static List<ChecklistItemApprovalStepDto> MapItemSteps(ChecklistItem item)
    {
        if (item.ApprovalSteps.Count > 0)
        {
            return item.ApprovalSteps
                .OrderBy(s => s.SequenceOrder)
                .Select(s => new ChecklistItemApprovalStepDto
                {
                    Id = s.Id,
                    SequenceOrder = s.SequenceOrder,
                    StepName = s.StepName,
                    ReviewerId = s.ReviewerId,
                    ReviewerName = s.Reviewer?.FullName ?? string.Empty,
                    DueInDays = s.DueInDays
                })
                .ToList();
        }

        if (item.AssignedReviewerId.HasValue)
        {
            return new List<ChecklistItemApprovalStepDto>
            {
                new()
                {
                    Id = Guid.Empty,
                    SequenceOrder = 1,
                    StepName = "Review",
                    ReviewerId = item.AssignedReviewerId.Value,
                    ReviewerName = item.AssignedReviewer?.FullName ?? string.Empty,
                    DueInDays = item.DueDays is > 0 ? item.DueDays.Value : 2
                }
            };
        }

        return new List<ChecklistItemApprovalStepDto>();
    }
}
