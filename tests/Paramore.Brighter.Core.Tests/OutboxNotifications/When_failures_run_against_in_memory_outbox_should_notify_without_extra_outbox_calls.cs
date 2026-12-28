#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class InMemoryOutboxShapeNotificationTests
{
    [Test]
    public async Task When_failures_run_against_in_memory_outbox_should_notify_without_extra_outbox_calls()
    {
        //Arrange
        var withoutNotifications = new Probes(withNotifications: false);
        var withNotifications = new Probes(withNotifications: true);

        //Act
        await RunTheScriptedFailuresAsync(withoutNotifications);
        await RunTheScriptedFailuresAsync(withNotifications);

        //Assert
        await Assert.That(withoutNotifications.OutboxCalls).IsEquivalentTo([
                "Add(sync-send-1)", "Get([sync-send-1])",
                "AddAsync(async-send-1)", "GetAsync([async-send-1])",
                "AddAsync(batch-1)", "OutstandingMessagesAsync",
                "Add(sync-mark-1)", "Get([sync-mark-1])", "MarkDispatched(sync-mark-1)", "MarkDispatched(sync-mark-1)",
                "MarkDispatched(sync-mark-1)", "MarkDispatched(sync-mark-1)",
                "AddAsync(async-mark-1)", "GetAsync([async-mark-1])", "MarkDispatchedAsync(async-mark-1)",
                "MarkDispatchedAsync(async-mark-1)", "MarkDispatchedAsync(async-mark-1)",
                "MarkDispatchedAsync(async-mark-1)",
                "MarkDispatched(sync-confirmation-mark-1)", "MarkDispatched(sync-confirmation-mark-1)",
                "MarkDispatched(sync-confirmation-mark-1)", "MarkDispatched(sync-confirmation-mark-1)",
                "MarkDispatchedAsync(async-confirmation-mark-1)", "MarkDispatchedAsync(async-confirmation-mark-1)",
                "MarkDispatchedAsync(async-confirmation-mark-1)", "MarkDispatchedAsync(async-confirmation-mark-1)",
                "Add(confirming-sync-send-1)", "Get([confirming-sync-send-1])",
                "AddAsync(batch-mark-1)", "OutstandingMessagesAsync", "MarkDispatchedAsync(batch-mark-1)",
                "MarkDispatchedAsync(batch-mark-1)", "MarkDispatchedAsync(batch-mark-1)",
                "MarkDispatchedAsync(batch-mark-1)"
            ], CollectionOrdering.Matching);
        await Assert.That(withNotifications.OutboxCalls).IsEquivalentTo(withoutNotifications.OutboxCalls, CollectionOrdering.Matching);
        await Assert.That(withNotifications.Notifications).IsEquivalentTo([
                "SendFailed(sync-send-1)",
                "SendFailed(async-send-1)",
                "SendFailed(batch-1)",
                "ConfirmationFailed(sync-confirmation-1)",
                "ConfirmationFailed(async-confirmation-1)",
                "MarkDispatchedFailed(sync-mark-1)",
                "MarkDispatchedFailed(async-mark-1)",
                "MarkDispatchedFailed(sync-confirmation-mark-1)",
                "MarkDispatchedFailed(async-confirmation-mark-1)",
                "SendFailed(confirming-sync-send-1)",
                "MarkDispatchedFailed(batch-mark-1)"
            ], CollectionOrdering.Matching);
    }

    private static async Task RunTheScriptedFailuresAsync(Probes probes)
    {
        await FailTheSyncSendAsync(probes);
        await FailAnAsyncSendAsync(probes);
        await FailABatchAsync(probes);
        await FailTheSyncConfirmationAsync(probes);
        await FailAnAsyncConfirmationAsync(probes);
        await FailTheSyncMarkDispatchedAsync(probes);
        await FailAnAsyncMarkDispatchedAsync(probes);
        await FailTheMarkAfterASyncConfirmationAsync(probes);
        await FailTheMarkAfterAnAsyncConfirmationAsync(probes);
        await FailTheConfirmingSyncSendAsync(probes);
        await FailTheMarkAfterABatchAsync(probes);
    }

    private static async Task FailTheSyncSendAsync(Probes probes)
    {
        var topic = new RoutingKey("sync-send");
        var producer = new FakeErroringMessageProducerSync();
        producer.Publication.Topic = topic;
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, producer), OutboxFor(probes), mediator =>
        {
            mediator.AddToOutbox(message, context);
            mediator.ClearOutbox([message.Id], context);
        });
    }

    private static async Task FailAnAsyncSendAsync(Probes probes)
    {
        var topic = new RoutingKey("async-send");
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new ScriptedThrowingProducerAsync(topic, BrokerFailure())), OutboxFor(probes),
            async mediator =>
            {
                await mediator.AddToOutboxAsync(message, context);
                await mediator.ClearOutboxAsync([message.Id], context);
            });
    }

    private static async Task FailABatchAsync(Probes probes)
    {
        var topic = new RoutingKey("batch");
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new NonConfirmingBulkProducerAsync(topic, BrokerFailure())), OutboxFor(probes),
            async mediator =>
            {
                await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
                probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
                await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context);
            });
    }

    private static async Task FailTheSyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("sync-confirmation");
        var producer = new SyncConfirmingProducer(topic, BrokerFailure());

        await RunAsync(probes, RegistryFor(topic, producer), OutboxFor(probes),
            _ => producer.Confirm(new PublishConfirmationResult(false, new Id("sync-confirmation-1"), topic, null)));
    }

    private static async Task FailAnAsyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("async-confirmation");
        var producer = new AsyncCallbackConfirmingProducer(topic);

        await RunAsync(probes, RegistryFor(topic, producer), OutboxFor(probes),
            _ => producer.ConfirmAsync(new PublishConfirmationResult(false, new Id("async-confirmation-1"), topic, null)));
    }

    private static async Task FailTheSyncMarkDispatchedAsync(Probes probes)
    {
        var topic = new RoutingKey("sync-mark");
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new NonConfirmingProducerSync(topic)), OutboxFailingMarkDispatchedFor(probes), mediator =>
        {
            mediator.AddToOutbox(message, context);
            mediator.ClearOutbox([message.Id], context);
        });
    }

    private static async Task FailAnAsyncMarkDispatchedAsync(Probes probes)
    {
        var topic = new RoutingKey("async-mark");
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new NonConfirmingProducerAsync(topic)), OutboxFailingMarkDispatchedFor(probes),
            async mediator =>
            {
                await mediator.AddToOutboxAsync(message, context);
                await mediator.ClearOutboxAsync([message.Id], context);
            });
    }

    private static async Task FailTheMarkAfterASyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("sync-confirmation-mark");
        var producer = new SucceedingSyncConfirmingProducer(topic);

        await RunAsync(probes, RegistryFor(topic, producer), OutboxFailingMarkDispatchedFor(probes),
            _ => producer.Confirm(new PublishConfirmationResult(true, new Id("sync-confirmation-mark-1"), topic, null)));
    }

    private static async Task FailTheMarkAfterAnAsyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("async-confirmation-mark");
        var producer = new AsyncCallbackConfirmingProducer(topic);

        await RunAsync(probes, RegistryFor(topic, producer), OutboxFailingMarkDispatchedFor(probes),
            _ => producer.ConfirmAsync(new PublishConfirmationResult(true, new Id("async-confirmation-mark-1"), topic, null)));
    }

    private static async Task FailTheConfirmingSyncSendAsync(Probes probes)
    {
        var topic = new RoutingKey("confirming-sync-send");
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new SyncConfirmingProducer(topic, BrokerFailure())), OutboxFor(probes), mediator =>
        {
            mediator.AddToOutbox(message, context);
            mediator.ClearOutbox([message.Id], context);
        });
    }

    private static async Task FailTheMarkAfterABatchAsync(Probes probes)
    {
        var topic = new RoutingKey("batch-mark");
        var context = new RequestContext();

        await RunAsync(probes, RegistryFor(topic, new NonConfirmingBulkProducerAsync(topic)), OutboxFailingMarkDispatchedFor(probes),
            async mediator =>
            {
                await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
                probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
                await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context);
            });
    }

    private static Task RunAsync(
        Probes probes, ProducerRegistry producerRegistry, IAmAnOutbox outbox,
        Action<OutboxProducerMediator<Message, CommittableTransaction>> act)
        => RunAsync(probes, producerRegistry, outbox, mediator =>
        {
            act(mediator);
            return Task.CompletedTask;
        });

    private static async Task RunAsync(
        Probes probes, ProducerRegistry producerRegistry, IAmAnOutbox outbox,
        Func<OutboxProducerMediator<Message, CommittableTransaction>, Task> act)
    {
        var notifications = probes.WithNotifications ? new OutboxNotificationRegistry(producerRegistry) : null;
        var subscribers = notifications is null
            ? []
            : producerRegistry.Producers.Select(p => new RecordingSubscriber(notifications.LookupBy(p.Publication.Topic!))).ToList();
        using (var mediator = MediatorFor(producerRegistry, outbox, notifications, probes))
        {
            await act(mediator);
        }

        notifications?.Dispose();
        foreach (var subscriber in subscribers)
        {
            probes.Notifications.AddRange(
                (await subscriber.ReceivedWhenClosedAsync()).Select(n => $"{n.Kind}({n.MessageId})"));
        }
    }

    private static IAmAnOutbox OutboxFor(Probes probes)
        => new CallRecordingOutbox<InMemoryOutbox>(new InMemoryOutbox(probes.TimeProvider), probes.OutboxCalls);

    private static IAmAnOutbox OutboxFailingMarkDispatchedFor(Probes probes)
        => new CallRecordingOutbox<FailingOutbox>(FailingMarkDispatched(probes), probes.OutboxCalls);

    private static FailingOutbox FailingMarkDispatched(Probes probes)
        => new(new InMemoryOutbox(probes.TimeProvider))
        {
            MarkDispatchedFailure = new InvalidOperationException("outbox unavailable")
        };

    private static Exception BrokerFailure() => new InvalidOperationException("broker unavailable");

    private static ProducerRegistry RegistryFor(RoutingKey topic, IAmAMessageProducer producer)
        => new(new Dictionary<RoutingKey, IAmAMessageProducer> { { topic, producer } });

    private static Message MessageOn(RoutingKey topic, Probes probes)
        => new(
            new MessageHeader(new Id($"{topic.Value}-1"), topic, MessageType.MT_COMMAND, timeStamp: probes.TimeProvider.GetUtcNow()),
            new MessageBody("{}"));

    private static OutboxProducerMediator<Message, CommittableTransaction> MediatorFor(
        ProducerRegistry producerRegistry,
        IAmAnOutbox outbox,
        OutboxNotificationRegistry? notifications,
        Probes probes)
        => new(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: probes.TimeProvider,
            notifications: notifications);

    private sealed class Probes(bool withNotifications)
    {
        public bool WithNotifications { get; } = withNotifications;

        public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));

        public List<string> OutboxCalls { get; } = [];

        public List<string> Notifications { get; } = [];
    }
}
