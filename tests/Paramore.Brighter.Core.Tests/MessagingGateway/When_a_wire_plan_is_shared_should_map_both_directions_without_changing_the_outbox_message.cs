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
using System.Collections.Generic;
using System.Text.Json;
using Paramore.Brighter.JsonConverters;
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class WireMessageMappingTests
{
    [Fact]
    public void When_dispatching_uuid_and_timestamp_bag_entries_from_the_outbox_should_write_canonical_strings()
    {
        //Arrange
        var storedBag = """{"partner-id":"C6E504CC-3D33-467D-BF9A-B34088DA6133","created":"2026-02-17T15:45:09Z"}""";
        var header = new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT)
        {
            Bag = JsonSerializer.Deserialize<Dictionary<string, object>>(storedBag, JsonSerialisationOptions.Options)!
        };
        header.Bag["offset"] = new DateTimeOffset(2026, 2, 17, 15, 45, 9, TimeSpan.FromHours(2));
        var source = new Message(header, new MessageBody("{}"));
        var mapping = new WireMessageMapping()
            .Map(WireField.Bag("partner-id"), WireTarget.Attribute("id"))
            .Map(WireField.Bag("created"), WireTarget.Attribute("created"))
            .Map(WireField.Bag("offset"), WireTarget.Attribute("offset"));

        //Act
        var projected = mapping.Write(source, out var attributes);
        var received = mapping.Read(projected, key => attributes[key]);

        //Assert
        Assert.IsType<Guid>(source.Header.Bag["partner-id"]);
        Assert.IsType<DateTime>(source.Header.Bag["created"]);
        Assert.Equal("c6e504cc-3d33-467d-bf9a-b34088da6133", attributes["id"]);
        Assert.Equal("2026-02-17T15:45:09.0000000Z", attributes["created"]);
        Assert.Equal("2026-02-17T15:45:09.0000000+02:00", attributes["offset"]);
        Assert.Equal(attributes["id"], received.Header.Bag["partner-id"]);
    }

    [Fact]
    public void When_a_wire_plan_is_shared_should_map_both_directions_without_changing_the_outbox_message()
    {
        //Arrange
        var plan = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Attribute("order-reference"))
            .Map(WireField.TraceParent, WireTarget.Body("meta", "parent"))
            .Map(WireField.Subject, WireTarget.Bag("order-kind"));
        var header = new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT)
        {
            TraceParent = new TraceParent("partner-parent"),
            CorrelationId = new Id("order-23"),
            Subject = "placed"
        };
        var original = new Message(header, new MessageBody("""{"items":2}""")) { Persist = true };
        var attributes = new Dictionary<string, string>();

        //Act
        var wire = plan.Write(original, attributes.Add);
        var received = plan.Read(wire, key => attributes[key]);

        //Assert
        Assert.Equal("order-23", attributes["order-reference"]);
        Assert.Equal("placed", wire.Header.Bag["order-kind"]);
        using var body = JsonDocument.Parse(wire.Body.Memory);
        Assert.Equal("partner-parent", body.RootElement.GetProperty("meta").GetProperty("parent").GetString());
        Assert.Null(wire.Header.TraceParent);
        Assert.Equal(Id.Empty, wire.Header.CorrelationId);
        Assert.Equal(header.TraceParent, received.Header.TraceParent);
        Assert.Equal(header.CorrelationId, received.Header.CorrelationId);
        Assert.Equal(header.Subject, received.Header.Subject);
        Assert.True(received.Persist);
        Assert.Equal("""{"items":2}""", original.Body.Value);
        Assert.Empty(original.Header.Bag);
        Assert.Equal("partner-parent", original.Header.TraceParent!.Value);
    }

    [Fact]
    public void When_configuring_duplicate_destinations_or_overlapping_json_paths_should_reject_the_plan()
    {
        //Arrange
        var empty = new WireMessageMapping();
        var plan = empty.Map(WireField.TraceParent, WireTarget.Body("context"));

        //Act
        var conflictingPath = Record.Exception(() => plan.Map(WireField.Subject, WireTarget.Body("context", "trace")));
        var duplicateTarget = Record.Exception(() => plan.Map(WireField.Subject, WireTarget.Body("context")));
        var duplicateSource = Record.Exception(() => plan.Map(WireField.TraceParent, WireTarget.Attribute("trace")));

        //Assert
        Assert.IsType<ConfigurationException>(conflictingPath);
        Assert.IsType<ConfigurationException>(duplicateTarget);
        Assert.IsType<ConfigurationException>(duplicateSource);
        Assert.False(empty.HasBodyTargets);
    }

    [Fact]
    public void When_the_partner_field_is_missing_should_keep_the_existing_header()
    {
        //Arrange
        var plan = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Body("metadata", "correlation"));
        var header = new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT)
        {
            CorrelationId = new Id("existing")
        };

        //Act
        var received = plan.Read(new Message(header, new MessageBody("""{"order":1}""")));

        //Assert
        Assert.Equal("existing", received.Header.CorrelationId.Value);
        Assert.Equal("""{"order":1}""", received.Body.Value);
    }

    [Fact]
    public void When_republishing_with_cleared_fields_should_remove_old_values_from_the_wire_copy()
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.CorrelationId, WireTarget.Body("meta", "externalId"))
            .Map(WireField.Subject, WireTarget.Bag("kind"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("""{"meta":{"externalId":"old","order":7}}"""));
        message.Header.Bag["kind"] = "old";

        //Act
        var wire = mapping.Write(message);

        //Assert
        using var body = JsonDocument.Parse(wire.Body.Memory);
        Assert.False(body.RootElement.GetProperty("meta").TryGetProperty("externalId", out _));
        Assert.Equal(7, body.RootElement.GetProperty("meta").GetProperty("order").GetInt32());
        Assert.False(wire.Header.Bag.ContainsKey("kind"));
        Assert.Equal("old", message.Header.Bag["kind"]);
        Assert.Contains("externalId", message.Body.Value);
    }

    [Fact]
    public void When_writing_a_body_rule_without_a_value_should_still_require_a_json_object()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.TraceState, WireTarget.Body("state"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("[]"));

        //Act
        var error = Record.Exception(() => mapping.Write(message));

        //Assert
        Assert.IsType<JsonException>(Assert.IsType<WireMappingException>(error).InnerException);
    }

    [Fact]
    public void When_partner_fields_identify_a_message_should_read_the_id_and_timestamp()
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.MessageType, WireTarget.Body("event_kind"))
            .Map(WireField.MessageId, WireTarget.Body("event_id"))
            .Map(WireField.TimeStamp, WireTarget.Body("created"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("""{"event_kind":"MT_COMMAND","event_id":"evt-12","created":"2026-02-17T15:45:09+02:00"}"""));

        //Act
        var received = mapping.Read(message);
        var projected = mapping.Write(received);

        //Assert
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
        Assert.Equal(MessageType.MT_COMMAND, received.Header.MessageType);
#pragma warning restore CS0618
        Assert.Equal("evt-12", received.Id.Value);
        Assert.Equal(received.Id, projected.Id);
        Assert.Equal(new DateTimeOffset(2026, 2, 17, 15, 45, 9, TimeSpan.FromHours(2)), projected.Header.TimeStamp);
        Assert.NotEqual(message.Id, received.Id);
    }

    [Theory]
    [InlineData(MessageType.MT_UNACCEPTABLE)]
    [InlineData(MessageType.MT_NONE)]
    [InlineData(MessageType.MT_QUIT)]
    public void When_aliasing_the_legacy_message_kind_should_preserve_pump_control_signals(MessageType control)
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.MessageType, WireTarget.Attribute("kind"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), control), new MessageBody(""));

        //Act
        var wire = mapping.Write(message, out var attributes);
        var received = mapping.Read(wire, _ => "MT_EVENT");

        //Assert
        Assert.Empty(attributes);
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
        Assert.Equal(control, received.Header.MessageType);
#pragma warning restore CS0618
    }
}
