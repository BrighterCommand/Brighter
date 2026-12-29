#region Licence
/* The MIT License (MIT)
Copyright © 2026 Sanzar Rehman <47343673+SanzarRehman@users.noreply.github.com>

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
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.InMemory.Tests.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Scheduler.Events;
using Paramore.Brighter.Scheduler.Handlers;
using Polly;
using Polly.Registry;

namespace Paramore.Brighter.InMemory.Tests.Scheduler;

[Property("Category", "InMemory")]
[NotInParallel]
public class RescheduleAfterFireTests : IDisposable
{
    private readonly InMemorySchedulerFactory _schedulerFactory;
    private readonly IAmACommandProcessor _processor;
    private readonly InternalBus _internalBus = new();
    private readonly RoutingKey _routingKey;
    private readonly CoordinatedSchedulerTimeProvider _timeProvider;
    private const string FIXED_SCHEDULER_ID = "fixed-scheduler-id";

    public RescheduleAfterFireTests()
    {
        _routingKey = new RoutingKey($"Test-{Guid.NewGuid():N}");
        _timeProvider = new CoordinatedSchedulerTimeProvider();

        _schedulerFactory = new InMemorySchedulerFactory
        {
            TimeProvider = _timeProvider,
            GetOrCreateMessageSchedulerId = _ => FIXED_SCHEDULER_ID,
            GetOrCreateRequestSchedulerId = _ => FIXED_SCHEDULER_ID,
            OnConflict = OnSchedulerConflict.Overwrite
        };

        var handlerFactory = new SimpleHandlerFactory(
            _ => new MyEventHandler(new Dictionary<string, string>()),
            type => type == typeof(FireSchedulerMessageHandler)
                ? new FireSchedulerMessageHandler(_processor!)
                : new FireSchedulerRequestHandler(_processor!));

        var subscriberRegistry = new SubscriberRegistry();
        subscriberRegistry.Register<MyEvent, MyEventHandler>();
        subscriberRegistry.RegisterAsync<FireSchedulerMessage, FireSchedulerMessageHandler>();
        subscriberRegistry.RegisterAsync<FireSchedulerRequest, FireSchedulerRequestHandler>();

        var policyRegistry = new PolicyRegistry
        {
            [CommandProcessor.RETRYPOLICY] = Policy.Handle<Exception>().Retry(),
            [CommandProcessor.CIRCUITBREAKER] =
                Policy.Handle<Exception>().CircuitBreaker(1, TimeSpan.FromMilliseconds(1))
        };

        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [_routingKey] = new InMemoryMessageProducer(_internalBus, new Publication { Topic = _routingKey, RequestType = typeof(MyEvent) })
        });

        var messageMapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new MyEventMessageMapper()),
            new SimpleMessageMapperFactoryAsync(_ => new MyEventMessageMapperAsync()));

        messageMapperRegistry.Register<MyEvent, MyEventMessageMapper>();
        messageMapperRegistry.RegisterAsync<MyEvent, MyEventMessageMapperAsync>();

        var trace = new BrighterTracer(_timeProvider);
        var outbox = new InMemoryOutbox(_timeProvider)
        {
            Tracer = trace,
            EntryTimeToLive = TimeSpan.FromHours(3)
        };

        var outboxBus = new OutboxProducerMediator<Message, CommittableTransaction>(
            producerRegistry,
            DefaultResiliencePipelines.SkippingRetryDelays(),
            messageMapperRegistry,
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            trace,
            new FindPublicationByPublicationTopicOrRequestType(),
            outbox
        );

        _processor = new CommandProcessor(
            subscriberRegistry,
            handlerFactory,
            new InMemoryRequestContextFactory(),
            policyRegistry,
            new ResiliencePipelineRegistry<string>(),
            outboxBus,
            _schedulerFactory
        );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_rescheduling_after_the_timer_fired_should_return_false(bool asyncReschedule)
    {
        //Arrange
        _timeProvider.CallbackOnWorker = true;
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        scheduler.Schedule(CreateMessage(1), TimeSpan.FromMinutes(1));
        _timeProvider.PauseNextActivation();
        var rescheduling = Task.Factory.StartNew(
            () => asyncReschedule
                ? scheduler.ReSchedulerAsync(FIXED_SCHEDULER_ID, TimeSpan.FromHours(1))
                : Task.FromResult(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromHours(1))),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        try
        {
            // The reschedule holds the timer's gate; the original due time passes and the timer fires
            // before the new due time is applied.
            await Assert.That(_timeProvider.WaitForActivation()).IsTrue();
            _timeProvider.Advance(TimeSpan.FromMinutes(1));
        }
        finally
        {
            _timeProvider.ResumeActivation();
            await rescheduling.WaitAsync(TimeSpan.FromSeconds(30));
        }

        //Assert
        // The timer dispatches the deferred fire on the thread pool.
        var delivered = SpinWait.SpinUntil(
            () => _internalBus.Stream(_routingKey).Any() && _timeProvider.ActiveTimerCount == 0,
            TimeSpan.FromSeconds(5));
        await Assert.That(delivered).IsTrue().Because("Expected the original fire to be delivered.");
        // The job went out at its original time, so the caller must not be told it was postponed.
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-1");
        await Assert.That(await rescheduling).IsFalse();
        _timeProvider.Advance(TimeSpan.FromHours(2));
        await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    private Message CreateMessage(int index)
    {
        var evt = new MyEvent { Id = $"event-{index}" };
        return new Message(
            new MessageHeader
            {
                MessageId = evt.Id,
                MessageType = MessageType.MT_EVENT,
                Topic = _routingKey
            },
            new MessageBody(JsonSerializer.Serialize(evt)));
    }

    public void Dispose() => _timeProvider.Dispose();
}
