#nullable enable

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[NotInParallel]
public class BreakerAndMeterParityNotificationTests
{
    [Test]
    public async Task When_the_same_failures_run_with_and_without_notifications_should_make_identical_breaker_and_meter_calls()
    {
        //Arrange
        var withoutNotifications = new Probes(withNotifications: false);
        var withNotifications = new Probes(withNotifications: true);

        //Act
        await RunTheScriptedFailuresAsync(withoutNotifications);
        await RunTheScriptedFailuresAsync(withNotifications);

        //Assert
        await Assert.That(withoutNotifications.Breaker.Calls).IsEquivalentTo([
                "TripTopic(async-send)", "CoolDown", "TripTopic(batch)",
                "TripTopic(sync-confirmation)", "TripTopic(async-confirmation)"
            ], CollectionOrdering.Matching);
        await Assert.That(withNotifications.Breaker.Calls).IsEquivalentTo(withoutNotifications.Breaker.Calls, CollectionOrdering.Matching);
        await Assert.That(withoutNotifications.Meter.Cleared).IsEquivalentTo([(new RoutingKey("success"), OutboxClearSource.Explicit)], CollectionOrdering.Matching);
        await Assert.That(withoutNotifications.Meter.Durations).IsEquivalentTo([(TimeSpan.FromSeconds(1), new RoutingKey("success"), OutboxClearSource.Explicit)], CollectionOrdering.Matching);
        await Assert.That(withNotifications.Meter.Added).IsEquivalentTo(withoutNotifications.Meter.Added, CollectionOrdering.Matching);
        await Assert.That(withNotifications.Meter.Cleared).IsEquivalentTo(withoutNotifications.Meter.Cleared, CollectionOrdering.Matching);
        await Assert.That(withNotifications.Meter.Durations).IsEquivalentTo(withoutNotifications.Meter.Durations, CollectionOrdering.Matching);
    }

    private static async Task RunTheScriptedFailuresAsync(Probes probes)
    {
        FailTheSyncSend(probes);
        await FailAnAsyncSendAsync(probes);
        await FailABatchAsync(probes);
        FailTheSyncConfirmation(probes);
        await FailAnAsyncConfirmationAsync(probes);
        FailTheSyncMarkDispatched(probes);
        await FailAnAsyncMarkDispatchedAsync(probes);
        await SucceedAsync(probes);
    }

    private static void FailTheSyncSend(Probes probes)
    {
        var topic = new RoutingKey("sync-send");
        var producer = new FakeErroringMessageProducerSync();
        producer.Publication.Topic = topic;
        var producerRegistry = RegistryFor(topic, producer);
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        mediator.AddToOutbox(message, context);
        mediator.ClearOutbox([message.Id], context);
    }

    private static async Task FailAnAsyncSendAsync(Probes probes)
    {
        var topic = new RoutingKey("async-send");
        var producerRegistry = RegistryFor(topic, new ScriptedThrowingProducerAsync(topic, BrokerFailure()));
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(message, context);
        await mediator.ClearOutboxAsync([message.Id], context);
    }

    private static async Task FailABatchAsync(Probes probes)
    {
        var topic = new RoutingKey("batch");
        var producerRegistry = RegistryFor(topic, new NonConfirmingBulkProducerAsync(topic, BrokerFailure()));
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
        probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context);
    }

    private static void FailTheSyncConfirmation(Probes probes)
    {
        var topic = new RoutingKey("sync-confirmation");
        var producer = new SyncConfirmingProducer(topic, BrokerFailure());
        var producerRegistry = RegistryFor(topic, producer);
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);

        producer.Confirm(new PublishConfirmationResult(false, new Id("sync-confirmation-1"), topic, null));
    }

    private static async Task FailAnAsyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("async-confirmation");
        var producer = new AsyncCallbackConfirmingProducer(topic);
        var producerRegistry = RegistryFor(topic, producer);
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);

        await producer.ConfirmAsync(new PublishConfirmationResult(false, new Id("async-confirmation-1"), topic, null));
    }

    private static void FailTheSyncMarkDispatched(Probes probes)
    {
        var topic = new RoutingKey("sync-mark");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerSync(topic));
        var outbox = new FailingOutbox(new InMemoryOutbox(probes.TimeProvider))
        {
            MarkDispatchedFailure = new InvalidOperationException("outbox unavailable")
        };
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, outbox, notifications, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        mediator.AddToOutbox(message, context);
        mediator.ClearOutbox([message.Id], context);
    }

    private static async Task FailAnAsyncMarkDispatchedAsync(Probes probes)
    {
        var topic = new RoutingKey("async-mark");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerAsync(topic));
        var outbox = new FailingOutbox(new InMemoryOutbox(probes.TimeProvider))
        {
            MarkDispatchedFailure = new InvalidOperationException("outbox unavailable")
        };
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, outbox, notifications, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(message, context);
        await mediator.ClearOutboxAsync([message.Id], context);
    }

    private static async Task SucceedAsync(Probes probes)
    {
        var topic = new RoutingKey("success");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerAsync(topic));
        using var notifications = NotificationsFor(producerRegistry, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), notifications, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(message, context);
        probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        await mediator.ClearOutboxAsync([message.Id], context);
    }

    private static Exception BrokerFailure() => new InvalidOperationException("broker unavailable");

    private static ProducerRegistry RegistryFor(RoutingKey topic, IAmAMessageProducer producer)
        => new(new Dictionary<RoutingKey, IAmAMessageProducer> { { topic, producer } });

    private static OutboxNotificationRegistry? NotificationsFor(ProducerRegistry producerRegistry, Probes probes)
        => probes.WithNotifications ? new OutboxNotificationRegistry(producerRegistry) : null;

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
            outboxCircuitBreaker: probes.Breaker,
            timeProvider: probes.TimeProvider,
            outboxMeter: probes.Meter,
            notifications: notifications);

    private sealed class Probes(bool withNotifications)
    {
        public bool WithNotifications { get; } = withNotifications;

        public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));

        public CountingOutboxCircuitBreaker Breaker { get; } = new();

        public SpyOutboxMeter Meter { get; } = new();
    }
}
