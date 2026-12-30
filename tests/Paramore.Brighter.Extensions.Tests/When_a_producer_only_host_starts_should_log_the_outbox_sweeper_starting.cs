#region Licence

/* The MIT License (MIT)
Copyright © 2026 Yash Chhikara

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
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Outbox.Hosting;

namespace Paramore.Brighter.Extensions.Tests;

[NotInParallel]
public class ProducerOnlyHostLoggingTests : IDisposable
{
    private readonly ILoggerFactory _originalFactory = ApplicationLogging.LoggerFactory;

    public ProducerOnlyHostLoggingTests()
    {
        // As at process start, before any host has installed its logging factory
        ApplicationLogging.LoggerFactory = new LoggerFactory();
    }

    [Test]
    public async Task When_a_producer_only_host_starts_should_log_the_outbox_sweeper_starting()
    {
        // Arrange
        var capture = new CapturingLoggerProvider();
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.SetMinimumLevel(LogLevel.Information);
        builder.Logging.AddProvider(capture);

        var routingKey = new RoutingKey("orders");
        var producer = new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = routingKey });
        var producers = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { routingKey, producer }
        });

        builder.Services
            .AddBrighter()
            .AddProducers(configuration => configuration.ProducerRegistry = producers)
            .UseOutboxSweeper();

        using var host = builder.Build();

        try
        {
            // Act - the command processor is never resolved, as in a producer-only app
            await host.StartAsync();

            // Assert
            await Assert.That(capture.Entries).Contains(entry =>
                entry.CategoryName == typeof(TimedOutboxSweeper).FullName &&
                entry.Message == "Outbox Sweeper Service is starting.");
        }
        finally
        {
            await host.StopAsync();
        }
    }

    public void Dispose() => ApplicationLogging.LoggerFactory = _originalFactory;
}
