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
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.ServiceActivator.Extensions.Diagnostics.HealthChecks;

namespace Paramore.Brighter.Extensions.Tests;

[NotInParallel]
public class ConsumerRestartMissingConsumersTests
{
    private static readonly TimeSpan s_guard = TimeSpan.FromSeconds(10);

    [Test]
    public async Task When_a_running_dispatcher_has_fewer_consumers_than_expected_should_report_missing_consumers()
    {
        //Arrange
        await using var host = new MultiSubscriptionReceiveHealthTestHost([new ReceiveHealthSubscription("orders", 2)]);
        host.Dispatcher.Receive();
        await ConsumersRunning(host, 2);
        var healthCheck = new ConsumerRestartHealthCheck(host.Dispatcher);

        //Act
        var allRunning = await healthCheck.CheckHealthAsync(new HealthCheckContext());
        host.StopPerformer("orders", 1);
        await ConsumersRunning(host, 1);
        var oneMissing = await healthCheck.CheckHealthAsync(new HealthCheckContext());

        //Assert
        await Assert.That(allRunning.Status).IsEqualTo(HealthStatus.Healthy);
        await Assert.That(allRunning.Description).Contains("2");
        await Assert.That(allRunning.Description).Contains("expected consumers are running");
        await Assert.That(allRunning.Data["remedy_kind"]).IsEqualTo("restart");

        await Assert.That(oneMissing.Status).IsEqualTo(HealthStatus.Degraded);
        await Assert.That(oneMissing.Description).Contains("orders");
        await Assert.That(oneMissing.Description).Contains("1");
        await Assert.That(oneMissing.Description).Contains("2");
        await Assert.That(oneMissing.Data["remedy_kind"]).IsEqualTo("restart");
        await Assert.That((((IEnumerable<string>)(((IEnumerable<string>)(await Assert.That(oneMissing.Data["conditions"]).IsAssignableTo<IEnumerable<string>>())))))).IsEquivalentTo(new[] { "missing_consumers" }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        var condition = ((IDictionary<string, object>)(((IDictionary<string, object>)(await Assert.That(oneMissing.Data["missing_consumers"]).IsAssignableTo<IDictionary<string, object>>()))));
        await Assert.That(condition["running_total"]).IsEqualTo(1);
        await Assert.That(condition["expected_total"]).IsEqualTo(2);
        var subscription = await Assert.That((((IEnumerable<IDictionary<string, object>>)(((IEnumerable<IDictionary<string, object>>)(await Assert.That(condition["subscriptions"]).IsAssignableTo<IEnumerable<IDictionary<string, object>>>())))))).HasSingleItem();
        await Assert.That(subscription["subscription"]).IsEqualTo("orders");
        await Assert.That(subscription["running"]).IsEqualTo(1);
        await Assert.That(subscription["expected"]).IsEqualTo(2);
        await Assert.That(oneMissing.Data["consumer_operations_in_flight"]).IsEqualTo(0);
    }

    private static async Task ConsumersRunning(MultiSubscriptionReceiveHealthTestHost host, int expected)
    {
        using var timeout = new System.Threading.CancellationTokenSource(s_guard);
        while (host.Dispatcher.Consumers.Count() != expected)
            await Task.Delay(5, timeout.Token);
    }
}
