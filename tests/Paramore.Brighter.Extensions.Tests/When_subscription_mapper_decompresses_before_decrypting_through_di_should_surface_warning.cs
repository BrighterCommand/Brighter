#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ahmed Shaban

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

using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.ServiceActivator.Extensions.DependencyInjection;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Extensions.Tests;

public class ValidatePipelinesDecryptBeforeDecompressTests
{
    [Test]
    public async Task When_subscription_mapper_decompresses_before_decrypting_through_di_should_surface_warning()
    {
        //Arrange
        var services = new ServiceCollection();
        services
            .AddConsumers(options => options.Subscriptions =
            [
                new Subscription<MisorderedDecryptionCommand>(
                    new SubscriptionName("greeting"),
                    new ChannelName("greeting-channel"),
                    new RoutingKey("greeting.command"),
                    messagePumpType: MessagePumpType.Reactor)
            ])
            .ValidatePipelines();
        var provider = services.BuildServiceProvider();

        //Act
        var result = PipelineValidationResult.Combine(
            provider.GetServices<IAmAPipelineValidator>().Select(validator => validator.Validate()).ToArray());

        //Assert
        await Assert.That(result.Errors.Any(error => error.Message.Contains("before it decrypts"))).IsFalse();
        await Assert.That(result.Warnings.Count(warning => warning.Message.Contains("before it decrypts"))).IsEqualTo(1);
    }
}
