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

public class DisposeRaisedConfirmationNotificationTests
{
    [Test]
    public async Task When_a_producer_raises_a_failed_confirmation_from_dispose_should_deliver_it()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new DisposeRaisingConfirmingProducer(orders, new Id("m1")) }
        });
        var notifications = new OutboxNotificationRegistry(producerRegistry);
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
        var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var waitingRead = stream.MoveNextAsync().AsTask();

        //Act
        await Task.Run(mediator.Dispose).WaitAsync(TimeSpan.FromSeconds(5));
        var received = new List<OutboxNotification>();
        var hasNext = await waitingRead.WaitAsync(TimeSpan.FromSeconds(5));
        while (hasNext)
        {
            received.Add(stream.Current);
            hasNext = await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        }

        //Assert
        var notification = await Assert.That(received).HasSingleItem();
        await Assert.That(notification.MessageId.Value).IsEqualTo("m1");
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.ConfirmationFailed);
    }
}
