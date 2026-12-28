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

public class EmptyConfirmationRoutingNotificationTests
{
    [Test]
    public async Task When_a_sync_confirming_producer_for_invoices_raises_an_empty_result_should_reach_the_invoices_channel()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var invoices = new RoutingKey("invoices");
        var invoicesProducer = new SucceedingSyncConfirmingProducer(invoices);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new SucceedingSyncConfirmingProducer(orders) },
            { invoices, invoicesProducer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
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

        //Act
        invoicesProducer.Confirm(new PublishConfirmationResult(false, Id.Empty, null, null));
        notifications.Dispose();

        //Assert
        var notification = await Assert.That(await invoicesSubscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.ConfirmationFailed);
    }
}
