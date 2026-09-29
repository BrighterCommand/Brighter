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

using System;
using System.Collections.Generic;
using System.Linq;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.Reactor;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class RmqRejectedRetryTests
{
    [Test]
    public async Task When_the_broker_rejects_a_retry_should_leave_the_original_available_for_redelivery()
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
            using var producer = new RmqMessageProducer(connection);
            producer.Send(original);

            admin.ConfirmSelect();
            for (var attempt = 0; attempt < 3; attempt++)
            {
                using var consumer = new RmqMessageConsumer(connection, queue, topic, isDurable: true, batchSize: 1,
                    makeChannels: OnMissingChannel.Assume);
                var received = consumer.Receive(TimeSpan.FromSeconds(5)).Single();
                await Assert.That(received.Id).IsEqualTo(original.Id);
                admin.BasicPublish(string.Empty, queue.Value, mandatory: true, basicProperties: null, body: new byte[] { 1 });
                admin.WaitForConfirmsOrDie(TimeSpan.FromSeconds(5));
                await Assert.That(admin.MessageCount(queue.Value)).IsEqualTo(1u);

                //Act
                var error = TestExceptionRecorder.Capture(() => consumer.Requeue(received, TimeSpan.Zero));

                //Assert
                await Assert.That(error).IsTypeOf<ChannelFailureException>();
                await Assert.That(admin.QueuePurge(queue.Value)).IsEqualTo(1u);
            }

            var context = new RequestContext();
            var pending = await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem();
            using var recovery = new RmqMessageConsumer(connection, queue, topic, isDurable: true,
                makeChannels: OnMissingChannel.Assume);
            var redelivered = recovery.Receive(TimeSpan.FromSeconds(5)).Single();
            await Assert.That(redelivered.Id).IsEqualTo(original.Id);
            await Assert.That(recovery.Requeue(redelivered, TimeSpan.Zero)).IsTrue();
            var retry = await Assert.That(recovery.Receive(TimeSpan.FromSeconds(5))).HasSingleItem();
            await Assert.That(retry.Id).IsEqualTo(pending.Id);
            recovery.Acknowledge(retry);
            await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).IsEmpty();
        }
        finally
        {
            admin.QueueDelete(queue.Value);
            admin.ExchangeDelete(exchange.Name);
        }
    }
}
