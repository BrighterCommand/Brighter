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

#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// An in-memory lock that tells a test when it has been released, which the archiver does at the end of each run.
/// </summary>
internal sealed class SignallingLock : IDistributedLock
{
    private readonly InMemoryLock _inner = new();
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task WhenReleasedAsync() => _released.Task.WaitAsync(TimeSpan.FromSeconds(5));

    public Task<string?> ObtainLockAsync(string resource, CancellationToken cancellationToken)
        => _inner.ObtainLockAsync(resource, cancellationToken);

    public async Task ReleaseLockAsync(string resource, string lockId, CancellationToken cancellationToken)
    {
        await _inner.ReleaseLockAsync(resource, lockId, cancellationToken);
        _released.TrySetResult();
    }
}
