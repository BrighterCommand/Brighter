#region Licence
/* The MIT License (MIT)
...
*/
#endregion
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Observability;
using Polly;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.CommandProcessors.Clear
{
    public class CommandProcessorPostBoxClearTests
    {
        private readonly RoutingKey _routingKey = new("MyCommand");
        private readonly CommandProcessor _commandProcessor;
        private readonly Message _message;
        private readonly InMemoryOutbox _outbox;
        private readonly InternalBus _internalBus = new();
        public CommandProcessorPostBoxClearTests()
        {
            var myCommand = new MyCommand
            {
                Value = "Hello World"
            };
            var timeProvider = new FakeTimeProvider();
            InMemoryMessageProducer messageProducer = new(_internalBus, new Publication { Topic = _routingKey, RequestType = typeof(MyCommand) });
            _message = new Message(new MessageHeader(myCommand.Id, _routingKey, MessageType.MT_COMMAND), new MessageBody(JsonSerializer.Serialize(myCommand, JsonSerialisationOptions.Options)));
            var messageMapperRegistry = new MessageMapperRegistry(new SimpleMessageMapperFactory((_) => new MyCommandMessageMapper()), null);
            messageMapperRegistry.Register<MyCommand, MyCommandMessageMapper>();
            var retryPolicy = Policy.Handle<Exception>().Retry();
            var circuitBreakerPolicy = Policy.Handle<Exception>().CircuitBreaker(1, TimeSpan.FromMilliseconds(1));
            var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { { _routingKey, messageProducer }, });
            var policyRegistry = new PolicyRegistry
            {
                {
                    CommandProcessor.RETRYPOLICY,
                    retryPolicy
                },
                {
                    CommandProcessor.CIRCUITBREAKER,
                    circuitBreakerPolicy
                }
            };
            var resiliencePipelineRegistry = DefaultResiliencePipelines.SkippingRetryDelays();
            var tracer = new BrighterTracer(timeProvider);
            _outbox = new InMemoryOutbox(timeProvider)
            {
                Tracer = tracer
            };
            IAmAnOutboxProducerMediator bus = new OutboxProducerMediator<Message, CommittableTransaction>(producerRegistry, resiliencePipelineRegistry, messageMapperRegistry, new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), tracer, new FindPublicationByPublicationTopicOrRequestType(), _outbox);
            _commandProcessor = new CommandProcessor(new InMemoryRequestContextFactory(), policyRegistry, resiliencePipelineRegistry, bus, requestSchedulerFactory: new InMemorySchedulerFactory());
        }

        [Test]
        public async Task When_Clearing_The_PostBox_On_The_Command_Processor()
        {
            //arrange
            var context = new RequestContext();
            await _outbox.AddAsync(_message, context);
            _commandProcessor.ClearOutbox(new[] { _message.Id });
            //_should_send_a_message_via_the_messaging_gateway
            var topic = new RoutingKey(_routingKey);
            await Assert.That(_internalBus.Stream(topic).Any()).IsTrue();
            var sentMessage = _internalBus.Dequeue(topic);
            await Assert.That(sentMessage).IsNotNull();
            await Assert.That(sentMessage.Id).IsEqualTo(_message.Id);
            await Assert.That(sentMessage.Header.Topic).IsEqualTo(_message.Header.Topic);
            await Assert.That(sentMessage.Body.Value).IsEqualTo(_message.Body.Value);
        }
    }
}
