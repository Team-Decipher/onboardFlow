namespace OnboardFlow.Api.Modules.Approvals.Domain;

public enum ApprovalStepStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Skipped = 3,
    Reassigned = 4,
    Cancelled = 5
}
