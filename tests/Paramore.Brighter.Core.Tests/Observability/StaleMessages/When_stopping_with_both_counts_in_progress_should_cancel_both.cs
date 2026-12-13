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
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Core.Tests.Observability.StaleMessages;

public class StoppingWithBothCountsInProgressTests
{
    private static readonly DateTimeOffset s_start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private readonly TimerCountingTimeProvider _clock = new(s_start);

    [Test]
    public async Task When_stopping_with_both_counts_in_progress_should_cancel_both()
    {
        //Arrange
        var outbox = new StaleMessageTopicCountingOutbox(_clock);
        outbox.BlockUntilReleased();
        outbox.BlockTopicCountUntilReleased();
        using var metrics = new StaleMessageMetricsFixture(services =>
        {
            services.AddSingleton<TimeProvider>(_clock);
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
        await monitor.StartAsync(default);
        await WaitUntilTheMonitorWaits(1);
        _clock.Advance(TimeSpan.FromMinutes(1));
        await Assert.That(SpinWait.SpinUntil(
            () => outbox.CountCalls.Count == 1 && outbox.TopicCountCalls.Count == 1,
            TimeSpan.FromSeconds(5))).IsTrue();
        var overallToken = outbox.CountCalls.Single().CancellationToken;
        var perTopicToken = outbox.TopicCountCalls.Single().CancellationToken;
        await Assert.That(AdvanceReturns(TimeSpan.FromSeconds(5))).IsTrue();

        bool cancelled;
        bool waitsForTheTimeout;
        bool timeoutReturned;
        bool stopped;
        bool laterReturned;

        //Act
        try
        {
            var stopping = monitor.StopAsync(CancellationToken.None);
            cancelled = SpinWait.SpinUntil(
                () => overallToken.IsCancellationRequested && perTopicToken.IsCancellationRequested,
                TimeSpan.FromSeconds(5));
            waitsForTheTimeout = SpinWait.SpinUntil(() => _clock.TimersCreated >= 2, TimeSpan.FromSeconds(5));
            timeoutReturned = AdvanceReturns(TimeSpan.FromSeconds(10));
            stopped = SpinWait.SpinUntil(() => stopping.IsCompleted, TimeSpan.FromSeconds(5));
            laterReturned = AdvanceReturns(TimeSpan.FromMinutes(10));
        }
        finally
        {
            outbox.Release(0);
            outbox.ReleaseTopicCount(new Dictionary<RoutingKey, int> { { new RoutingKey("orders"), 0 } });
        }

        //Assert
        await Assert.That(cancelled).IsTrue();
        await Assert.That(waitsForTheTimeout).IsTrue();
        await Assert.That(timeoutReturned).IsTrue();
        await Assert.That(stopped).IsTrue();
        await Assert.That(laterReturned).IsTrue();
        await Assert.That(outbox.CountCalls.Select(call => call.CalledAt)).IsEquivalentTo(new DateTimeOffset?[] { s_start.AddMinutes(1) }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(outbox.TopicCountCalls.Select(call => call.CalledAt)).IsEquivalentTo(new DateTimeOffset?[] { s_start.AddMinutes(1) }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private static InMemoryMessageProducer Producer(string topic) =>
        new(new InternalBus(), new Publication { Topic = new RoutingKey(topic) });

    private bool AdvanceReturns(TimeSpan step)
    {
        var advance = Task.Run(() => _clock.Advance(step));
        return SpinWait.SpinUntil(() => advance.IsCompleted, TimeSpan.FromSeconds(5));
    }

    private async Task WaitUntilTheMonitorWaits(int timers) =>
        await Assert.That(SpinWait.SpinUntil(() => _clock.TimersCreated >= timers, TimeSpan.FromSeconds(5))).IsTrue();
}
