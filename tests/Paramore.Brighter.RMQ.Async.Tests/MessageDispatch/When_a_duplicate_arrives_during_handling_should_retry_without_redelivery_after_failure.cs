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

using Paramore.Brighter.Inbox.Handlers;
using Paramore.Brighter.MessageMappers;
using Paramore.Brighter.RMQ.Async.Tests.MessagingGateway;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using Paramore.Brighter.ServiceActivator;
using Polly.Registry;

namespace Paramore.Brighter.RMQ.Async.Tests.MessageDispatch;

public class InboxRedeliveryTests
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(15);
    private readonly RmqClassicMessageGatewayProvider _gateway = new();
    private Publication _publication = null!;
    private IAmAMessageProducerAsync _producer = null!;
    private IAmAChannelAsync _channel = null!;
    private readonly TaskCompletionSource _received = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource<Id> _redelivered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _retried = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly InMemoryInbox _inbox = new(TimeProvider.System);
    private int _attempts;

    [Before(HookType.Test)]
    public async Task SetUpAsync()
    {
        var topic = _gateway.GetOrCreateRoutingKey();
        var publication = _gateway.CreatePublication(topic);
        var subscription = _gateway.CreateSubscription(topic, _gateway.GetOrCreateChannelName(), OnMissingChannel.Create);
        _publication = publication;
        _producer = await _gateway.CreateProducerAsync(publication);
        _channel = await _gateway.CreateChannelAsync(subscription);
    }

    [Test]
    public async Task When_a_duplicate_arrives_during_handling_should_retry_without_redelivery_after_failure()
    {
        //Arrange
        var request = new InFlightCommand();
        var message = new JsonMessageMapper<InFlightCommand>().MapToMessage(request, _publication);
        var processor = CreateProcessor();
        var mappers = new MessageMapperRegistry(null,
            new SimpleMessageMapperFactoryAsync(_ => new JsonMessageMapper<InFlightCommand>()));
        mappers.RegisterAsync<InFlightCommand, JsonMessageMapper<InFlightCommand>>();
        var pump = new Proactor(processor, ObserveDelivery, mappers, new EmptyMessageTransformerFactoryAsync(),
            new InMemoryRequestContextFactory(), _channel)
        {
            TimeOut = TimeSpan.FromMilliseconds(100),
            DontAckDelay = TimeSpan.FromMilliseconds(100),
            UnacceptableMessageLimit = 1
        };
        var first = TestExceptionRecorder.CaptureAsync(() => processor.SendAsync(request));
        Exception? error;
        Task? running = null;

        //Act
        try
        {
            await _entered.Task.WaitAsync(s_timeout);
            await _producer.SendAsync(message);
            running = Task.Factory.StartNew(pump.Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await _received.Task.WaitAsync(s_timeout);
            await Task.WhenAny(_redelivered.Task, Task.Delay(pump.DontAckDelay * 5));
            await Assert.That(_redelivered.Task.IsCompleted).IsFalse();
            _release.TrySetResult();
            await _retried.Task.WaitAsync(s_timeout);
        }
        finally
        {
            _release.TrySetResult();
            if (running is not null)
            {
                if (!running.IsCompleted)
                    _channel.Stop(_channel.RoutingKey);
                await running.WaitAsync(s_timeout);
            }

            error = await first.WaitAsync(s_timeout);
        }

        //Assert
        await Assert.That(_redelivered.Task.IsCompleted).IsFalse();
        await Assert.That(error).IsTypeOf<InvalidOperationException>();
        await Assert.That(_attempts).IsEqualTo(2);
        await Assert.That(_inbox.Exists<InFlightCommand>(request.Id.Value, "in-flight", null)).IsTrue();
        await Assert.That(pump.Status).IsEqualTo(MessagePumpStatus.MP_STOPPED);
    }

    [After(HookType.Test)]
    public Task CleanUpAsync() => _gateway.CleanUpAsync(_producer, _channel, []);

    private Type ObserveDelivery(Message message)
    {
        if (message.Redelivered)
            _redelivered.TrySetResult(message.Id);
        else
            _received.TrySetResult();

        return typeof(InFlightCommand);
    }

    private CommandProcessor CreateProcessor()
    {
        var registry = new SubscriberRegistry();
        registry.RegisterAsync<InFlightCommand, InFlightCommandHandlerAsync>();
        var factory = new SimpleHandlerFactoryAsync(type => type == typeof(UseInboxHandlerAsync<InFlightCommand>)
            ? new UseInboxHandlerAsync<InFlightCommand>(_inbox)
            : new InFlightCommandHandlerAsync(HandleAsync));
        return new CommandProcessor(registry, factory, new InMemoryRequestContextFactory(),
            new PolicyRegistry(), new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory());
    }

    private async Task HandleAsync()
    {
        if (Interlocked.Increment(ref _attempts) == 1)
        {
            _entered.TrySetResult();
            await _release.Task.WaitAsync(s_timeout);
            throw new InvalidOperationException("The original handler failed");
        }

        _retried.TrySetResult();
    }
}
