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
using System.Text.Json;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Property("Category", "Kafka")]
[NotInParallel("Kafka")]
public class KafkaDeclarativeWireMappingTests
{
    [Test]
    public async Task When_declaring_wire_fields_should_write_native_attributes_and_restore_a_trace_from_json()
    {
        //Arrange
        using var tracerProvider = Sdk.CreateTracerProviderBuilder().Build();
        using var activity = new Activity("wire-mapping").SetIdFormat(ActivityIdFormat.W3C).Start();
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var publication = provider.CreatePublication(topic);
        var mapping = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Attribute("order-reference"))
            .Map(WireField.Topic, WireTarget.Attribute("application-topic"))
            .Map(WireField.Subject, WireTarget.Bag("legacy-subject"))
            .Map(WireField.TraceParent, WireTarget.Body("metadata", "traceparent"));
        publication.WireMapping = mapping;
        subscription.WireMapping = mapping;
        string? nativeReference = null;
        string? nativeBody = null;
        bool carriedDefaultTrace = true;
        publication.MapToWire = (_, wire) =>
        {
            nativeReference = wire.Headers.TryGetLastBytes("order-reference", out var value) ? Encoding.UTF8.GetString(value) : null;
            carriedDefaultTrace = wire.Headers.TryGetLastBytes(HeaderNames.CLOUD_EVENTS_TRACE_PARENT, out var traceHeader);
            nativeBody = Encoding.UTF8.GetString(wire.Value);
            wire.Headers.Remove("order-reference");
            wire.Headers.Add("order-reference", null);
            wire.Headers.Add("order-reference", value);
            wire.Headers.Remove("application-topic");
            wire.Headers.Add("application-topic", "legacy-orders"u8.ToArray());
            return wire;
        };
        const string BODY = """{"quantity":2}""";
        var sent = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT,
            correlationId: "order-17", subject: "A12E6AF4-82CB-42BC-9BD4-1304BBD940FD"), new MessageBody(BODY));
        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(publication);
            producer.Span = activity;

            //Act
            await producer.SendAsync(sent);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));

            //Assert
            await Assert.That(nativeReference).IsEqualTo("order-17");
            await Assert.That(carriedDefaultTrace).IsFalse();
            using var json = JsonDocument.Parse(nativeBody!);
            await Assert.That(json.RootElement.GetProperty("metadata").GetProperty("traceparent").GetString()).IsEqualTo(activity.Id);
            await Assert.That(sent.Body.Value).IsEqualTo(BODY);
            await Assert.That(received.Header.CorrelationId.Value).IsEqualTo("order-17");
            await Assert.That(received.Header.Subject).IsEqualTo("A12E6AF4-82CB-42BC-9BD4-1304BBD940FD");
            await Assert.That(received.Header.Topic.Value).IsEqualTo("legacy-orders");
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(activity.Id);
            await Assert.That(await channel.RequeueAsync(received)).IsTrue();
            received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));
            await Assert.That(received.Header.Topic.Value).IsEqualTo("legacy-orders");
            await Assert.That(received.Header.CorrelationId.Value).IsEqualTo("order-17");
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(activity.Id);
            await channel.AcknowledgeAsync(received);
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }
}
