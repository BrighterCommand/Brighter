using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class CompetingReadersNotificationTests
{
    [Fact]
    public async Task When_two_readers_read_one_channel_should_deliver_each_notification_to_one_of_them()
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
        var ids = new[] { new Id("m1"), new Id("m2"), new Id("m3") };
        foreach (var id in ids)
        {
            await mediator.AddToOutboxAsync(
                new Message(
                    new MessageHeader(id, orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                    new MessageBody("{}")),
                context);
        }
        var channel = notifications.LookupBy(orders);
        var firstReader = ReadToEndAsync(channel);
        var secondReader = ReadToEndAsync(channel);
        var bothReadersWaiting = !firstReader.IsCompleted && !secondReader.IsCompleted;

        //Act
        await mediator.ClearOutboxAsync(ids, context);
        notifications.Dispose();
        var readFault = await Record.ExceptionAsync(() => Task.WhenAll(firstReader, secondReader).WaitAsync(TimeSpan.FromSeconds(5)));

        //Assert
        Assert.Null(readFault);
        Assert.True(bothReadersWaiting);
        var received = (await firstReader).Concat(await secondReader).Order();
        Assert.Equal(["m1", "m2", "m3"], received);
    }

    private static async Task<List<string>> ReadToEndAsync(IAmAnOutboxNotificationChannel channel)
    {
        var received = new List<string>();
        var stream = channel.ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current.MessageId.Value);
        }
        return received;
    }
}
