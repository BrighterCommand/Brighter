using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class UnadvancedClockNotificationTests
{
    [Test]
    public async Task When_a_clear_fails_with_a_subscriber_waiting_should_deliver_without_the_clock_advancing()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        var pipelinesWithoutRetry = new ResiliencePipelineRegistry<string>();
        pipelinesWithoutRetry.TryAddBuilder(CommandProcessor.OutboxProducer, (_, _) => { });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            pipelinesWithoutRetry,
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        var m1 = new Id("m1");
        await mediator.AddToOutboxAsync(
            new Message(
                new MessageHeader(m1, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody("{}")),
            context);
        var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        var waitingRead = stream.MoveNextAsync().AsTask();

        //Act
        var clear = Task.Run(() => mediator.ClearOutboxAsync([m1], context));
        var timeout = await TestExceptionRecorder.CaptureAsync(() => Task.WhenAll(clear, waitingRead).WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        await Assert.That(timeout).IsNull();
        await Assert.That(await waitingRead).IsTrue();
        await Assert.That(stream.Current.MessageId).IsEqualTo(m1);
    }
}
