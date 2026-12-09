using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using OnboardFlow.Api.Common.Authorization;
using OnboardFlow.Api.Data;
using OnboardFlow.Api.Modules.Checklists.Domain;
using OnboardFlow.Api.Modules.Checklists.DTOs;
using OnboardFlow.Api.Modules.Checklists.Validators;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Checklists.Services;

public sealed class ChecklistApprovalWorkflowService : IChecklistApprovalWorkflowService
{
    private readonly AppDbContext _context;
    private readonly IValidator<UpdateChecklistItemApprovalStepsRequestDto> _validator;
    private readonly TimeProvider _timeProvider;

    public ChecklistApprovalWorkflowService(
        AppDbContext context,
        IValidator<UpdateChecklistItemApprovalStepsRequestDto>? validator = null,
        TimeProvider? timeProvider = null)
    {
        _context = context;
        _validator = validator ?? new UpdateChecklistItemApprovalStepsRequestValidator(context);
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ChecklistItemApprovalWorkflowDto?> GetWorkflowAsync(
        Guid checklistId,
        Guid itemId,
        CancellationToken ct = default)
    {
        var item = await _context.ChecklistItems
            .AsNoTracking()
            .Include(i => i.ChecklistTemplate)
            .Include(i => i.AssignedReviewer)
            .Include(i => i.ApprovalSteps)
                .ThenInclude(s => s.Reviewer)
            .FirstOrDefaultAsync(i => i.Id == itemId && i.ChecklistTemplateId == checklistId, ct);

        if (item is null || item.ChecklistTemplate is null)
        {
            return null;
        }

        var eligibleReviewers = await _context.Users
            .AsNoTracking()
            .Where(u => u.IsActive && u.Role == AppRoles.Reviewer)
            .OrderBy(u => u.FullName)
            .Select(u => new EligibleReviewerDto
            {
                Id = u.Id,
                FullName = u.FullName,
                Email = u.Email
            })
            .ToListAsync(ct);

        return new ChecklistItemApprovalWorkflowDto
        {
            ItemId = item.Id,
            DocumentName = item.DocumentName,
            ChecklistId = item.ChecklistTemplate.Id,
            ChecklistName = item.ChecklistTemplate.Name,
            Steps = ChecklistApprovalStepMapper.MapItemSteps(item),
            EligibleReviewers = eligibleReviewers
        };
    }

    public async Task<ApprovalWorkflowUpdateResult> UpdateWorkflowAsync(
        Guid checklistId,
        Guid itemId,
        UpdateChecklistItemApprovalStepsRequestDto request,
        ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        var item = await _context.ChecklistItems
            .Include(i => i.ChecklistTemplate)
            .FirstOrDefaultAsync(i => i.Id == itemId && i.ChecklistTemplateId == checklistId, ct);

        if (item is null || item.ChecklistTemplate is null)
        {
            return new ApprovalWorkflowUpdateResult
            {
                Outcome = ApprovalWorkflowUpdateOutcome.NotFound,
                Message = $"Checklist item '{itemId}' was not found on checklist '{checklistId}'."
            };
        }

        var validation = await _validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
        {
            var errors = validation.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(
                    g => g.Key,
                    g => g.Select(e => e.ErrorMessage).Distinct().ToArray());

            return new ApprovalWorkflowUpdateResult
            {
                Outcome = ApprovalWorkflowUpdateOutcome.ValidationFailed,
                Message = validation.Errors.First().ErrorMessage,
                Errors = errors
            };
        }

        var orderedInput = request.Steps
            .OrderBy(s => s.SequenceOrder)
            .Select(s => new ChecklistItemApprovalStepInputDto
            {
                SequenceOrder = s.SequenceOrder,
                StepName = s.StepName.Trim(),
                ReviewerId = s.ReviewerId,
                DueInDays = s.DueInDays
            })
            .ToList();

        var nowUtc = _timeProvider.GetUtcNow().UtcDateTime;

        await using var transaction = _context.Database.IsRelational()
            ? await _context.Database.BeginTransactionAsync(ct)
            : null;

        var existingSteps = await _context.ChecklistItemApprovalSteps
            .Where(s => s.ChecklistItemId == item.Id)
            .ToListAsync(ct);

        if (existingSteps.Count > 0)
        {
            _context.ChecklistItemApprovalSteps.RemoveRange(existingSteps);
            // Flush deletes first so PostgreSQL unique index (ChecklistItemId, SequenceOrder) never collides on replace/reorder.
            await _context.SaveChangesAsync(ct);
        }

        var newSteps = orderedInput.Select(input => new ChecklistItemApprovalStep
        {
            Id = Guid.NewGuid(),
            ChecklistItemId = item.Id,
            SequenceOrder = input.SequenceOrder,
            StepName = input.StepName,
            ReviewerId = input.ReviewerId,
            DueInDays = input.DueInDays,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc
        }).ToList();

        await _context.ChecklistItemApprovalSteps.AddRangeAsync(newSteps, ct);

        // Preserve backwards compatibility with single-reviewer consumers
        item.AssignedReviewerId = orderedInput[0].ReviewerId;

        var actorId = actor.FindFirstValue("userId")
            ?? actor.FindFirstValue("sub")
            ?? actor.FindFirstValue(ClaimTypes.NameIdentifier);
        var actorName = actor.FindFirstValue(ClaimTypes.Name) ?? actor.FindFirstValue("name");
        var actorEmail = actor.FindFirstValue(ClaimTypes.Email) ?? actor.FindFirstValue("email");
        var actorRole = actor.FindFirstValue(ClaimTypes.Role) ?? actor.FindFirstValue("role") ?? AppRoles.Administrator;

        var stepChain = string.Join(
            " -> ",
            orderedInput.Select(s => $"{s.StepName} ({s.DueInDays}d)"));

        _context.AuditLogs.Add(new AuditEntry
        {
            Id = Guid.NewGuid(),
            Action = "Approval workflow updated",
            ActorId = actorId,
            ActorName = string.IsNullOrWhiteSpace(actorName) ? "Administrator" : actorName,
            ActorEmail = actorEmail,
            ActorRole = actorRole,
            TargetEntity = nameof(ChecklistItem),
            TargetId = item.Id.ToString(),
            Details = $"Updated approval workflow for item '{item.DocumentName}' on checklist '{item.ChecklistTemplate.Name}': {stepChain}.",
            TimestampUtc = nowUtc
        });

        await _context.SaveChangesAsync(ct);

        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        var updatedWorkflow = await GetWorkflowAsync(checklistId, itemId, ct);
        return new ApprovalWorkflowUpdateResult
        {
            Outcome = ApprovalWorkflowUpdateOutcome.Succeeded,
            Workflow = updatedWorkflow
        };
    }
}
