using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Confirmation.TestDoubles;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class TripTopicAfterSyncConfirmationNotificationTests
{
    private const string MediatorCategory = "Paramore.Brighter.CommandProcessor";
    private readonly CapturingLoggerProvider _logs;

    public TripTopicAfterSyncConfirmationNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_trip_topic_throws_after_a_sync_confirmation_fails_should_notify_once()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new SyncConfirmingProducer(orders, new InvalidOperationException("not sent in this test"));
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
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
            outboxCircuitBreaker: new ThrowingOutboxCircuitBreaker(),
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        var exception = TestExceptionRecorder.Capture(
            () => producer.Confirm(new PublishConfirmationResult(false, new Id("m1"), orders, null)));
        notifications.Dispose();

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(_logs.Entries).Contains(entry =>
            entry.Message == "Error handling publish confirmation for message Id:m1 on topic orders; message left un-dispatched for Sweeper retry"
            && entry.Exception is InvalidOperationException { Message: "Circuit breaker failure injected by the test" });
        var notification = await Assert.That(await subscriber.ReceivedWhenClosedAsync()).HasSingleItem();
        await Assert.That(notification).IsEqualTo(new OutboxNotification(new Id("m1"), orders, OutboxNotificationKind.ConfirmationFailed, null, timeProvider.GetUtcNow()));
    }
}
