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

#nullable enable

using System;
using System.Threading;
using Confluent.Kafka;
using Paramore.Brighter.MessagingGateway.Kafka;
using Xunit;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Trait("Category", "Kafka")]
[Collection("Kafka")]
public class KafkaSyncRetryPersistenceTests
{
    [Fact]
    public void When_synchronous_requeue_cannot_persist_should_leave_the_original_offset_available_for_nack()
    {
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var callingContext = SynchronizationContext.Current;
        SynchronizationContext? writerContext = null;
        subscription.MapToWire = (_, record) =>
        {
            writerContext = SynchronizationContext.Current;
            record.Value = new byte[2 * 1024 * 1024];
            return record;
        };
        var channel = provider.CreateChannel(subscription);
        var producer = provider.CreateProducer(provider.CreatePublication(topic));
        try
        {
            var source = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order"));
            producer.Send(source);
            var received = channel.Receive(TimeSpan.FromSeconds(20));
            var offset = Assert.IsType<TopicPartitionOffset>(received.Header.Bag[HeaderNames.PARTITION_OFFSET]);

            Assert.Throws<ChannelFailureException>(() => channel.Requeue(received));
            Assert.Same(callingContext, writerContext);
            Assert.Equal(offset, received.Header.Bag[HeaderNames.PARTITION_OFFSET]);
            channel.Nack(received);
            var redelivered = channel.Receive(TimeSpan.FromSeconds(20));
            Assert.Equal(offset, redelivered.Header.Bag[HeaderNames.PARTITION_OFFSET]);
            Assert.Equal(source.Id, redelivered.Id);
            channel.Acknowledge(redelivered);
        }
        finally
        {
            provider.CleanUp(producer, channel, []);
        }
    }
}
