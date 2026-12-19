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

using System.Net.Mime;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class JsonWireSettlementTests
{
    [Fact]
    public void When_projecting_application_json_should_protect_settlement_and_preserve_business_fields()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("metadata", "subject"));
        var topic = new RoutingKey("orders");
        var source = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "sale"), new MessageBody("{}"));
        string[] localKeys = ["ReceiptHandle", Message.DeliveryTagHeaderName, Message.RedeliveredHeaderName, Message.ProducerTopicHeaderName];
        foreach (var key in localKeys)
            source.Header.Bag[key] = "local";
        source.Header.Bag["partner"] = "keep";

        //Act
        var payload = JsonNode.Parse(JsonWireMessage.Write(source, mapping))!.AsObject();

        //Assert
        var bag = payload["$brighter"]!["header"]!["bag"]!.AsObject();
        foreach (var key in localKeys)
        {
            Assert.False(bag.ContainsKey(key));
            Assert.Equal("local", source.Header.Bag[key]);
            bag[key] = "foreign";
        }

        var decoded = JsonWireMessage.Read(payload.ToJsonString(), topic, mapping);
        Assert.Equal("sale", decoded.Header.Subject);
        Assert.Equal("keep", decoded.Header.Bag["partner"]);
        foreach (var key in localKeys)
            Assert.False(decoded.Header.Bag.ContainsKey(key));
    }

    [Fact]
    public void When_foreign_order_contains_header_and_body_should_retain_application_fields()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("metadata", "subject"));
        var wire = """{"header":{"messageId":"business"},"body":{"value":"delivered"},"metadata":{"subject":"sale"}}""";

        //Act
        var decoded = JsonWireMessage.Read(wire, new RoutingKey("orders"), mapping);

        //Assert
        Assert.Equal("sale", decoded.Header.Subject);
        using var business = JsonDocument.Parse(decoded.Body.Value);
        Assert.Equal("business", business.RootElement.GetProperty("header").GetProperty("messageId").GetString());
    }

    [Fact]
    public void When_a_legacy_envelope_has_non_json_content_should_restore_its_other_mappings()
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.Subject, WireTarget.Body("meta", "subject"))
            .Map(WireField.CorrelationId, WireTarget.Bag("partner-order"));
        var topic = new RoutingKey("orders");
        var source = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "legacy"),
            new MessageBody("the old system sends text"));
        source.Header.Bag["partner-order"] = "order-42";

        //Act
        var decoded = JsonWireMessage.Read(JsonWireMessage.Write(source, null), topic, mapping);

        //Assert
        Assert.Equal(source.Id, decoded.Id);
        Assert.Equal("legacy", decoded.Header.Subject);
        Assert.Equal("order-42", decoded.Header.CorrelationId.Value);
        Assert.Equal(source.Body.Value, decoded.Body.Value);
    }

    [Fact]
    public void When_a_rule_targets_reserved_json_metadata_should_reject_the_plan()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("$brighter", "subject"));

        //Act
        var error = Record.Exception(() => JsonWireMessage.Validate(mapping));

        //Assert
        Assert.IsType<ConfigurationException>(error);
    }

    [Fact]
    public void When_header_and_body_have_different_content_types_should_restore_the_body_metadata()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject"));
        var topic = new RoutingKey("orders");
        var source = new Message(new MessageHeader(Id.Random(), topic, MessageType.MT_EVENT, subject: "sale"),
            new MessageBody("{}", new ContentType("application/vnd.order+json"), CharacterEncoding.ASCII));

        //Act
        var decoded = JsonWireMessage.Read(JsonWireMessage.Write(source, mapping), topic, mapping);

        //Assert
        Assert.Equal(source.Body.ContentType!.ToString(), decoded.Body.ContentType!.ToString());
        Assert.Equal(CharacterEncoding.ASCII, decoded.Body.CharacterEncoding);
    }
}
