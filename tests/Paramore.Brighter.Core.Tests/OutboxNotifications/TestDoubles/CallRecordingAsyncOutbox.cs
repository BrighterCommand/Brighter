#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// An outbox with only the async role that records, in order, the name of every method the mediator calls on it,
/// and passes the call on to the outbox it wraps.
/// </summary>
public class CallRecordingAsyncOutbox(IAmAnOutboxAsync<Message, CommittableTransaction> inner, ICollection<string> calls)
    : IAmAnOutboxAsync<Message, CommittableTransaction>
{
    public IAmABrighterTracer? Tracer
    {
        set => inner.Tracer = value;
    }

    public bool ContinueOnCapturedContext
    {
        get => inner.ContinueOnCapturedContext;
        set => inner.ContinueOnCapturedContext = value;
    }

    public Task AddAsync(Message message, RequestContext requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
        CancellationToken cancellationToken = default)
    {
        Record($"AddAsync({message.Id})");
        return inner.AddAsync(message, requestContext, outBoxTimeout, transactionProvider, cancellationToken);
    }

    public Task AddAsync(IEnumerable<Message> messages, RequestContext? requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
        CancellationToken cancellationToken = default)
    {
        Record("AddAsync(messages)");
        return inner.AddAsync(messages, requestContext, outBoxTimeout, transactionProvider, cancellationToken);
    }

    public Task DeleteAsync(Id[] messageIds, RequestContext requestContext, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
    {
        Record("DeleteAsync");
        return inner.DeleteAsync(messageIds, requestContext, args, cancellationToken);
    }

    public Task<IEnumerable<Message>> DispatchedMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, int outboxTimeout = -1, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
    {
        Record("DispatchedMessagesAsync");
        return inner.DispatchedMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, outboxTimeout, args, cancellationToken);
    }

    public Task<Message> GetAsync(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
    {
        Record($"GetAsync({messageId})");
        return inner.GetAsync(messageId, requestContext, outBoxTimeout, args, cancellationToken);
    }

    public Task<IEnumerable<Message>> GetAsync(IEnumerable<Id> messageIds, RequestContext requestContext,
        int outBoxTimeout = -1, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
    {
        Record($"GetAsync([{string.Join(",", messageIds)}])");
        return inner.GetAsync(messageIds, requestContext, outBoxTimeout, args, cancellationToken);
    }

    public Task MarkDispatchedAsync(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
    {
        Record($"MarkDispatchedAsync({id})");
        return inner.MarkDispatchedAsync(id, requestContext, dispatchedAt, args, cancellationToken);
    }

    public Task MarkDispatchedAsync(IEnumerable<Id> ids, RequestContext requestContext,
        DateTimeOffset? dispatchedAt = null, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
    {
        Record($"MarkDispatchedAsync([{string.Join(",", ids)}])");
        return inner.MarkDispatchedAsync(ids, requestContext, dispatchedAt, args, cancellationToken);
    }

    public Task<IEnumerable<Message>> OutstandingMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, IEnumerable<RoutingKey>? trippedTopics = null,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
    {
        Record("OutstandingMessagesAsync");
        return inner.OutstandingMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args, cancellationToken);
    }

    public Task<int> GetOutstandingMessageCountAsync(TimeSpan dispatchedSince, RequestContext? requestContext,
        int maxCount = 100, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
    {
        Record("GetOutstandingMessageCountAsync");
        return inner.GetOutstandingMessageCountAsync(dispatchedSince, requestContext, maxCount, args, cancellationToken);
    }

    private void Record(string call)
    {
        lock (calls)
        {
            calls.Add(call);
        }
    }
}
