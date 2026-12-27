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

using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    [Test]
    [Arguments("LockToken")]
    [Arguments("SequenceNumber")]
    public async Task When_mapping_settlement_metadata_should_reject_the_configuration(string key)
    {
        //Arrange
        var attribute = new WireMessageMapping().Map(WireField.Subject, WireTarget.Attribute(key));
        var bag = new WireMessageMapping().Map(WireField.Bag(key), WireTarget.Body("token"));

        //Act
        var attributeError = TestExceptionRecorder.Capture(() => new AzureServiceBusPublication { WireMapping = attribute });
        var bagError = TestExceptionRecorder.Capture(() => new AzureServiceBusSubscription<ASBTestCommand>(
            new SubscriptionName("reader"), new ChannelName("orders"), new RoutingKey("orders")) { WireMapping = bag });

        //Assert
        await Assert.That(attributeError).IsTypeOf<ConfigurationException>();
        await Assert.That(bagError).IsTypeOf<ConfigurationException>();
    }
}
