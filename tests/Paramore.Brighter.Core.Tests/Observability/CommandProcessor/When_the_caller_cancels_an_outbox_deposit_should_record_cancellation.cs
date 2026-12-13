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

using Microsoft.Extensions.Logging.Abstractions;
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
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly;
using Polly.Registry;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor;

[Collection("Observability")]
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
    private readonly InMemoryOutboxCircuitBreaker _breaker = new(NullLogger<InMemoryOutboxCircuitBreaker>.Instance);
    private readonly OutboxProducerMediator<Message, CommittableTransaction> _mediator;
    private readonly Brighter.CommandProcessor _processor;
    private readonly ResiliencePipelineRegistry<string> _pipelines = new();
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
        _pipelines.AddBrighterDefault();
        _mediator = new OutboxProducerMediator<Message, CommittableTransaction>(
            new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer> { [_topic] = _producer }),
            _pipelines, _mappers, new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(),
            _tracer, new FindPublicationByPublicationTopicOrRequestType(), NullLoggerFactory.Instance, _outbox, outboxCircuitBreaker: _breaker);
        _processor = new Brighter.CommandProcessor(new InMemoryRequestContextFactory(), new PolicyRegistry(),
            _pipelines, _mediator, new InMemorySchedulerFactory(NullLoggerFactory.Instance), NullLoggerFactory.Instance, tracer: _tracer);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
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
            await Assert.ThrowsAsync<ChannelFailureException>(() =>
                _processor.DepositPostAsync<MyEvent>([message], requestContext: context, cancellationToken: token));
        else
            await Assert.ThrowsAsync<ChannelFailureException>(() =>
                _processor.PostAsync(message, context, cancellationToken: token));

        // Assert
        Assert.Equal(0, _outbox.EntryCount);
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == (bulk ? "MyEvent create" : "MyEvent deposit")));
        AssertNoErrorLog();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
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
        Assert.Equal(message.Id, Assert.Single(_outbox.OutstandingMessages(TimeSpan.Zero, context)).Id);
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{_topic} publish"));
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear"));
        if (!sweep)
            AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} create"));
        AssertNoErrorLog();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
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
        Assert.Equal(first.Id, Assert.Single(_outbox.OutstandingMessages(TimeSpan.Zero, context)).Id);
        _producer.OnSending = null;
        _outbox.Add(next, context);
        await _mediator.ClearOutstandingFromOutboxAsync(2, TimeSpan.Zero, bulk, new RequestContext());

        // Assert
        Assert.Empty(_breaker.TrippedTopics);
        Assert.Empty(_outbox.OutstandingMessages(TimeSpan.Zero, context));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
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
        Assert.Empty(_breaker.TrippedTopics);
        Assert.Equal(message.Id, Assert.Single(_outbox.OutstandingMessages(TimeSpan.Zero, context)).Id);
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{_topic} publish"));
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear"));
        AssertNoErrorLog();

        _producer.OnSending = null;
        await _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, bulk, new RequestContext());
        Assert.Empty(_outbox.OutstandingMessages(TimeSpan.Zero, context));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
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
        var thrown = await Record.ExceptionAsync(() => _mediator.ClearOutstandingFromOutboxAsync(1, TimeSpan.Zero, true, context));

        // Assert
        Assert.Same(fault, thrown);
        var producer = Assert.Single(_spans, s => s.DisplayName == $"{_topic} publish");
        Assert.Equal(ActivityStatusCode.Error, producer.Status);
        Assert.Single(producer.Events, e => e.Name == "exception");
        Assert.DoesNotContain(producer.Events, e => e.Name == "paramore.brighter.cancelled");
        var clear = Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear");
        Assert.Equal(ActivityStatusCode.Error, clear.Status);
        Assert.Equal(message.Id, Assert.Single(_outbox.OutstandingMessages(TimeSpan.Zero, context)).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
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
        Assert.Equal(ActivityStatusCode.Unset, parent.Status);
        Assert.DoesNotContain(parent.Events, e => e.Name is "exception" or "paramore.brighter.cancelled");
        var clear = Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ClearMessages} clear");
        Assert.Equal(parent.SpanId, clear.ParentSpanId);
        if (callerCancels)
            AssertCancelled(clear);
        else
        {
            Assert.Equal(ActivityStatusCode.Error, clear.Status);
            Assert.Contains(_topic, _breaker.TrippedTopics);
        }
    }

    [Fact]
    public async Task When_the_caller_cancels_archiving_should_record_cancellation()
    {
        // Arrange
        using var logs = TestCorrelator.CreateContext();
        var archiver = new OutboxArchiver<Message, CommittableTransaction>(_outbox, new InMemoryArchiveProvider(), loggerFactory: NullLoggerFactory.Instance, tracer: _tracer);
        _caller.Cancel();

        // Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => archiver.ArchiveAsync(TimeSpan.Zero, cancellationToken: _caller.Token));

        // Assert
        AssertCancelled(Assert.Single(_spans, s => s.DisplayName == $"{BrighterSemanticConventions.ArchiveMessages} archive"));
        AssertNoErrorLog();
    }

    private static void AssertCancelled(Activity span)
    {
        Assert.Equal(ActivityStatusCode.Unset, span.Status);
        Assert.Single(span.Events, e => e.Name == "paramore.brighter.cancelled");
        Assert.DoesNotContain(span.Events, e => e.Name == "exception");
        Assert.Null(span.GetTagItem("error.type"));
    }

    private static void AssertNoErrorLog()
        => Assert.DoesNotContain(TestCorrelator.GetLogEventsFromCurrentContext(), e => e.Level >= LogEventLevel.Error);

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
