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

using System.Collections.Generic;
using System.Text.Json;

namespace Paramore.Brighter.Core.Tests.MessagingGateway;

public class ApplicationBagStringMappingTests
{
    [Test]
    [Arguments("body")]
    [Arguments("bag")]
    [Arguments("attribute")]
    public async Task When_projecting_application_bag_strings_should_preserve_empty_values_and_remove_cleared_aliases(string location)
    {
        //Arrange
        const string KEY = "partner-code";
        const string ALIAS = "external-code";
        var target = location switch
        {
            "body" => WireTarget.Body(ALIAS),
            "bag" => WireTarget.Bag(ALIAS),
            _ => WireTarget.Attribute(ALIAS)
        };
        var mapping = new WireMessageMapping().Map(WireField.Bag(KEY), target);
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("""{"order":17}"""));

        //Act
        foreach (var value in new string?[] { "west", "", null })
        {
            if (value == null)
                message.Header.Bag.Remove(KEY);
            else
                message.Header.Bag[KEY] = value;
            var wire = mapping.Write(message, out var attributes);
            using var json = JsonDocument.Parse(wire.Body.Memory);
            string? actual;
            bool present;
            switch (location)
            {
                case "body":
                    present = json.RootElement.TryGetProperty(ALIAS, out var element);
                    actual = present ? element.GetString() : null;
                    break;
                case "bag":
                    present = wire.Header.Bag.TryGetValue(ALIAS, out var entry);
                    actual = entry as string;
                    break;
                default:
                    present = attributes.TryGetValue(ALIAS, out actual);
                    break;
            }

            //Assert
            await Assert.That(present).IsEqualTo(value != null);
            await Assert.That(actual).IsEqualTo(value);
            message = mapping.Read(wire, key => attributes.GetValueOrDefault(key));
            await Assert.That(message.Header.Bag.TryGetValue(KEY, out var restored)).IsEqualTo(value != null);
            await Assert.That(restored).IsEqualTo(value);
        }
    }
}
