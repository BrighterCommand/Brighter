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
using Microsoft.Extensions.Time.Testing;

namespace Paramore.Brighter.InMemory.Tests.TestDoubles;

/// <summary>
/// A frozen clock that can run another operation from inside a chosen clock read, so a test can
/// land that operation part-way through a caller that reads the clock.
/// </summary>
public sealed class InterleavingTimeProvider : TimeProvider
{
    private readonly FakeTimeProvider _inner = new();
    private int _reads;
    private int _interleaveOnRead;
    private Action? _interleave;

    /// <summary>
    /// Gets the number of times the clock has been read.
    /// </summary>
    public int Reads => Volatile.Read(ref _reads);

    /// <summary>
    /// Gets whether the interleaved operation has run.
    /// </summary>
    public bool Interleaved { get; private set; }

    /// <summary>
    /// Runs <paramref name="interleave"/> once, inside the clock read that is
    /// <paramref name="readsFromNow"/> reads from now. Clock reads made by the interleaved
    /// operation itself do not trigger it again.
    /// </summary>
    public void InterleaveOnRead(int readsFromNow, Action interleave)
    {
        _interleave = interleave;
        _interleaveOnRead = Reads + readsFromNow;
    }

    /// <inheritdoc />
    public override DateTimeOffset GetUtcNow()
    {
        if (Interlocked.Increment(ref _reads) == _interleaveOnRead)
            RunInterleave();

        return _inner.GetUtcNow();
    }

    private void RunInterleave()
    {
        var interleave = Interlocked.Exchange(ref _interleave, null);
        if (interleave is null)
            return;

        Interleaved = true;
        interleave();
    }
}
