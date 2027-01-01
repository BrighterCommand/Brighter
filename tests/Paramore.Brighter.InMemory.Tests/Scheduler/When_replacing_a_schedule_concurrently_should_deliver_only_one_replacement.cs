#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
public class ConcurrentSchedulerReplacementTests : IDisposable
{
    private static readonly AsyncLocal<string> s_callbackContext = new();
    private string _observedCallbackContext = string.Empty;
    private readonly InMemorySchedulerFactory _schedulerFactory;
    private readonly IAmACommandProcessor _processor;
    private readonly InternalBus _internalBus = new();
    private readonly RoutingKey _routingKey;
    private readonly CoordinatedSchedulerTimeProvider _timeProvider;
    private const string FIXED_SCHEDULER_ID = "fixed-scheduler-id";

    public ConcurrentSchedulerReplacementTests()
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
            {
                PublishFailurePredicate = _ =>
                {
                    _observedCallbackContext = s_callbackContext.Value;
                    return false;
                }
            }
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
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_replacing_a_schedule_concurrently_should_deliver_only_one_replacement(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        scheduler.Schedule(CreateMessage(0), TimeSpan.FromMinutes(1));
        _timeProvider.CoordinateNextTwoTimers();

        //Act
        await ReplaceConcurrently(scheduler, asyncSchedule, requestSchedule);
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(1);
        _timeProvider.Advance(TimeSpan.FromMinutes(2));

        //Assert
        var delivered = await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem();
        await Assert.That(new[] { "event-1", "event-2" }).Contains(delivered.Id.Value);
        await Assert.That(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(false, true, false)]
    [Arguments(false, true, true)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task When_cancelling_concurrent_replacements_should_deliver_no_messages(
        bool asyncSchedule, bool requestSchedule, bool asyncCancel)
    {
        //Arrange
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        scheduler.Schedule(CreateMessage(0), TimeSpan.FromMinutes(1));
        _timeProvider.CoordinateNextTwoTimers();
        await ReplaceConcurrently(scheduler, asyncSchedule, requestSchedule);

        //Act
        if (asyncCancel)
        {
            await scheduler.CancelAsync(FIXED_SCHEDULER_ID);
        }
        else
        {
            scheduler.Cancel(FIXED_SCHEDULER_ID);
        }
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
        _timeProvider.Advance(TimeSpan.FromMinutes(2));

        //Assert
        await Assert.That(_internalBus.Stream(_routingKey)).IsEmpty();
        await Assert.That(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_scheduling_with_zero_delay_should_deliver_once_and_release_the_id(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);

        //Act
        await Schedule(scheduler, 1, TimeSpan.Zero, asyncSchedule, requestSchedule);

        //Assert
        await WaitForDeliveryAsync();
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-1");
        await Assert.That(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_rejecting_a_duplicate_with_zero_delay_should_not_dispatch_it(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        _schedulerFactory.OnConflict = OnSchedulerConflict.Throw;
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        scheduler.Schedule(CreateMessage(0), TimeSpan.FromMinutes(1));

        //Act
        await Assert.That(() =>
            Schedule(scheduler, 1, TimeSpan.Zero, asyncSchedule, requestSchedule)).ThrowsExactly<InvalidOperationException>();

        //Assert
        await Assert.That(_internalBus.Stream(_routingKey)).IsEmpty();
        _timeProvider.Advance(TimeSpan.FromMinutes(2));
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-0");
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_rescheduling_during_activation_should_keep_the_rescheduled_delay(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        _timeProvider.PauseNextActivation();
        var scheduling = Task.Factory.StartNew(
            () => Schedule(scheduler, 1, TimeSpan.FromMinutes(10), asyncSchedule, requestSchedule),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        Task<bool> rescheduling = Task.FromResult(false);
        try
        {
            await Assert.That(_timeProvider.WaitForActivation()).IsTrue();
            var reschedulingStarted = new ManualResetEventSlim(false);
            var reschedulingTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var reschedulingThread = new Thread(() =>
            {
                reschedulingStarted.Set();
                try
                {
                    reschedulingTcs.SetResult(
                        scheduler.ReSchedulerAsync(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1)).GetAwaiter().GetResult());
                }
                catch (Exception ex)
                {
                    reschedulingTcs.SetException(ex);
                }
            }) { IsBackground = true };
            rescheduling = reschedulingTcs.Task;
            reschedulingThread.Start();
            reschedulingStarted.Wait(TimeSpan.FromSeconds(5));
            SpinWait.SpinUntil(
                () => rescheduling.IsCompleted || (reschedulingThread.ThreadState & ThreadState.WaitSleepJoin) != 0,
                TimeSpan.FromSeconds(1));
        }
        finally
        {
            _timeProvider.ResumeActivation();
            await scheduling.WaitAsync(TimeSpan.FromSeconds(30));
        }
        await Assert.That(await rescheduling.WaitAsync(TimeSpan.FromSeconds(30))).IsTrue();
        _timeProvider.Advance(TimeSpan.FromMinutes(2));

        //Assert
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-1");
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
        _timeProvider.Advance(TimeSpan.FromMinutes(10));
        await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_a_timer_fires_on_another_thread_during_activation_should_preserve_callback_context(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        s_callbackContext.Value = "scheduling-context";
        _timeProvider.CallbackOnWorker = true;
        _timeProvider.BeforeCallback = () => s_callbackContext.Value = "timer-callback-context";

        //Act
        await Schedule(scheduler, 1, TimeSpan.Zero, asyncSchedule, requestSchedule);

        //Assert
        await WaitForDeliveryAsync("timer-callback-context");
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-1");
        await Assert.That(_observedCallbackContext).IsEqualTo("timer-callback-context");
        await Assert.That(s_callbackContext.Value).IsEqualTo("scheduling-context");
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false, false)]
    [Arguments(false, false, true)]
    [Arguments(false, true, false)]
    [Arguments(false, true, true)]
    [Arguments(true, false, false)]
    [Arguments(true, false, true)]
    [Arguments(true, true, false)]
    [Arguments(true, true, true)]
    public async Task When_cancelling_during_activation_should_complete_without_dispatching(
        bool asyncSchedule, bool requestSchedule, bool asyncCancel)
    {
        //Arrange
        _timeProvider.ThrowOnChangeAfterDisposal = true;
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        _timeProvider.PauseNextActivation();
        var scheduling = Task.Factory.StartNew(
            () => Schedule(scheduler, 1, TimeSpan.FromMinutes(1), asyncSchedule, requestSchedule),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        try
        {
            await Assert.That(_timeProvider.WaitForActivation()).IsTrue();
            if (asyncCancel)
            {
                await scheduler.CancelAsync(FIXED_SCHEDULER_ID);
            }
            else
            {
                scheduler.Cancel(FIXED_SCHEDULER_ID);
            }
            await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
        }
        finally
        {
            _timeProvider.ResumeActivation();
            await scheduling.WaitAsync(TimeSpan.FromSeconds(30));
        }

        //Assert
        await Assert.That(await scheduling).IsEqualTo(FIXED_SCHEDULER_ID);
        _timeProvider.Advance(TimeSpan.FromMinutes(2));
        await Assert.That(_internalBus.Stream(_routingKey)).IsEmpty();
        await Assert.That(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_replacing_during_activation_should_complete_and_deliver_only_the_replacement(
        bool asyncSchedule, bool requestSchedule)
    {
        //Arrange
        _timeProvider.ThrowOnChangeAfterDisposal = true;
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        _timeProvider.PauseNextActivation();
        var scheduling = Task.Factory.StartNew(
            () => Schedule(scheduler, 1, TimeSpan.FromMinutes(1), asyncSchedule, requestSchedule),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        try
        {
            await Assert.That(_timeProvider.WaitForActivation()).IsTrue();
            await Assert.That(await Schedule(scheduler, 2, TimeSpan.FromMinutes(1), asyncSchedule, requestSchedule)).IsEqualTo(FIXED_SCHEDULER_ID);
            await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(1);
        }
        finally
        {
            _timeProvider.ResumeActivation();
            await scheduling.WaitAsync(TimeSpan.FromSeconds(30));
        }

        //Assert
        await Assert.That(await scheduling).IsEqualTo(FIXED_SCHEDULER_ID);
        _timeProvider.Advance(TimeSpan.FromMinutes(2));
        await Assert.That((await Assert.That(_internalBus.Stream(_routingKey)).HasSingleItem()).Id.Value).IsEqualTo("event-2");
        await Assert.That(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(1))).IsFalse();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_cancelling_during_rescheduling_should_return_false_without_dispatching(bool asyncReschedule)
    {
        //Arrange
        _timeProvider.ThrowOnChangeAfterDisposal = true;
        using var scheduler = (InMemoryScheduler)_schedulerFactory.Create(_processor);
        scheduler.Schedule(CreateMessage(1), TimeSpan.FromMinutes(1));
        _timeProvider.PauseNextActivation();
        var rescheduling = Task.Factory.StartNew(
            () => asyncReschedule
                ? scheduler.ReSchedulerAsync(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(10))
                : Task.FromResult(scheduler.ReScheduler(FIXED_SCHEDULER_ID, TimeSpan.FromMinutes(10))),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        try
        {
            await Assert.That(_timeProvider.WaitForActivation()).IsTrue();
            scheduler.Cancel(FIXED_SCHEDULER_ID);
        }
        finally
        {
            _timeProvider.ResumeActivation();
            await rescheduling.WaitAsync(TimeSpan.FromSeconds(30));
        }

        //Assert
        await Assert.That(await rescheduling).IsFalse();
        _timeProvider.Advance(TimeSpan.FromMinutes(11));
        await Assert.That(_internalBus.Stream(_routingKey)).IsEmpty();
        await Assert.That(_timeProvider.ActiveTimerCount).IsEqualTo(0);
    }

    private async Task WaitForDeliveryAsync(string? expectedCallbackContext = null)
    {
        var delivered = SpinWait.SpinUntil(
            () => _internalBus.Stream(_routingKey).Any()
                && (expectedCallbackContext == null
                    || Volatile.Read(ref _observedCallbackContext) == expectedCallbackContext),
            TimeSpan.FromSeconds(5));
        await Assert.That(delivered).IsTrue().Because("Expected scheduled callback to be delivered.");
    }

    private Task<string> Schedule(InMemoryScheduler scheduler, int index, TimeSpan delay,
        bool asyncSchedule, bool requestSchedule)
    {
        if (requestSchedule)
        {
            var request = new MyEvent { Id = $"event-{index}" };
            return asyncSchedule
                ? scheduler.ScheduleAsync(request, RequestSchedulerType.Post, delay)
                : Task.FromResult(scheduler.Schedule(request, RequestSchedulerType.Post, delay));
        }

        return asyncSchedule
            ? scheduler.ScheduleAsync(CreateMessage(index), delay)
            : Task.FromResult(scheduler.Schedule(CreateMessage(index), delay));
    }

    private async Task ReplaceConcurrently(InMemoryScheduler scheduler, bool asyncSchedule, bool requestSchedule)
    {
        var first = StartReplacement(1);
        var second = StartReplacement(2);
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(30));

        Task StartReplacement(int index) => Task.Factory.StartNew(
            () => Schedule(scheduler, index, TimeSpan.FromMinutes(1), asyncSchedule, requestSchedule),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();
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
