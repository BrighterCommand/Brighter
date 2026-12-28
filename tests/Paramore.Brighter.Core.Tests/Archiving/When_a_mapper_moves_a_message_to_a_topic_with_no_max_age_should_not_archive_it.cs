using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverStoredTopicTests
{
    [Test]
    public async Task When_a_mapper_moves_a_message_to_a_topic_with_no_max_age_should_not_archive_it()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var ordersEu = new RoutingKey("orders.eu");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new ExpiryIgnoringOutbox(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        var header = new MessageHeader(new Id("m3"), ordersEu, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-15));
        header.Bag[Message.ProducerTopicHeaderName] = orders.Value;
        await outbox.AddAsync(new Message(header, new MessageBody("{}")), context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That((await outbox.GetAsync(new Id("m3"), context)).Id).IsEqualTo(new Id("m3"));
        await Assert.That(archiveProvider.ArchivedMessages).IsEmpty();
    }
}
