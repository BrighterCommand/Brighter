using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class BulkSendFailureNotificationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_a_bulk_send_fails_should_notify_once_per_id_with_the_same_exception(bool wireMappingFailure)
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        Exception failure = wireMappingFailure
            ? new WireMappingException("Cannot encode order")
            : new InvalidOperationException("broker unavailable");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new NonConfirmingBulkProducerAsync(orders, failure) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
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
        var context = new RequestContext();
        foreach (var id in new[] { "m1", "m2", "m3" })
        {
            await outbox.AddAsync(
                new Message(
                    new MessageHeader(new Id(id), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        //Act
        await mediator.ClearOutstandingFromOutboxAsync(3, TimeSpan.Zero, true, context);
        notifications.Dispose();

        //Assert
        var received = await subscriber.ReceivedWhenClosedAsync();
        Assert.Equal(["m1", "m2", "m3"], received.Select(n => n.MessageId.Value).Order());
        Assert.All(received, n =>
        {
            Assert.Equal(orders, n.Topic);
            Assert.Equal(OutboxNotificationKind.SendFailed, n.Kind);
            Assert.Same(failure, n.Exception);
        });
    }
}
