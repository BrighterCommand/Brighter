#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Inbox.Exceptions;
using ActiveClaims = System.Collections.Concurrent.ConcurrentDictionary<(Paramore.Brighter.Id RequestId, string ContextKey), byte>;

namespace Paramore.Brighter.Inbox.Handlers;

// Sync and async handlers share claims by inbox identity, regardless of request type.
internal sealed partial class InboxClaim : IDisposable
{
    private static readonly ConditionalWeakTable<IAmAnInbox, ActiveClaims> s_claimsByInbox = new();
    private readonly (Id RequestId, string ContextKey) _key;
    private ActiveClaims? _activeClaims;

    private InboxClaim(ActiveClaims activeClaims, (Id RequestId, string ContextKey) key)
    {
        _activeClaims = activeClaims;
        _key = key;
    }

    internal static InboxClaim? TryAcquire(IAmAnInbox inbox, Id requestId, string contextKey,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var activeClaims = s_claimsByInbox.GetOrCreateValue(inbox);
        var key = (requestId, contextKey);
        return activeClaims.TryAdd(key, 0) ? new InboxClaim(activeClaims, key) : null;
    }

    internal static void HandleContention(IRequestContext? context, IRequest request, OnceOnlyAction action, ILogger logger)
    {
        Log.RequestInFlight(logger, request.Id.Value);
        if (RequestContext.TryMarkInFlight(context, request))
            return;

        if (action == OnceOnlyAction.Throw)
            throw new OnceOnlyException($"A command with id {request.Id} is already being handled");
    }

    public void Dispose() => Interlocked.Exchange(ref _activeClaims, null)?.TryRemove(_key, out _);

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Request {Id} is already in flight")]
        internal static partial void RequestInFlight(ILogger logger, string id);
    }
}
