using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Testing;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.ServiceActivator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Proactor
{
    public class MessagePumpCommandRequeueCountThresholdTestsAsync
    {
        private const string Channel = "MyChannel";
        private readonly DrainSignal _drain = new();
        private readonly RoutingKey _routingKey = new("MyTopic");
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();
        private readonly IAmAMessagePump _messagePump;
        private readonly ChannelAsync _channel;
        private readonly SpyRequeueCommandProcessor _commandProcessor;
        public MessagePumpCommandRequeueCountThresholdTestsAsync()
        {
            _commandProcessor = new SpyRequeueCommandProcessor();
            _channel = new ChannelAsync(new(Channel) ,_routingKey, _drain.Observe(new InMemoryMessageConsumer(_routingKey, _bus, _timeProvider, ackTimeout: TimeSpan.FromMilliseconds(1000))));
            
            var messageMapperRegistry = new MessageMapperRegistry(
                null,
                new SimpleMessageMapperFactoryAsync(_ => new MyCommandMessageMapperAsync()));
            messageMapperRegistry.RegisterAsync<MyCommand, MyCommandMessageMapperAsync>();
            
             _messagePump = new ServiceActivator.Proactor(_commandProcessor, (message) => typeof(MyCommand), 
                     messageMapperRegistry, new EmptyMessageTransformerFactoryAsync(), new InMemoryRequestContextFactory(), _channel) 
                { Channel = _channel, TimeOut = TimeSpan.FromMilliseconds(5000), EmptyChannelDelay = TimeSpan.FromMilliseconds(10), RequeueCount = 3 };

             var message1 = new Message(new MessageHeader(Guid.NewGuid().ToString(), _routingKey, MessageType.MT_COMMAND), 
                new MessageBody(JsonSerializer.Serialize((MyCommand)new(), JsonSerialisationOptions.Options))
            );
            var message2 = new Message(new MessageHeader(Guid.NewGuid().ToString(), _routingKey, MessageType.MT_COMMAND), 
                new MessageBody(JsonSerializer.Serialize((MyCommand)new(), JsonSerialisationOptions.Options))
            );
            _bus.Enqueue(message1);
            _bus.Enqueue(message2);
        }

        [Test]
        public async Task When_A_Requeue_Count_Threshold_For_Commands_Has_Been_Reached()
        {
            var task = Task.Factory.StartNew(() => _messagePump.Run(), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await _drain.WhenDrainedAsync(_routingKey, task);
            
            _timeProvider.Advance(TimeSpan.FromSeconds(2)); //This will trigger requeue of not acked/rejected messages
            var quitMessage = MessageFactory.CreateQuitMessage(new RoutingKey("MyTopic"));
            _channel.Enqueue(quitMessage);
            await Task.WhenAll(task);
            await Assert.That(_commandProcessor.Commands[0]).IsEqualTo(CommandType.SendAsync);
            await Assert.That(_commandProcessor.SendCount).IsEqualTo(6);
            await Assert.That(_bus.Stream(_routingKey)).IsEmpty();
        //TODO: How can we observe that the channel has been closed? Observability?
        }
    }
}
