using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Logging;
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
public class RaiseFaultLoggingNotificationTests
{
    private const string Body = "{\"card\":\"4111-1111-1111-1111\"}";
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public RaiseFaultLoggingNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_raising_a_notification_faults_should_log_only_the_exception_type()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ChannelCategory);
        _logs.ThrowOnce(
            entry => entry.Category == ChannelCategory && entry.LogLevel == LogLevel.Warning,
            new InvalidOperationException("logger unavailable"));
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 30, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException($"broker rejected {Body}")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
        using var mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(timeProvider),
            timeProvider: timeProvider,
            notifications: notifications);

        //Act
        await ClearFailingMessageAsync(mediator, "n1", orders, timeProvider);
        await ClearFailingMessageAsync(mediator, "n2", orders, timeProvider);

        //Assert
        var fault = await Assert.That(_logs.Entries.Where(entry => entry.Category == ChannelCategory)).HasSingleItem();
        await Assert.That(fault.Message).IsEqualTo("Outbox notification channel for topic 'orders' and type '' caught a fault while raising a notification: System.AggregateException");
        await Assert.That(fault.Exception).IsNull();
        await Assert.That(fault.Message).DoesNotContain(Body);
    }

    private static async Task ClearFailingMessageAsync(
        OutboxProducerMediator<Message, CommittableTransaction> mediator,
        string id,
        RoutingKey topic,
        TimeProvider timeProvider)
    {
        var context = new RequestContext();
        await mediator.AddToOutboxAsync(
            new Message(
                new MessageHeader(new Id(id), topic, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody(Body)),
            context);
        await mediator.ClearOutboxAsync([new Id(id)], context);
    }
}
