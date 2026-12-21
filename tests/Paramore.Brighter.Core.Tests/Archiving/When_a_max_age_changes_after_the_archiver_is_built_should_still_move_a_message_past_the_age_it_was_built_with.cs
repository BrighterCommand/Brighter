using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverMaxAgeReadOnceTests
{
    [Test]
    public async Task When_a_max_age_changes_after_the_archiver_is_built_should_still_move_a_message_past_the_age_it_was_built_with()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(At(12, 30));
        var orders = new RoutingKey("orders");
        var publication = new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) };
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), publication) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(NewMessage("m1", orders, At(12, 0)), context);

        publication.MaxAge = TimeSpan.FromMinutes(60);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);

        //Assert
        await Assert.That(archiveProvider.ArchivedMessages.Keys).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
        await Assert.That(outbox.EntryCount).IsEqualTo(0);
    }

    private static DateTimeOffset At(int hour, int minute) => new(2026, 12, 4, hour, minute, 0, TimeSpan.Zero);

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_EVENT, timeStamp: stamp),
            new MessageBody("{}"));
}
