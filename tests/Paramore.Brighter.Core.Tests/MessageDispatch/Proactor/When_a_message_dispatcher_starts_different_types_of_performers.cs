using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Testing;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.ServiceActivator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Proactor
{
    public class MessageDispatcherMultipleConnectionTestsAsync
    {
        private readonly Dispatcher _dispatcher;
        private readonly DrainSignal _drain = new();
        private int _numberOfConsumers;
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();
        private readonly RoutingKey _commandRoutingKey = new("myCommand");
        private readonly RoutingKey _eventRoutingKey = new("myEvent");
        public MessageDispatcherMultipleConnectionTestsAsync()
        {
            var commandProcessor = new SpyCommandProcessor();
            var container = new ServiceCollection();
            container.AddTransient<MyEventMessageMapperAsync>();
            container.AddTransient<MyCommandMessageMapperAsync>();
            var messageMapperRegistry = new MessageMapperRegistry(null, new ServiceProviderMapperFactoryAsync(container.BuildServiceProvider()));
            messageMapperRegistry.RegisterAsync<MyEvent, MyEventMessageMapperAsync>();
            messageMapperRegistry.RegisterAsync<MyCommand, MyCommandMessageMapperAsync>();

            var myEventConnection = new Subscription<MyEvent>(
                new SubscriptionName("test"), 
                noOfPerformers: 1, 
                timeOut: TimeSpan.FromMilliseconds(1000),
                emptyChannelDelay: TimeSpan.FromMilliseconds(10),
                channelFactory: _drain.ChannelFactory(_bus, _timeProvider), 
                messagePumpType: MessagePumpType.Proactor,
                channelName: new ChannelName("fakeEventChannel"), 
                routingKey: _eventRoutingKey
            );
            var myCommandConnection = new Subscription<MyCommand>(
                new SubscriptionName("anothertest"), 
                noOfPerformers: 1, 
                timeOut: TimeSpan.FromMilliseconds(1000),
                emptyChannelDelay: TimeSpan.FromMilliseconds(10),
                channelFactory: _drain.ChannelFactory(_bus, _timeProvider), 
                channelName: new ChannelName("fakeCommandChannel"), 
                messagePumpType: MessagePumpType.Proactor, 
                routingKey: _commandRoutingKey
                );
            _dispatcher = new Dispatcher(commandProcessor, new List<Subscription> { myEventConnection, myCommandConnection }, messageMapperRegistryAsync: messageMapperRegistry);
        }

        [Before(HookType.Test)]
        public async Task Setup()
        {
            var @event = new MyEvent();
            var eventMessage = await new MyEventMessageMapperAsync().MapToMessageAsync(@event, new Publication { Topic = _eventRoutingKey });
            _bus.Enqueue(eventMessage);
            var command = new MyCommand();
            var commandMessage = await new MyCommandMessageMapperAsync().MapToMessageAsync(command, new Publication { Topic = _commandRoutingKey });
            _bus.Enqueue(commandMessage);
            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_AWAITING);
            _dispatcher.Receive();
        }

        [Test]
        public async Task When_A_Message_Dispatcher_Starts_Different_Types_Of_Performers()
        {
            await _drain.WhenDrainedAsync(_commandRoutingKey);
            await _drain.WhenDrainedAsync(_eventRoutingKey);
            
            _numberOfConsumers = _dispatcher.Consumers.Count();
            _timeProvider.Advance(TimeSpan.FromSeconds(2)); //This will trigger requeue of not acked/rejected messages
            await _dispatcher.End();
            await Assert.That(_bus.Stream(_eventRoutingKey)).IsEmpty();
            await Assert.That(_bus.Stream(_commandRoutingKey)).IsEmpty();
            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_STOPPED);
            await Assert.That(_dispatcher.Consumers).IsEmpty();
            await Assert.That(_numberOfConsumers).IsEqualTo(2);
        }

        [After(HookType.Test)]
        public async Task Dispose()
        {
            if (_dispatcher?.State == DispatcherState.DS_RUNNING)
                await _dispatcher.End();
        }
    }
}
