using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ConsumedNotificationTests
{
    [Fact]
    public async Task When_a_subscriber_reads_again_with_no_further_failure_should_not_receive_the_notification_again()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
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
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await mediator.AddToOutboxAsync(m1, context);
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await mediator.ClearOutboxAsync([m1.Id], context);
        var channel = notifications.LookupBy(orders);
        await using (var firstRead = channel.ReadAllAsync().GetAsyncEnumerator())
        {
            Assert.True(await firstRead.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal("m1", firstRead.Current.MessageId.Value);
        }

        //Act
        using var cancellation = new CancellationTokenSource();
        await using var secondRead = channel.ReadAllAsync(cancellation.Token).GetAsyncEnumerator();
        var pendingRead = secondRead.MoveNextAsync();
        await cancellation.CancelAsync();
        var exception = await Record.ExceptionAsync(() => pendingRead.AsTask().WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        Assert.IsAssignableFrom<OperationCanceledException>(exception);
        var outstanding = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context);
        Assert.Equal(["m1"], outstanding.Select(message => message.Id.Value));
    }
}
