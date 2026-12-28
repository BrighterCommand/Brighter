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

public class AsyncSendFailureRoutingTests
{
    [Test]
    public async Task When_an_async_send_fails_on_one_of_two_publications_should_notify_only_on_that_publications_channel()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var failure = new InvalidOperationException("broker unavailable");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders }) },
            { invoices, new ScriptedThrowingProducerAsync(invoices, failure) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var ordersSubscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var invoicesSubscriber = new RecordingSubscriber(notifications.LookupBy(invoices));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        var message = new Message(
            new MessageHeader(new Id("m1"), invoices, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await mediator.AddToOutboxAsync(message, context);

        //Act
        await mediator.ClearOutboxAsync([message.Id], context);
        notifications.Dispose();

        //Assert
        await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        var notification = await Assert.That(await invoicesSubscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.Topic).IsEqualTo(invoices);
        await Assert.That(notification.Exception).IsSameReferenceAs(failure);
    }
}
