#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Linq;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using RabbitMQ.Client;
using Xunit;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.Reactor;

[Trait("Category", "RMQ")]
[Collection("RMQ")]
public class RmqRejectedRetryTests
{
    [Fact]
    public void When_the_broker_rejects_a_retry_should_leave_the_original_available_for_redelivery()
    {
        //Arrange
        var uri = new Uri("amqp://guest:guest@localhost:5672/%2f");
        var exchange = new Exchange(Guid.NewGuid().ToString(), durable: true);
        var connection = new RmqMessagingGatewayConnection { AmpqUri = new AmqpUriSpecification(uri), Exchange = exchange };
        var topic = new RoutingKey("accounting");
        var queue = new ChannelName(Guid.NewGuid().ToString());
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, topic);
        var original = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("invoice"));
        using var broker = new ConnectionFactory { Uri = uri }.CreateConnection();
        using var admin = broker.CreateModel();
        admin.ExchangeDeclare(exchange.Name, ExchangeType.Direct, durable: true);
        try
        {
            admin.QueueDeclare(queue.Value, durable: true, exclusive: false, autoDelete: false,
                arguments: new Dictionary<string, object> { ["x-max-length"] = 1, ["x-overflow"] = "reject-publish" });
            admin.QueueBind(queue.Value, exchange.Name, topic.Value);
            using var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance);
            producer.Send(original);

            admin.ConfirmSelect();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var consumer = new RmqMessageConsumer(connection, queue, topic, isDurable: true, batchSize: 1,
                    makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance);
                var received = consumer.Receive(TimeSpan.FromSeconds(5)).Single();
                Assert.Equal(original.Id, received.Id);
                admin.BasicPublish(string.Empty, queue.Value, mandatory: true, basicProperties: null, body: new byte[] { 1 });
                admin.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                Assert.Equal(1u, admin.MessageCount(queue.Value));

                //Act
                var error = Record.Exception(() => consumer.Requeue(received, TimeSpan.Zero));

                //Assert
                Assert.IsType<ChannelFailureException>(error);
                Assert.Equal(1u, admin.QueuePurge(queue.Value));
            }

            var context = new RequestContext();
            var pending = Assert.Single(outbox.OutstandingMessages(TimeSpan.Zero, context));
            using var recovery = new RmqMessageConsumer(connection, queue, topic, isDurable: true,
                makeChannels: OnMissingChannel.Assume, loggerFactory: NullLoggerFactory.Instance);
            var redelivered = recovery.Receive(TimeSpan.FromSeconds(5)).Single();
            Assert.Equal(original.Id, redelivered.Id);
            Assert.True(recovery.Requeue(redelivered, TimeSpan.Zero));
            var retry = Assert.Single(recovery.Receive(TimeSpan.FromSeconds(5)));
            Assert.Equal(pending.Id, retry.Id);
            recovery.Acknowledge(retry);
            Assert.Empty(outbox.OutstandingMessages(TimeSpan.Zero, context));
        }
        finally
        {
            admin.QueueDelete(queue.Value);
            admin.ExchangeDelete(exchange.Name);
        }
    }
}
