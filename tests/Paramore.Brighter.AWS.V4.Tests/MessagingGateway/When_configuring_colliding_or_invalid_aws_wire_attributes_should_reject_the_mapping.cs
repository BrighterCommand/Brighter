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

using Paramore.Brighter.MessagingGateway.AWSSQS.V4;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

public class AwsTraceAttributeNameTests
{
    [Test]
    [Arguments("partner-trace")]
    [Arguments("correlation-id")]
    [Arguments("AWS.trace")]
    [Arguments("aMaZoN.trace")]
    [Arguments("partner..trace")]
    [Arguments("partner.trace.")]
    [Arguments("")]
    public async Task When_configuring_colliding_or_invalid_aws_wire_attributes_should_reject_the_mapping(string name)
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
                    .Map(WireField.TraceParent, WireTarget.Attribute("partner-trace"));

        //Act
        var publication = new SqsPublication { WireMapping = mapping };
        var exception = await Assert.That(() =>
            publication.WireMapping = mapping.Map(WireField.Baggage, WireTarget.Attribute(name))).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(exception.Message).Contains(name);
        await Assert.That(publication.WireMapping).IsSameReferenceAs(mapping);
    }
}
