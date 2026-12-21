#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Collections.Generic;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.InMemory.Tests.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Scheduler.Events;
using Paramore.Brighter.Scheduler.Handlers;
using Polly.Registry;

namespace Paramore.Brighter.InMemory.Tests.Scheduler;

[Property("Category", "InMemory")]
[NotInParallel("CommandProcess")]
public class InMemorySchedulerFailedMessageFireTests
{
    private readonly InMemorySchedulerFactory _schedulerFactory;
    private readonly IAmACommandProcessor _processor;
    private readonly FakeTimeProvider _timeProvider;
    private readonly RoutingKey _unregisteredTopic = new($"Unregistered-{Guid.NewGuid():N}");

    public InMemorySchedulerFailedMessageFireTests()
    {
        _timeProvider = new FakeTimeProvider();
        _timeProvider.SetUtcNow(DateTimeOffset.UtcNow);

        _schedulerFactory = new InMemorySchedulerFactory { TimeProvider = _timeProvider };

        var handlerFactory = new SimpleHandlerFactory(
            _ => new MyEventHandler(new Dictionary<string, string>()),
            _ => new FireSchedulerMessageHandler(_processor!));

        var subscriberRegistry = new SubscriberRegistry();
        subscriberRegistry.RegisterAsync<FireSchedulerMessage, FireSchedulerMessageHandler>();

        var registeredTopic = new RoutingKey($"Registered-{Guid.NewGuid():N}");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [registeredTopic] = new InMemoryMessageProducer(new InternalBus(),
                new Publication { Topic = registeredTopic, RequestType = typeof(MyEvent) })
        });

        var tracer = new BrighterTracer(_timeProvider);
        var outboxBus = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => new MyEventMessageMapper()), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            tracer,
            new FindPublicationByPublicationTopicOrRequestType(),
            new InMemoryOutbox(_timeProvider) { Tracer = tracer });

        _processor = new CommandProcessor(
            subscriberRegistry,
            handlerFactory,
            new InMemoryRequestContextFactory(),
            new PolicyRegistry(),
            new ResiliencePipelineRegistry<string>(),
            outboxBus,
            _schedulerFactory);
    }

    [Test]
    public async Task When_a_scheduled_message_has_no_producer_should_contain_the_failure()
    {
        //Arrange
        var message = new Message(
            new MessageHeader(Id.Random(), _unregisteredTopic, MessageType.MT_EVENT),
            new MessageBody("scheduled"));
        var scheduler = (IAmAMessageSchedulerSync)_schedulerFactory.Create(_processor);
        scheduler.Schedule(message, TimeSpan.FromSeconds(1));

        //Act
        var fireException = TestExceptionRecorder.Capture(() => _timeProvider.Advance(TimeSpan.FromSeconds(2)));

        //Assert
        await Assert.That(fireException).IsNull();
    }
}
