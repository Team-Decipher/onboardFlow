using System;
using System.Collections.Concurrent;
using System.Threading;

namespace OnboardFlow.Api.Modules.Approvals.Services;

internal static class ApprovalStepLocks
{
    private static readonly ConcurrentDictionary<Guid, SemaphoreSlim> Locks = new();

    public static SemaphoreSlim GetLock(Guid stepId) =>
        Locks.GetOrAdd(stepId, _ => new SemaphoreSlim(1, 1));
}
