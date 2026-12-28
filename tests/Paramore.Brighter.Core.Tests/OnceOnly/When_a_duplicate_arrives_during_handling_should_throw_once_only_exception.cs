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

using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Inbox;
using Paramore.Brighter.Inbox.Exceptions;
using Paramore.Brighter.Inbox.Handlers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.OnceOnly;

public class InFlightOnceOnlyTests
{
    private const string CONTEXT_KEY = "payments";
    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(10);
    private readonly InMemoryInbox _inbox = new(TimeProvider.System);
    private readonly MyCommand _command = new();
    private readonly TaskCompletionSource _handlerEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _releaseHandler = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _handleCount;

    [Test]
    [Arguments(false, false)]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    public async Task When_a_duplicate_arrives_during_handling_should_throw_once_only_exception(
        bool firstAsync, bool duplicateAsync)
    {
        //Arrange
        var first = CreateProcessor(firstAsync, BlockFirstHandlerAsync);
        var second = firstAsync == duplicateAsync ? first : CreateProcessor(duplicateAsync, BlockFirstHandlerAsync);
        var duplicate = new MyCommand { Id = _command.Id };

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() =>
            DuringHandlingAsync(first, firstAsync, () => SendAsync(second, duplicate, duplicateAsync)));

        //Assert
        await Assert.That(_handleCount).IsEqualTo(1);
        await Assert.That(error).IsTypeOf<OnceOnlyException>();
    }

    [Test]
    [Arguments(false, OnceOnlyAction.Warn)]
    [Arguments(true, OnceOnlyAction.Warn)]
    [Arguments(false, OnceOnlyAction.Replay)]
    [Arguments(true, OnceOnlyAction.Replay)]
    public async Task When_a_duplicate_requests_warn_or_replay_during_handling_should_skip_it(
        bool useAsync, OnceOnlyAction action)
    {
        //Arrange
        var processor = CreateProcessor(useAsync, BlockFirstHandlerAsync, action: action);
        var duplicate = new MyCommand { Id = _command.Id };

        //Act
        await DuringHandlingAsync(processor, useAsync, async () =>
        {
            await SendAsync(processor, duplicate, useAsync);
            await SendAsync(processor, duplicate, useAsync);
            await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsFalse();
        });

        //Assert
        await Assert.That(_handleCount).IsEqualTo(1);
        await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_handler_fails_should_allow_a_retry(bool useAsync)
    {
        //Arrange
        var failure = new InvalidOperationException("Handling failed");
        var processor = CreateProcessor(useAsync, () => ++_handleCount == 1
            ? Task.FromException(failure)
            : Task.CompletedTask);

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() => SendAsync(processor, _command, useAsync));
        await SendAsync(processor, new MyCommand { Id = _command.Id }, useAsync);

        //Assert
        await Assert.That(error).IsSameReferenceAs(failure);
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    [Test]
    public async Task When_handling_is_cancelled_should_allow_a_retry()
    {
        //Arrange
        using var cancellation = new CancellationTokenSource();
        var processor = CreateProcessor(true, () =>
        {
            if (++_handleCount == 1)
                cancellation.Cancel();

            return Task.CompletedTask;
        });

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() =>
            processor.SendAsync(_command, cancellationToken: cancellation.Token));
        await processor.SendAsync(new MyCommand { Id = _command.Id });

        //Assert
        await Assert.That(error).IsAssignableTo<OperationCanceledException>();
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_context_key_differs_should_handle_the_same_id_concurrently(bool useAsync)
    {
        //Arrange
        var first = CreateProcessor(useAsync, BlockFirstHandlerAsync);
        var second = CreateProcessor(useAsync, BlockFirstHandlerAsync, contextKey: "audit");

        //Act
        await DuringHandlingAsync(first, useAsync, () =>
            SendAsync(second, new MyCommand { Id = _command.Id }, useAsync));

        //Assert
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, "audit", null)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_inbox_instances_differ_should_handle_the_same_id_concurrently(bool useAsync)
    {
        //Arrange
        var otherInbox = new InMemoryInbox(TimeProvider.System);
        var first = CreateProcessor(useAsync, BlockFirstHandlerAsync);
        var second = CreateProcessor(useAsync, BlockFirstHandlerAsync, inbox: otherInbox);

        //Act
        await DuringHandlingAsync(first, useAsync, () =>
            SendAsync(second, new MyCommand { Id = _command.Id }, useAsync));

        //Assert
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(otherInbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_request_id_differs_should_handle_both_concurrently(bool useAsync)
    {
        //Arrange
        var processor = CreateProcessor(useAsync, BlockFirstHandlerAsync);
        var other = new MyCommand();

        //Act
        await DuringHandlingAsync(processor, useAsync, () => SendAsync(processor, other, useAsync));

        //Assert
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(_inbox.Exists<MyCommand>(other.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_once_only_is_disabled_should_handle_overlapping_duplicates(bool useAsync)
    {
        //Arrange
        var processor = CreateProcessor(useAsync, BlockFirstHandlerAsync, onceOnly: false);

        //Act
        await DuringHandlingAsync(processor, useAsync, () =>
            SendAsync(processor, new MyCommand { Id = _command.Id }, useAsync));

        //Assert
        await Assert.That(_handleCount).IsEqualTo(2);
        await Assert.That(_inbox.Exists<MyCommand>(_command.Id.Value, CONTEXT_KEY, null)).IsTrue();
    }

    private Task BlockFirstHandlerAsync()
    {
        if (Interlocked.Increment(ref _handleCount) != 1)
            return Task.CompletedTask;

        _handlerEntered.SetResult();
        return _releaseHandler.Task.WaitAsync(s_timeout);
    }

    private async Task DuringHandlingAsync(CommandProcessor processor, bool useAsync, Func<Task> sendOtherAsync)
    {
        var first = SendAsync(processor, _command, useAsync);
        try
        {
            await _handlerEntered.Task.WaitAsync(s_timeout);
            await sendOtherAsync().WaitAsync(s_timeout);
        }
        finally
        {
            _releaseHandler.TrySetResult();
            await first.WaitAsync(s_timeout);
        }
    }

    private static Task SendAsync(CommandProcessor processor, MyCommand command, bool useAsync) =>
        useAsync ? processor.SendAsync(command) : Task.Run(() => processor.Send(command));

    private CommandProcessor CreateProcessor(bool useAsync, Func<Task> handleAsync,
        OnceOnlyAction action = OnceOnlyAction.Throw, string contextKey = CONTEXT_KEY,
        InMemoryInbox? inbox = null, bool onceOnly = true)
    {
        inbox ??= _inbox;
        var registry = new SubscriberRegistry();
        if (useAsync)
            registry.RegisterAsync<MyCommand, ReceivedRequestHandlerAsync<MyCommand>>();
        else
            registry.Register<MyCommand, ReceivedRequestHandler<MyCommand>>();

        var factory = new SimpleHandlerFactory(
            type => type == typeof(UseInboxHandler<MyCommand>)
                ? new UseInboxHandler<MyCommand>(inbox)
                : new ReceivedRequestHandler<MyCommand>((_, _) => handleAsync().GetAwaiter().GetResult()),
            type => type == typeof(UseInboxHandlerAsync<MyCommand>)
                ? new UseInboxHandlerAsync<MyCommand>(inbox)
                : new ReceivedRequestHandlerAsync<MyCommand>((_, _) => handleAsync()));

        return new CommandProcessor(registry, factory, new InMemoryRequestContextFactory(),
            new PolicyRegistry(), new ResiliencePipelineRegistry<string>(), new InMemorySchedulerFactory(),
            inboxConfiguration: new InboxConfiguration(inbox, onceOnly: onceOnly, actionOnExists: action, context: _ => contextKey));
    }
}
