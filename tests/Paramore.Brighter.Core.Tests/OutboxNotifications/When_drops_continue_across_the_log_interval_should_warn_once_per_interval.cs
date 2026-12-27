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
public class DropWarningIntervalNotificationTests
{
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public DropWarningIntervalNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_drops_continue_across_the_log_interval_should_warn_once_per_interval()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ChannelCategory);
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
        foreach (var id in new[] { "n1", "n2", "n3", "n4", "n5" })
        {
            await ClearFailingMessageAsync(mediator, id, orders, timeProvider);
        }
        timeProvider.Advance(TimeSpan.FromSeconds(59));
        await ClearFailingMessageAsync(mediator, "n6", orders, timeProvider);
        timeProvider.Advance(TimeSpan.FromSeconds(1));
        await ClearFailingMessageAsync(mediator, "n7", orders, timeProvider);

        //Assert
        var warnings = _logs.Entries
            .Where(entry => entry.Category == ChannelCategory && entry.LogLevel == LogLevel.Warning)
            .Select(entry => entry.Message);
        await Assert.That(warnings).IsEquivalentTo([
                "Outbox notification channel for topic 'orders' and type '' is full; notifications dropped so far: 1",
                "Outbox notification channel for topic 'orders' and type '' is full; notifications dropped so far: 6"
            ], CollectionOrdering.Matching);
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
