#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages;
using Paramore.Brighter.Core.Tests.Observability.StaleMessages.TestDoubles;
using Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;
using Paramore.Brighter.Extensions;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications;

[NotInParallel]
[ClassDataSource<StaleMessageLoggingFixture>(Shared = SharedType.PerTestSession)]
public class ThrowingDropWarningNotificationTests
{
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public ThrowingDropWarningNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_the_drop_warning_logger_throws_should_return_from_each_clear_and_keep_accepting_notifications()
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
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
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
        var failures = new List<Exception?>();
        foreach (var id in new[] { "n1", "n2", "n3" })
        {
            failures.Add(await TestExceptionRecorder.CaptureAsync(() => ClearFailingMessageAsync(mediator, id, orders, timeProvider)));
        }
        notifications.Dispose();

        //Assert
        foreach (var item in failures)
        {
            await Assert.That(item).IsNull();
        }
        var received = new List<OutboxNotification>();
        await using var stream = notifications.LookupBy(orders).ReadAllAsync().GetAsyncEnumerator();
        while (await stream.MoveNextAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5)))
        {
            received.Add(stream.Current);
        }
        await Assert.That(received.Select(n => n.MessageId.Value)).IsEquivalentTo(["n3"], CollectionOrdering.Matching);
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
                new MessageBody("{}")),
            context);
        await mediator.ClearOutboxAsync([new Id(id)], context);
    }
}
