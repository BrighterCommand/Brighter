using TUnit.Core;
using TUnit.Core.Helpers;

[assembly: ParallelLimiter<ProcessorCountParallelLimit>]

namespace Paramore.Brighter.Core.Tests;

public static class GlobalSetup
{
    private const int WorkersPerProcessor = 8;

    /// <summary>
    /// Many tests block their thread while they wait for background work, and as many tests run at once as there are
    /// processors, which is also the pool's default minimum. Raising the minimum leaves threads for that background work,
    /// which would otherwise wait for the pool to add them slowly.
    /// </summary>
    [Before(HookType.Assembly)]
    public static void RaiseThreadPoolMinimum()
    {
        ThreadPool.GetMinThreads(out var workers, out var completionPorts);
        ThreadPool.SetMinThreads(Math.Max(workers, Environment.ProcessorCount * WorkersPerProcessor), completionPorts);
    }
}
