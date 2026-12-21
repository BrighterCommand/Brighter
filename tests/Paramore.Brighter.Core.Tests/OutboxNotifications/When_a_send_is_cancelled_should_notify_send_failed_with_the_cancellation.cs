using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class CancelledSendNotificationTests
{
    [Test]
    public async Task When_a_send_is_cancelled_should_notify_send_failed_with_the_cancellation()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new TokenWaitingProducerAsync(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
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
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await mediator.AddToOutboxAsync(message, context);
        using var cancellation = new CancellationTokenSource();

        //Act
        var clearing = mediator.ClearOutboxAsync([message.Id], context, cancellationToken: cancellation.Token);
        await producer.SendStarted.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        await clearing.WaitAsync(TimeSpan.FromSeconds(5));
        notifications.Dispose();

        //Assert
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification.Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
        await Assert.That(notification.Exception).IsAssignableTo<OperationCanceledException>();
    }
}
