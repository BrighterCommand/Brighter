using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class NoPositiveMaxAgeArchiveTests
{
    [Test]
    [Arguments(null)]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task When_no_positive_max_age_is_set_should_archive_as_today_and_let_the_sweep_send(int? maxAgeMinutes)
    {
        //Arrange
        var maxAge = maxAgeMinutes is null ? (TimeSpan?)null : TimeSpan.FromMinutes(maxAgeMinutes.Value);
        var asToday = await RunAsync(null, archiverSeesPublications: false);

        //Act
        var run = await RunAsync(maxAge);

        //Assert
        await Assert.That(run.Outbox.Get(new Id("m1"), new RequestContext()).Id).IsEqualTo(new Id("m1"));
        await Assert.That(run.Outbox.OutstandingMessagesAsyncCount).IsEqualTo(asToday.Outbox.OutstandingMessagesAsyncCount);
        await Assert.That(run.Outbox.MarkDispatchedAsyncCount).IsEqualTo(asToday.Outbox.MarkDispatchedAsyncCount);
        await Assert.That((await Assert.That(run.Sent).HasSingleItem()).Id).IsEqualTo(new Id("m1"));
        await Assert.That(run.Received).IsEmpty();
    }

    private static async Task<Run> RunAsync(TimeSpan? maxAge, bool archiverSeesPublications = true)
    {
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var bus = new InternalBus();
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new InMemoryMessageProducer(bus, new Publication { Topic = orders, MaxAge = maxAge }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new CountingOutbox(timeProvider);
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(
            outbox,
            new InMemoryArchiveProvider(),
            producerRegistry: archiverSeesPublications ? producerRegistry : null,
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
                new MessageHeader(new Id("m1"), orders, MessageType.MT_EVENT, timeStamp: timeProvider.GetUtcNow().AddSeconds(-1)),
                new MessageBody("{}")),
            context);

        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        await mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, false, context);
        notifications.Dispose();

        return new Run(outbox, bus.Stream(orders).ToArray(), await subscriber.ReceivedWhenClosedAsync());
    }

    private sealed record Run(CountingOutbox Outbox, Message[] Sent, IReadOnlyList<OutboxNotification> Received);
}
