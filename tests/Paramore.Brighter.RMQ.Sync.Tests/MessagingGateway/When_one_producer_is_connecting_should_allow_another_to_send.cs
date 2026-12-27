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

using System;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway.TestDoubles;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class IndependentProducerTests
{
    [Test]
    public async Task When_one_producer_is_connecting_should_allow_another_to_send()
    {
        // Arrange
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        using var resume = new ManualResetEventSlim();
        using var first = new PausedProducer(connection, resume);
        using var second = new RmqMessageProducer(connection);
        var topic = new RoutingKey(Guid.NewGuid().ToString());
        Message CreateMessage() => new(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("payload"));
        var blocked = Task.Run(() => first.Send(CreateMessage()));
        Task independent = Task.CompletedTask;
        try
        {
            await first.Connecting.Task.WaitAsync(TimeSpan.FromSeconds(10));

            // Act
            independent = Task.Run(() => second.Send(CreateMessage()));

            // Assert
            await independent.WaitAsync(TimeSpan.FromSeconds(10));
            await Assert.That(blocked.IsCompleted).IsFalse();
        }
        finally
        {
            resume.Set();
            await Task.WhenAll(blocked, independent);
        }
    }
}
