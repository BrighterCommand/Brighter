#region Licence
/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using Microsoft.Extensions.Time.Testing;
using OpenTelemetry;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;
using Paramore.Brighter.ServiceActivator;
using Polly.Registry;
using Baggage = OpenTelemetry.Baggage;

namespace Paramore.Brighter.Core.Tests.Observability.MessageDispatch
{
    [NotInParallel]
    public class MessagePumpDispatchObservabilityTests
    {
        private const string ChannelName = "myChannel";
        private readonly RoutingKey _routingKey = new("MyTopic");
        private readonly InternalBus _bus = new();
        private readonly FakeTimeProvider _timeProvider = new();
        private readonly IAmAMessagePump _messagePump;
        private readonly MyEvent _myEvent = new();
        private readonly IDictionary<string, string> _receivedMessages = new Dictionary<string, string>();
        private readonly List<Activity> _exportedActivities;
        private readonly TracerProvider _traceProvider;
        private readonly Message _message;
        public MessagePumpDispatchObservabilityTests()
        {
            var builder = Sdk.CreateTracerProviderBuilder();
            _exportedActivities = new List<Activity>();
            _traceProvider = builder.AddSource("Paramore.Brighter.Tests", "Paramore.Brighter").ConfigureResource(r => r.AddService("in-memory-tracer")).AddInMemoryExporter(_exportedActivities).Build();
            var subscriberRegistry = new SubscriberRegistry();
            subscriberRegistry.Register<MyEvent, MyEventHandler>();
            var handlerFactory = new SimpleHandlerFactorySync(_ => new MyEventHandler(_receivedMessages));
            var timeProvider = new FakeTimeProvider();
            var tracer = new BrighterTracer(timeProvider);
            var instrumentationOptions = InstrumentationOptions.All;
            var commandProcessor = new Brighter.CommandProcessor(subscriberRegistry, handlerFactory, new InMemoryRequestContextFactory(), new PolicyRegistry(), new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory(), tracer: tracer, instrumentationOptions: instrumentationOptions);
            var channel = new Channel(new(ChannelName), _routingKey, new InMemoryMessageConsumer(_routingKey, _bus, _timeProvider, ackTimeout: TimeSpan.FromMilliseconds(1000)));
            var messageMapperRegistry = new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => new MyEventMessageMapper()), null);
            messageMapperRegistry.Register<MyEvent, MyEventMessageMapper>();
            _messagePump = new Reactor(commandProcessor, (message) => typeof(MyEvent), messageMapperRegistry, new EmptyMessageTransformerFactory(), new InMemoryRequestContextFactory(), channel, tracer, instrumentationOptions)
            {
                Channel = channel, TimeOut = TimeSpan.FromMilliseconds(5000), EmptyChannelDelay = TimeSpan.FromMilliseconds(10)
            };
            var externalActivity = new ActivitySource("Paramore.Brighter.Tests").StartActivity("MessagePumpSpanTests");
            Baggage.SetBaggage("mykey", "myvalue");
            _message = new Message(new MessageHeader(_myEvent.Id, _routingKey, MessageType.MT_EVENT, replyTo: new RoutingKey("io.paramorebrighter.myevent")), new MessageBody(JsonSerializer.Serialize(_myEvent, JsonSerialisationOptions.Options)));
            var contextPropogator = new TextContextPropogator();
            contextPropogator.PropogateContext(externalActivity?.Context, _message);
            externalActivity?.Stop();
            channel.Enqueue(_message);
            var quitMessage = MessageFactory.CreateQuitMessage(new RoutingKey("MyTopic"));
            channel.Enqueue(quitMessage);
        }

        [Test]
        public async Task When_a_message_is_dispatched_it_should_begin_a_span()
        {
            _messagePump.Run();
            _traceProvider.ForceFlush();

            await Assert.That(_exportedActivities.Count).IsEqualTo(7);
            await Assert.That((_exportedActivities).Any(a => a.Source.Name == "Paramore.Brighter")).IsTrue();

            //there should be a receive span (broker-call timing) and a process span (dispatch timing) for the serviceable message
            var createActivity = _exportedActivities.FirstOrDefault(a =>
                a.DisplayName == $"{_message.Header.Topic} {MessagePumpSpanOperation.Receive.ToSpanName()}"
                && a.TagObjects.Any(to => to is { Value: not null, Key: BrighterSemanticConventions.MessageType } && Enum.Parse<MessageType>(to.Value.ToString() ?? string.Empty) == MessageType.MT_EVENT)
                );
            await Assert.That(createActivity).IsNotNull();

            var processActivity = _exportedActivities.FirstOrDefault(a =>
                a.DisplayName == $"{_message.Header.Topic} {MessagePumpSpanOperation.Process.ToSpanName()}"
                && a.TagObjects.Any(to => to is { Value: not null, Key: BrighterSemanticConventions.MessageType } && Enum.Parse<MessageType>(to.Value.ToString() ?? string.Empty) == MessageType.MT_EVENT)
                );
            await Assert.That(processActivity).IsNotNull();

            //the process span carries the producer's traceparent so handler spans descend from the producer trace
            await Assert.That(processActivity!.ParentId).IsEqualTo(_message.Header.TraceParent?.Value);
            await Assert.That((Baggage.Current.GetBaggage()).Any(b => b.Key == "mykey" && b.Value == "myvalue")).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t is { Key: BrighterSemanticConventions.MessagingOperationType, Value: "receive" })).IsTrue();
            await Assert.That((processActivity.Tags).Any(t => t is { Key: BrighterSemanticConventions.MessagingOperationType, Value: "process" })).IsTrue();
            await Assert.That((createActivity.TagObjects).Any(t => t.Key == BrighterSemanticConventions.MessagingDestination && t.Value == _message.Header.Topic)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessagingDestinationPartitionId && t.Value == _message.Header.PartitionKey.Value)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessageId && t.Value == _message.Id.Value)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessageType && t.Value == _message.Header.MessageType.ToString())).IsTrue();
            await Assert.That((createActivity.TagObjects).Any(t => t.Value != null && t.Key == BrighterSemanticConventions.MessageBodySize && Convert.ToInt32(t.Value) == _message.Body.Bytes.Length)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessageBody && t.Value == _message.Body.Value)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessageHeaders && t.Value == JsonSerializer.Serialize(_message.Header, JsonSerialisationOptions.Options))).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.ConversationId && t.Value == _message.Header.CorrelationId.Value)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.MessagingSystem && t.Value == MessagingSystem.InternalBus.ToMessagingSystemName())).IsTrue();
            await Assert.That((createActivity.TagObjects).Any(t => t.Value != null && t.Key == BrighterSemanticConventions.CeSource && ((Uri)(t.Value)) == _message.Header.Source)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.CeSubject && t.Value == _message.Header.Subject)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.CeVersion && t.Value == "1.0")).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.CeType && t.Value == _message.Header.Type)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.CeMessageId && t.Value == _message.Id.Value)).IsTrue();
            await Assert.That((createActivity.TagObjects).Any(t => t.Key == BrighterSemanticConventions.HandledCount && Convert.ToInt32(t.Value) == _message.Header.HandledCount)).IsTrue();
            await Assert.That((createActivity.Tags).Any(t => t.Key == BrighterSemanticConventions.ReplyTo && t.Value == _message.Header.ReplyTo?.Value)).IsTrue();
        }
    }
}
