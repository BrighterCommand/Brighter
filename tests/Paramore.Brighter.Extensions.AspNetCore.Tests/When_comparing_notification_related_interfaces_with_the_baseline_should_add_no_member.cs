#region Licence
/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Extensions.AspNetCore.Tests;

public class NotificationRelatedInterfacesBaselineTests
{
    private static readonly Dictionary<Type, string[]> s_recordedInterfaceMembers = new()
    {
        [typeof(IAmAnOutbox)] =
        [
            "IAmABrighterTracer Tracer { set; }",
        ],
        [typeof(IAmAnOutboxSync<,>)] =
        [
            "IEnumerable<Message> DispatchedMessages(TimeSpan dispatchedSince, RequestContext requestContext, Int32 pageSize = optional, Int32 pageNumber = optional, Int32 outBoxTimeout = optional, Dictionary<String, Object> args = optional)",
            "IEnumerable<Message> Get(IEnumerable<Id> messageIds, RequestContext requestContext, Int32 outBoxTimeout = optional, Dictionary<String, Object> args = optional)",
            "IEnumerable<Message> OutstandingMessages(TimeSpan dispatchedSince, RequestContext requestContext, Int32 pageSize = optional, Int32 pageNumber = optional, IEnumerable<RoutingKey> trippedTopics = optional, Dictionary<String, Object> args = optional)",
            "Int32 GetOutstandingMessageCount(TimeSpan dispatchedSince, RequestContext requestContext, Int32 maxCount = optional, Dictionary<String, Object> args = optional)",
            "Message Get(Id messageId, RequestContext requestContext, Int32 outBoxTimeout = optional, Dictionary<String, Object> args = optional)",
            "Void Add(IEnumerable<T> messages, RequestContext requestContext, Int32 outBoxTimeout = optional, IAmABoxTransactionProvider<TTransaction> transactionProvider = optional)",
            "Void Add(T message, RequestContext requestContext, Int32 outBoxTimeout = optional, IAmABoxTransactionProvider<TTransaction> transactionProvider = optional)",
            "Void Delete(Id[] messageIds, RequestContext requestContext, Dictionary<String, Object> args = optional)",
            "Void MarkDispatched(Id id, RequestContext requestContext, Nullable<DateTimeOffset> dispatchedAt = optional, Dictionary<String, Object> args = optional)",
        ],
        [typeof(IAmAnOutboxAsync<,>)] =
        [
            "Boolean ContinueOnCapturedContext { get; set; }",
            "Task AddAsync(IEnumerable<T> messages, RequestContext requestContext, Int32 outBoxTimeout = optional, IAmABoxTransactionProvider<TTransaction> transactionProvider = optional, CancellationToken cancellationToken = optional)",
            "Task AddAsync(T message, RequestContext requestContext, Int32 outBoxTimeout = optional, IAmABoxTransactionProvider<TTransaction> transactionProvider = optional, CancellationToken cancellationToken = optional)",
            "Task DeleteAsync(Id[] messageIds, RequestContext requestContext, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task MarkDispatchedAsync(Id id, RequestContext requestContext, Nullable<DateTimeOffset> dispatchedAt = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task MarkDispatchedAsync(IEnumerable<Id> ids, RequestContext requestContext, Nullable<DateTimeOffset> dispatchedAt = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<IEnumerable<Message>> DispatchedMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext, Int32 pageSize = optional, Int32 pageNumber = optional, Int32 outboxTimeout = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<IEnumerable<Message>> GetAsync(IEnumerable<Id> messageId, RequestContext requestContext, Int32 outBoxTimeout = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<IEnumerable<Message>> OutstandingMessagesAsync(TimeSpan dispatchedSince, RequestContext requestContext, Int32 pageSize = optional, Int32 pageNumber = optional, IEnumerable<RoutingKey> trippedTopics = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<Int32> GetOutstandingMessageCountAsync(TimeSpan dispatchedSince, RequestContext requestContext, Int32 maxCount = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<Message> GetAsync(Id messageId, RequestContext requestContext, Int32 outBoxTimeout = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
        ],
        [typeof(IAmAnOutboxProducerMediator)] =
        [
            "Boolean HasAsyncOutbox()",
            "Boolean HasOutbox()",
            "IAmAnOutbox Outbox { get; }",
            "Message CreateMessageFromRequest<TRequest>(TRequest request, RequestContext requestContext)",
            "Task ClearOutboxAsync(IEnumerable<Id> posts, RequestContext requestContext, Boolean continueOnCapturedContext = optional, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task ClearOutstandingFromOutboxAsync(Int32 amountToClear, TimeSpan minimumAge, Boolean useBulk, RequestContext requestContext, Dictionary<String, Object> args = optional, CancellationToken cancellationToken = optional)",
            "Task<Message> CreateMessageFromRequestAsync<TRequest>(TRequest request, RequestContext requestContext, CancellationToken cancellationToken)",
            "Void CallViaExternalBus<T, TResponse>(Message outMessage, RequestContext requestContext)",
            "Void ClearOutbox(Id[] posts, RequestContext requestContext, Dictionary<String, Object> args = optional)",
            "Void CreateRequestFromMessage<TRequest>(Message message, RequestContext requestContext, TRequest& request)",
        ],
        [typeof(IAmAnOutboxProducerMediator<,>)] =
        [
            "String StartBatchAddToOutbox()",
            "Task AddToOutboxAsync(TMessage message, RequestContext requestContext, IAmABoxTransactionProvider<TTransaction> overridingTransactionProvider = optional, Boolean continueOnCapturedContext = optional, CancellationToken cancellationToken = optional, String batchId = optional)",
            "Task EndBatchAddToOutboxAsync(String batchId, IAmABoxTransactionProvider<TTransaction> transactionProvider, RequestContext requestContext, CancellationToken cancellationToken)",
            "Void AddToOutbox(TMessage message, RequestContext requestContext, IAmABoxTransactionProvider<TTransaction> overridingTransactionProvider = optional, String batchId = optional)",
            "Void EndBatchAddToOutbox(String batchId, IAmABoxTransactionProvider<TTransaction> transactionProvider, RequestContext requestContext)",
        ],
        [typeof(IAmAMessageProducer)] =
        [
            "Activity Span { get; set; }",
            "IAmAMessageScheduler Scheduler { get; set; }",
            "Publication Publication { get; }",
        ],
        [typeof(IAmAMessageProducerSync)] =
        [
            "Void Send(Message message)",
            "Void SendWithDelay(Message message, Nullable<TimeSpan> delay)",
        ],
        [typeof(IAmAMessageProducerAsync)] =
        [
            "Task SendAsync(Message message, CancellationToken cancellationToken = optional)",
            "Task SendWithDelayAsync(Message message, Nullable<TimeSpan> delay, CancellationToken cancellationToken = optional)",
        ],
        [typeof(IAmABulkMessageProducerAsync)] =
        [
            "Task SendAsync(IAmAMessageBatch batch, CancellationToken cancellationToken)",
            "ValueTask<IEnumerable<IAmAMessageBatch>> CreateBatchesAsync(IEnumerable<Message> messages, CancellationToken cancellationToken)",
        ],
        [typeof(ISupportPublishConfirmation)] =
        [
            "event Action<PublishConfirmationResult> OnMessagePublished",
        ],
        [typeof(ISupportPublishConfirmationAsync)] =
        [
            "Boolean UseAsyncPublishConfirmation { get; }",
            "event Func<PublishConfirmationResult, Task> OnMessagePublishedAsync",
        ],
        [typeof(IAmAnOutboxCircuitBreaker)] =
        [
            "IEnumerable<RoutingKey> TrippedTopics { get; }",
            "Void CoolDown()",
            "Void TripTopic(RoutingKey topic)",
        ],
        [typeof(IAmABrighterOutboxMeter)] =
        [
            "Boolean Enabled { get; }",
            "Void AddMessageAdded(RoutingKey destination)",
            "Void AddMessageCleared(RoutingKey destination, OutboxClearSource clearSource)",
            "Void RecordPublishDuration(TimeSpan wait, RoutingKey destination, OutboxClearSource clearSource)",
        ],
        [typeof(IAmABrighterTracer)] =
        [
            "Activity CreateArchiveSpan(Activity parentActivity, TimeSpan dispatchedSince, InstrumentationOptions options = optional)",
            "Activity CreateBatchSpan<TRequest>(Activity parentActivity = optional, ActivityLink[] links = optional, InstrumentationOptions options = optional)",
            "Activity CreateCircuitBreakerSpan(CircuitBreakerSpanInfo info, InstrumentationOptions options = optional)",
            "Activity CreateClaimCheckSpan(ClaimCheckSpanInfo info, InstrumentationOptions options = optional)",
            "Activity CreateClearSpan(CommandProcessorSpanOperation operation, Activity parentActivity, String messageId = optional, InstrumentationOptions options = optional)",
            "Activity CreateConfirmationSpan(Id messageId, RoutingKey topic, Boolean success, ActivityLink[] links = optional, InstrumentationOptions options = optional)",
            "Activity CreateDbSpan(BoxSpanInfo info, Activity parentActivity, InstrumentationOptions options = optional)",
            "Activity CreateMessagePumpExceptionSpan(Exception messagePumpException, RoutingKey topic, MessagePumpSpanOperation operation, MessagingSystem messagingSystem, InstrumentationOptions options = optional)",
            "Activity CreateMessagePumpSpan(MessagePumpSpanOperation operation, RoutingKey topic, MessagingSystem messagingSystem, InstrumentationOptions options = optional)",
            "Activity CreateProducerSpan(Publication publication, Message message, Activity parentActivity, InstrumentationOptions instrumentationOptions = optional)",
            "Activity CreateReceiveSpan(RoutingKey topic, MessagingSystem messagingSystem, InstrumentationOptions options = optional)",
            "Activity CreateSpan(MessagePumpSpanOperation operation, Message message, MessagingSystem messagingSystem, InstrumentationOptions options = optional, String serializedHeader = optional)",
            "Activity CreateSpan<TRequest>(CommandProcessorSpanOperation operation, TRequest request, Activity parentActivity = optional, ActivityLink[] links = optional, InstrumentationOptions options = optional)",
            "ActivitySource ActivitySource { get; }",
            "String EnrichReceiveSpan(Activity span, Message message, InstrumentationOptions options = optional)",
            "Void AddExceptionToSpan(Activity span, IEnumerable<Exception> exceptions)",
            "Void EndSpan(Activity span)",
            "Void EndSpans(ConcurrentDictionary<String, Activity> handlerSpans)",
            "Void LinkSpans(ConcurrentDictionary<String, Activity> handlerSpans)",
            "Void PropagateConsumerContext(Message message)",
        ],
        [typeof(IAmProducersConfiguration)] =
        [
            "Boolean UseRpc { get; set; }",
            "Dictionary<String, Object> OutBoxBag { get; set; }",
            "IAmAChannelFactory ResponseChannelFactory { get; set; }",
            "IAmAMessageMapperRegistry MessageMapperRegistry { get; set; }",
            "IAmAMessageSchedulerFactory MessageSchedulerFactory { get; set; }",
            "IAmAnArchiveProvider ArchiveProvider { get; set; }",
            "IAmAnOutbox Outbox { get; set; }",
            "IAmAProducerRegistry ProducerRegistry { get; set; }",
            "IAmARequestContextFactory RequestContextFactory { get; set; }",
            "IAmARequestSchedulerFactory RequestSchedulerFactory { get; set; }",
            "IDistributedLock DistributedLock { get; set; }",
            "IEnumerable<Subscription> ReplyQueueSubscriptions { get; set; }",
            "InMemoryBoxConfiguration DefaultBoxConfiguration { get; set; }",
            "Int32 MaxOutStandingMessages { get; set; }",
            "Nullable<Int32> ArchiveBatchSize { get; set; }",
            "Nullable<Int32> OutboxBulkChunkSize { get; set; }",
            "Nullable<Int32> OutboxTimeout { get; set; }",
            "TimeSpan MaxOutStandingCheckInterval { get; set; }",
            "Type ConnectionProvider { get; set; }",
            "Type TransactionProvider { get; set; }",
        ],
        [typeof(IAmAProducerRegistry)] =
        [
            "IAmAMessageProducer LookupBy(RoutingKey topic, CloudEventsType requestType = optional, RequestContext requestContext = optional)",
            "IAmAMessageProducerAsync LookupAsyncBy(RoutingKey topic, CloudEventsType requestType = optional)",
            "IAmAMessageProducerSync LookupSyncBy(RoutingKey topic, CloudEventsType requestType = optional)",
            "IEnumerable<IAmAMessageProducer> Producers { get; }",
            "Void CloseAll()",
        ],
        [typeof(IAmAnArchiveProvider)] =
        [
            "Task ArchiveMessageAsync(Message message, CancellationToken cancellationToken)",
            "Task<Id[]> ArchiveMessagesAsync(Message[] messages, CancellationToken cancellationToken)",
            "Void ArchiveMessage(Message message)",
        ],
    };

    private static readonly string[] s_recordedPublishConfirmationResultProperties =
    [
        "Boolean Success { get; set; }",
        "Id MessageId { get; set; }",
        "Nullable<ActivityContext> PublishSpanContext { get; set; }",
        "RoutingKey Topic { get; set; }",
    ];

    [Test]
    public async Task When_comparing_notification_related_interfaces_with_the_baseline_should_add_no_member()
    {
        //Arrange
        var differences = new List<string>();

        //Act
        foreach (var (type, recorded) in s_recordedInterfaceMembers)
            differences.AddRange(Compare(type, DeclaredMembers(type), recorded));
        differences.AddRange(Compare(
            typeof(PublishConfirmationResult),
            PublicProperties(typeof(PublishConfirmationResult)),
            s_recordedPublishConfirmationResultProperties));

        //Assert
        await Assert.That(differences.Count == 0).IsTrue().Because(string.Join(Environment.NewLine, differences));
    }

    private const BindingFlags DECLARED_PUBLIC = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    private static IEnumerable<string> Compare(Type type, string[] actual, string[] recorded) =>
        actual.Except(recorded).Select(member => $"{TypeName(type)} added: {member}")
            .Concat(recorded.Except(actual).Select(member => $"{TypeName(type)} lost: {member}"));

    private static string[] DeclaredMembers(Type type)
    {
        var methods = type.GetMethods(DECLARED_PUBLIC).Where(method => !method.IsSpecialName).Select(Describe);
        var properties = type.GetProperties(DECLARED_PUBLIC).Select(Describe);
        var events = type.GetEvents(DECLARED_PUBLIC).Select(Describe);
        return methods.Concat(properties).Concat(events).OrderBy(member => member, StringComparer.Ordinal).ToArray();
    }

    private static string[] PublicProperties(Type type) =>
        type.GetProperties(DECLARED_PUBLIC).Select(Describe).OrderBy(member => member, StringComparer.Ordinal).ToArray();

    private static string Describe(MethodInfo method) =>
        $"{TypeName(method.ReturnType)} {method.Name}{GenericArguments(method)}({string.Join(", ", method.GetParameters().Select(Describe))})";

    private static string Describe(ParameterInfo parameter) =>
        $"{TypeName(parameter.ParameterType)} {parameter.Name}{(parameter.IsOptional ? " = optional" : "")}";

    private static string Describe(PropertyInfo property) =>
        $"{TypeName(property.PropertyType)} {property.Name} {{ {(property.GetMethod?.IsPublic == true ? "get; " : "")}{(property.SetMethod?.IsPublic == true ? "set; " : "")}}}";

    private static string Describe(EventInfo @event) => $"event {TypeName(@event.EventHandlerType!)} {@event.Name}";

    private static string GenericArguments(MethodInfo method) =>
        method.IsGenericMethodDefinition ? $"<{string.Join(", ", method.GetGenericArguments().Select(TypeName))}>" : "";

    private static string TypeName(Type type)
    {
        if (type.IsByRef)
            return TypeName(type.GetElementType()!) + "&";
        if (type.IsArray)
            return TypeName(type.GetElementType()!) + "[]";
        if (!type.IsGenericType)
            return type.Name;
        var name = type.Name[..type.Name.IndexOf('`')];
        return $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>";
    }
}
