using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Sweeping.TestDoubles;
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Core.Tests.Sweeping;

public class SweeperAllocationTests
{
    private const int SweepsToRun = 10_000;
    private const int WindowSize = 100;
    private const int WarmUpSweeps = 100;
    private const int TimerIntervalSeconds = 5;

    // Re-jitting a hot method can shift what a sweep allocates by a few bytes, once. A leak that each sweep re-reads grows
    // with the number of sweeps, so over this run it adds at least tens of kilobytes and is well clear of this tolerance.
    private const double JitTolerance = 1.05;

    [Test]
    public async Task When_ten_thousand_sweeps_run_should_not_grow_the_per_sweep_allocation()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider();
        using var outbox = new SweepableOutbox();
        using var meter = new AllocationReadingSweeperMeter(SweepsToRun);
        var sweeper = new TimedOutboxSweeper(
            outbox.ScopeFactory,
            new InMemoryLock(),
            new TimedOutboxSweeperOptions { TimerInterval = TimerIntervalSeconds, MinimumMessageAge = TimeSpan.Zero },
            timeProvider: timeProvider,
            meter: meter);

        //Act
        await sweeper.StartAsync(CancellationToken.None);
        var allSwept = true;
        for (var sweep = 1; sweep <= SweepsToRun && allSwept; sweep++)
        {
            if (sweep > 1)
                timeProvider.Advance(TimeSpan.FromSeconds(TimerIntervalSeconds));
            allSwept = meter.WaitForSweep(sweep, TimeSpan.FromSeconds(10));
        }
        await sweeper.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        sweeper.Dispose();

        //Assert
        await Assert.That(allSwept).IsTrue().Because($"The sweeper recorded only {meter.Sweeps} of {SweepsToRun} sweeps");
        var earlierMean = MeanBytesPerSweep(meter, WarmUpSweeps);
        var lastMean = MeanBytesPerSweep(meter, SweepsToRun - WindowSize);
        await Assert.That(lastMean <= earlierMean * JitTolerance).IsTrue().Because($"Mean bytes per sweep grew from {earlierMean} (sweeps {WarmUpSweeps + 1}-{WarmUpSweeps + WindowSize}) to {lastMean} (the last {WindowSize} sweeps)");
    }

    private static double MeanBytesPerSweep(AllocationReadingSweeperMeter meter, int firstSweep)
    {
        long total = 0;
        for (var sweep = firstSweep; sweep < firstSweep + WindowSize; sweep++)
            total += meter.BytesAllocatedBySweep(sweep);
        return (double)total / WindowSize;
    }
}
