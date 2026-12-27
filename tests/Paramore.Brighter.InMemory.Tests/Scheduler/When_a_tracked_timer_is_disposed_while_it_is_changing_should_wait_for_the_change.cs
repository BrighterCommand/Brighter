#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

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
using Paramore.Brighter.InMemory.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.InMemory.Tests.Scheduler;

public class TrackedSchedulerTimerDisposalTests
{
    private static readonly TimeSpan s_overlapWindow = TimeSpan.FromMilliseconds(200);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_a_tracked_timer_is_disposed_while_it_is_changing_should_wait_for_the_change(bool disposeAsync)
    {
        //Arrange
        var inner = new ChangeHoldingTimer();
        var timer = new TrackedSchedulerTimer(inner, () => { }, _ => { });
        var change = OnOwnThread(() => timer.Change(TimeSpan.FromMinutes(1), Timeout.InfiniteTimeSpan));
        inner.WaitUntilChanging();

        //Act
        var dispose = OnOwnThread(() =>
        {
            if (disposeAsync) timer.DisposeAsync().AsTask().GetAwaiter().GetResult();
            else timer.Dispose();
            return true;
        });
        inner.WaitUntilDisposed(s_overlapWindow);
        inner.FinishChange();
        await Task.WhenAll(change, dispose).WaitAsync(TimeSpan.FromSeconds(10));

        //Assert
        Assert.False(inner.WasDisposedDuringChange);
    }

    private static Task<bool> OnOwnThread(Func<bool> action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
}
