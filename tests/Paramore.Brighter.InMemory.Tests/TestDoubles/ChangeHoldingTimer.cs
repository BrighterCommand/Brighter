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

namespace Paramore.Brighter.InMemory.Tests.TestDoubles;

/// <summary>
/// An <see cref="ITimer"/> whose <see cref="Change"/> stays in progress until <see cref="FinishChange"/> is called,
/// and which records whether it was disposed while a change was still in progress.
/// </summary>
public sealed class ChangeHoldingTimer : ITimer
{
    private static readonly TimeSpan s_holdLimit = TimeSpan.FromSeconds(10);
    private readonly ManualResetEventSlim _changing = new();
    private readonly ManualResetEventSlim _finishChange = new();
    private readonly ManualResetEventSlim _disposed = new();
    private int _changeInProgress;
    private int _disposedDuringChange;

    public bool WasDisposedDuringChange => Volatile.Read(ref _disposedDuringChange) != 0;

    public bool Change(TimeSpan dueTime, TimeSpan period)
    {
        Volatile.Write(ref _changeInProgress, 1);
        _changing.Set();
        _finishChange.Wait(s_holdLimit);
        Volatile.Write(ref _changeInProgress, 0);
        return true;
    }

    public void WaitUntilChanging() => _changing.Wait(s_holdLimit);

    public bool WaitUntilDisposed(TimeSpan timeout) => _disposed.Wait(timeout);

    public void FinishChange() => _finishChange.Set();

    public void Dispose()
    {
        if (Volatile.Read(ref _changeInProgress) != 0) Volatile.Write(ref _disposedDuringChange, 1);
        _disposed.Set();
    }

    public ValueTask DisposeAsync()
    {
        Dispose();
        return ValueTask.CompletedTask;
    }
}
