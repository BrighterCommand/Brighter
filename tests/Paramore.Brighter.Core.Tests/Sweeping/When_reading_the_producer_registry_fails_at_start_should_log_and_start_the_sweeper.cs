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
public class TimedOutboxSweeperUnreadableRegistryTests
{
    private const string SweeperCategory = "Paramore.Brighter.Outbox.Hosting.TimedOutboxSweeper";
    private readonly CapturingLoggerProvider _logs;

    public TimedOutboxSweeperUnreadableRegistryTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_reading_the_producer_registry_fails_at_start_should_log_and_start_the_sweeper()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(SweeperCategory);
        var failure = new InvalidOperationException("broker unreachable");
        var services = new ServiceCollection();
        services.AddSingleton<IAmAProducerRegistry>(_ => throw failure);
        await using var provider = services.BuildServiceProvider();
        using var sweeper = new TimedOutboxSweeper(
            provider.GetRequiredService<IServiceScopeFactory>(),
            new InMemoryLock(),
            new TimedOutboxSweeperOptions());

        //Act
        var thrown = await TestExceptionRecorder.CaptureAsync(() => sweeper.StartAsync(CancellationToken.None));
        await sweeper.StopAsync(CancellationToken.None);

        //Assert
        await Assert.That(thrown).IsNull();
        await Assert.That(_logs.Entries.Where(entry => entry.Category == SweeperCategory
                     && entry.LogLevel == LogLevel.Error
                     && ReferenceEquals(entry.Exception, failure))).HasSingleItem();
    }
}
