#region Licence
/* The MIT License (MIT)
Copyright © 2026 Sanzar Rehman <47343673+SanzarRehman@users.noreply.github.com>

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

namespace Paramore.Brighter.Core.Tests.Confirmation;

public class InMemoryProducerConfirmationTopicTests
{
    private static readonly RoutingKey s_topic = new("Confirmation.Topic.Published");
    private static readonly RoutingKey s_deadLetterTopic = new("Confirmation.Topic.Published.dlq");

    [Test]
    public async Task When_a_consumer_rejects_before_a_sync_confirmation_should_confirm_the_published_topic()
    {
        // Arrange
        var producer = new InMemoryMessageProducer(
            new RejectingOnEnqueueBus(s_deadLetterTopic), new Publication { Topic = s_topic });
        PublishConfirmationResult? confirmation = null;
        producer.OnMessagePublished += result => confirmation = result;

        // Act
        producer.Send(CreateMessage());

        // Assert
        await Assert.That(confirmation).IsNotNull();
        await Assert.That(confirmation.Success).IsTrue();
        await Assert.That(confirmation.Topic).IsEqualTo(s_topic);
    }

    [Test]
    public async Task When_a_consumer_rejects_before_an_async_confirmation_should_confirm_the_published_topic()
    {
        // Arrange
        var producer = new InMemoryMessageProducer(
            new RejectingOnEnqueueBus(s_deadLetterTopic), new Publication { Topic = s_topic })
        {
            UseAsyncPublishConfirmation = true
        };
        var confirmed = new TaskCompletionSource<PublishConfirmationResult>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        producer.OnMessagePublished += result => confirmed.TrySetResult(result);

        // Act
        producer.Send(CreateMessage());
        var confirmation = await confirmed.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await producer.DisposeAsync();

        // Assert
        await Assert.That(confirmation.Success).IsTrue();
        await Assert.That(confirmation.Topic).IsEqualTo(s_topic);
    }

    private static Message CreateMessage() => new(
        new MessageHeader(Id.Random(), s_topic, MessageType.MT_EVENT),
        new MessageBody("test"));

    /// <summary>
    /// Stands in for a consumer that receives and rejects the message as soon as it reaches the bus:
    /// <see cref="InMemoryMessageConsumer"/>'s reject rewrites the shared header's topic to its dead-letter topic.
    /// </summary>
    private sealed class RejectingOnEnqueueBus(RoutingKey deadLetterTopic) : IAmABus
    {
        private readonly InternalBus _inner = new();

        public void Enqueue(Message message, TimeSpan? timeout = null)
        {
            _inner.Enqueue(message, timeout);
            message.Header.Topic = deadLetterTopic;
        }

        public Message Dequeue(RoutingKey topic, TimeSpan? timeout = null) => _inner.Dequeue(topic, timeout);

        public IEnumerable<Message> Stream(RoutingKey topic) => _inner.Stream(topic);
    }
}
