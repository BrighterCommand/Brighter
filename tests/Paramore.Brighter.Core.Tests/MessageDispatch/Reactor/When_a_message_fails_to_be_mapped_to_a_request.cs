using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.ServiceActivator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch.Reactor
{
    public class MessagePumpFailingMessageTranslationTests
    {
        private const string ChannelName = "myChannel";
        private readonly RoutingKey _routingKey = new($"MyTopic-{Guid.NewGuid():N}");
        private readonly RoutingKey _invalidMessageKey = new("MyInvalidMessageTopic");
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();
        private readonly IAmAMessagePump _messagePump;
        private readonly Channel _channel;
        private readonly List<Activity> _exportedActivities;
        private readonly TracerProvider _traceProvider;
        private readonly string _messageId;

        public MessagePumpFailingMessageTranslationTests()
        {
            _exportedActivities = new List<Activity>();
            _traceProvider = Sdk.CreateTracerProviderBuilder()
                .AddSource("Paramore.Brighter")
                .AddInMemoryExporter(_exportedActivities)
                .Build();

            var tracer = new BrighterTracer(_timeProvider);
            var instrumentationOptions = InstrumentationOptions.All;

            _channel = new Channel(
                new(ChannelName), _routingKey,
                new InMemoryMessageConsumer(_routingKey, _bus, _timeProvider,
                    invalidMessageTopic: _invalidMessageKey,
                    ackTimeout: TimeSpan.FromMilliseconds(1000))
            );

            var messageMapperRegistry = new MessageMapperRegistry(
                new SimpleMessageMapperFactory(_ => new FailingEventMessageMapper()),
                null);
            messageMapperRegistry.Register<MyFailingMapperEvent, FailingEventMessageMapper>();
            var messageTransformerFactory = new SimpleMessageTransformerFactory(_ => throw new NotImplementedException());

            _messagePump = new ServiceActivator.Reactor(
                new SpyRequeueCommandProcessor(),
                (message) => typeof(MyFailingMapperEvent),
                messageMapperRegistry,
                messageTransformerFactory,
                new InMemoryRequestContextFactory(),
                _channel,
                tracer,
                instrumentationOptions)
            {
                Channel = _channel,
                TimeOut = TimeSpan.FromMilliseconds(5000), EmptyChannelDelay = TimeSpan.FromMilliseconds(10),
                RequeueCount = 3,
                UnacceptableMessageLimit = 3
            };

            _messageId = Guid.NewGuid().ToString();
            var unmappableMessage = new Message(
                new MessageHeader(_messageId, _routingKey, MessageType.MT_EVENT),
                new MessageBody("{ \"Id\" : \"48213ADB-A085-4AFF-A42C-CF8209350CF7\" }"));

            _channel.Enqueue(unmappableMessage);
            _channel.Stop(_routingKey);
        }

        [Test]
        public async Task When_A_Message_Fails_To_Be_Mapped_To_A_Request_Should_Reject()
        {
            _messagePump.Run();
            _traceProvider.ForceFlush();

            // Message was routed to the invalid message topic — Reject(Unacceptable) was called
            await Assert.That((_bus.Stream(_invalidMessageKey)).Count()).IsEqualTo(1);
            await Assert.That((_bus.Stream(_routingKey)).Any()).IsFalse();

            // Process span should reflect the mapping failure
            var processActivity = _exportedActivities.FirstOrDefault(a =>
                a.DisplayName == $"{_routingKey} {MessagePumpSpanOperation.Process.ToSpanName()}");
            await Assert.That(processActivity).IsNotNull();
            await Assert.That(processActivity!.Status).IsEqualTo(ActivityStatusCode.Error);
            await Assert.That(processActivity.StatusDescription).Contains(_messageId);
        }
    }
}
