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
public class BatchIdsFaultLoggingNotificationTests
{
    private const string Body = "{\"card\":\"4111-1111-1111-1111\"}";
    private static readonly string MediatorCategory = typeof(CommandProcessor).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public BatchIdsFaultLoggingNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_a_batch_throws_while_its_ids_are_read_should_log_only_the_exception_type_and_return()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(MediatorCategory);
        var timeProvider = new FakeTimeProvider(new DateTimeOffset(2026, 12, 4, 12, 0, 30, TimeSpan.Zero));
        var orders = new RoutingKey("orders");
        var idsFailure = new InvalidOperationException($"batch content unreadable: {Body}");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            {
                orders,
                new NonConfirmingBulkProducerAsync(
                    orders,
                    new TimeoutException("broker timed out"),
                    messages => new ThrowingIdsBatch(messages, orders, idsFailure))
            }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry);
        var breaker = new CountingOutboxCircuitBreaker();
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
            outboxCircuitBreaker: breaker,
            notifications: notifications);
        var context = new RequestContext();
        await outbox.AddAsync(
            new Message(
                new MessageHeader(new Id("b1"), orders, MessageType.MT_COMMAND, timeStamp: timeProvider.GetUtcNow()),
                new MessageBody(Body)),
            context);
        timeProvider.Advance(TimeSpan.FromSeconds(1));

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(
            () => mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context));

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(breaker.Calls).Contains("TripTopic(orders)");
        var fault = await Assert.That(_logs.Entries.Where(entry => entry.Category == MediatorCategory
                     && entry.Message.Contains("failed to raise notifications for a batch"))).HasSingleItem();
        await Assert.That(fault.Message).IsEqualTo("Outbox notification channel for topic 'orders' and type '' failed to raise notifications for a batch: System.InvalidOperationException");
        await Assert.That(fault.Exception).IsNull();
        await Assert.That(fault.Message).DoesNotContain(Body);
    }
}
