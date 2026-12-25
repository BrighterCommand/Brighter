using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[Collection(StaleMessageLoggingCollection.Name)]
public class ThrowingConfirmationCatchLoggerAsyncNotificationTests
{
    private const string MediatorCategory = "Paramore.Brighter.CommandProcessor";
    private readonly CapturingLoggerProvider _logs;

    public ThrowingConfirmationCatchLoggerAsyncNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Fact]
    public async Task When_the_logger_throws_in_an_async_confirmation_catch_should_still_notify()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        var loggerFailure = new InvalidOperationException("logger unavailable");
        _logs.ThrowOnce(entry => entry.Message == "Error handling publish confirmation for message Id:async-unmarked-confirmation on topic orders; message left un-dispatched for Sweeper retry", loggerFailure);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producer = new AsyncCallbackConfirmingProducer(orders);
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, producer }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var subscriber = new RecordingSubscriber(notifications.LookupBy(orders));
        var outbox = new InMemoryOutbox(timeProvider);
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: outbox,
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        var exception = await Record.ExceptionAsync(
            () => producer.ConfirmAsync(new PublishConfirmationResult(true, new Id("async-unmarked-confirmation"), orders, null)));
        notifications.Dispose();

        //Assert
        var loggingError = Assert.IsType<AggregateException>(exception);
        Assert.Same(loggerFailure, Assert.Single(loggingError.InnerExceptions));
        var notification = Assert.Single(await subscriber.ReceivedWhenClosedAsync());
        Assert.Equal(new Id("async-unmarked-confirmation"), notification.MessageId);
        Assert.Equal(OutboxNotificationKind.MarkDispatchedFailed, notification.Kind);
        Assert.IsType<KeyNotFoundException>(notification.Exception);
    }
}
