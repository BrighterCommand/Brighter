using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.ServiceActivator;
using Paramore.Brighter.Testing;
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Proactor
{
    public class MessagePumpCommandDontAckActionTestsAsync
    {
        private const string ChannelName = "MyChannel";
        private readonly RoutingKey _routingKey = new("MyTopic");
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();
        private readonly IAmAMessagePump _messagePump;
        private readonly SpyDontAckCommandProcessor _commandProcessor;
        private readonly ChannelAsync _channel;

        public MessagePumpCommandDontAckActionTestsAsync()
        {
            _commandProcessor = new SpyDontAckCommandProcessor();
            _channel = new ChannelAsync(
                new(ChannelName),
                _routingKey,
                new InMemoryMessageConsumer(_routingKey, _bus, _timeProvider, ackTimeout: TimeSpan.FromMilliseconds(1000), loggerFactory: Initializer.TestLoggerFactory)
            );

            var messageMapperRegistry = new MessageMapperRegistry(
                null,
                new SimpleMessageMapperFactoryAsync(_ => new MyCommandMessageMapperAsync()));
            messageMapperRegistry.RegisterAsync<MyCommand, MyCommandMessageMapperAsync>();

            _messagePump = new ServiceActivator.Proactor(
                _commandProcessor,
                (message) => typeof(MyCommand),
                messageMapperRegistry,
                new EmptyMessageTransformerFactoryAsync(),
                new InMemoryRequestContextFactory(),
                _channel, loggerFactory: Initializer.TestLoggerFactory)
            {
                Channel = _channel,
                TimeOut = TimeSpan.FromMilliseconds(5000), EmptyChannelDelay = TimeSpan.FromMilliseconds(10),
                RequeueCount = -1,
                UnacceptableMessageLimit = 0,
                DontAckDelay = TimeSpan.Zero
            };

            // Arrange: enqueue the message to the BUS (not the channel's internal queue)
            // so that InMemoryMessageConsumer.Receive locks it in _lockedMessages.
            // DontAckAction is translated to Nack for this channel, which unlocks and re-enqueues immediately.
            var message = new Message(
                new MessageHeader(Guid.NewGuid().ToString(), _routingKey, MessageType.MT_COMMAND),
                new MessageBody(JsonSerializer.Serialize(new MyCommand(), JsonSerialisationOptions.Options))
            );
            _bus.Enqueue(message);
        }

        [Fact]
        public async Task When_A_Handler_Throws_DontAck_Action_Should_Not_Acknowledge_Async()
        {
            // Act: run the pump in the background
            var task = Task.Factory.StartNew(() => _messagePump.Run(), TaskCreationOptions.LongRunning);

            // Wait for the handler to be invoked (first delivery)
            Assert.True(_commandProcessor.WaitForHandle(), "Handler was not invoked within timeout");
            Assert.True(_commandProcessor.SendCount >= 1,
                $"Expected at least 1 send, but got {_commandProcessor.SendCount}");

            // For InMemoryMessageConsumer, DontAckAction is translated to Nack. Nack removes the lock and
            // re-enqueues the message immediately; the fake ack timeout is not part of this redelivery path.

            // Wait for the handler to be invoked again (re-delivery of unacknowledged message)
            Assert.True(_commandProcessor.WaitForHandle(), "Re-delivery did not occur - message may have been acknowledged");

            // Assert: handler was called at least twice (original delivery + re-delivery)
            // This proves the message was NOT acknowledged by the DontAckAction handler
            Assert.True(_commandProcessor.SendCount >= 2,
                $"Expected at least 2 sends (original + re-delivery), but got {_commandProcessor.SendCount}");

            // Clean up: send quit so pump can exit
            _channel.Enqueue(MessageFactory.CreateQuitMessage(_routingKey));

            // Let the pump finish
            await Task.WhenAll(task);
        }
    }
}
