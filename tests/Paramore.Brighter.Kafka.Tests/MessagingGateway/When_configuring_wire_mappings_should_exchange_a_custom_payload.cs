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
using System.Diagnostics;
using System.Text;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Property("Category", "Kafka")]
[NotInParallel("Kafka")]
public class KafkaWireMappingTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_configuring_wire_mappings_should_exchange_a_custom_payload(bool exceedBrokerLimit)
    {
        //Arrange
        using var tracerProvider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("wire-mapping").SetIdFormat(ActivityIdFormat.W3C).Start();
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var publication = provider.CreatePublication(topic);
        publication.MapToWire = (message, wire) =>
        {
            wire.Headers.Remove(HeaderNames.MESSAGE_ID);
            wire.Headers.Remove(HeaderNames.CLOUD_EVENTS_TRACE_PARENT);
            wire.Headers.Remove("trace-context");
            wire.Headers.Add("trace-context", Encoding.UTF8.GetBytes(message.Header.TraceParent!.Value));
            wire.Value = Encoding.UTF8.GetBytes(message.Header.Subject!);
            return wire;
        };
        var failRetry = true;
        subscription.MapToWire = (message, wire) =>
        {
            if (failRetry)
            {
                if (!exceedBrokerLimit)
                    throw new FormatException("Cannot encode retry");
                wire.Value = new byte[2 * 1024 * 1024];
                return wire;
            }

            return publication.MapToWire(message, wire);
        };
        subscription.MapFromWire = wire =>
        {
            wire.Headers.Add(HeaderNames.CLOUD_EVENTS_TRACE_PARENT, wire.Headers.GetLastBytes("trace-context"));
            return new Confluent.Kafka.Message<string, byte[]>
            {
                Headers = wire.Headers,
                Key = wire.Key,
                Value = Encoding.UTF8.GetBytes($"decoded:{Encoding.UTF8.GetString(wire.Value)}")
            };
        };
        var sent = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "order-17"),
            new MessageBody("internal payload"));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(publication);
            producer.Span = activity;

            var confirmed = new TaskCompletionSource<PublishConfirmationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            ((ISupportPublishConfirmation)producer).OnMessagePublished += result => confirmed.TrySetResult(result);

            //Act
            await producer.SendAsync(sent);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            await Assert.That(received.Id).IsEqualTo(sent.Id);
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(activity.Id);
            await Assert.That(received.Body.Value).IsEqualTo("decoded:order-17");
            await Assert.That((await confirmed.Task.WaitAsync(TimeSpan.FromSeconds(10))).MessageId).IsEqualTo(sent.Id);
            if (exceedBrokerLimit)
                await Assert.That(() => channel.RequeueAsync(received)).ThrowsExactly<ChannelFailureException>();
            else
                await Assert.That(() => channel.RequeueAsync(received)).ThrowsExactly<FormatException>();
            await Assert.That(received.Header.Bag[HeaderNames.PARTITION_OFFSET]).IsTypeOf<Confluent.Kafka.TopicPartitionOffset>();
            failRetry = false;
            await Assert.That(await channel.RequeueAsync(received)).IsTrue();
            var retried = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));
            await Assert.That(retried.Body.Value).IsEqualTo("decoded:order-17");
            await channel.AcknowledgeAsync(retried);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}
