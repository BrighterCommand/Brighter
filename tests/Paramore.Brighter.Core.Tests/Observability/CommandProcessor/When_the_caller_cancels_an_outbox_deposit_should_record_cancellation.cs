#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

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

#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Transactions;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly;
using Polly.Registry;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor;

[NotInParallel]
public class OutboxCancellationTracingTests : IDisposable
{
    private readonly List<Activity> _spans = [];
    private readonly TracerProvider _provider;
    private readonly BrighterTracer _tracer = new();
    private readonly CancellationTokenSource _caller = new();
    private readonly ResilienceContext _resilience;
    private readonly RoutingKey _topic = new("cancel-outbox");
    private readonly InMemoryCancellationOutbox _outbox = new(TimeProvider.System);
    private readonly InMemoryCancellationMessageProducer _producer;
    private readonly InMemoryOutboxCircuitBreaker _breaker = new();
    private readonly OutboxProducerMediator<Message, CommittableTransaction> _mediator;
    private readonly Brighter.CommandProcessor _processor;
    private readonly ResiliencePipelineRegistry<string> _pipelines = DefaultResiliencePipelines.SkippingRetryDelays();
    private readonly MessageMapperRegistry _mappers = new(null,
        new SimpleMessageMapperFactoryAsync(_ => new MyEventMessageMapperAsync()));

    public OutboxCancellationTracingTests()
    {
        _resilience = ResilienceContextPool.Shared.Get(_caller.Token);
        _provider = Sdk.CreateTracerProviderBuilder().AddSource(BrighterSemanticConventions.SourceName)
            .AddInMemoryExporter(_spans).Build();
        _producer = new InMemoryCancellationMessageProducer(new InternalBus(),
            new Publication { Topic = _topic, RequestType = typeof(MyEvent) });
        _mappers.RegisterAsync<MyEvent, MyEventMessageMapperAsync>();
        _mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { [_topic] = _producer }),
            _pipelines, _mappers, new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(),
            _tracer, new FindPublicationByPublicationTopicOrRequestType(), _outbox, outboxCircuitBreaker: _breaker);
        _processor = new Brighter.CommandProcessor(new InMemoryRequestContextFactory(), new PolicyRegistry(),
            _pipelines, _mediator, new InMemorySchedulerFactory(), tracer: _tracer);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    [Arguments(true, true)]
    public async Task When_the_caller_cancels_an_outbox_deposit_should_record_cancellation(bool bulk, bool contextOnly)
    {
        // Arrange
        using var logs = TestCorrelator.CreateContext();
        _outbox.OnAdding = _caller.Cancel;
        var message = new MyEvent();
        var context = new RequestContext { ResilienceContext = contextOnly ? _resilience : null };
        var token = contextOnly ? CancellationToken.None : _caller.Token;

        // Act
        if (bulk)
            await Assert.That(() =>
                _processor.DepositPostAsync<MyEvent>([message], requestContext: context, cancellationToken: token)).ThrowsExactly<ChannelFailureException>();
        else
            await Assert.That(() =>
                _processor.PostAsync(message, context, cancellationToken: token)).ThrowsExactly<ChannelFailureException>();

        // Assert
        await Assert.That(_outbox.EntryCount).IsEqualTo(0);
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == (bulk ? "MyEvent create" : "MyEvent deposit"))).HasSingleItem());
        await AssertNoErrorLog();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task When_the_caller_cancels_outbox_dispatch_should_record_cancellation(bool sweep, bool bulk)
    {
        // Arrange
        using var logs = TestCorrelator.CreateContext();
        var context = new RequestContext();
        var message = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("event"));
        _outbox.Add(message, context);
        _producer.OnSending = _caller.Cancel;

        // Act
        if (sweep)
            await _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, bulk, context, cancellationToken: _caller.Token);
        else
            await _processor.ClearOutboxAsync([message.Id], context, cancellationToken: _caller.Token);

        // Assert
        await Assert.That((await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem()).Id).IsEqualTo(message.Id);
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{_topic} publish")).HasSingleItem());
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear")).HasSingleItem());
        if (!sweep)
            await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} create")).HasSingleItem());
        await AssertNoErrorLog();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_a_send_is_cancelled_should_dispatch_the_same_topic_on_the_next_sweep(bool bulk)
    {
        // Arrange
        var context = new RequestContext();
        var first = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("first"));
        var next = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("next"));
        _outbox.Add(first, context);
        _producer.OnSending = _caller.Cancel;

        // Act
        await _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, bulk, context, cancellationToken: _caller.Token);
        await Assert.That((await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem()).Id).IsEqualTo(first.Id);
        _producer.OnSending = null;
        _outbox.Add(next, context);
        await _mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, bulk, new RequestContext());

        // Assert
        await Assert.That(_breaker.TrippedTopics).IsEmpty();
        await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_context_token_cancels_a_send_should_leave_the_topic_available_for_retry(bool bulk)
    {
        // Arrange
        using var logs = TestCorrelator.CreateContext();
        var context = new RequestContext { ResilienceContext = _resilience };
        var message = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("event"));
        _outbox.Add(message, context);
        _producer.OnSending = _caller.Cancel;

        // Act
        await _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, bulk, context);

        // Assert
        await Assert.That(_breaker.TrippedTopics).IsEmpty();
        await Assert.That((await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem()).Id).IsEqualTo(message.Id);
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{_topic} publish")).HasSingleItem());
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear")).HasSingleItem());
        await AssertNoErrorLog();

        _producer.OnSending = null;
        await _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, bulk, new RequestContext());
        await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).IsEmpty();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_batch_creation_fails_should_record_the_fault_on_the_producer_and_clear_spans(bool independentCancellation)
    {
        // Arrange
        var context = new RequestContext();
        var message = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("event"));
        _outbox.Add(message, context);
        Exception fault = independentCancellation
            ? new OperationCanceledException("producer deadline")
            : new InvalidOperationException("batch creation failed");
        _producer.OnCreatingBatches = () => throw fault;

        // Act
        var thrown = await TestExceptionRecorder.CaptureAsync(() => _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context));

        // Assert
        await Assert.That(thrown).IsSameReferenceAs(fault);
        var producer = await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{_topic} publish")).HasSingleItem();
        await Assert.That(producer.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That(System.Linq.Enumerable.Where(producer.Events, e => e.Name == "exception")).HasSingleItem();
        await Assert.That(System.Linq.Enumerable.Any(producer.Events, e => e.Name == "paramore.brighter.cancelled")).IsFalse();
        var clear = await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear")).HasSingleItem();
        await Assert.That(clear.Status).IsEqualTo(ActivityStatusCode.Error);
        await Assert.That((await Assert.That(_outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem()).Id).IsEqualTo(message.Id);
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_clearing_directly_should_keep_the_outcome_on_the_owned_spans(bool callerCancels)
    {
        // Arrange
        using var parent = new Activity("application request").SetIdFormat(ActivityIdFormat.W3C);
        parent.ActivityTraceFlags = ActivityTraceFlags.Recorded;
        parent.Start();
        var context = new RequestContext { Span = parent };
        var message = new Message(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT), new MessageBody("event"));
        _outbox.Add(message, context);
        _producer.OnSending = callerCancels ? _caller.Cancel : () => throw new InvalidOperationException("broker failed");

        // Act
        await _mediator.ClearOutboxAsync([message.Id], context, cancellationToken: _caller.Token);

        // Assert
        await Assert.That(parent.Status).IsEqualTo(ActivityStatusCode.Unset);
        await Assert.That(System.Linq.Enumerable.Any(parent.Events, e => e.Name is "exception" or "paramore.brighter.cancelled")).IsFalse();
        var clear = await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear")).HasSingleItem();
        await Assert.That(clear.ParentSpanId).IsEqualTo(parent.SpanId);
        if (callerCancels)
            await AssertCancelled(clear);
        else
        {
            await Assert.That(clear.Status).IsEqualTo(ActivityStatusCode.Error);
            await Assert.That(_breaker.TrippedTopics).Contains(_topic);
        }
    }

    [Test]
    public async Task When_the_caller_cancels_archiving_should_record_cancellation()
    {
        // Arrange
        using var logs = TestCorrelator.CreateContext();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(_outbox, new InMemoryArchiveProvider(), tracer: _tracer);
        _caller.Cancel();

        // Act
        await Assert.That(() => archiver.ArchiveAsync(TimeSpan.Zero, cancellationToken: _caller.Token)).Throws<OperationCanceledException>();

        // Assert
        await AssertCancelled(await Assert.That(System.Linq.Enumerable.Where(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ArchiveMessages} archive")).HasSingleItem());
        await AssertNoErrorLog();
    }

    private static async Task AssertCancelled(Activity span)
    {
        await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
        await Assert.That(System.Linq.Enumerable.Where(span.Events, e => e.Name == "paramore.brighter.cancelled")).HasSingleItem();
        await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "exception")).IsFalse();
        await Assert.That(span.GetTagItem("error.type")).IsNull();
    }

    private static async Task AssertNoErrorLog()
        => await Assert.That(System.Linq.Enumerable.Any(TestCorrelator.GetLogEventsFromCurrentContext(), e => e.Level >= LogEventLevel.Error)).IsFalse();

    public void Dispose()
    {
        _mediator.Dispose();
        _mappers.Dispose();
        _pipelines.Dispose();
        _tracer.Dispose();
        _provider.Dispose();
        ResilienceContextPool.Shared.Return(_resilience);
        _caller.Dispose();
    }
}
