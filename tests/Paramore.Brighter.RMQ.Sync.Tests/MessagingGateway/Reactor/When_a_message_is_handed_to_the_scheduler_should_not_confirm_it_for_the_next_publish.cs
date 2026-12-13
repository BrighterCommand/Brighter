using System;
using System.Collections.Generic;
using System.Linq;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using Paramore.Brighter.RMQ.Sync.Tests.TestDoubles;
using System.Threading.Tasks;
namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.Reactor;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class RmqScheduledMessageConfirmationTests : IDisposable
{
    private readonly RoutingKey _routingKey = new(Guid.NewGuid().ToString());
    private readonly SpyMessageSchedulerSync _scheduler = new();
    private readonly CoalescingConfirmsRmqProducer _messageProducer;

    public RmqScheduledMessageConfirmationTests()
    {
        var rmqConnection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };

        _messageProducer = new CoalescingConfirmsRmqProducer(rmqConnection) { Scheduler = _scheduler };

        new QueueFactory(rmqConnection, new ChannelName(Guid.NewGuid().ToString()), new RoutingKeys(_routingKey))
            .Create(TimeSpan.FromMilliseconds(1000));
    }

    [Test]
    public async Task When_a_message_is_handed_to_the_scheduler_should_not_confirm_it_for_the_next_publish()
    {
        //Arrange
        var confirmations = new List<PublishConfirmationResult>();
        _messageProducer.OnMessagePublished += confirmations.Add;

        var scheduled = NewMessage();
        _messageProducer.SendWithDelay(scheduled, TimeSpan.FromSeconds(5));
        await Assert.That(_scheduler.Scheduled.Select(m => m.Id)).IsEquivalentTo([scheduled.Id], TUnit.Assertions.Enums.CollectionOrdering.Matching);

        var published = NewMessage();
        _messageProducer.Send(published);

        //Act
        _messageProducer.Confirms.RaiseAck(deliveryTag: 1, multiple: false);

        //Assert
        await Assert.That(confirmations.Select(c => c.MessageId)).IsEquivalentTo([published.Id], TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    private Message NewMessage() => new(
        new MessageHeader(Id.Random(), _routingKey, MessageType.MT_COMMAND),
        new MessageBody("confirm me"));

    public void Dispose() => _messageProducer.Dispose();
}
