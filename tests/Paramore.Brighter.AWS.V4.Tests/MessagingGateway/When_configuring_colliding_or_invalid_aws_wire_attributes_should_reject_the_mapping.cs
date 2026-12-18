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
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

public class AwsTraceAttributeNameTests
{
    [Theory]
    [InlineData("partner-trace")]
    [InlineData("correlation-id")]
    [InlineData("AWS.trace")]
    [InlineData("aMaZoN.trace")]
    [InlineData("partner..trace")]
    [InlineData("partner.trace.")]
    [InlineData("")]
    public void When_configuring_colliding_or_invalid_aws_wire_attributes_should_reject_the_mapping(string name)
    {
        //Arrange
        var mapping = new WireMessageMapping()
            .Map(WireField.ReplyTo, WireTarget.Bag("reply-address"))
                    .Map(WireField.TraceParent, WireTarget.Attribute("partner-trace"));

        //Act
        var publication = new SqsPublication { WireMapping = mapping };
        var exception = Assert.Throws<ConfigurationException>(() =>
            publication.WireMapping = mapping.Map(WireField.Baggage, WireTarget.Attribute(name)));

        //Assert
        Assert.Contains(name, exception.Message);
        Assert.Same(mapping, publication.WireMapping);
    }
}
