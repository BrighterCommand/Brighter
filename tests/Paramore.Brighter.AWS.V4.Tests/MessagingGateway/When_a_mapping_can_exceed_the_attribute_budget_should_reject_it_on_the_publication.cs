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

[Property("Category", "AWS")]
public class AwsWireAttributeBudgetTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_a_mapping_can_exceed_the_attribute_budget_should_reject_it_on_the_publication(bool sns)
    {
        //Arrange
        Publication publication = sns ? new SnsPublication() : new SqsPublication();
        var mapping = new WireMessageMapping().Map(WireField.TraceParent, WireTarget.Attribute("parent"))
            .Map(WireField.TraceState, WireTarget.Attribute("state"));

        //Act
        var error = await Assert.That(() => publication.WireMapping = mapping).ThrowsExactly<ConfigurationException>();

        //Assert
        await Assert.That(error.Message).Contains("10");
        await Assert.That(publication.WireMapping).IsNull();
        publication.WireMapping = mapping.Map(WireField.CorrelationId, WireTarget.Bag("reference"))
            .Map(WireField.ReplyTo, WireTarget.Bag("reply"));
        await Assert.That(publication.WireMapping).IsNotNull();
    }
}
