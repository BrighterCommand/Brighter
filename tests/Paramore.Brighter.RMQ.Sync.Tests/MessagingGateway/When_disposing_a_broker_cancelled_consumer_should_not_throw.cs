#region Licence

/* The MIT License (MIT)
Copyright (c) 2026 Epi Lo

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
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using RabbitMQ.Client;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

public class RmqDisposeBrokerCancelledConsumerTests
{
    [Test]
    public async Task When_disposing_a_broker_cancelled_consumer_should_not_throw()
    {
        //Arrange
        var queueName = new ChannelName(Guid.NewGuid().ToString());
        var routingKey = new RoutingKey(queueName.Value);
        var connection = new RmqMessagingGatewayConnection
        {
            Name = "test",
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var operations = new ConcurrentQueue<string>();
        var (fakeChannel, channelState) = BrokerCancelledRmqChannel.Create(operations);
        var consumer = new BrokerCancelledRmqConsumer(connection, queueName, routingKey, fakeChannel);
        var channel = new Channel(queueName, routingKey, consumer);

        consumer.Receive(TimeSpan.Zero);
        channelState.BufferMessage(deliveryTag: 1);

        try
        {
            //Act
            channel.Dispose();

            //Assert
            await Assert.That(operations).IsEquivalentTo(
                [nameof(IModel.BasicNack), nameof(IModel.Abort)],
                CollectionOrdering.Matching);
        }
        finally
        {
            await channelState.WaitForCancelCallbackAsync();
        }
    }

    private sealed class BrokerCancelledRmqConsumer(
        RmqMessagingGatewayConnection connection,
        ChannelName queue,
        RoutingKey routingKey,
        IModel channel)
        : RmqMessageConsumer(connection, queue, routingKey, isDurable: false, makeChannels: OnMissingChannel.Assume)
    {
        protected override void ConnectToBroker(OnMissingChannel makeExchange)
        {
            Channel = channel;
        }
    }

    // Simulates RabbitMQ.Client 6.8.1 when the broker already cancelled the consumer:
    // BasicCancel throws NullReferenceException while OnCancel is still queued on another thread.
    public class BrokerCancelledRmqChannel : DispatchProxy
    {
        private static readonly TimeSpan s_cancelCallbackDelay = TimeSpan.FromMilliseconds(50);
        private static readonly TimeSpan s_continuationTimeout = TimeSpan.FromSeconds(5);

        private ConcurrentQueue<string> _operations = null!;
        private IBasicConsumer? _consumer;
        private string? _consumerTag;
        private Task _cancelTask = Task.CompletedTask;

        public static (IModel Channel, BrokerCancelledRmqChannel State) Create(ConcurrentQueue<string> operations)
        {
            var proxy = Create<IModel, BrokerCancelledRmqChannel>();
            var state = (BrokerCancelledRmqChannel)proxy;
            state._operations = operations;
            return (proxy, state);
        }

        public void BufferMessage(ulong deliveryTag)
        {
            _consumer!.HandleBasicDeliver(
                _consumerTag!,
                deliveryTag,
                redelivered: false,
                exchange: "paramore.brighter.exchange",
                routingKey: "test",
                properties: null!,
                body: new byte[] { 1 });
        }

        public Task WaitForCancelCallbackAsync() => _cancelTask;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case $"get_{nameof(IModel.IsClosed)}":
                    return false;
                case $"get_{nameof(IModel.IsOpen)}":
                    return true;
                case $"get_{nameof(IModel.ChannelNumber)}":
                    return 1;
                case $"get_{nameof(IModel.ContinuationTimeout)}":
                    return s_continuationTimeout;
                case nameof(IModel.BasicConsume):
                    var tag = (string)args![2]!;
                    var consumer = (IBasicConsumer)args[6]!;
                    _consumerTag = tag;
                    _consumer = consumer;
                    consumer.HandleBasicConsumeOk(tag);
                    return tag;
                case nameof(IModel.BasicCancel):
                    var cancelledTag = (string)args![0]!;
                    _cancelTask = Task.Run(() =>
                    {
                        Thread.Sleep(s_cancelCallbackDelay);
                        _consumer!.HandleBasicCancel(cancelledTag);
                    });
                    throw new NullReferenceException();
                case nameof(IModel.BasicNack):
                case nameof(IModel.Abort):
                    _operations.Enqueue(targetMethod.Name);
                    return null;
                case nameof(IModel.BasicQos):
                case nameof(IDisposable.Dispose):
                    return null;
                default:
                    throw new NotSupportedException($"Unexpected channel call: {targetMethod.Name}");
            }
        }
    }
}
