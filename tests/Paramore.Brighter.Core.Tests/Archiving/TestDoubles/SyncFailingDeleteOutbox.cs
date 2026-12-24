using System;
using System.Collections.Generic;
using System.Transactions;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

/// <summary>
/// Wraps an InMemoryOutbox exposing only the sync interface, and throws when it is asked to delete a chosen message
/// until the test turns the failure off.
/// </summary>
public class SyncFailingDeleteOutbox : IAmAnOutboxSync<Message, CommittableTransaction>
{
    private readonly InMemoryOutbox _inner;

    private readonly Id _failingId;
    private bool _failing = true;

    public SyncFailingDeleteOutbox(InMemoryOutbox inner, Id failingId)
    {
        _inner = inner;
        _failingId = failingId;
    }

    public void StopFailing() => _failing = false;

    public IAmABrighterTracer? Tracer
    {
        set => _inner.Tracer = value;
    }

    public void Add(Message message, RequestContext requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
        => _inner.Add(message, requestContext, outBoxTimeout, transactionProvider);

    public void Add(IEnumerable<Message> messages, RequestContext? requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
        => _inner.Add(messages, requestContext, outBoxTimeout, transactionProvider);

    public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
    {
        if (_failing && Array.IndexOf(messageIds, _failingId) >= 0)
            throw new InvalidOperationException("outbox delete failed");

        _inner.Delete(messageIds, requestContext, args);
    }

    public IEnumerable<Message> DispatchedMessages(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, int outBoxTimeout = -1, Dictionary<string, object>? args = null)
        => _inner.DispatchedMessages(dispatchedSince, requestContext, pageSize, pageNumber, outBoxTimeout, args);

    public Message Get(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
        => _inner.Get(messageId, requestContext, outBoxTimeout, args);

    public IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
        => _inner.Get(messageIds, requestContext, outBoxTimeout, args);

    public void MarkDispatched(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
        Dictionary<string, object>? args = null)
        => _inner.MarkDispatched(id, requestContext, dispatchedAt, args);

    public IEnumerable<Message> OutstandingMessages(TimeSpan dispatchedSince, RequestContext? requestContext,
        int pageSize = 100, int pageNumber = 1, IEnumerable<RoutingKey>? trippedTopics = null,
        Dictionary<string, object>? args = null)
        => _inner.OutstandingMessages(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args);

    public int GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext? requestContext,
        int maxCount = 100, Dictionary<string, object>? args = null)
        => _inner.GetOutstandingMessageCount(dispatchedSince, requestContext, maxCount, args);
}
