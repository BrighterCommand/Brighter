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
public class RejectedMediatorClockNotificationTests
{
    private static readonly string ChannelCategory = typeof(OutboxNotificationChannel).FullName!;
    private readonly CapturingLoggerProvider _logs;

    public RejectedMediatorClockNotificationTests(StaleMessageLoggingFixture fixture)
    {
        _logs = fixture.Logs;
    }

    [Test]
    public async Task When_a_second_mediator_with_another_clock_is_rejected_should_keep_warning_on_the_first_clock()
    {
        //Arrange
        _logs.Reset();
        _logs.Capture(ChannelCategory);
        var start = new DateTimeOffset(2026, 12, 4, 12, 0, 30, TimeSpan.Zero);
        var firstClock = new FakeTimeProvider(start);
        var secondClock = new FakeTimeProvider(start);
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { orders, new ScriptedThrowingProducerAsync(orders, new InvalidOperationException("broker unavailable")) }
        });
        using var notifications = new OutboxNotificationRegistry(producerRegistry, new OutboxNotificationOptions { Capacity = 1 });
        using var first = MediatorOver(producerRegistry, notifications, firstClock);
        await ClearFailingMessageAsync(first, "n1", orders, firstClock);
        await ClearFailingMessageAsync(first, "n2", orders, firstClock);

        //Act
        await Assert.That(() => MediatorOver(producerRegistry, notifications, secondClock)).ThrowsExactly<ConfigurationException>();
        secondClock.Advance(TimeSpan.FromSeconds(60));
        await ClearFailingMessageAsync(first, "n3", orders, firstClock);
        firstClock.Advance(TimeSpan.FromSeconds(60));
        await ClearFailingMessageAsync(first, "n4", orders, firstClock);

        //Assert
        var warnings = _logs.Entries
            .Where(entry => entry.Category == ChannelCategory && entry.LogLevel == LogLevel.Warning)
            .Select(entry => entry.Message);
        await Assert.That(warnings).IsEquivalentTo([
                "Outbox notification channel for topic 'orders' and type '' is full; notifications dropped so far: 1",
                "Outbox notification channel for topic 'orders' and type '' is full; notifications dropped so far: 3"
            ], CollectionOrdering.Matching);
    }

    private static OutboxProducerMediator<Message, CommittableTransaction> MediatorOver(
        IAmAProducerRegistry producerRegistry, OutboxNotificationRegistry notifications, TimeProvider clock)
        => new(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => null!), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer: null,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox: new InMemoryOutbox(clock),
            timeProvider: clock,
            notifications: notifications);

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
