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

using Paramore.Brighter.MessagingGateway.MQTT;
using Xunit;

namespace Paramore.Brighter.MQTT.Tests.MessagingGateway;

[Trait("Category", "MQTT")]
public class MqttWireConfigurationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_configuring_an_unsupported_mqtt_mapping_should_keep_the_previous_plan(bool nativeAttribute)
    {
        //Arrange
        var valid = new WireMessageMapping().Map(WireField.Subject, WireTarget.Body("subject"));
        var target = nativeAttribute ? WireTarget.Attribute("subject") : WireTarget.Body("$brighter");
        var invalid = new WireMessageMapping().Map(WireField.Subject, target);
        var publication = new MqttPublication { WireMapping = valid };
        var subscription = new MqttSubscription<Command> { WireMapping = valid };

        //Act
        var writerError = Record.Exception(() => { publication.WireMapping = invalid; });
        var readerError = Record.Exception(() => { subscription.WireMapping = invalid; });

        //Assert
        Assert.IsType<ConfigurationException>(writerError);
        Assert.IsType<ConfigurationException>(readerError);
        Assert.Same(valid, publication.WireMapping);
        Assert.Same(valid, subscription.WireMapping);
    }
}
