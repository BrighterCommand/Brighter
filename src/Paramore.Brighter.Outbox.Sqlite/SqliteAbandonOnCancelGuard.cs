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

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Outbox.Sqlite;

// Runs a Sqlite call on the thread pool so that a cancelled token ends the wait for it: Microsoft.Data.Sqlite runs a
// step that is blocked on a lock synchronously, so the token cannot interrupt it. The call keeps its thread until it
// ends. While an abandoned call has not ended, a later call with a token that can be cancelled waits for it first,
// and ends with OperationCanceledException without running if its own token is cancelled first. A token that cannot
// be cancelled runs the call inline, unless the guard offloads uncancellable calls too.
internal sealed class SqliteAbandonOnCancelGuard(bool offloadUncancellableCalls = false)
{
    private readonly object _abandonedLock = new();
    private Task _abandoned = Task.CompletedTask;

    public async Task<T> RunAsync<T>(Func<Task<T>> call, bool continueOnCapturedContext, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled && !offloadUncancellableCalls)
        {
            return await call().ConfigureAwait(continueOnCapturedContext);
        }

        if (!await EndsBeforeCancellationAsync(Abandoned, continueOnCapturedContext, cancellationToken).ConfigureAwait(continueOnCapturedContext))
        {
            throw new OperationCanceledException(cancellationToken);
        }

        var running = Task.Run(call, CancellationToken.None);
        if (await EndsBeforeCancellationAsync(running, continueOnCapturedContext, cancellationToken).ConfigureAwait(continueOnCapturedContext))
        {
            return await running.ConfigureAwait(continueOnCapturedContext);
        }

        Abandon(running);
        throw new OperationCanceledException(cancellationToken);
    }

    private Task Abandoned
    {
        get
        {
            lock (_abandonedLock)
            {
                return _abandoned;
            }
        }
    }

    private void Abandon(Task running)
    {
        var observed = running.ContinueWith(abandoned => abandoned.Exception, TaskScheduler.Default);
        lock (_abandonedLock)
        {
            _abandoned = _abandoned.IsCompleted ? observed : Task.WhenAll(_abandoned, observed);
        }
    }

    private static async Task<bool> EndsBeforeCancellationAsync(
        Task task,
        bool continueOnCapturedContext,
        CancellationToken cancellationToken)
    {
        if (task.IsCompleted)
        {
            return true;
        }

        var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        using (cancellationToken.Register(() => cancelled.TrySetResult(true)))
        {
            return await Task.WhenAny(task, cancelled.Task).ConfigureAwait(continueOnCapturedContext) == task;
        }
    }
}
