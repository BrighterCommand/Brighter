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
using System.Security.Cryptography;
using Confluent.Kafka.Admin;
using Confluent.Kafka;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Property("Category", "Kafka")]
[NotInParallel("Kafka")]
public class KafkaDefaultRetryConfirmationTests
{
    [Test]
    public async Task When_the_broker_refuses_an_unmapped_retry_should_keep_the_original_offset_for_redelivery()
    {
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var channel = provider.CreateChannel(subscription);
        var producer = provider.CreateProducer(provider.CreatePublication(topic));
        try
        {
            var source = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order"));
            producer.Send(source);
            var received = channel.Receive(TimeSpan.FromSeconds(20));
            var offset = await Assert.That(received.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsTypeOf<TopicPartitionOffset>();

            using var admin = new AdminClientBuilder(new AdminClientConfig { BootstrapServers = "localhost:9092" }).Build();
            await admin.IncrementalAlterConfigsAsync(new()
            {
                [new ConfigResource { Type = ResourceType.Topic, Name = topic.Value }] =
                    [new ConfigEntry { Name = "max.message.bytes", Value = "8192", IncrementalOperation = AlterConfigOpType.Set }]
            });
            received.Body = new MessageBody(RandomNumberGenerator.GetBytes(128 * 1024));

            var error = await Assert.That(() => channel.Requeue(received)).ThrowsExactly<ChannelFailureException>();
            await Assert.That(error.Message).Contains("confirm persistence");
            await Assert.That(received.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsEqualTo(offset);
            channel.Nack(received);
            var redelivered = channel.Receive(TimeSpan.FromSeconds(20));
            await Assert.That(redelivered.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsEqualTo(offset);
            await Assert.That(redelivered.Id).IsEqualTo(source.Id);
            channel.Acknowledge(redelivered);
        }
        finally
        {
            provider.CleanUp(producer, channel, []);
        }
    }
}
