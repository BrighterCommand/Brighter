using System;
using System.Collections.Generic;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverTopicOrderTests
{
    [Test]
    public async Task When_an_upper_case_topic_and_a_lower_case_topic_have_expired_messages_should_start_at_the_first_in_ordinal_order()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var billing = new RoutingKey("billing");
        var orders = new RoutingKey("Orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { billing, new InMemoryMessageProducer(bus, new Publication { Topic = billing, MaxAge = TimeSpan.FromMinutes(10) }) },
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new SyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            archiveBatchSize: 1,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        outbox.Add(NewMessage("b1", billing, At(11, 0)), context);
        outbox.Add(NewMessage("o1", orders, At(11, 0)), context);

        //Act
        archiver.Archive(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That(archiveProvider.ArchivedMessages.Keys).IsEquivalentTo(["o1"], CollectionOrdering.Matching);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}
