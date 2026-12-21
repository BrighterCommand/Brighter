#region Licence

/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Diagnostics.Metrics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Core.Tests.Sweeping.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.Hosting;
using Paramore.Brighter.Outbox.Hosting.HealthChecks;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Sweeping;

[NotInParallel]
public class BreakerLookupThrowsOnInactiveSweeperTests
{
    private const string TrippedTopics = "paramore.brighter.outbox_sweeper.tripped_topics";

    [Test]
    public async Task When_the_breaker_lookup_throws_on_an_inactive_sweeper_should_report_tripped_topics_unreadable()
    {
        //Arrange
        var marker = $"inactive-lookup-check-{Guid.NewGuid():N}";
        var state = InactiveState();
        var check = new OutboxSweeperInvestigateHealthCheck(state, new TimedOutboxSweeperOptions(), () => throw new InvalidOperationException(marker), 3);

        //Act
        HealthCheckResult result = default;
        var exception = await TestExceptionRecorder.CaptureAsync(async () => result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None));

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(state.Read().IsActive).IsFalse();
        await Assert.That(state.Read().IsStopped).IsFalse();
        await Assert.That(result.Status).IsEqualTo(HealthStatus.Degraded);
        await Assert.That(result.Data[RemedyCheckConvention.RemedyKindKey]).IsEqualTo(RemedyCheckConvention.Name(RemedyKind.Investigate));
        await Assert.That(await Assert.That(result.Data[RemedyCheckConvention.ConditionsKey]).IsTypeOf<string[]>()).IsEquivalentTo(new[] { "tripped_topics_unreadable" }, CollectionOrdering.Matching);
        var logged = await Assert.That(CapturingLogSink.Instance.Find(typeof(OutboxSweeperInvestigateHealthCheck).FullName!, marker)).HasSingleItem();
        await Assert.That(logged.Level).IsEqualTo(Serilog.Events.LogEventLevel.Error);
        await Assert.That(logged.Exception).IsTypeOf<InvalidOperationException>();
    }

    [Test]
    public async Task When_the_breaker_lookup_throws_on_an_inactive_sweeper_should_record_zero_and_log_the_gauge_fault_once()
    {
        //Arrange
        var marker = $"inactive-lookup-gauge-{Guid.NewGuid():N}";
        var state = InactiveState();

        //Act
        var values = Observe(state, () => throw new InvalidOperationException(marker), out var recordException);

        //Assert
        await Assert.That(recordException).IsNull();
        await Assert.That(values).IsEquivalentTo([0L], CollectionOrdering.Matching);
        var logged = await Assert.That(CapturingLogSink.Instance.Find(typeof(SweeperMeter).FullName!, marker)).HasSingleItem();
        await Assert.That(logged.Level).IsEqualTo(Serilog.Events.LogEventLevel.Warning);
    }

    [Test]
    public async Task When_the_breaker_lookup_throws_on_a_stopped_sweeper_should_report_healthy_without_calling_the_lookup()
    {
        //Arrange
        var state = InactiveState();
        state.Stopped();
        var calls = 0;
        var check = new OutboxSweeperInvestigateHealthCheck(state, new TimedOutboxSweeperOptions(), () =>
        {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("stopped-lookup");
        }, 3);

        //Act
        var result = await check.CheckHealthAsync(new HealthCheckContext(), CancellationToken.None);

        //Assert
        await Assert.That(state.Read().IsStopped).IsTrue();
        await Assert.That(calls).IsEqualTo(0);
        await Assert.That(result.Status).IsEqualTo(HealthStatus.Healthy);
    }

    private static OutboxSweeperState InactiveState()
    {
        var state = new OutboxSweeperState(new FakeTimeProvider());
        state.SweepStarted();
        state.SweepEnded(SweepOutcome.LockUnavailable);
        return state;
    }

    private static List<long> Observe(OutboxSweeperState state, Func<IAmAnOutboxCircuitBreaker?> findCircuitBreaker, out Exception? recordException)
    {
        using var metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meterFactory = metrics.GetRequiredService<IMeterFactory>();
        var meter = new SweeperMeter(meterFactory, state, findCircuitBreaker);
        var values = new List<long>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, l) =>
        {
            if (!ReferenceEquals(instrument.Meter.Scope, meterFactory) || instrument.Name != TrippedTopics) return;
            l.EnableMeasurementEvents(instrument);
        };
        listener.SetMeasurementEventCallback<long>((_, value, _, _) => values.Add(value));
        listener.Start();

        recordException = TestExceptionRecorder.Capture(listener.RecordObservableInstruments);

        GC.KeepAlive(meter);
        return values;
    }
}
