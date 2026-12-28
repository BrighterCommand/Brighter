#region Licence

/* The MIT License (MIT)
Copyright © 2026 Tom Longhurst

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
using System.Diagnostics;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using RabbitMQ.Client;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class RmqDisposeBufferedConsumerTests
{
    [Test]
    public async Task When_disposing_a_consumer_with_buffered_messages_should_return_them_before_closing_the_channel()
    {
        //Arrange
        var queueName = new ChannelName(Guid.NewGuid().ToString());
        var routingKey = new RoutingKey(queueName.Value);
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var operations = new ConcurrentQueue<string>();
        var factory = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        await using var adminConnection = await factory.CreateConnectionAsync();
        await using var adminChannel = await adminConnection.CreateChannelAsync();
        await using var producer = new RmqMessageProducer(connection);
        var consumer = new SlowNackRmqConsumer(connection, queueName, routingKey, operations, batchSize: 3);

        try
        {
            await consumer.ReceiveAsync(TimeSpan.Zero);
            for (var i = 0; i < 3; i++)
            {
                await producer.SendAsync(CreateMessage(routingKey));
            }

            await WaitForReadyMessages(adminChannel, queueName, 0);

            //Act
            consumer.Dispose();

            //Assert
            await Assert.That(operations).IsEquivalentTo([nameof(IChannel.BasicNackAsync), nameof(IChannel.BasicNackAsync), nameof(IChannel.BasicNackAsync), nameof(IChannel.CloseAsync)], CollectionOrdering.Matching);
            await WaitForReadyMessages(adminChannel, queueName, 3);
        }
        finally
        {
            await adminChannel.QueueDeleteAsync(queueName.Value);
        }
    }

    [Test]
    public async Task When_disposing_a_consumer_with_buffered_messages_should_return_them_before_closing_the_channel_async()
    {
        //Arrange
        var queueName = new ChannelName(Guid.NewGuid().ToString());
        var routingKey = new RoutingKey(queueName.Value);
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var operations = new ConcurrentQueue<string>();
        var factory = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        await using var adminConnection = await factory.CreateConnectionAsync();
        await using var adminChannel = await adminConnection.CreateChannelAsync();
        await using var producer = new RmqMessageProducer(connection);
        var consumer = new SlowNackRmqConsumer(connection, queueName, routingKey, operations, batchSize: 3);

        try
        {
            await consumer.ReceiveAsync(TimeSpan.Zero);
            for (var i = 0; i < 3; i++)
            {
                await producer.SendAsync(CreateMessage(routingKey));
            }

            await WaitForReadyMessages(adminChannel, queueName, 0);

            //Act
            await consumer.DisposeAsync();

            //Assert
            await Assert.That(operations).IsEquivalentTo([nameof(IChannel.BasicNackAsync), nameof(IChannel.BasicNackAsync), nameof(IChannel.BasicNackAsync), nameof(IChannel.CloseAsync)], CollectionOrdering.Matching);
            await WaitForReadyMessages(adminChannel, queueName, 3);
        }
        finally
        {
            await adminChannel.QueueDeleteAsync(queueName.Value);
        }
    }

    private static Message CreateMessage(RoutingKey routingKey)
        => new(new MessageHeader(Id.Random(), routingKey, MessageType.MT_COMMAND), new MessageBody("buffered"));

    private static async Task WaitForReadyMessages(IChannel channel, ChannelName queueName, uint expected)
    {
        var elapsed = Stopwatch.StartNew();
        while ((await channel.QueueDeclarePassiveAsync(queueName.Value)).MessageCount != expected && elapsed.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(50);
        }

        await Assert.That((await channel.QueueDeclarePassiveAsync(queueName.Value)).MessageCount).IsEqualTo(expected);
    }
}
