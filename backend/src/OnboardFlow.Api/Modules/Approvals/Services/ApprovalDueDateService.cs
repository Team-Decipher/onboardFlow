using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using OnboardFlow.Api.Modules.Approvals.Domain;
using OnboardFlow.Api.Modules.Approvals.DTOs;
using OnboardFlow.Api.Modules.Approvals.Repositories;
using OnboardFlow.Api.Modules.UsersAndAccess.Domain;

namespace OnboardFlow.Api.Modules.Approvals.Services;

/// <summary>
/// Tier 2 business logic service for US-34: Set Approval Due Date.
/// </summary>
public sealed class ApprovalDueDateService : IApprovalDueDateService
{
    private readonly IApprovalDueDateRepository _repository;
    private readonly TimeProvider _timeProvider;

    public ApprovalDueDateService(
        IApprovalDueDateRepository repository,
        TimeProvider? timeProvider = null)
    {
        _repository = repository;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<SetApprovalStepDueDateResult> SetDueDateAsync(
        SetApprovalStepDueDateCommand command,
        CancellationToken ct = default)
    {
        if (command.DueDate == default)
        {
            return ValidationFailed("A due date must be selected.");
        }

        var utcNow = _timeProvider.GetUtcNow().UtcDateTime;
        var todayUtc = utcNow.Date;
        var newDueDateUtc = DateTime.SpecifyKind(command.DueDate.Date, DateTimeKind.Utc);

        if (newDueDateUtc < todayUtc)
        {
            return ValidationFailed("The due date cannot be in the past.");
        }

        if (_repository.IsRelationalDatabase)
        {
            return await SetDueDateRelationalAsync(command, newDueDateUtc, utcNow, ct);
        }

        return await SetDueDateNonRelationalAsync(command, newDueDateUtc, utcNow, ct);
    }

    private async Task<SetApprovalStepDueDateResult> SetDueDateRelationalAsync(
        SetApprovalStepDueDateCommand command,
        DateTime newDueDateUtc,
        DateTime utcNow,
        CancellationToken ct)
    {
        await using var transaction = await _repository.BeginTransactionAsync(ct);

        var step = await _repository.GetApprovalStepWithDetailsAsync(command.ApprovalStepId, ct);
        var validationFailure = ValidateStepAndDate(step, command.ApprovalStepId, newDueDateUtc);
        if (validationFailure is not null)
        {
            await transaction.RollbackAsync(ct);
            return validationFailure;
        }

        var previousDueDate = step!.DueDate;
        var updated = await _repository.TryConditionalUpdateDueDateAsync(
            step.Id,
            step.RowVersion,
            newDueDateUtc,
            utcNow,
            ct);

        if (!updated)
        {
            await transaction.RollbackAsync(ct);
            return ConflictResult("This approval step was modified concurrently. Please refresh and try again.");
        }

        await AddDueDateAuditAsync(step, previousDueDate, newDueDateUtc, command, utcNow, ct);
        await _repository.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return SucceededResult(step, previousDueDate, newDueDateUtc, utcNow);
    }

    private async Task<SetApprovalStepDueDateResult> SetDueDateNonRelationalAsync(
        SetApprovalStepDueDateCommand command,
        DateTime newDueDateUtc,
        DateTime utcNow,
        CancellationToken ct)
    {
        var stepLock = ApprovalStepLocks.GetLock(command.ApprovalStepId);
        await stepLock.WaitAsync(ct);
        try
        {
            var step = await _repository.GetApprovalStepWithDetailsAsync(command.ApprovalStepId, ct);
            var validationFailure = ValidateStepAndDate(step, command.ApprovalStepId, newDueDateUtc);
            if (validationFailure is not null)
            {
                return validationFailure;
            }

            var previousDueDate = step!.DueDate;

            step.DueDate = newDueDateUtc;
            step.UpdatedAtUtc = utcNow;
            step.RowVersion = Guid.NewGuid();

            await AddDueDateAuditAsync(step, previousDueDate, newDueDateUtc, command, utcNow, ct);
            await _repository.SaveChangesAsync(ct);

            return SucceededResult(step, previousDueDate, newDueDateUtc, utcNow);
        }
        finally
        {
            stepLock.Release();
        }
    }

    private static SetApprovalStepDueDateResult? ValidateStepAndDate(
        ApprovalStep? step,
        Guid approvalStepId,
        DateTime newDueDateUtc)
    {
        if (step is null)
        {
            return new SetApprovalStepDueDateResult
            {
                Outcome = SetApprovalStepDueDateOutcome.NotFound,
                Message = $"Approval step '{approvalStepId}' was not found."
            };
        }

        if (!ApprovalStepStateHelper.IsPendingMutableStep(step))
        {
            return ConflictResult($"Only Pending approval steps can have their due date changed. Current status is '{step.Status}'.");
        }

        if (step.DueDate.HasValue && step.DueDate.Value.Date == newDueDateUtc.Date)
        {
            return ValidationFailed("The due date is already set to that date.");
        }

        return null;
    }

    private Task AddDueDateAuditAsync(
        ApprovalStep step,
        DateTime? previousDueDate,
        DateTime newDueDateUtc,
        SetApprovalStepDueDateCommand command,
        DateTime utcNow,
        CancellationToken ct)
    {
        var documentName = step.CaseChecklistItem?.DocumentName ?? "Document review";
        var stepName = string.IsNullOrWhiteSpace(step.StepName) ? "Approval step" : step.StepName.Trim();
        var oldText = previousDueDate.HasValue
            ? previousDueDate.Value.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)
            : "none";
        var newText = newDueDateUtc.ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var actorDisplay = command.ActorName ?? command.ActorEmail ?? "System";

        return _repository.AddAuditEntryAsync(new AuditEntry
        {
            Action = "APPROVAL_DUE_DATE_CHANGED",
            ActorId = command.ActorUserId?.ToString(),
            ActorName = actorDisplay,
            ActorEmail = command.ActorEmail,
            ActorRole = command.ActorRole,
            RelatedCaseId = step.OnboardingCaseId,
            TargetEntity = "ApprovalStep",
            TargetId = step.Id.ToString(),
            Details = $"Changed due date for {documentName} review ({stepName}) from {oldText} to {newText}.",
            TimestampUtc = utcNow
        }, ct);
    }

    private static SetApprovalStepDueDateResult ValidationFailed(string message) => new()
    {
        Outcome = SetApprovalStepDueDateOutcome.ValidationFailed,
        Message = message
    };

    private static SetApprovalStepDueDateResult ConflictResult(string message) => new()
    {
        Outcome = SetApprovalStepDueDateOutcome.Conflict,
        Message = message
    };

    private static SetApprovalStepDueDateResult SucceededResult(
        ApprovalStep step,
        DateTime? previousDueDate,
        DateTime newDueDateUtc,
        DateTime utcNow) => new()
    {
        Outcome = SetApprovalStepDueDateOutcome.Succeeded,
        Message = $"Due date updated to {newDueDateUtc.ToString("dd MMM yyyy", CultureInfo.InvariantCulture)}.",
        Response = new SetApprovalStepDueDateResponseDto
        {
            ApprovalStepId = step.Id,
            OnboardingCaseId = step.OnboardingCaseId,
            CaseChecklistItemId = step.CaseChecklistItemId,
            PreviousDueDate = previousDueDate,
            DueDate = newDueDateUtc,
            UpdatedAtUtc = utcNow
        }
    };
}
