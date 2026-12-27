using System;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.Reactor;

[NotInParallel("RMQ")]
[Category("RMQ")]
public class RmqBrokerNotPreCreatedTests : IDisposable
{
    private Message _message;
    private RmqMessageProducer _messageProducer;

    public RmqBrokerNotPreCreatedTests()
    {
        _message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), new RoutingKey(Guid.NewGuid().ToString()),
                MessageType.MT_COMMAND),
            new MessageBody("test content"));

        var rmqConnection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange(Guid.NewGuid().ToString())
        };

        _messageProducer = new RmqMessageProducer(rmqConnection, new RmqPublication{MakeChannels = OnMissingChannel.Validate});

    }

    [Test]
    public async Task When_posting_a_message_but_no_broker_created()
    {
        await Assert.That(() => _messageProducer.Send(_message)).ThrowsExactly<ChannelFailureException>();
    }

    public void Dispose()
    {
        _messageProducer.Dispose();
    }
}
