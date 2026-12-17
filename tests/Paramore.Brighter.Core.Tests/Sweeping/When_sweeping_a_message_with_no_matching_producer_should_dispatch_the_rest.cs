#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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
using System.Threading.Tasks;
using System.Transactions;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Polly.Registry;
using Serilog.Events;
using Serilog.Sinks.TestCorrelator;
using Xunit;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Sweeping;

public class SweepWithNoMatchingProducerTests
{
    private static readonly TimeSpan s_minimumAge = TimeSpan.FromSeconds(5);

    private readonly RoutingKey _routableTopic = new("Sweep.Routable");
    private readonly RoutingKey _unroutableTopic = new("Sweep.No.Producer");
    private readonly FakeTimeProvider _timeProvider = new();
    private readonly InternalBus _bus = new();
    private readonly InMemoryOutbox _outbox;
    private readonly InMemoryOutboxCircuitBreaker _circuitBreaker = new();

    public SweepWithNoMatchingProducerTests()
    {
        _outbox = new InMemoryOutbox(_timeProvider) { Tracer = new BrighterTracer(_timeProvider) };
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_sweeping_a_message_with_no_matching_producer_should_dispatch_the_rest(bool useBulk)
    {
        //Arrange
        var unroutable = await AddOutstandingMessage(_unroutableTopic);
        var routable = await AddOutstandingMessage(_routableTopic);
        var sweeper = CreateSweeper(CreateMediator(RegistryWithRoutableTopic()), useBulk);

        //Act
        await sweeper.SweepAsync();

        //Assert
        Assert.Equal(routable.Id, Assert.Single(_bus.Stream(_routableTopic)).Id);
        Assert.Equal(_unroutableTopic, Assert.Single(_circuitBreaker.TrippedTopics));

        var outstanding = await _outbox.OutstandingMessagesAsync(TimeSpan.Zero, new RequestContext());
        Assert.Equal(unroutable.Id, Assert.Single(outstanding).Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_sweeping_a_message_with_no_matching_producer_should_log_an_error_naming_the_topic(bool useBulk)
    {
        //Arrange
        await AddOutstandingMessage(_unroutableTopic);
        var sweeper = CreateSweeper(CreateMediator(RegistryWithRoutableTopic()), useBulk);
        using var logs = TestCorrelator.CreateContext();

        //Act
        await sweeper.SweepAsync();

        //Assert
        var error = Assert.Single(
            TestCorrelator.GetLogEventsFromCurrentContext(), e => e.Level == LogEventLevel.Error);
        Assert.Contains(_unroutableTopic.Value, error.RenderMessage());
        Assert.IsType<ConfigurationException>(error.Exception);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task When_sweeping_with_an_empty_producer_registry_should_still_throw(bool useBulk)
    {
        //Arrange
        await AddOutstandingMessage(_unroutableTopic);
        var emptyRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>());
        var sweeper = CreateSweeper(CreateMediator(emptyRegistry), useBulk);

        //Act
        var exception = await Record.ExceptionAsync(() => sweeper.SweepAsync());

        //Assert
        Assert.IsType<ConfigurationException>(exception);
    }

    [Fact]
    public async Task When_explicitly_clearing_a_message_with_no_matching_producer_should_still_throw()
    {
        //Arrange
        var unroutable = await AddOutstandingMessage(_unroutableTopic);
        var mediator = CreateMediator(RegistryWithRoutableTopic());

        //Act
        var exception = await Record.ExceptionAsync(
            () => mediator.ClearOutboxAsync([unroutable.Id], new RequestContext()));

        //Assert
        Assert.IsType<ConfigurationException>(exception);
        Assert.Empty(_circuitBreaker.TrippedTopics);
    }

    private async Task<Message> AddOutstandingMessage(RoutingKey topic)
    {
        var message = new Message(
            new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, timeStamp: _timeProvider.GetUtcNow()),
            new MessageBody("test"));
        await _outbox.AddAsync(message, new RequestContext());
        _timeProvider.Advance(s_minimumAge + s_minimumAge);
        return message;
    }

    private ProducerRegistry RegistryWithRoutableTopic() =>
        new(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [_routableTopic] = new InMemoryMessageProducer(_bus, new Publication { Topic = _routableTopic })
        });

    private OutboxProducerMediator<Message, CommittableTransaction> CreateMediator(ProducerRegistry producerRegistry) =>
        new(
            producerRegistry,
            BrighterDefaultRegistry.On(new DelaySkippingTimeProvider()),
            new MessageMapperRegistry(
                new SimpleMessageMapperFactory(_ => throw new NotImplementedException()),
                new SimpleMessageMapperFactoryAsync(_ => throw new NotImplementedException())),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            new BrighterTracer(_timeProvider),
            new FindPublicationByPublicationTopicOrRequestType(),
            _outbox,
            outboxCircuitBreaker: _circuitBreaker,
            timeProvider: _timeProvider);

    private static OutboxSweeper CreateSweeper(IAmAnOutboxProducerMediator mediator, bool useBulk) =>
        new(s_minimumAge, mediator, new InMemoryRequestContextFactory(), useBulk: useBulk);
}
