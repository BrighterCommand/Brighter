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
using System.Threading.Tasks;
using Confluent.Kafka;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Property("Category", "Kafka")]
[NotInParallel("Kafka")]
public class KafkaValueOnlyMappingTests
{
    [Test]
    public async Task When_a_wire_reader_returns_only_a_value_should_restore_the_body_field_and_commit_the_original_offset()
    {
        //Arrange
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        subscription.MapFromWire = record => new Confluent.Kafka.Message<string, byte[]> { Value = record.Value };
        subscription.WireMapping = new WireMessageMapping()
            .Map(WireField.Subject, WireTarget.Body("subject"))
            .Map(WireField.Bag("partner"), WireTarget.Attribute("partner-id"));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(provider.CreatePublication(topic));
            var header = new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT);
            await producer.SendAsync(new Message(header, new MessageBody("""{"subject":"order-42"}""")));
            await producer.SendAsync(new Message(header, new MessageBody("invalid JSON")));

            //Act
            var valid = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));
            var malformed = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            await Assert.That(valid.Header.Subject).IsEqualTo("order-42");
            await Assert.That(valid.Header.Bag.ContainsKey("partner")).IsFalse();
            var partition = new TopicPartition(topic.Value, new Partition(0));
            await Assert.That(valid.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsEqualTo(new TopicPartitionOffset(partition, 0));
#pragma warning disable CS0618 // The pump uses this signal to reject an unreadable delivery.
            await Assert.That(malformed.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
            await Assert.That(malformed.Body.Value).IsEqualTo("invalid JSON");
            await Assert.That(malformed.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsEqualTo(new TopicPartitionOffset(partition, 1));

            await channel.AcknowledgeAsync(valid);
            await channel.DisposeAsync();
            using var observer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
            {
                BootstrapServers = "localhost:9092", GroupId = subscription.GroupId
            }).Build();
            await Assert.That(await Assert.That(observer.Committed([partition], TimeSpan.FromSeconds(10))).HasSingleItem()).IsEqualTo(new TopicPartitionOffset(partition, 1));
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}
