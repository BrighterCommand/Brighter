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
using MongoDB.Driver.Core.Events;

namespace Paramore.Brighter.MongoDb.Tests.TestDoubles;

/// <summary>
/// Holds the first <c>find</c> a client issues after one of its <c>update</c> commands, until released. The
/// <c>CommandStartedEvent</c> handler blocks synchronously inside the driver, so the held call must run on its own thread.
/// </summary>
public sealed class HeldFindAfterUpdate : IDisposable
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(20);

    private readonly ManualResetEventSlim _held = new(false);
    private readonly ManualResetEventSlim _release = new(false);
    private int _updated;
    private int _isHolding;

    public void OnCommandStarted(CommandStartedEvent started)
    {
        if (started.CommandName == "update")
            Volatile.Write(ref _updated, 1);

        if (started.CommandName != "find" || Volatile.Read(ref _updated) == 0 || Interlocked.Exchange(ref _isHolding, 1) == 1)
            return;

        _held.Set();
        _release.Wait(s_bound);
    }

    public bool WaitUntilHeld() => _held.Wait(s_bound);

    public void Release() => _release.Set();

    public void Dispose()
    {
        _release.Set();
        _held.Dispose();
        _release.Dispose();
    }
}
