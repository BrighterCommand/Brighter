using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Testing;
using Paramore.Brighter.ServiceActivator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Reactor
{
    public class MessageDispatcherShutConnectionTests
    {
        private const string Topic = "fakekey";
        private readonly DrainSignal _drain = new();
        private const string ChannelName = "fakeChannel";
        private readonly Dispatcher _dispatcher;
        private readonly Subscription _subscription;
        private readonly RoutingKey _routingKey = new(Topic);
        private readonly FakeTimeProvider _timeProvider = new();
        public MessageDispatcherShutConnectionTests()
        {
            InternalBus bus = new();
            IAmACommandProcessor commandProcessor = new SpyCommandProcessor();
            var messageMapperRegistry = new MessageMapperRegistry(new SimpleMessageMapperFactory((_) => new MyEventMessageMapper()), null);
            messageMapperRegistry.Register<MyEvent, MyEventMessageMapper>();

            _subscription = new Subscription<MyEvent>(
                new SubscriptionName("test"), 
                noOfPerformers: 3, 
                timeOut: TimeSpan.FromMilliseconds(1000),
                emptyChannelDelay: TimeSpan.FromMilliseconds(10),
                channelFactory: _drain.ChannelFactory(bus, _timeProvider), 
                channelName: new ChannelName(ChannelName), 
                messagePumpType: MessagePumpType.Reactor,
                routingKey: _routingKey
            );
            _dispatcher = new Dispatcher(commandProcessor, new List<Subscription> { _subscription }, messageMapperRegistry);
            var @event = new MyEvent();
            var message = new MyEventMessageMapper().MapToMessage(@event, new Publication { Topic = _subscription.RoutingKey });
            for (var i = 0; i < 6; i++)
                bus.Enqueue(message);
        }

        [Before(HookType.Test)]
        public async Task Setup()
        {
            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_AWAITING);
            _dispatcher.Receive();
        }

        [Test]
        public async Task When_A_Message_Dispatcher_Shuts_A_Connection()
        {
            await _drain.WhenDrainedAsync(_routingKey);
            _dispatcher.Shut(_subscription);
            await _dispatcher.End();
            await Assert.That((_dispatcher.Consumers).Any(consumer => consumer.Name == _subscription.Name && consumer.State == ConsumerState.Open)).IsFalse();
            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_STOPPED);
            await Assert.That(_dispatcher.Consumers).IsEmpty();
        }

        [After(HookType.Test)]
        public async Task Dispose()
        {
            if (_dispatcher?.State == DispatcherState.DS_RUNNING)
                await _dispatcher.End();
        }
    }
}
