#nullable enable

using System;
using System.Collections.Generic;
using System.Transactions;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An outbox with only the sync role that records, in order, the name of every method the mediator calls on it,
/// and passes the call on to the outbox it wraps.
/// </summary>
public class CallRecordingSyncOutbox(IAmAnOutboxSync<Message, CommittableTransaction> inner, ICollection<string> calls)
    : IAmAnOutboxSync<Message, CommittableTransaction>
{
    public IAmABrighterTracer? Tracer
    {
        set => inner.Tracer = value;
    }

    public void Add(Message message, RequestContext requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
    {
        Record($"Add({message.Id})");
        inner.Add(message, requestContext, outBoxTimeout, transactionProvider);
    }

    public void Add(IEnumerable<Message> messages, RequestContext? requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
    {
        Record("Add(messages)");
        inner.Add(messages, requestContext, outBoxTimeout, transactionProvider);
    }

    public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
    {
        Record("Delete");
        inner.Delete(messageIds, requestContext, args);
    }

    public IEnumerable<Message> DispatchedMessages(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, int outBoxTimeout = -1, Dictionary<string, object>? args = null)
    {
        Record("DispatchedMessages");
        return inner.DispatchedMessages(dispatchedSince, requestContext, pageSize, pageNumber, outBoxTimeout, args);
    }

    public Message Get(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
    {
        Record($"Get({messageId})");
        return inner.Get(messageId, requestContext, outBoxTimeout, args);
    }

    public IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
    {
        Record($"Get([{string.Join(",", messageIds)}])");
        return inner.Get(messageIds, requestContext, outBoxTimeout, args);
    }

    public void MarkDispatched(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
        Dictionary<string, object>? args = null)
    {
        Record($"MarkDispatched({id})");
        inner.MarkDispatched(id, requestContext, dispatchedAt, args);
    }

    public IEnumerable<Message> OutstandingMessages(TimeSpan dispatchedSince, RequestContext? requestContext,
        int pageSize = 100, int pageNumber = 1, IEnumerable<RoutingKey>? trippedTopics = null,
        Dictionary<string, object>? args = null)
    {
        Record("OutstandingMessages");
        return inner.OutstandingMessages(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args);
    }

    public int GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext? requestContext,
        int maxCount = 100, Dictionary<string, object>? args = null)
    {
        Record("GetOutstandingMessageCount");
        return inner.GetOutstandingMessageCount(dispatchedSince, requestContext, maxCount, args);
    }

    private void Record(string call)
    {
        lock (calls)
        {
            calls.Add(call);
        }
    }
}
