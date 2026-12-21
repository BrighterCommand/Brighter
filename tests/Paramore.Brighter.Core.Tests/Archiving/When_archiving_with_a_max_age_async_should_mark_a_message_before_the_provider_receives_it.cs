using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Archiving.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class ArchiverMarkBeforeProviderAsyncTests
{
    [Test]
    public async Task When_archiving_with_a_max_age_async_should_mark_a_message_before_the_provider_receives_it()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        var outbox = new InMemoryOutbox(timeProvider);
        var archiveProvider = new BagCopyingArchiveProvider();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            new AsyncOnlyOutboxWrapper(outbox),
            archiveProvider,
            producerRegistry: producerRegistry,
            timeProvider: timeProvider);
        var context = new RequestContext();
        await outbox.AddAsync(new Message(
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: runAt.AddMinutes(-15)),
                new MessageBody("{}")),
            context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(30), context);

        //Assert
        await Assert.That(archiveProvider.BagsAtArchive["m1"]).ContainsKey(Message.ExpiredAtHeaderName);
        var marker = archiveProvider.BagsAtArchive["m1"][Message.ExpiredAtHeaderName];
        await Assert.That(await Assert.That(marker).IsTypeOf<string>()).IsEqualTo(runAt.ToString("O"));
    }
}
