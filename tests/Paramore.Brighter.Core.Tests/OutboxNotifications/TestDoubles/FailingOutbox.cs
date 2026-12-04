#nullable enable

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// Wraps an InMemoryOutbox and throws a set exception from the methods it is told to fail.
/// </summary>
public class FailingOutbox(InMemoryOutbox inner)
    : IAmAnOutboxSync<Message, CommittableTransaction>, IAmAnOutboxAsync<Message, CommittableTransaction>
{
    public Exception? MarkDispatchedFailure { get; init; }

    public Exception? AddFailure { get; init; }

    public Exception? GetFailure { get; init; }

    public Exception? OutstandingMessagesFailure { get; init; }

    public IAmABrighterTracer? Tracer
    {
        set => inner.Tracer = value;
    }

    public bool ContinueOnCapturedContext
    {
        get => inner.ContinueOnCapturedContext;
        set => inner.ContinueOnCapturedContext = value;
    }

    public void Add(Message message, RequestContext requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
        => inner.Add(message, requestContext, outBoxTimeout, transactionProvider);

    public void Add(IEnumerable<Message> messages, RequestContext? requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null)
        => inner.Add(messages, requestContext, outBoxTimeout, transactionProvider);

    public void Delete(Id[] messageIds, RequestContext? requestContext, Dictionary<string, object>? args = null)
        => inner.Delete(messageIds, requestContext, args);

    public IEnumerable<Message> DispatchedMessages(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, int outBoxTimeout = -1, Dictionary<string, object>? args = null)
        => inner.DispatchedMessages(dispatchedSince, requestContext, pageSize, pageNumber, outBoxTimeout, args);

    public Message Get(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
        => inner.Get(messageId, requestContext, outBoxTimeout, args);

    public IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null)
    {
        if (GetFailure is not null)
            throw GetFailure;
        return inner.Get(messageIds, requestContext, outBoxTimeout, args);
    }

    public void MarkDispatched(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
        Dictionary<string, object>? args = null)
    {
        if (MarkDispatchedFailure is not null)
            throw MarkDispatchedFailure;
        inner.MarkDispatched(id, requestContext, dispatchedAt, args);
    }

    public IEnumerable<Message> OutstandingMessages(TimeSpan dispatchedSince, RequestContext? requestContext,
        int pageSize = 100, int pageNumber = 1, IEnumerable<RoutingKey>? trippedTopics = null,
        Dictionary<string, object>? args = null)
        => inner.OutstandingMessages(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args);

    public int GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext? requestContext,
        int maxCount = 100, Dictionary<string, object>? args = null)
        => inner.GetOutstandingMessageCount(dispatchedSince, requestContext, maxCount, args);

    public Task AddAsync(Message message, RequestContext requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
        CancellationToken cancellationToken = default)
        => AddFailure is not null
            ? Task.FromException(AddFailure)
            : inner.AddAsync(message, requestContext, outBoxTimeout, transactionProvider, cancellationToken);

    public Task AddAsync(IEnumerable<Message> messages, RequestContext? requestContext, int outBoxTimeout = -1,
        IAmABoxTransactionProvider<CommittableTransaction>? transactionProvider = null,
        CancellationToken cancellationToken = default)
        => inner.AddAsync(messages, requestContext, outBoxTimeout, transactionProvider, cancellationToken);

    public Task DeleteAsync(Id[] messageIds, RequestContext requestContext, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
        => inner.DeleteAsync(messageIds, requestContext, args, cancellationToken);

    public Task<IEnumerable<Message>> DispatchedMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, int outboxTimeout = -1, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
        => inner.DispatchedMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, outboxTimeout, args, cancellationToken);

    public Task<Message> GetAsync(Id messageId, RequestContext requestContext, int outBoxTimeout = -1,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        => inner.GetAsync(messageId, requestContext, outBoxTimeout, args, cancellationToken);

    public Task<IEnumerable<Message>> GetAsync(IEnumerable<Id> messageIds, RequestContext requestContext,
        int outBoxTimeout = -1, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        => GetFailure is not null
            ? Task.FromException<IEnumerable<Message>>(GetFailure)
            : inner.GetAsync(messageIds, requestContext, outBoxTimeout, args, cancellationToken);

    public Task MarkDispatchedAsync(Id id, RequestContext requestContext, DateTimeOffset? dispatchedAt = null,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        => MarkDispatchedFailure is not null
            ? Task.FromException(MarkDispatchedFailure)
            : inner.MarkDispatchedAsync(id, requestContext, dispatchedAt, args, cancellationToken);

    public Task MarkDispatchedAsync(IEnumerable<Id> ids, RequestContext requestContext,
        DateTimeOffset? dispatchedAt = null, Dictionary<string, object>? args = null,
        CancellationToken cancellationToken = default)
        => MarkDispatchedFailure is not null
            ? Task.FromException(MarkDispatchedFailure)
            : inner.MarkDispatchedAsync(ids, requestContext, dispatchedAt, args, cancellationToken);

    public Task<IEnumerable<Message>> OutstandingMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext,
        int pageSize = 100, int pageNumber = 1, IEnumerable<RoutingKey>? trippedTopics = null,
        Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        => OutstandingMessagesFailure is not null
            ? Task.FromException<IEnumerable<Message>>(OutstandingMessagesFailure)
            : inner.OutstandingMessagesAsync(dispatchedSince, requestContext, pageSize, pageNumber, trippedTopics, args, cancellationToken);

    public Task<int> GetOutstandingMessageCountAsync(TimeSpan dispatchedSince, RequestContext? requestContext,
        int maxCount = 100, Dictionary<string, object>? args = null, CancellationToken cancellationToken = default)
        => inner.GetOutstandingMessageCountAsync(dispatchedSince, requestContext, maxCount, args, cancellationToken);
}
