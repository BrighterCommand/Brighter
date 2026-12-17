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

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

/// <summary>
/// A <see cref="FakeTimeProvider"/> on which every delay elapses as soon as it is armed, so a resilience pipeline's
/// retry delays pass without the test waiting for them. A timeout does not elapse until the test advances the clock.
/// </summary>
/// <remarks>
/// A delay arms a one-shot timer with a finite due time when it creates it. A cancellation token source created on a
/// <see cref="TimeProvider"/> creates its timer unarmed and arms it later, which is how a timeout is set, so it is not
/// moved past. The clock is moved on the thread pool, so a synchronous caller blocked on the delay is released.
/// </remarks>
public sealed class DelaySkippingTimeProvider : FakeTimeProvider
{
    private static readonly TimeSpan s_never = global::System.Threading.Timeout.InfiniteTimeSpan;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = base.CreateTimer(callback, state, dueTime, period);
        if (IsDelay(dueTime, period))
        {
            _ = Task.Run(() => Advance(dueTime));
        }

        return timer;
    }

    private static bool IsDelay(TimeSpan dueTime, TimeSpan period) => dueTime != s_never && period == s_never;
}
