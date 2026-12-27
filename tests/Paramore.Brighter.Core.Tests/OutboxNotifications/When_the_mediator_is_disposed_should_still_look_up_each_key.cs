using System;
using System.Collections.Generic;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class LookupAfterMediatorDisposeTests
{
    [Test]
    public async Task When_the_mediator_is_disposed_should_still_look_up_each_key()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders }) },
            { invoices, new InMemoryMessageProducer(bus, new Publication { Topic = invoices }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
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
        var ordersBefore = notifications.LookupBy(orders);
        var invoicesBefore = notifications.LookupBy(invoices);

        //Act
        mediator.Dispose();

        //Assert
        await Assert.That(notifications.LookupBy(orders)).IsSameReferenceAs(ordersBefore);
        await Assert.That(notifications.LookupBy(invoices)).IsSameReferenceAs(invoicesBefore);
    }
}
