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
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway;

[Property("Category", "Kafka")]
[NotInParallel("Kafka")]
public class KafkaClearedWireMappingTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_forwarding_a_mapped_message_should_remove_cleared_native_headers(bool retainTraceState)
    {
        //Arrange
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var publication = provider.CreatePublication(topic);
        var mapping = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Attribute("partner-reference"))
            .Map(WireField.TraceState, WireTarget.Bag(HeaderNames.CLOUD_EVENTS_TRACE_STATE));
        publication.WireMapping = mapping;
        subscription.WireMapping = mapping;
        bool aliasPresent = true;
        bool canonicalPresent = true;
        string? traceState = null;
        publication.MapToWire = (_, wire) =>
        {
            aliasPresent = wire.Headers.Any(header => header.Key == "partner-reference");
            canonicalPresent = wire.Headers.Any(header => string.Equals(header.Key, HeaderNames.CORRELATION_ID, StringComparison.OrdinalIgnoreCase));
            traceState = wire.Headers.TryGetLastBytes(HeaderNames.CLOUD_EVENTS_TRACE_STATE, out var state) ? Encoding.UTF8.GetString(state) : null;
            return wire;
        };

        IAmAChannelAsync? channel = null;
        IAmAMessageProducerAsync? producer = null;
        try
        {
            channel = await provider.CreateChannelAsync(subscription);
            producer = await provider.CreateProducerAsync(publication);
            var original = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT,
                correlationId: "original-order"), new MessageBody("order"));
            await producer.SendAsync(original);
            var received = await channel.ReceiveAsync(TimeSpan.FromSeconds(20));
            await Assert.That(received.Header.CorrelationId.Value).IsEqualTo("original-order");
            await channel.AcknowledgeAsync(received);

            var forward = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT,
                traceState: retainTraceState ? new TraceState("tenant=green") : null), received.Body);
            forward.Header.Bag["partner-reference"] = received.Header.Bag["partner-reference"];
            forward.Header.Bag[HeaderNames.CORRELATION_ID] = "old-canonical";
            forward.Header.Bag["correlationid"] = "old-lowercase-canonical";
            forward.Header.Bag[HeaderNames.CLOUD_EVENTS_TRACE_STATE] = "old=state";

            //Act
            await producer.SendAsync(forward);

            //Assert
            await Assert.That(aliasPresent).IsFalse();
            await Assert.That(canonicalPresent).IsFalse();
            await Assert.That(traceState).IsEqualTo(retainTraceState ? "tenant=green" : null);
            await Assert.That(forward.Header.Bag["partner-reference"]).IsEqualTo("original-order");
        }
        finally
        {
            await provider.CleanUpAsync(producer, channel, []);
        }
    }

    [Test]
    [Arguments("handledcount")]
    [Arguments("X-DELAY")]
    public async Task When_binding_a_case_variant_of_a_delivery_header_should_reject_the_configuration(string header)
    {
        //Arrange
        var publication = new KafkaPublication();
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Attribute(header));

        //Act
        void ConfigurePublication() => publication.WireMapping = mapping;

        //Assert
        await Assert.That(ConfigurePublication).ThrowsExactly<ConfigurationException>();
    }

    [Test]
    public async Task When_bag_and_attribute_bindings_share_a_native_header_should_reject_the_configuration()
    {
        //Arrange
        var provider = new KafkaClassicMessageGatewayProvider();
        var topic = provider.GetOrCreateRoutingKey();
        var subscription = provider.CreateSubscription(topic, provider.GetOrCreateChannelName(), OnMissingChannel.Create);
        var publication = provider.CreatePublication(topic);
        var mapping = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Attribute("same-name"))
            .Map(WireField.Subject, WireTarget.Bag("same-name"));
        //Act
        void ConfigurePublication() => publication.WireMapping = mapping;

        //Assert
        await Assert.That(ConfigurePublication).ThrowsExactly<ConfigurationException>();
        await Assert.That(() => subscription.WireMapping = mapping).ThrowsExactly<ConfigurationException>();
    }
}
