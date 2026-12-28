#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Paramore.Brighter.MessagingGateway.RMQ.Sync;
using Paramore.Brighter.RMQ.Sync.Tests.TestDoubles;
using OpenTelemetry;
using OpenTelemetry.Trace;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Sync.Tests.MessagingGateway;

[Property("Category", "RMQ")]
[NotInParallel("RMQ")]
public class RmqWireMappingTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_targeting_a_required_header_should_only_allow_its_own_field(bool bag)
    {
        //Arrange
        var target = bag ? WireTarget.Bag(HeaderNames.CLOUD_EVENTS_TYPE) : WireTarget.Attribute(HeaderNames.CLOUD_EVENTS_TYPE);
        var invalid = new WireMessageMapping().Map(WireField.Subject, target);
        var valid = new WireMessageMapping().Map(WireField.Type, target);

        //Act
        var invalidError = TestExceptionRecorder.Capture(() => new RmqPublication { WireMapping = invalid });
        var publication = new RmqPublication { WireMapping = valid };

        //Assert
        await Assert.That(invalidError).IsTypeOf<ConfigurationException>();
        await Assert.That(publication.WireMapping).IsSameReferenceAs(valid);
    }

    [Test]
    public async Task When_mapping_a_bag_and_attribute_to_the_same_native_header_should_reject_the_configuration()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Bag("alias"))
            .Map(WireField.CorrelationId, WireTarget.Attribute("alias"));

        //Act
        var error = TestExceptionRecorder.Capture(() => new RmqPublication { WireMapping = mapping });

        //Assert
        await Assert.That(error).IsTypeOf<ConfigurationException>();
    }

    [Test]
    public async Task When_mapping_to_a_delivery_tag_should_reject_the_configuration()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Attribute(Message.DeliveryTagHeaderName));

        //Act
        var error = TestExceptionRecorder.Capture(() => new RmqPublication { WireMapping = mapping });

        //Assert
        await Assert.That(error).IsTypeOf<ConfigurationException>();
    }

    [Test]
    public async Task When_the_writer_returns_an_empty_packet_should_fail_before_publishing()
    {
        //Arrange
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var topic = new RoutingKey("bad-wire");
        var publication = new RmqPublication { Topic = topic, MakeChannels = OnMissingChannel.Create, MapToWire = (_, _) => default };
        using var producer = new RmqMessageProducer(connection, publication);
        var message = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order"));

        //Act
        var error = TestExceptionRecorder.Capture(() => producer.Send(message));

        //Assert
        await Assert.That(error).IsTypeOf<WireMappingException>();
    }

    public enum MappingFailure
    {
        None,
        Exception,
        InvalidContentType
    }

    [Test]
    [Arguments(MappingFailure.None)]
    [Arguments(MappingFailure.Exception)]
    [Arguments(MappingFailure.InvalidContentType)]
    public async Task When_customizing_wire_messages_should_map_amqp_headers_and_body(MappingFailure failure)
    {
        //Arrange
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var name = $"wire-{Guid.NewGuid():N}";
        var topic = new RoutingKey(name);
        var mapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Attribute("partner-reference"));
        var mapped = new ConcurrentQueue<(object? Reference, string ExpectedReference)>();
        var publication = new RmqPublication
        {
            Topic = topic,
            WireMapping = mapping,
            MakeChannels = OnMissingChannel.Create,
            MapToWire = (brighter, wire) =>
            {
                mapped.Enqueue((wire.Properties.Headers!["partner-reference"], brighter.Header.CorrelationId.Value));
                if (failure == MappingFailure.Exception)
                    wire.Properties.MessageId = null;
                wire.Properties.Headers!["external-id"] = brighter.Id.Value;
                return new RmqWireMessage(wire.Properties, Encoding.UTF8.GetBytes("foreign body"));
            }
        };
        var subscription = new RmqSubscription(new SubscriptionName(name), new ChannelName(name), topic,
            requestType: typeof(MyCommand), messagePumpType: MessagePumpType.Reactor,
            makeChannels: OnMissingChannel.Create)
        {
            WireMapping = mapping,
            MapToWire = (brighter, wire) =>
            {
                mapped.Enqueue((wire.Properties.Headers!["partner-reference"], brighter.Header.CorrelationId.Value));
                wire.Properties.Headers!["external-id"] = brighter.Id.Value;
                return new RmqWireMessage(wire.Properties, Encoding.UTF8.GetBytes("retry body"));
            },
            MapFromWire = wire =>
            {
                if (failure == MappingFailure.Exception)
                {
                    wire.Properties.MessageId = "partially normalized id";
                    ((byte[])wire.Properties.Headers![HeaderNames.CLOUD_EVENTS_ID]!)[0] = 0;
                    if (System.Runtime.InteropServices.MemoryMarshal.TryGetArray(wire.Body, out var payload))
                        payload.Array![payload.Offset] = 0;
                    throw new FormatException("Unknown message format");
                }
                if (failure == MappingFailure.InvalidContentType)
                    wire.Properties.ContentType = "invalid mime type";
                var externalId = Encoding.UTF8.GetString((byte[])wire.Properties.Headers!["external-id"]!);
                var reference = Encoding.UTF8.GetString((byte[])wire.Properties.Headers!["partner-reference"]!);
                wire.Properties.Headers["partner-reference"] = Encoding.UTF8.GetBytes(reference + "-read");
                var body = Encoding.UTF8.GetString(wire.Body.ToArray());
                return new RmqWireMessage(wire.Properties, Encoding.UTF8.GetBytes($"{externalId}: {body}"));
            }
        };
        using var channel = new ChannelFactory(new RmqMessageConsumerFactory(connection)).CreateSyncChannel(subscription);
        using var producer = new RmqMessageProducer(connection, publication);
        var message = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT), new MessageBody("order"));
        message.Header.CorrelationId = new Id("order-17");

        try
        {
            //Act
            producer.Send(message);
            var received = ReceiveOrFail(channel);

            //Assert
            await AssertMappedReferencesAsync(mapped, 1);
            await Assert.That(received.Id).IsEqualTo(message.Id);
            await Assert.That(received.DeliveryTag > 0).IsTrue();
            if (failure != MappingFailure.None)
            {
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
                await Assert.That(received.Header.MessageType).IsEqualTo(MessageType.MT_UNACCEPTABLE);
#pragma warning restore CS0618
                await Assert.That(received.Body.Value).IsEqualTo("foreign body");
                channel.Acknowledge(received);
                return;
            }

            await Assert.That(received.Header.CorrelationId.Value).IsEqualTo("order-17-read");
            await Assert.That(message.Header.CorrelationId.Value).IsEqualTo("order-17");
            await Assert.That(received.Body.Value).IsEqualTo($"{message.Id.Value}: foreign body");
            await Assert.That(channel.Requeue(received)).IsTrue();
            var retry = ReceiveOrFail(channel);
            await AssertMappedReferencesAsync(mapped, 2);
            await Assert.That(retry.Body.Value).IsEqualTo($"{message.Id.Value}: retry body");
            await Assert.That(retry.Header.CorrelationId.Value).IsEqualTo("order-17-read-read");
            await Assert.That(retry.DeliveryTag).IsNotEqualTo(received.DeliveryTag);
            channel.Acknowledge(retry);
        }
        finally
        {
            // Deleting the queue first makes the broker cancel the consumer while Dispose is cancelling it.
            channel.Dispose();
            DeleteQueue(connection, name);
        }
    }

    private static async Task AssertMappedReferencesAsync(
        IReadOnlyCollection<(object? Reference, string ExpectedReference)> mapped, int expectedCount)
    {
        await Assert.That(mapped.Count).IsEqualTo(expectedCount);
        foreach (var (reference, expectedReference) in mapped)
        {
            await Assert.That(reference).IsEqualTo(expectedReference);
        }
    }

    [Test]
    public async Task When_mapping_trace_and_subject_should_round_trip_json_and_headers_without_native_callbacks()
    {
        //Arrange
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(new Uri("amqp://guest:guest@localhost:5672/%2f")),
            Exchange = new Exchange("paramore.brighter.exchange")
        };
        var name = $"wire-{Guid.NewGuid():N}";
        var topic = new RoutingKey(name);
        var mapping = new WireMessageMapping()
            .Map(WireField.TraceParent, WireTarget.Body("meta", "trace"))
            .Map(WireField.Type, WireTarget.Bag("order-type"))
            .Map(WireField.CorrelationId, WireTarget.Attribute("partner-reference"))
            .Map(WireField.Subject, WireTarget.Bag("order-subject"));
        var publication = new RmqPublication { Topic = topic, MakeChannels = OnMissingChannel.Create, WireMapping = mapping };
        var subscription = new RmqSubscription(new SubscriptionName(name), new ChannelName(name), topic,
            requestType: typeof(MyCommand), messagePumpType: MessagePumpType.Reactor, makeChannels: OnMissingChannel.Create)
        {
            WireMapping = mapping
        };
        using var source = new ActivitySource("RmqWireMapping");
        using var tracing = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).Build();
        using var span = source.StartActivity("publish");
        using var channel = new ChannelFactory(new RmqMessageConsumerFactory(connection)).CreateSyncChannel(subscription);
        using var producer = new RmqMessageProducer(connection, publication) { Span = span };
        var original = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "order"),
            new MessageBody("""{"order":17}"""));
        original.Header.Type = new CloudEventsType("order-event");
        original.Header.Bag[HeaderNames.CLOUD_EVENTS_TYPE] = "stale type";
        original.Header.Bag["partner-reference"] = "stale reference";
        original.Header.Bag[HeaderNames.CLOUD_EVENTS_TRACE_PARENT] = "stale trace";
        original.Header.Bag[HeaderNames.CLOUD_EVENTS_SUBJECT] = "stale subject";

        try
        {
            //Act
            producer.Send(original);
            var received = channel.Receive(TimeSpan.FromSeconds(5));

            //Assert
            await Assert.That(received.Header.TraceParent?.Value).IsEqualTo(span!.Id);
            await Assert.That(received.Header.Bag[HeaderNames.CLOUD_EVENTS_TYPE]).IsEqualTo("order-event");
            await Assert.That(received.Header.Subject).IsEqualTo("order");
            await Assert.That(received.Header.Bag["order-subject"]).IsEqualTo("order");
            await Assert.That(received.Header.Bag.ContainsKey("partner-reference")).IsFalse();
            await Assert.That(received.Header.Bag.ContainsKey(HeaderNames.CLOUD_EVENTS_TRACE_PARENT)).IsFalse();
            await Assert.That(received.Header.Bag.ContainsKey(HeaderNames.CLOUD_EVENTS_SUBJECT)).IsFalse();
            using var body = JsonDocument.Parse(received.Body.Memory);
            await Assert.That(body.RootElement.GetProperty("meta").GetProperty("trace").GetString()).IsEqualTo(span.Id);
            await Assert.That(body.RootElement.GetProperty("order").GetInt32()).IsEqualTo(17);
            await Assert.That(original.Body.Value).IsEqualTo("""{"order":17}""");
            channel.Acknowledge(received);
        }
        finally
        {
            // Deleting the queue first makes the broker cancel the consumer while Dispose is cancelling it.
            channel.Dispose();
            DeleteQueue(connection, name);
        }
    }

    private static Message ReceiveOrFail(IAmAChannelSync channel)
    {
        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < TimeSpan.FromSeconds(15))
        {
            var received = channel.Receive(TimeSpan.FromSeconds(1));
#pragma warning disable CS0618 // Message types still identify pump control signals.
            if (received is not null && received.Header is not null && received.Header.MessageType != MessageType.MT_NONE)
#pragma warning restore CS0618
                return received;
        }

        Assert.Fail("No message arrived on the channel within 15 seconds");
        return null!;
    }

    private static void DeleteQueue(RmqMessagingGatewayConnection connection, string name)
    {
        var factory = new ConnectionFactory { Uri = connection.AmpqUri.Uri };
        using var admin = factory.CreateConnection();
        using var adminChannel = admin.CreateModel();
        adminChannel.QueueDelete(name, ifUnused: false, ifEmpty: false);
    }
}
