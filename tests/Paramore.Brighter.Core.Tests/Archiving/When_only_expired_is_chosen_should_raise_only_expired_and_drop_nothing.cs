using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class OnlyExpiredChosenTests
{
    [Test]
    public async Task When_only_expired_is_chosen_should_raise_only_expired_and_drop_nothing()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var payments = new RoutingKey("payments");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) },
            { payments, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = payments, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(
            producerRegistry,
            new OutboxNotificationOptions { Kinds = OutboxNotificationKind.Expired });
        var ordersChannel = notifications.LookupBy(orders);
        var paymentsChannel = notifications.LookupBy(payments);
        var ordersSubscriber = new RecordingSubscriber(ordersChannel);
        var paymentsSubscriber = new RecordingSubscriber(paymentsChannel);
        var outbox = new InMemoryOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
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
                new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: runAt),
                new MessageBody("{}")),
            context);
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("m2"), payments, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-15)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        await mediator.ClearOutstandingFromOutboxAsync(10, TimeSpan.Zero, false, context);
        notifications.Dispose();

        //Assert
        await Assert.That(await Assert.That(await paymentsSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).IsEqualTo(new OutboxNotification(new Id("m2"), payments, OutboxNotificationKind.Expired, null, runAt));
        await Assert.That(await ordersSubscriber.ReceivedWhenClosedAsync()).IsEmpty();
        await Assert.That(paymentsChannel.DroppedCount).IsEqualTo(0);
        await Assert.That(ordersChannel.DroppedCount).IsEqualTo(0);
    }
}
