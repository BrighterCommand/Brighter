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
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Text;
using MQTTnet;
using Paramore.Brighter.MQTT.Tests.MessagingGateway.Helpers.Server;
using Paramore.Brighter.MessagingGateway.MQTT;
using Xunit;

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Trait("Category", "MQTT")]
public class MqttDeclarativeWireMappingTests
{
    [Theory]
    [InlineData("mapped")]
    [InlineData("foreign")]
    [InlineData("legacy")]
    [InlineData("legacy-text")]
    [InlineData("bag")]
    [InlineData("foreign-id")]
    public async Task When_mapping_a_header_to_a_json_body_path_should_exchange_application_json(string input)
    {
        //Arrange
        var target = input == "bag" ? WireTarget.Bag("order-reference") : WireTarget.Body("metadata", "order");
        var plan = new WireMessageMapping().Map(WireField.CorrelationId, target);
        if (input == "foreign-id")
            plan = plan.Map(WireField.MessageId, WireTarget.Body("externalId"));
        var id = Id.Random();
        var correlationId = new Id(Guid.NewGuid().ToString("D").ToUpperInvariant());
        string? emitted = null;
        string ToWire(string wire)
        {
            emitted = wire;
            if (input == "foreign-id")
                return JsonSerializer.Serialize(new { sku = "A42", externalId = "partner-42", metadata = new { order = correlationId.Value } });
            if (input != "foreign")
                return wire;
            return JsonSerializer.Serialize(new { sku = "A42", metadata = new { order = correlationId.Value } });
        }
        using var server = MqttTestServer.CreateTestMqttServer(new MqttFactory())!;
        var config = new MqttMessagingGatewayConsumerConfiguration
        {
            Hostname = "127.0.0.1", Port = server.ServerPort, TopicPrefix = "orders", ClientID = "buyer"
        };
        var topic = new RoutingKey("placed");
        var subscription = new MqttSubscription<Command> { WireMapping = plan };
        await using var channel = new MqttMessageConsumerFactory(config).CreateAsync(subscription);
        var publication = new MqttPublication
        {
            WireMapping = input.StartsWith("legacy", StringComparison.Ordinal) ? null : plan,
            MapToWire = (_, packet) => new MqttApplicationMessageBuilder().WithTopic(packet.Topic)
                .WithPayload(ToWire(Encoding.UTF8.GetString(packet.PayloadSegment))).Build()
        };
        await using var producer = new MqttMessageProducer(new MqttMessagePublisher(
            new MqttMessagingGatewayProducerConfiguration { Hostname = config.Hostname, Port = config.Port, TopicPrefix = config.TopicPrefix }), publication);
        var message = new Message(new MessageHeader(id, topic, MessageType.MT_EVENT, correlationId: correlationId),
            new MessageBody(input == "legacy-text" ? "order A42" : """{"sku":"A42"}"""));
        try
        {
            //Act
            await producer.SendAsync(message);
            var received = Assert.Single(await channel.ReceiveAsync(TimeSpan.FromSeconds(4)));

            //Assert
            Assert.Equal(correlationId, received.Header.CorrelationId);
            Assert.Equal(topic, received.Header.Topic);
            if (input == "foreign-id")
                Assert.Equal("partner-42", received.Id.Value);
            else if (input == "foreign")
                Assert.False(Id.IsNullOrEmpty(received.Id));
            else
                Assert.Equal(id, received.Id);

            if (input == "bag")
                Assert.Contains("order-reference", emitted);
            else if (!input.StartsWith("legacy", StringComparison.Ordinal))
            {
                var payload = JsonNode.Parse(emitted!)!;
                Assert.Equal(correlationId.Value, (string?)payload["metadata"]!["order"]);
                Assert.Equal("A42", (string?)payload["sku"]);
            }

            Assert.True(await channel.RequeueAsync(received, TimeSpan.Zero));
            var retried = Assert.Single(await channel.ReceiveAsync(TimeSpan.FromSeconds(4)));
            Assert.Equal(received.Id, retried.Id);
            Assert.Equal(correlationId, retried.Header.CorrelationId);
            await channel.AcknowledgeAsync(retried);
        }
        finally
        {
            await channel.PurgeAsync();
        }
    }
}
