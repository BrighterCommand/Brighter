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
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class ThrowingSendLoggerNotificationTests
{
    private const string MediatorCategory = "Paramore.Brighter.CommandProcessor";
    private readonly CapturingLoggerProvider _logs;

    public ThrowingSendLoggerNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_the_logger_throws_inside_the_send_helpers_catch_should_propagate_and_raise_nothing()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        var loggerFailure = new InvalidOperationException("logger unavailable");
        _logs.ThrowOnce(entry => entry.Message == "Exception whilst trying to publish message", loggerFailure);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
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
            timeProvider: timeProvider,
            notifications: notifications);
        var context = new RequestContext();
        var m1 = new Message(
            new MessageHeader(new Id("m1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
            new MessageBody("{}"));
        await outbox.AddAsync(m1, context);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutboxAsync([m1.Id], context));
        notifications.Dispose();

        //Assert
        var loggingError = await Assert.That(exception).IsTypeOf<AggregateException>();
        await Assert.That(await Assert.That(loggingError.InnerExceptions).HasSingleItem()).IsSameReferenceAs(loggerFailure);
        await Assert.That(await subscriber.ReceivedWhenClosedAsync()).IsEmpty();
    }
}
