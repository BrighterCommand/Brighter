using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class SucceedingSendsAndCallNotificationTests
{
    [Test]
    public async Task When_sends_and_a_call_succeed_should_raise_nothing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new NonConfirmingProducerSync(orders) },
            { invoices, new NonConfirmingProducerAsync(invoices) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var ordersSubscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var invoicesSubscriber = new RecordingSubscriber(notifications.LookupBy(invoices));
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
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        var m2 = new Message(
            new MessageHeader(new Id("m2"), invoices, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        var call = new Message(
            new MessageHeader(new Id("m3"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        mediator.AddToOutbox(m1, context);
        await mediator.AddToOutboxAsync(m2, context);

        //Act
        mediator.ClearOutbox([m1.Id], context);
        await mediator.ClearOutboxAsync([m2.Id], context);
        mediator.CallViaExternalBus<Request, Reply>(call, context);
        notifications.Dispose();

        //Assert
        await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(await invoicesSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).IsEmpty();
    }
}
