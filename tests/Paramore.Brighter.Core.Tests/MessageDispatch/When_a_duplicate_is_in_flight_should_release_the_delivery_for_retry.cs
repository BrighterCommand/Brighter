#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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

#nullable enable

using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Inbox;
using Paramore.Brighter.Inbox.Handlers;
using Paramore.Brighter.MessageMappers;
using Paramore.Brighter.Observability;
using Paramore.Brighter.ServiceActivator;
using Polly.Registry;
using Serilog.Sinks.TestCorrelator;

namespace Paramore.Brighter.Core.Tests.MessageDispatch;

public class InFlightDeliveryTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan s_backoff = TimeSpan.FromMilliseconds(40);
    private readonly InternalBus _bus = new();
    private readonly RoutingKey _topic = new("in-flight-deliveries");
    private readonly InMemoryInbox _inbox = new(TimeProvider.System);
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _attempts;
    private int _otherSubscriberCalls;

    [Test]
    [Arguments(false, OnceOnlyAction.Throw, false)]
    [Arguments(false, OnceOnlyAction.Warn, false)]
    [Arguments(false, OnceOnlyAction.Replay, false)]
    [Arguments(true, OnceOnlyAction.Throw, false)]
    [Arguments(true, OnceOnlyAction.Warn, false)]
    [Arguments(true, OnceOnlyAction.Replay, false)]
    [Arguments(false, OnceOnlyAction.Throw, true)]
    [Arguments(false, OnceOnlyAction.Warn, true)]
    [Arguments(false, OnceOnlyAction.Replay, true)]
    [Arguments(true, OnceOnlyAction.Throw, true)]
    [Arguments(true, OnceOnlyAction.Warn, true)]
    [Arguments(true, OnceOnlyAction.Replay, true)]
    public async Task When_a_duplicate_is_in_flight_should_release_the_delivery_for_retry(
        bool useProactor, OnceOnlyAction action, bool ownerFails)
    {
        await VerifyRedeliveryAsync(new SettlementFailureCommand(), useProactor, action, ownerFails);
    }

    [Test]
    [Arguments(false, OnceOnlyAction.Throw)]
    [Arguments(false, OnceOnlyAction.Warn)]
    [Arguments(false, OnceOnlyAction.Replay)]
    [Arguments(true, OnceOnlyAction.Throw)]
    [Arguments(true, OnceOnlyAction.Warn)]
    [Arguments(true, OnceOnlyAction.Replay)]
    public async Task When_an_event_subscriber_is_in_flight_should_release_the_delivery_for_retry(
        bool useProactor, OnceOnlyAction action)
    {
        await VerifyRedeliveryAsync(new SettlementFailureEvent(), useProactor, action, ownerFails: true);
        await Assert.That(_otherSubscriberCalls).IsEqualTo(1);
    }

    private async Task VerifyRedeliveryAsync<T>(T request, bool useProactor, OnceOnlyAction action, bool ownerFails)
        where T : class, IRequest
    {
        //Arrange
        using var logs = TestCorrelator.CreateContext();
        var events = new ConcurrentQueue<string>();
        using var tracer = new BrighterTracer();
        using var listener = ObserveInboxEvents(tracer, request.Id, events);
        var owner = CreateProcessor<T>(useProactor, action, ownerFails, tracer, fanOut: false);
        var processor = CreateProcessor<T>(useProactor, action, ownerFails, tracer, fanOut: request is IEvent);
        var message = new JsonMessageMapper<T>().MapToMessage(request,
            new Publication { Topic = _topic, Type = new CloudEventsType(typeof(T).FullName!) });
        _bus.Enqueue(message);
        var first = Task.Factory.StartNew(() => DispatchAsync(owner, request, useProactor),
            CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).Unwrap();

        //Act
        Exception? firstFailure;
        try
        {
            await _entered.Task.WaitAsync(s_timeout);
            for (var attempt = 0; attempt < 2; attempt++)
            {
                var timer = Stopwatch.StartNew();
                var status = await RunOneDeliveryAsync<T>(processor, useProactor, stopBeforeRetry: true);
                var pending = await Assert.That(_bus.Stream(_topic)).HasSingleItem();
                await Assert.That(pending.Id).IsEqualTo(message.Id);
                await Assert.That(pending.Header.HandledCount).IsEqualTo(0);
                await Assert.That(status).IsEqualTo(MessagePumpStatus.MP_STOPPED);
                await Assert.That(timer.Elapsed).IsGreaterThanOrEqualTo(s_backoff - TimeSpan.FromMilliseconds(5));
                await Assert.That(_attempts).IsEqualTo(1);
            }
        }
        finally
        {
            _release.TrySetResult();
            firstFailure = await TestExceptionRecorder.CaptureAsync(() => first.WaitAsync(s_timeout));
        }

        var finalStatus = await RunOneDeliveryAsync<T>(processor, useProactor, stopBeforeRetry: false);

        //Assert
        if (ownerFails)
            await Assert.That(firstFailure?.GetBaseException()).IsTypeOf<InvalidOperationException>();
        else
            await Assert.That(firstFailure).IsNull();

        await Assert.That(_attempts).IsEqualTo(ownerFails ? 2 : 1);
        var completedThrow = !ownerFails && action == OnceOnlyAction.Throw;
        await Assert.That(finalStatus).IsEqualTo(completedThrow
            ? MessagePumpStatus.MP_LIMIT_EXCEEDED
            : MessagePumpStatus.MP_STOPPED);
        await Assert.That(_inbox.Exists<T>(request.Id.Value, "primary", null)).IsTrue();
        await Assert.That(_bus.Stream(_topic)).IsEmpty();
        await Assert.That(events.Count(name => name == "UseInboxHandler Duplicate In Flight")).IsEqualTo(2);
        if (action == OnceOnlyAction.Replay)
            await Assert.That(events.Count(name => name == "UseInboxHandler Duplicate Replay Skipped")).IsGreaterThanOrEqualTo(2);
        await Assert.That(TestCorrelator.GetLogEventsFromCurrentContext().Any(log =>
            log.RenderMessage().Contains(request.Id.Value) && log.RenderMessage().Contains("in flight"))).IsTrue();
    }

    private static ActivityListener ObserveInboxEvents(BrighterTracer tracer, Id requestId, ConcurrentQueue<string> events)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => ReferenceEquals(source, tracer.ActivitySource),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                foreach (var item in activity.Events)
                {
                    if (item.Tags.Any(tag => tag.Key == BrighterSemanticConventions.RequestId && Equals(tag.Value, requestId.Value)))
                        events.Enqueue(item.Name);
                }
            }
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private static Task DispatchAsync<T>(CommandProcessor processor, T request, bool useProactor) where T : class, IRequest
    {
        if (useProactor)
            return request is IEvent ? processor.PublishAsync(request) : processor.SendAsync(request);

        if (request is IEvent)
            processor.Publish(request);
        else
            processor.Send(request);

        return Task.CompletedTask;
    }

    private async Task HandleAsync(bool ownerFails)
    {
        if (Interlocked.Increment(ref _attempts) != 1)
            return;

        _entered.SetResult();
        await _release.Task.WaitAsync(s_timeout).ConfigureAwait(false);
        if (ownerFails)
            throw new InvalidOperationException("The first delivery failed");
    }

    private CommandProcessor CreateProcessor<T>(bool useProactor, OnceOnlyAction action, bool ownerFails,
        BrighterTracer tracer, bool fanOut)
        where T : class, IRequest
    {
        var registry = new SubscriberRegistry();
        if (useProactor)
        {
            registry.RegisterAsync<T, ReceivedRequestHandlerAsync<T>>();
            if (fanOut)
                registry.RegisterAsync<T, SettlementFailureHandlerAsync<T>>();
        }
        else
        {
            registry.Register<T, ReceivedRequestHandler<T>>();
            if (fanOut)
                registry.Register<T, SettlementFailureHandler<T>>();
        }

        string ContextKey(Type handler) =>
            handler == typeof(ReceivedRequestHandler<T>) || handler == typeof(ReceivedRequestHandlerAsync<T>)
                ? "primary" : "other";

        var factory = new SimpleHandlerFactory(
            type => type switch
            {
                _ when type == typeof(UseInboxHandler<T>) => new UseInboxHandler<T>(_inbox),
                _ when type == typeof(ReceivedRequestHandler<T>) =>
                    new ReceivedRequestHandler<T>((_, _) => HandleAsync(ownerFails).GetAwaiter().GetResult()),
                _ when type == typeof(SettlementFailureHandler<T>) =>
                    new SettlementFailureHandler<T>(_ => Interlocked.Increment(ref _otherSubscriberCalls)),
                _ => throw new InvalidOperationException(type.FullName)
            },
            type => type switch
            {
                _ when type == typeof(UseInboxHandlerAsync<T>) => new UseInboxHandlerAsync<T>(_inbox),
                _ when type == typeof(ReceivedRequestHandlerAsync<T>) =>
                    new ReceivedRequestHandlerAsync<T>((_, _) => HandleAsync(ownerFails)),
                _ when type == typeof(SettlementFailureHandlerAsync<T>) =>
                    new SettlementFailureHandlerAsync<T>(_ => Interlocked.Increment(ref _otherSubscriberCalls)),
                _ => throw new InvalidOperationException(type.FullName)
            });

        return new CommandProcessor(registry, factory, new InMemoryRequestContextFactory(),
            new PolicyRegistry(), new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory(),
            inboxConfiguration: new InboxConfiguration(_inbox, actionOnExists: action, context: ContextKey),
            tracer: tracer);
    }

    private async Task<MessagePumpStatus> RunOneDeliveryAsync<T>(CommandProcessor processor, bool useProactor,
        bool stopBeforeRetry)
        where T : class, IRequest
    {
        if (stopBeforeRetry)
            _bus.Enqueue(MessageFactory.CreateQuitMessage(_topic));

        var mappers = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new JsonMessageMapper<T>()),
            new SimpleMessageMapperFactoryAsync(_ => new JsonMessageMapper<T>()));
        mappers.Register<T, JsonMessageMapper<T>>();
        mappers.RegisterAsync<T, JsonMessageMapper<T>>();
        var drain = new DrainSignal();
        var consumer = drain.Observe(new InMemoryMessageConsumer(_topic, _bus, new FakeTimeProvider()));
        IAmAChannel channel = useProactor
            ? new ChannelAsync(new ChannelName("in-flight"), _topic, consumer)
            : new Channel(new ChannelName("in-flight"), _topic, consumer);
        IAmAMessagePump pump = useProactor
            ? new ServiceActivator.Proactor(processor, _ => typeof(T), mappers, new EmptyMessageTransformerFactoryAsync(),
                new InMemoryRequestContextFactory(), (IAmAChannelAsync)channel)
                { DontAckDelay = s_backoff, UnacceptableMessageLimit = 1, TimeOut = TimeSpan.FromMilliseconds(20) }
            : new ServiceActivator.Reactor(processor, _ => typeof(T), mappers, new EmptyMessageTransformerFactory(),
                new InMemoryRequestContextFactory(), (IAmAChannelSync)channel)
                { DontAckDelay = s_backoff, UnacceptableMessageLimit = 1, TimeOut = TimeSpan.FromMilliseconds(20) };

        var running = Task.Factory.StartNew(pump.Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            await drain.WhenDrainedAsync(_topic, running);
        }
        finally
        {
            if (!running.IsCompleted)
                channel.Stop(_topic);
            await running.WaitAsync(s_timeout);
        }

        return pump.Status;
    }
}
