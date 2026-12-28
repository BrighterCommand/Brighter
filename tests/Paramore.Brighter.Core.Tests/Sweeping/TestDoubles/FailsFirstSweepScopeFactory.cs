using System;
using System.Threading;
using Microsoft.Extensions.DependencyInjection;

namespace Paramore.Brighter.Core.Tests.Sweeping.TestDoubles;

/// <summary>
/// An <see cref="IServiceScopeFactory"/> whose scope for the first sweep throws, as a provider being torn down at
/// shutdown would. That is the second <see cref="CreateScope"/> of a sweeper, after the one it creates when it starts;
/// the other calls go to the real factory.
/// </summary>
public sealed class FailsFirstSweepScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
{
    private int _calls;

    public ManualResetEventSlim FirstSweepFailed { get; } = new(false);

    public IServiceScope CreateScope()
    {
        if (Interlocked.Increment(ref _calls) == 2)
        {
            FirstSweepFailed.Set();
            throw new ObjectDisposedException(nameof(IServiceProvider));
        }

        return inner.CreateScope();
    }
}
