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

namespace Paramore.Brighter.Core.Tests.OutboxMaxAge;

[NotInParallel]
public class ZeroMaxAgeBreakerAndMeterParityTests
{
    [Test]
    public async Task When_a_max_age_of_zero_is_set_should_make_identical_breaker_and_meter_calls()
    {
        //Arrange
        var withoutMaxAge = new Probes(maxAge: null);
        var withZeroMaxAge = new Probes(maxAge: TimeSpan.Zero);

        //Act
        await RunTheScriptedFailuresAsync(withoutMaxAge);
        await RunTheScriptedFailuresAsync(withZeroMaxAge);

        //Assert
        await Assert.That(withoutMaxAge.Breaker.Calls).IsEquivalentTo([
                "CoolDown", "TripTopic(async-send)", "CoolDown", "TripTopic(batch)",
                "TripTopic(sync-confirmation)", "TripTopic(async-confirmation)", "CoolDown", "CoolDown"
            ], CollectionOrdering.Matching);
        await Assert.That(withZeroMaxAge.Breaker.Calls).IsEquivalentTo(withoutMaxAge.Breaker.Calls, CollectionOrdering.Matching);
        await Assert.That(withoutMaxAge.Meter.Cleared).IsEquivalentTo([(new RoutingKey("success"), OutboxClearSource.Sweeper)], CollectionOrdering.Matching);
        await Assert.That(withZeroMaxAge.Meter.Added).IsEquivalentTo(withoutMaxAge.Meter.Added, CollectionOrdering.Matching);
        await Assert.That(withZeroMaxAge.Meter.Cleared).IsEquivalentTo(withoutMaxAge.Meter.Cleared, CollectionOrdering.Matching);
        await Assert.That(withoutMaxAge.Meter.Durations).IsEquivalentTo([(TimeSpan.FromSeconds(2), new RoutingKey("success"), OutboxClearSource.Sweeper)], CollectionOrdering.Matching);
        await Assert.That(withZeroMaxAge.Meter.Durations).IsEquivalentTo(withoutMaxAge.Meter.Durations, CollectionOrdering.Matching);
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
        var producerRegistry = RegistryFor(topic, producer, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        mediator.AddToOutbox(message, context);
        mediator.ClearOutbox([message.Id], context);
    }

    private static async Task FailAnAsyncSendAsync(Probes probes)
    {
        var topic = new RoutingKey("async-send");
        var producerRegistry = RegistryFor(topic, new ScriptedThrowingProducerAsync(topic, BrokerFailure()), probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);
    }

    private static async Task FailABatchAsync(Probes probes)
    {
        var topic = new RoutingKey("batch");
        var producerRegistry = RegistryFor(topic, new NonConfirmingBulkProducerAsync(topic, BrokerFailure()), probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
        probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: true, context);
    }

    private static void FailTheSyncConfirmation(Probes probes)
    {
        var topic = new RoutingKey("sync-confirmation");
        var producer = new SyncConfirmingProducer(topic, BrokerFailure());
        var producerRegistry = RegistryFor(topic, producer, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);

        producer.Confirm(new PublishConfirmationResult(false, new Id("sync-confirmation-1"), topic, null));
    }

    private static async Task FailAnAsyncConfirmationAsync(Probes probes)
    {
        var topic = new RoutingKey("async-confirmation");
        var producer = new AsyncCallbackConfirmingProducer(topic);
        var producerRegistry = RegistryFor(topic, producer, probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);

        await producer.ConfirmAsync(new PublishConfirmationResult(false, new Id("async-confirmation-1"), topic, null));
    }

    private static void FailTheSyncMarkDispatched(Probes probes)
    {
        var topic = new RoutingKey("sync-mark");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerSync(topic), probes);
        var outbox = new FailingOutbox(new InMemoryOutbox(probes.TimeProvider))
        {
            MarkDispatchedFailure = new InvalidOperationException("outbox unavailable")
        };
        using var mediator = MediatorFor(producerRegistry, outbox, probes);
        var message = MessageOn(topic, probes);
        var context = new RequestContext();

        mediator.AddToOutbox(message, context);
        mediator.ClearOutbox([message.Id], context);
    }

    private static async Task FailAnAsyncMarkDispatchedAsync(Probes probes)
    {
        var topic = new RoutingKey("async-mark");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerAsync(topic), probes);
        var outbox = new FailingOutbox(new InMemoryOutbox(probes.TimeProvider))
        {
            MarkDispatchedFailure = new InvalidOperationException("outbox unavailable")
        };
        using var mediator = MediatorFor(producerRegistry, outbox, probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);
    }

    private static async Task SucceedAsync(Probes probes)
    {
        var topic = new RoutingKey("success");
        var producerRegistry = RegistryFor(topic, new NonConfirmingProducerAsync(topic), probes);
        using var mediator = MediatorFor(producerRegistry, new InMemoryOutbox(probes.TimeProvider), probes);
        var context = new RequestContext();

        await mediator.AddToOutboxAsync(MessageOn(topic, probes), context);
        probes.TimeProvider.Advance(TimeSpan.FromSeconds(1));
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, useBulk: false, context);
    }

    private static Exception BrokerFailure() => new InvalidOperationException("broker unavailable");

    private static ProducerRegistry RegistryFor(RoutingKey topic, IAmAMessageProducer producer, Probes probes)
    {
        producer.Publication.MaxAge = probes.MaxAge;
        return new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { { topic, producer } });
    }

    private static Message MessageOn(RoutingKey topic, Probes probes)
        => new(
            new MessageHeader(
                new Id($"{topic.Value}-1"),
                topic,
                MessageType.MT_COMMAND,
                timeStamp: probes.TimeProvider.GetUtcNow() - TimeSpan.FromSeconds(1)),
            new MessageBody("{}"));

    private static OutboxProducerMediator<Message, CommittableTransaction> MediatorFor(
        ProducerRegistry producerRegistry,
        IAmAnOutbox outbox,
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
            outboxMeter: probes.Meter);

    private sealed class Probes(TimeSpan? maxAge)
    {
        public TimeSpan? MaxAge { get; } = maxAge;

        public FakeTimeProvider TimeProvider { get; } = new(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));

        public CountingOutboxCircuitBreaker Breaker { get; } = new();

        public SpyOutboxMeter Meter { get; } = new();
    }
}
