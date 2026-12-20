#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.Logging;
using Paramore.Brighter.ServiceActivator;
using Paramore.Brighter.ServiceActivator.Extensions.DependencyInjection;
using Xunit;

namespace Paramore.Brighter.Extensions.Tests;

[Collection(LoggerCaptureCollection.NAME)]
public class DispatcherLoggingLifetimeTests : IDisposable
{
    private readonly ILoggerFactory _originalFactory = ApplicationLogging.LoggerFactory;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_hosts_are_disposed_in_either_order_should_log_to_the_remaining_factory(bool disposeDispatcherFirst)
    {
        // Arrange
        var capture = new CapturingLoggerProvider();
        using var factory = LoggerFactory.Create(logging => logging.AddProvider(capture));
        ApplicationLogging.LoggerFactory = factory;
        var consumerCapture = new CapturingLoggerProvider();
        var consumers = new ServiceCollection();
        consumers.AddLogging(logging => logging.AddProvider(consumerCapture));
        consumers.AddConsumers();
        using var consumer = consumers.BuildServiceProvider();
        consumer.GetRequiredService<IDispatcher>();

        var senderCapture = new CapturingLoggerProvider();
        var senders = new ServiceCollection();
        senders.AddLogging(logging => logging.AddProvider(senderCapture));
        senders.AddBrighter();
        using var sender = senders.BuildServiceProvider();
        sender.GetRequiredService<IAmACommandProcessor>();
        var logger = ApplicationLogging.CreateLogger(typeof(DispatcherLoggingLifetimeTests));
        logger.LogWarning("Both hosts active");

        // Act
        (disposeDispatcherFirst ? consumer : sender).Dispose();
        logger.LogWarning("One host active");
        (disposeDispatcherFirst ? sender : consumer).Dispose();
        ApplicationLogging.CreateLogger<DispatcherLoggingLifetimeTests>().LogWarning("Both hosts disposed");

        // Assert
        var remaining = disposeDispatcherFirst ? senderCapture : consumerCapture;
        Assert.Contains(senderCapture.Entries, entry => entry.Message == "Both hosts active");
        Assert.Contains(remaining.Entries, entry => entry.Message == "One host active");
        Assert.Contains(capture.Entries, entry => entry.Message == "Both hosts disposed");
    }

    public void Dispose() => ApplicationLogging.LoggerFactory = _originalFactory;
}
