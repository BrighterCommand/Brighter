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
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Base.Test.CircuitBreaker;

/// <summary>
/// What the generated trip store cancellation tests run against: a store, whether the backend is held, how to release
/// it, and the counter the store's operations increment.
/// </summary>
public sealed class TrippedTopicStoreCancellationSetup : IAsyncDisposable
{
    private readonly Func<ValueTask> _release;
    private int _released;

    /// <summary>
    /// Creates the setup.
    /// </summary>
    /// <param name="store">The trip store under test.</param>
    /// <param name="storeHeld">Whether the backend is held, so that an operation blocks.</param>
    /// <param name="release">Releases the hold and then removes the store.</param>
    /// <param name="operationCounter">The counter the store's operations increment.</param>
    /// <param name="clientCancellationException">
    /// The exception the backend's client ends a cancelled call with, or null when it ends one with
    /// <see cref="OperationCanceledException"/>.
    /// </param>
    /// <param name="holdFor">
    /// How long a held backend stays held. When given, the setup releases the backend on its own after that time, if
    /// it has not been disposed by then.
    /// </param>
    /// <param name="callHeld">Completes when the store call reaches the hold, if the provider can observe it.</param>
    public TrippedTopicStoreCancellationSetup(
        IAmATrippedTopicStore store,
        bool storeHeld,
        Func<ValueTask> release,
        TrippedTopicStoreOperationCounter operationCounter,
        Type? clientCancellationException = null,
        TimeSpan? holdFor = null,
        Task? callHeld = null)
    {
        Store = store;
        StoreHeld = storeHeld;
        _release = release;
        OperationCounter = operationCounter;
        ClientCancellationException = clientCancellationException;
        CallHeld = callHeld;

        if (holdFor.HasValue)
        {
            _ = Task.Delay(holdFor.Value).ContinueWith(
                _ => DisposeAsync().AsTask(), TaskScheduler.Default);
        }
    }

    public IAmATrippedTopicStore Store { get; }

    public bool StoreHeld { get; }

    /// <summary>
    /// Completes when the store call reaches the hold, if the provider can observe it.
    /// </summary>
    public Task? CallHeld { get; }

    public TrippedTopicStoreOperationCounter OperationCounter { get; }

    public Type? ClientCancellationException { get; }

    /// <summary>
    /// Releases the hold and removes the store, once. It never throws.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _released, 1) == 1)
        {
            return;
        }

        try
        {
            await _release();
        }
        catch (Exception)
        {
        }
    }
}
