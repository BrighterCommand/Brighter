using System;
using System.Collections.Generic;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[Collection(StaleMessageLoggingCollection.Name)]
public class ConfirmationAfterDisposeNotificationTests
{
    private const string MediatorCategory = "Paramore.Brighter.CommandProcessor";
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private static readonly string RegistryCategory = typeof(OutboxNotificationRegistry).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public ConfirmationAfterDisposeNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Fact]
    public void When_a_confirmation_fails_after_dispose_should_count_it_dropped_and_log_nothing()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        _logs.Capture(ChannelCategory);
        _logs.Capture(RegistryCategory);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        var notifications = new OutboxNotificationRegistry(producerRegistry);
        var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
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
        var channel = notifications.LookupBy(orders);
        mediator.Dispose();
        var droppedBefore = channel.DroppedCount;

        //Act
        var exception = Record.Exception(
            () => producer.Confirm(new PublishConfirmationResult(false, new Id("late-confirmation"), orders, null)));

        //Assert
        Assert.Null(exception);
        Assert.Equal(droppedBefore + 1, channel.DroppedCount);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Category == ChannelCategory || entry.Category == RegistryCategory);
        Assert.DoesNotContain(_logs.Entries, entry => entry.Message.StartsWith("Error handling publish confirmation"));
        Assert.Contains(_logs.Entries, entry =>
            entry.Category == MediatorCategory
            && entry.Message == "Publish confirmation failed for message Id:late-confirmation on topic orders");
    }
}
