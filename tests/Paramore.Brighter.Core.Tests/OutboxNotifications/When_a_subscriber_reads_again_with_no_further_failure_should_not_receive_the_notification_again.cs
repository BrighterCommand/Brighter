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
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class ConsumedNotificationTests
{
    [Test]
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
            DefaultResiliencePipelines.SkippingRetryDelays(),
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
            await Assert.That(await firstRead.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5))).IsTrue();
            await Assert.That(firstRead.Current.MessageId.Value).IsEqualTo("m1");
        }

        //Act
        using var cancellation = new CancellationTokenSource();
        await using var secondRead = channel.ReadAllAsync(cancellation.Token).GetAsyncEnumerator();
        var pendingRead = secondRead.MoveNextAsync();
        await cancellation.CancelAsync();
        var exception = await TestExceptionRecorder.CaptureAsync(() => pendingRead.AsTask().WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        await Assert.That(exception).IsAssignableTo<OperationCanceledException>();
        var outstanding = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, context);
        await Assert.That(outstanding.Select(message => message.Id.Value)).IsEquivalentTo(["m1"], CollectionOrdering.Matching);
    }
}
