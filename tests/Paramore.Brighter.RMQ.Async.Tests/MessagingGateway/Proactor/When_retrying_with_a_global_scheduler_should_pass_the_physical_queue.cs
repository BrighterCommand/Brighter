#region Licence
/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.Proactor;

[Trait("Category", "RMQ")]
public class RmqGlobalRetrySchedulerTests : IAsyncDisposable
{
    private readonly RmqMessageProducer _messageProducer;
    private readonly RmqMessagingGatewayConnection _connection;
    private readonly RmqMessageConsumer _consumer;
    private readonly RecordingRequeueSchedulerAsync _scheduler;
    private readonly Message _message;
    private readonly ChannelName _queue = new(Guid.NewGuid().ToString());

    public RmqGlobalRetrySchedulerTests()
    {
        _connection = new RmqMessagingGatewayConnection
        {
            RequeueScheduler = RequeueSchedulerMode.Global,
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };

        var topic = new RoutingKey(Guid.NewGuid().ToString());

        _message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), topic, MessageType.MT_COMMAND),
            new MessageBody("test content for scheduler injection"));

        _messageProducer = new RmqMessageProducer(_connection, loggerFactory: NullLoggerFactory.Instance);

        _scheduler = new RecordingRequeueSchedulerAsync();

        _consumer = new RmqMessageConsumer(
            _connection,
            _queue,
            topic,
            isDurable: true,
            scheduler: _scheduler, loggerFactory: NullLoggerFactory.Instance);

        new QueueFactory(_connection, _queue, new RoutingKeys(topic))
            .CreateAsync()
            .GetAwaiter()
            .GetResult();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task When_retrying_with_a_global_scheduler_should_pass_the_physical_queue(int seconds)
    {
        //Arrange
        await _messageProducer.SendAsync(_message);
        var received = Assert.Single(await _consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(_message.Id, received.Id);
        var delay = TimeSpan.FromSeconds(seconds);

        //Act
        var accepted = await _consumer.RequeueAsync(received, delay);

        //Assert
        Assert.True(accepted);
        Assert.Equal(_queue, _scheduler.Queue);
        Assert.Equal(delay, _scheduler.Delay);
        Assert.Same(received, _scheduler.Message);
        Assert.Equal(_message.Header.Topic, received.Header.Topic);
    }

    [Fact]
    public async Task When_cancelling_before_acceptance_should_preserve_the_original()
    {
        //Arrange
        await _messageProducer.SendAsync(_message);
        var received = Assert.Single(await _consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));

        //Act
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _consumer.RequeueAsync(received, TimeSpan.Zero, new CancellationToken(canceled: true)));

        //Assert
        Assert.Null(_scheduler.Message);
        await _consumer.NackAsync(received);
        Assert.Equal(_message.Id, Assert.Single(await _consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).Id);
    }

    [Fact]
    public async Task When_acknowledgement_fails_after_acceptance_should_preserve_both_deliveries()
    {
        //Arrange
        await _messageProducer.SendAsync(_message);
        var original = Assert.Single(await _consumer.ReceiveAsync(TimeSpan.FromSeconds(5)));
        _scheduler.Accept = async (message, destination, delay, token) =>
        {
            await _messageProducer.RequeueAsync(message, destination, delay, token);
            await _consumer.DisposeAsync();
        };

        //Act
        await Assert.ThrowsAsync<ChannelFailureException>(() => _consumer.RequeueAsync(original, TimeSpan.Zero));

        //Assert
        await using var recovery = new RmqMessageConsumer(_connection, _queue, _message.Header.Topic,
            isDurable: true, makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance);
        var ids = new HashSet<Id>();
        for (var i = 0; i < 2; i++)
        {
            var delivery = Assert.Single(await recovery.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.False(delivery.IsEmpty);
            ids.Add(delivery.Id);
            if (delivery.Id != original.Id)
                Assert.Equal(original.Id.Value, delivery.Header.Bag[Message.OriginalMessageIdHeaderName]);
            await recovery.AcknowledgeAsync(delivery);
        }
        Assert.Equal(2, ids.Count);
        Assert.Contains(original.Id, ids);
    }

    public async ValueTask DisposeAsync()
    {
        _consumer.Dispose();
        await _messageProducer.DisposeAsync();
    }
}
