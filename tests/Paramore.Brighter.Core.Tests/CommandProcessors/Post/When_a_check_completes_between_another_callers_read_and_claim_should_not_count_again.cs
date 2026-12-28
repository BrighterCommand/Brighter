#region Licence
/* The MIT License (MIT)
Copyright © 2026 Sanzar Rehman <47343673+SanzarRehman@users.noreply.github.com>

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;

namespace Paramore.Brighter.Core.Tests.CommandProcessors.Post;

/// <summary>
/// The check of the outstanding message count reads the time of the last check, tests the interval, and only then
/// claims the right to queue a check. A caller that read the time before another caller queued and finished a whole
/// check must not queue a second one within the interval when it then wins the claim.
/// </summary>
/// <remarks>
/// The "Time since last check" debug entry is logged between the read and the claim, so holding the thread that logs
/// it lets the other caller run a full check in between. The fixture captures log entries, so the test runs alone.
/// </remarks>
[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class OutstandingCheckStaleReadTests
{
    private static readonly TimeSpan s_deadline = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan s_interval = TimeSpan.FromHours(1);
    private readonly CapturingLoggerProvider _logs;

    public OutstandingCheckStaleReadTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_a_check_completes_between_another_callers_read_and_claim_should_not_count_again()
    {
        //Arrange
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));
        var outbox = new CountingOutbox(clock);
        var commandProcessor = CountingOutboxCommandProcessorBuilder.Build(
            outbox,
            maxOutStandingMessages: 100,
            maxOutStandingCheckInterval: s_interval,
            timeProvider: clock);
        //the mediator takes its creation as the last check, so make a check due
        clock.Advance(s_interval);

        _logs.Reset();
        _logs.Capture(typeof(CommandProcessor).FullName!);
        var held = new Thread(() => commandProcessor.Post(new MyCommand { Value = "held between read and claim" }));
        var heldThreadId = held.ManagedThreadId;
        _logs.HoldEntry(entry =>
            Environment.CurrentManagedThreadId == heldThreadId
            && entry.LogLevel == LogLevel.Debug
            && entry.Message.StartsWith("Time since last check", StringComparison.Ordinal));

        try
        {
            //Act
            held.Start();
            //throws a TimeoutException if the first caller never reads the time of the last check
            await _logs.EntryHeld.WaitAsync(s_deadline);

            //a second caller runs the whole check while the first one holds a stale read of its time
            commandProcessor.Post(new MyCommand { Value = "runs the check" });
            await Assert.That(await outbox.WaitForOutstandingCountCallsAsync(1, s_deadline)).IsTrue()
                .Because("The second caller never counted the outstanding messages");
            //the check gives its claim back just after the count returns
            await Task.Delay(TimeSpan.FromMilliseconds(200));

            _logs.ReleaseHeldEntry();
            await Assert.That(held.Join(s_deadline)).IsTrue().Because("The first caller did not finish its post");
        }
        finally
        {
            _logs.Reset();
        }

        //Assert
        //the interval has not passed since the second caller's check, so the first caller must not queue another one
        await Assert.That(await outbox.WaitForOutstandingCountCallsAsync(2, TimeSpan.FromSeconds(1))).IsFalse()
            .Because("A second check was queued within the interval");
        await Assert.That(outbox.OutstandingCountCalls).IsEqualTo(1);
    }
}
