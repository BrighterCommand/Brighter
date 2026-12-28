using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class MissingProducerClearNotificationTests
{
    [Test]
    public async Task When_clearing_a_message_with_no_producer_should_throw_as_before_and_raise_nothing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var producer = new SequencedThrowingProducerAsync(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m1"), invoices, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m2"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutboxAsync([new Id("m1"), new Id("m2")], context));
        notifications.Dispose();

        //Assert
        await Assert.That(exception).IsTypeOf<ConfigurationException>();
        await Assert.That(producer.SendCount).IsEqualTo(0);
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}
