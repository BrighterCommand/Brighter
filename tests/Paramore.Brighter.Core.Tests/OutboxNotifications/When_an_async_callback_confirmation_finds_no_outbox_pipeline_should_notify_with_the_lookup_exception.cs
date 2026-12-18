using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

public class AsyncCallbackMissingPipelineNotificationTests
{
    [Fact]
    public async Task When_an_async_callback_confirmation_finds_no_outbox_pipeline_should_notify_with_the_lookup_exception()
    {
        //Arrange
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new AsyncCallbackConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        var raised = await Record.ExceptionAsync(
            () => producer.ConfirmAsync(new PublishConfirmationResult(true, new Id("m1"), orders, null)));
        notifications.Dispose();

        //Assert
        Assert.Null(raised);
        var notification = Assert.Single(await subscriber.ReceivedWhenClosedAsync());
        Assert.Equal(new Id("m1"), notification.MessageId);
        Assert.Equal(orders, notification.Topic);
        Assert.Equal(OutboxNotificationKind.MarkDispatchedFailed, notification.Kind);
        Assert.IsType<KeyNotFoundException>(notification.Exception);
        Assert.Equal(timeProvider.GetUtcNow(), notification.OccurredAt);
    }
}
