using System;
using System.Collections.Generic;
using System.Threading.Tasks;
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
public class ThrowingConfirmationFailedLoggerSyncNotificationTests
{
    private const string MediatorCategory = "Paramore.Brighter.CommandProcessor";
    private readonly CapturingLoggerProvider _logs;

    public ThrowingConfirmationFailedLoggerSyncNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Fact]
    public async Task When_the_logger_throws_after_a_sync_confirmation_fails_should_still_notify()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        var loggerFailure = new InvalidOperationException("logger unavailable");
        _logs.ThrowOnce(entry => entry.Message == "Publish confirmation failed for message Id:sync-failed-confirmation on topic orders", loggerFailure);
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
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        var exception = Record.Exception(
            () => producer.Confirm(new PublishConfirmationResult(false, new Id("sync-failed-confirmation"), orders, null)));
        notifications.Dispose();

        //Assert
        Assert.Null(exception);
        Assert.Contains(_logs.Entries, entry =>
            entry.Message == "Error handling publish confirmation for message Id:sync-failed-confirmation on topic orders; message left un-dispatched for Sweeper retry"
            && entry.Exception is AggregateException loggingError
            && loggingError.InnerExceptions is [var only] && only == loggerFailure);
        var notification = Assert.Single(await subscriber.ReceivedWhenClosedAsync());
        Assert.Equal(
            new OutboxNotification(new Id("sync-failed-confirmation"), orders, OutboxNotificationKind.ConfirmationFailed, null, timeProvider.GetUtcNow()),
            notification);
    }
}
