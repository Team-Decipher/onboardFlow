using System;
using System.Collections.Concurrent;
using System.Threading;

namespace OnboardFlow.Api.Modules.Approvals.Services;

internal static class ApprovalStepLocks
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> StepLocks = new();
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> CaseLocks = new();
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> RoutingLocks = new();

    public static SemaphoreSlim GetLock(Guid stepId) =>
        StepLocks.GetOrAdd(stepId, _ => new SemaphoreSlim(1, 1));

    public static SemaphoreSlim GetCaseLock(Guid onboardingCaseId) =>
        CaseLocks.GetOrAdd(onboardingCaseId, _ => new SemaphoreSlim(1, 1));

    public static SemaphoreSlim GetRoutingLock(Guid caseChecklistItemId, Guid? documentVersionId, int versionNumber)
    {
        var key = documentVersionId.HasValue
            ? $"{caseChecklistItemId:N}:v:{documentVersionId.Value:N}"
            : $"{caseChecklistItemId:N}:n:{versionNumber}";
        return RoutingLocks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
    }
}
