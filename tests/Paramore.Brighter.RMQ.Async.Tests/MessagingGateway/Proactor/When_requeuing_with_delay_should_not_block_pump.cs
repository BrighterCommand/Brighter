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
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using Xunit;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.Proactor;

/// <summary>The native scheduler accepts a delayed retry without blocking the message pump for the delay.</summary>
[Trait("Category", "RMQ")]
public class RmqMessageConsumerDelayTestsAsync : IAsyncDisposable
{
    private readonly IAmAMessageProducerAsync _messageProducer;
    private readonly IAmAChannelAsync _channel;
    private readonly Message _message;

    public RmqMessageConsumerDelayTestsAsync()
    {
        //Arrange
        var rmqConnection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };

        var topic = new RoutingKey(Guid.NewGuid().ToString());
        var queueName = new ChannelName(Guid.NewGuid().ToString());

        _message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), topic, MessageType.MT_COMMAND),
            new MessageBody("test content for delay requeue"));

        _messageProducer = new RmqMessageProducer(rmqConnection, loggerFactory: NullLoggerFactory.Instance);

        var subscription = new RmqSubscription(
            subscriptionName: new SubscriptionName("rmq-delay-producer-test"),
            channelName: queueName,
            routingKey: topic,
            requestType: typeof(MyCommand),
            messagePumpType: MessagePumpType.Proactor);

        _channel = new ChannelFactory(new RmqMessageConsumerFactory(rmqConnection, loggerFactory: NullLoggerFactory.Instance))
            .CreateAsyncChannel(subscription);

        new QueueFactory(rmqConnection, queueName, new RoutingKeys(topic), isDurable: subscription.IsDurable)
            .CreateAsync()
            .GetAwaiter()
            .GetResult();
    }

    [Fact]
    public async Task When_requeuing_with_delay_should_not_block_pump()
    {
        //Arrange
        await _messageProducer.SendAsync(_message);
        var received = await _channel.ReceiveAsync(TimeSpan.FromMilliseconds(10000));
        Assert.False(received.IsEmpty);

        //Act
        var stopwatch = Stopwatch.StartNew();
        var result = await _channel.RequeueAsync(received, TimeSpan.FromSeconds(5));
        stopwatch.Stop();

        //Assert
        Assert.True(result, "Requeue should succeed");

        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2),
            $"Requeue should not block with Task.Delay; took {stopwatch.Elapsed.TotalSeconds:F1}s");

        var requeued = await _channel.ReceiveAsync(TimeSpan.FromMilliseconds(10000));
        Assert.Equal(_message.Body.Value, requeued.Body.Value);
    }

    public async ValueTask DisposeAsync()
    {
        _channel.Dispose();
        await _messageProducer.DisposeAsync();
    }
}
