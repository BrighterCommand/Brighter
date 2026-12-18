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

public class SeparateMediatorsNotificationTests
{
    [Fact]
    public async Task When_two_mediators_have_their_own_registries_should_notify_only_the_failing_mediators_subscriber()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var firstProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        var secondProducerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var firstNotifications = new OutboxNotificationRegistry(firstProducerRegistry);
        using var secondNotifications = new OutboxNotificationRegistry(secondProducerRegistry);
        var firstSubscriber = new RecordingSubscriber(firstNotifications.LookupBy(orders));
        var secondChannel = secondNotifications.LookupBy(orders);
        var secondSubscriber = new RecordingSubscriber(secondChannel);
        using var firstMediator = NewMediator(firstProducerRegistry, firstNotifications, timeProvider);
        using var secondMediator = NewMediator(secondProducerRegistry, secondNotifications, timeProvider);
        var context = new RequestContext();
        var message = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await firstMediator.AddToOutboxAsync(message, context);

        //Act
        await firstMediator.ClearOutboxAsync([message.Id], context);
        firstNotifications.Dispose();
        secondNotifications.Dispose();

        //Assert
        Assert.Single(await firstSubscriber.ReceivedWhenClosedAsync());
        Assert.Empty(await secondSubscriber.ReceivedWhenClosedAsync());
        Assert.Equal(0, secondChannel.DroppedCount);
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> NewMediator(
        ProducerRegistry producerRegistry, OutboxNotificationRegistry notifications, TimeProvider timeProvider)
        => new(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
}
