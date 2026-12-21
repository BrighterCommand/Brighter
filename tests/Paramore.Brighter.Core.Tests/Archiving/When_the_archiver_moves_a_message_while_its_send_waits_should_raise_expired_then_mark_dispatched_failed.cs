using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverRacingSweepNotificationTests
{
    [Test]
    public async Task When_the_archiver_moves_a_message_while_its_send_waits_should_raise_expired_then_mark_dispatched_failed()
    {
        //Arrange
        var sentAt = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);
        var sweepAt = new DateTimeOffset(2026, 12, 4, 12, 9, 59, TimeSpan.Zero);
        var archiveAt = new DateTimeOffset(2026, 12, 4, 12, 10, 1, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(sentAt);
        var orders = new RoutingKey("orders");
        var failure = new InvalidOperationException("row is gone");
        var producer = new GatedProducerAsync(orders);
        producer.Publication.MaxAge = TimeSpan.FromMinutes(10);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var store = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new FailingOutbox(store) { MarkDispatchedFailure = failure },
            timeProvider: timeProvider,
            notifications: notifications);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(store),
            new InMemoryArchiveProvider(),
            producerRegistry: producerRegistry,
            notifications: notifications,
            timeProvider: timeProvider);
        var context = new RequestContext();
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: sentAt),
            new MessageBody("{}"));
        await store.AddAsync(m1, context);
        timeProvider.SetUtcNow(sweepAt);
        var sweep = mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context);
        await producer.SendStarted.WaitAsync(TimeSpan.FromSeconds(5));
        timeProvider.SetUtcNow(archiveAt);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        producer.Release();
        await sweep.WaitAsync(TimeSpan.FromSeconds(5));
        notifications.Dispose();

        //Assert
        var received = await subscriber.ReceivedWhenClosedAsync();
        await Assert.That(received.Count).IsEqualTo(2);
        await Assert.That(received[0].Kind).IsEqualTo(OutboxNotificationKind.Expired);
        await Assert.That(received[0].MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(received[1].Kind).IsEqualTo(OutboxNotificationKind.MarkDispatchedFailed);
        await Assert.That(received[1].MessageId).IsEqualTo(new Id("m1"));
        await Assert.That(producer.SendCount).IsEqualTo(1);
    }
}
