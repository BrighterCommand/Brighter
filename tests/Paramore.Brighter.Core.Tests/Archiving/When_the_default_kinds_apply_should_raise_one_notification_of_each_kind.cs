using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Archiving;

public class DefaultKindsNotificationTests
{
    [Test]
    public async Task When_the_default_kinds_apply_should_raise_one_notification_of_each_kind()
    {
        //Arrange
        var runAt = new DateTimeOffset(2026, 12, 4, 12, 30, 0, TimeSpan.Zero);
        var timeProvider = new FakeTimeProvider(runAt);
        var sends = new RoutingKey("sends");
        var confirms = new RoutingKey("confirms");
        var marks = new RoutingKey("marks");
        var expires = new RoutingKey("expires");
        var confirmingProducer = new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = confirms })
        {
            UseAsyncPublishConfirmation = true,
            PublishFailurePredicate = message => message.Id == new Id("m2")
        };
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { sends, new ScriptedThrowingProducerAsync(sends, new InvalidOperationException("broker unavailable")) },
            { confirms, confirmingProducer },
            { marks, new NonConfirmingProducerAsync(marks) },
            { expires, new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = expires, MaxAge = TimeSpan.FromMinutes(10) }) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var sendsSubscriber = new RecordingSubscriber(notifications.LookupBy(sends));
        var confirmsSubscriber = new RecordingSubscriber(notifications.LookupBy(confirms));
        var marksSubscriber = new RecordingSubscriber(notifications.LookupBy(marks));
        var expiresSubscriber = new RecordingSubscriber(notifications.LookupBy(expires));
        var inner = new InMemoryOutbox(timeProvider);
        var outbox = new FailingOutbox(inner) { MarkDispatchedFailure = new InvalidOperationException("outbox unavailable") };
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
        await outbox.AddAsync(NewMessage("m1", sends, runAt), context);
        await outbox.AddAsync(NewMessage("m2", confirms, runAt), context);
        await outbox.AddAsync(NewMessage("m3", marks, runAt), context);
        await outbox.AddAsync(NewMessage("m4", expires, runAt.AddMinutes(-15)), context);

        //Act
        await archiver.ArchiveAsync(TimeSpan.FromMinutes(15), context);
        await mediator.ClearOutstandingFromOutboxAsync(10, TimeSpan.Zero, false, context);
        await confirmingProducer.DisposeAsync();
        notifications.Dispose();

        //Assert
        await Assert.That((await Assert.That(await sendsSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).Kind).IsEqualTo(OutboxNotificationKind.SendFailed);
        await Assert.That((await Assert.That(await confirmsSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).Kind).IsEqualTo(OutboxNotificationKind.ConfirmationFailed);
        await Assert.That((await Assert.That(await marksSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).Kind).IsEqualTo(OutboxNotificationKind.MarkDispatchedFailed);
        await Assert.That((await Assert.That(await expiresSubscriber.ReceivedWhenClosedAsync()).HasSingleItem()).Kind).IsEqualTo(OutboxNotificationKind.Expired);
    }

    private static Message NewMessage(string id, RoutingKey topic, DateTimeOffset stamp) =>
        new(
            new MessageHeader(new Id(id), topic, MessageType.MT_COMMAND, timeStamp: stamp),
            new MessageBody("{}"));
}
