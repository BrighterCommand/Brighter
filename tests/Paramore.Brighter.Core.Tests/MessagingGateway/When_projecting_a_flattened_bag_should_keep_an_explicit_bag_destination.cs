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


namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class FlattenedWireBagTests
{
    [Test]
    public async Task When_projecting_a_flattened_bag_should_keep_an_explicit_bag_destination()
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.TraceState, WireTarget.Attribute("x-state"))
            .Map(WireField.CorrelationId, WireTarget.Bag("correlation"))
            .Map(WireField.Subject, WireTarget.Body("subject"));
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("{}"));
        message.Header.CorrelationId = new Id("current");
        message.Header.Bag["x-state"] = "old";
        message.Header.Bag["subject"] = "old";
        message.Header.Bag["other"] = "keep";

        //Act
        var projected = mapping.Write(message, out var attributes);
        mapping.Gateway.RemoveStaleFlattenedBagEntries(projected.Header.Bag,
            (WireField.Subject, "subject"), (WireField.CorrelationId, "correlation"));

        //Assert
        await Assert.That(attributes).IsEmpty();
        await Assert.That(projected.Header.Bag.ContainsKey("x-state")).IsFalse();
        await Assert.That(projected.Header.Bag.ContainsKey("subject")).IsFalse();
        await Assert.That(projected.Header.Bag["correlation"]).IsEqualTo("current");
        await Assert.That(projected.Header.Bag["other"]).IsEqualTo("keep");
        await Assert.That(message.Header.Bag["x-state"]).IsEqualTo("old");
    }

    [Test]
    public async Task When_bag_and_attribute_rules_share_one_physical_header_should_reject_the_mapping()
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.TraceState, WireTarget.Attribute("x-state"))
            .Map(WireField.Subject, WireTarget.Bag("x-state"));

        //Act
        var error = await Assert.That(mapping.Gateway.ValidateDistinctBagAndAttributeTargets).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(error.Message).Contains("x-state");
    }
}
