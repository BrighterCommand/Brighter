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
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Inbox.Exceptions;
using ActiveClaims = System.Collections.Concurrent.ConcurrentDictionary<(Paramore.Brighter.Id RequestId, string ContextKey), Paramore.Brighter.Inbox.Handlers.InboxClaim>;

namespace Paramore.Brighter.Inbox.Handlers;

// Sync and async handlers share claims by inbox identity, regardless of request type.
internal sealed partial class InboxClaim : IDisposable
{
    private static readonly ConditionalWeakTable<IAmAnInbox, ActiveClaims> s_claimsByInbox = new();
    private readonly (Id RequestId, string ContextKey) _key;
    private readonly TaskCompletionSource<bool> _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ActiveClaims _claims;
    private readonly MessageDelivery.InboxDispatch? _dispatch;
    private InboxClaim? _owner;

    internal bool IsOwner => ReferenceEquals(this, _owner);

    internal InboxClaim(IAmAnInbox inbox, IRequest request, string contextKey, IRequestContext? context,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _key = (request.Id, contextKey);
        _dispatch = RequestContext.GetInboxDispatch(context, request);
        _claims = s_claimsByInbox.GetOrCreateValue(inbox);
        _owner = _claims.GetOrAdd(_key, this);
    }

    // Only the receiving pipeline can wait. Recursive sends must never wait for their own claim.
    internal bool CanWait(OnceOnlyAction action, ILogger logger)
    {
        Log.RequestInFlight(logger, _key.RequestId.Value);
        if (_dispatch != null && !ReferenceEquals(_dispatch, _owner!._dispatch))
            return true;

        if (action == OnceOnlyAction.Throw)
            throw new OnceOnlyException($"A command with id {_key.RequestId} is already being handled");
        return false;
    }

    internal void WaitForTurn()
    {
        var stopping = _dispatch!.Stopping;
        try
        {
            do
            {
                _owner!._released.Task.Wait(stopping);
                stopping.ThrowIfCancellationRequested();
                _owner = _claims.GetOrAdd(_key, this);
            } while (!IsOwner);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            _dispatch.Interrupt();
        }
    }

    internal async Task WaitForTurnAsync(CancellationToken cancellationToken)
    {
        var stopping = _dispatch!.Stopping;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stopping, cancellationToken);
        try
        {
            do
            {
                await _owner!._released.Task.WaitAsync(Timeout.InfiniteTimeSpan, TimeProvider.System, linked.Token)
                    .ConfigureAwait(false);
                linked.Token.ThrowIfCancellationRequested();
                _owner = _claims.GetOrAdd(_key, this);
            } while (!IsOwner);
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested)
        {
            _dispatch.Interrupt();
        }
    }

    public void Dispose()
    {
        if (!ReferenceEquals(Interlocked.Exchange(ref _owner, null), this)) return;
        _claims.TryRemove(_key, out _);
        _released.TrySetResult(true);
    }

    private static partial class Log
    {
        [LoggerMessage(LogLevel.Warning, "Request {Id} is already in flight")]
        internal static partial void RequestInFlight(ILogger logger, string id);
    }
}
