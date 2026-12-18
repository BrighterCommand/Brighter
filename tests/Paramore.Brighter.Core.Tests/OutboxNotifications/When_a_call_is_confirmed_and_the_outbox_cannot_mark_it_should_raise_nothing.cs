using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ConfirmedCallCannotBeMarkedNotificationTests
{
    [Fact]
    public async Task When_a_call_is_confirmed_and_the_outbox_cannot_mark_it_should_raise_nothing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var failure = new InvalidOperationException("outbox unavailable");
        var producer = new AsyncCallbackConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var calls = new List<string>();
        var outbox = new CallRecordingOutbox<FailingOutbox>(
            new FailingOutbox(new InMemoryOutbox(timeProvider)) { MarkDispatchedFailure = failure }, calls);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: timeProvider,
            notifications: notifications);
        var call = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        mediator.CallViaExternalBus<Request, Reply>(call, new RequestContext());

        //Act
        await producer.ConfirmAsync(new PublishConfirmationResult(true, new Id("m1"), orders, null));
        notifications.Dispose();

        //Assert
        // A Call has no outbox row, so the mediator must not attempt the mark at all: an outbox that
        // throws on the missing write (DynamoDB, Firestore) used to turn every confirmed Call into a
        // false MarkDispatchedFailed notification.
        Assert.Empty(await subscriber.ReceivedWhenClosedAsync());
        Assert.DoesNotContain(calls, c => c.StartsWith("MarkDispatched"));
    }
}
