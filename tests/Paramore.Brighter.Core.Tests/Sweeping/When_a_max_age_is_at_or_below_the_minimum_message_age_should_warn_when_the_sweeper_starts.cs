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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Core.Tests.Sweeping;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class TimedOutboxSweeperShortMaxAgeTests
{
    private const string SweeperCategory = "Paramore.Brighter.Outbox.Hosting.TimedOutboxSweeper";
    private readonly CapturingLoggerProvider _logs;

    public TimedOutboxSweeperShortMaxAgeTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_a_max_age_is_at_or_below_the_minimum_message_age_should_warn_when_the_sweeper_starts()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(SweeperCategory);
        var bus = new InternalBus();
        var producers = new Dictionary<RoutingKey, IAmAMessageProducer>();
        foreach (var (topic, seconds) in new[] { ("orders", 3), ("payments", 5), ("billing", 6), ("refunds", 0) })
        {
            var routingKey = new RoutingKey(topic);
            producers.Add(routingKey, new InMemoryMessageProducer(
                bus, new Publication { Topic = routingKey, MaxAge = TimeSpan.FromSeconds(seconds) }));
        }
        var services = new ServiceCollection();
        services.AddSingleton<IAmAProducerRegistry>(new ProducerRegistry(producers));
        await using var provider = services.BuildServiceProvider();
        using var sweeper = new TimedOutboxSweeper(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new InMemoryLock(),
            new TimedOutboxSweeperOptions { MinimumMessageAge = TimeSpan.FromSeconds(5) });

        //Act
        await sweeper.StartAsync(CancellationToken.None);
        await sweeper.StopAsync(CancellationToken.None);

        //Assert
        var warnings = _logs.Entries
            .Where(entry => entry.Category == SweeperCategory && entry.LogLevel == LogLevel.Warning)
            .Select(entry => entry.Message)
            .ToArray();
        await Assert.That(warnings.Where(message => message.Contains("orders"))).HasSingleItem();
        await Assert.That(warnings.Where(message => message.Contains("payments"))).HasSingleItem();
        await Assert.That(warnings.Length).IsEqualTo(2);
    }
}
