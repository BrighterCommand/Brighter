#region Licence
/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion
#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Core.Tests.Observability.StaleMessages;

[NotInParallel]
public class RepeatedAbandonmentTests
{
    private const string COUNT = "paramore.brighter.outbox.stale.count";
    private const string OUTCOME = "paramore.brighter.outbox.stale.outcome";
    private static readonly DateTimeOffset s_start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Test]
    public async Task When_counts_keep_being_abandoned_should_differ_from_counts_of_zero()
    {
        //Arrange
        Action<StaleMessageCountingOutbox> blockTheNextTwoCounts = outbox =>
        {
            outbox.BlockUntilCancelled();
            outbox.BlockUntilCancelled();
        };

        //Act
        var abandoned = await CollectAsync(blockTheNextTwoCounts);
        var zero = await CollectAsync(_ => { });

        //Assert
        await Assert.That(abandoned.Select(totals => totals.At)).IsEquivalentTo(zero.Select(totals => totals.At), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        foreach (var pair in abandoned.Zip(zero))
        {
            await Assert.That(pair.First.Completed).IsNotEqualTo(pair.Second.Completed);
        }
        foreach (var pair in abandoned.Zip(zero))
        {
            await Assert.That(pair.First.Abandoned).IsNotEqualTo(pair.Second.Abandoned);
        }
        foreach (var value in abandoned.SelectMany(totals => totals.Gauge))
        {
            await Assert.That(value).IsEqualTo(0);
        }
        foreach (var value in zero.SelectMany(totals => totals.Gauge))
        {
            await Assert.That(value).IsEqualTo(0);
        }
    }

    private static async Task<IReadOnlyList<CollectedTotals>> CollectAsync(Action<StaleMessageCountingOutbox> afterTheFirstCount)
    {
        var clock = new TimerCountingTimeProvider(s_start);
        var outbox = new StaleMessageCountingOutbox(clock);
        outbox.Returns(0);
        using var metrics = new StaleMessageMetricsFixture(services =>
        {
            services.AddSingleton<TimeProvider>(clock);
            var builder = new ServiceCollectionBrighterBuilder(
                services,
                new ServiceCollectionSubscriberRegistry(services),
                new ServiceCollectionMessageMapperRegistryBuilder(services));
            builder.AddProducers(configuration =>
            {
                configuration.ProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
                {
                    { new RoutingKey("orders"), Producer("orders") }
                });
                configuration.Outbox = outbox;
            });
            builder.UseOutboxStaleMessageMonitor(TimeSpan.FromMinutes(5), options =>
                options.MeasurementInterval = TimeSpan.FromMinutes(1));
        });
        using var monitor = metrics.Services.GetServices<IHostedService>().OfType<TimedOutboxStaleMessageMonitor>().Single();
        var readings = metrics.Services.GetRequiredService<OutboxStaleMessageReadings>();
        await monitor.StartAsync(default);
        await Assert.That(SpinWait.SpinUntil(() => clock.TimersCreated >= 1, TimeSpan.FromSeconds(5))).IsTrue();
        clock.Advance(TimeSpan.FromSeconds(59));

        var firstCollection = s_start.AddMinutes(2).AddSeconds(15);
        var end = s_start.AddMinutes(3).AddSeconds(30);
        var now = s_start.AddSeconds(59);
        var dueTimes = 0;
        var collected = new List<CollectedTotals>();

        while (now < end)
        {
            now = now.AddSeconds(1);
            await Assert.That(AdvanceReturns(clock, TimeSpan.FromSeconds(1))).IsTrue().Because($"the clock was held at {now:HH:mm:ss}");

            if (now.Second == 0)
            {
                dueTimes++;
                SpinWait.SpinUntil(() => outbox.CountCalls.Count >= dueTimes, TimeSpan.FromSeconds(5));
            }

            if (now.Second == 10)
            {
                SpinWait.SpinUntil(() => Ended(readings) >= dueTimes, TimeSpan.FromSeconds(5));
                if (dueTimes == 1)
                    afterTheFirstCount(outbox);
            }

            var observed = metrics.Observe();
            if (now >= firstCollection && now.Second % 10 == 5)
                collected.Add(new CollectedTotals(now, Overall(observed, "completed"), Overall(observed, "abandoned"), Gauge(observed)));
        }

        return collected;
    }

    private static long Ended(OutboxStaleMessageReadings readings) =>
        readings.GetTotal(StaleMessageCount.Overall, StaleMeasurementOutcome.Completed)
        + readings.GetTotal(StaleMessageCount.Overall, StaleMeasurementOutcome.Abandoned);

    private static long Overall(IEnumerable<StaleMeasurement> measurements, string outcome) =>
        measurements
            .Where(m => m.Instrument == ObservedStaleMessageInstruments.MEASUREMENTS
                && Equals(m.Attributes[COUNT], "overall")
                && Equals(m.Attributes[OUTCOME], outcome))
            .Sum(m => m.Value);

    private static IReadOnlyList<long> Gauge(IEnumerable<StaleMeasurement> measurements) =>
        measurements
            .Where(m => m.Instrument == ObservedStaleMessageInstruments.MESSAGES)
            .Select(m => m.Value)
            .ToList();

    private static InMemoryMessageProducer Producer(string topic) =>
        new(new InternalBus(), new Publication { Topic = new RoutingKey(topic) });

    private static bool AdvanceReturns(TimerCountingTimeProvider clock, TimeSpan step)
    {
        var advance = Task.Run(() => clock.Advance(step));
        return SpinWait.SpinUntil(() => advance.IsCompleted, TimeSpan.FromSeconds(5));
    }

    private sealed record CollectedTotals(DateTimeOffset At, long Completed, long Abandoned, IReadOnlyList<long> Gauge);
}
