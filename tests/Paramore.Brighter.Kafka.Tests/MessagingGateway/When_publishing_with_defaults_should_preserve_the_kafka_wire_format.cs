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
using System.Text;
using System.Threading.Tasks;
using Confluent.Kafka;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[NotInParallel("Kafka")]
[Property("Category", "Kafka")]
public class DefaultKafkaWireFormatTests
{
    [Test]
    public async Task When_publishing_with_defaults_should_preserve_the_kafka_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7", subject: "invoice"), new MessageBody("order placed"));
        message.Header.Bag["tenant"] = "north";

        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        message.Header.Topic = topic;
        var channel = await provider.CreateChannelAsync(subscription);
        var producer = await provider.CreateProducerAsync(provider.CreatePublication(topic));
        try
        {
            using var observer = new ConsumerBuilder<string, byte[]>(new ConsumerConfig
            {
                BootstrapServers = "localhost:9092", GroupId = Guid.NewGuid().ToString()
            }).Build();
            observer.Assign(new TopicPartitionOffset(topic.Value, new Partition(0), Offset.Beginning));
            await producer.SendAsync(message);
            var packet = observer.Consume(TimeSpan.FromSeconds(15)).Message;

            await Assert.That(Encoding.UTF8.GetString(packet.Value)).IsEqualTo("order placed");
            await Assert.That(Encoding.UTF8.GetString(packet.Headers.GetLastBytes("MessageId"))).IsEqualTo("order-42");
            await Assert.That(Encoding.UTF8.GetString(packet.Headers.GetLastBytes("CorrelationId"))).IsEqualTo("batch-7");
            await Assert.That(Encoding.UTF8.GetString(packet.Headers.GetLastBytes("ce_subject"))).IsEqualTo("invoice");
            await Assert.That(Encoding.UTF8.GetString(packet.Headers.GetLastBytes("tenant"))).IsEqualTo("north");
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}
