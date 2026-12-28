using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Testing;
using Paramore.Brighter.ServiceActivator;


namespace Paramore.Brighter.Core.Tests.MessageDispatch.Reactor
{
    public class DispatcherRestartConnectionTests
    {
        private const string ChannelName = "fakeChannel";
        private readonly DrainSignal _drain = new();
        private readonly Dispatcher _dispatcher;
        private readonly Publication _publication;
        private readonly RoutingKey _routingKey = new("fakekey");
        private readonly ChannelName _channelName = new(ChannelName);
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();

        public DispatcherRestartConnectionTests()
        {
            IAmACommandProcessor commandProcessor = new SpyCommandProcessor();

            var messageMapperRegistry = new MessageMapperRegistry(
                new SimpleMessageMapperFactory((_) => new MyEventMessageMapper()),
                null);
            messageMapperRegistry.Register<MyEvent, MyEventMessageMapper>();

            Subscription subscription = new Subscription<MyEvent>(
                new SubscriptionName("test"),
                noOfPerformers: 1,
                timeOut: TimeSpan.FromMilliseconds(100),
                emptyChannelDelay: TimeSpan.FromMilliseconds(10),
                channelFactory: _drain.ChannelFactory(_bus, _timeProvider),
                channelName: _channelName,
                messagePumpType: MessagePumpType.Reactor,
                routingKey: _routingKey
            );
            
            Subscription newSubscription = new Subscription<MyEvent>(
                new SubscriptionName("newTest"), 
                noOfPerformers: 1, timeOut: TimeSpan.FromMilliseconds(100),
                emptyChannelDelay: TimeSpan.FromMilliseconds(10),
                channelFactory: _drain.ChannelFactory(_bus, _timeProvider), 
                channelName: _channelName, 
                messagePumpType: MessagePumpType.Reactor,
                routingKey: _routingKey
            );
            
            _publication = new Publication{Topic = subscription.RoutingKey};
            
            _dispatcher = new Dispatcher(
                commandProcessor, 
                new List<Subscription> { subscription, newSubscription }, 
                messageMapperRegistry)
            ;

        }

        [Before(HookType.Test)]
        public async Task Setup()
        {
            var @event = new MyEvent();
            var message = new MyEventMessageMapper().MapToMessage(@event, _publication );
           
            _bus.Enqueue(message);

            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_AWAITING);
            
            _dispatcher.Receive();
            await _drain.WhenDrainedAsync(_routingKey);
            _dispatcher.Shut(new SubscriptionName("test"));
            _dispatcher.Shut(new SubscriptionName("newTest"));
            SpinWait.SpinUntil(() => _dispatcher.State == DispatcherState.DS_STOPPED, TimeSpan.FromSeconds(5));
            
            await Assert.That(_dispatcher.Consumers).IsEmpty();
            
        }

        [Test]
        public async Task When_A_Message_Dispatcher_Restarts_A_Connection_After_All_Connections_Have_Stopped()
        {
            _dispatcher.Open(new SubscriptionName("newTest"));
            var @event = new MyEvent();
            var message = new MyEventMessageMapper().MapToMessage(@event, _publication);
            _bus.Enqueue(message);
            await _drain.WhenDrainedAsync(_routingKey);

            _timeProvider.Advance(TimeSpan.FromSeconds(2)); //This will trigger requeue of not acked/rejected messages

            // Poll rather than rely on the fixed delay having been enough: under parallel test load
            // the reopened consumer can need longer than 500ms to consume and ack the message.
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (_bus.Stream(_routingKey).Any() && DateTime.UtcNow < deadline)
            {
                await Task.Delay(100);
                _timeProvider.Advance(TimeSpan.FromSeconds(2));
            }

            await Assert.That(_bus.Stream(_routingKey)).IsEmpty();
            await Assert.That(_dispatcher.State).IsEqualTo(DispatcherState.DS_RUNNING);
            await Assert.That(_dispatcher.Consumers).HasSingleItem();
            await Assert.That(_dispatcher.Subscriptions.Count()).IsEqualTo(2);
        }

        [After(HookType.Test)]
        public async Task Dispose()
        {
            if (_dispatcher?.State == DispatcherState.DS_RUNNING)
                await _dispatcher.End();
        }
    }
}
