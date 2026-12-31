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

using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Core.Tests.Validation.TestDoubles;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Core.Tests.Validation;

public class ValidatePipelinesCompressBeforeEncryptTests
{
    [Test]
    public async Task When_publication_mapper_encrypts_before_compressing_through_di_should_surface_warning()
    {
        //Arrange
        var routingKey = new RoutingKey("greeting");
        var producer = new InMemoryMessageProducer(
            new InternalBus(),
            new Publication { Topic = routingKey, RequestType = typeof(MyMisorderedEncryptionCommand) });

        var services = new ServiceCollection();
        var subscriberRegistry = new ServiceCollectionSubscriberRegistry(services);
        services.AddSingleton(subscriberRegistry);
        services.AddSingleton<IAmAProducerRegistry>(new ProducerRegistry(
            new Dictionary<RoutingKey, IAmAMessageProducer> { { routingKey, producer } }));
        var mapperRegistry = new ServiceCollectionMessageMapperRegistryBuilder(services);
        mapperRegistry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        services.AddSingleton(mapperRegistry);
        new ServiceCollectionBrighterBuilder(services, subscriberRegistry, mapperRegistry).ValidatePipelines();
        var provider = services.BuildServiceProvider();

        //Act
        var result = PipelineValidationResult.Combine(
            provider.GetServices<IAmAPipelineValidator>().Select(validator => validator.Validate()).ToArray());

        //Assert
        await Assert.That(result.IsValid).IsTrue();
        await Assert.That(result.Warnings.Count(warning => warning.Message.Contains("before it compresses"))).IsEqualTo(1);
    }
}
