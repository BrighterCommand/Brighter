#region Licence
/* The MIT License (MIT)
Copyright © 2026 Furkan Tasci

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
using System.Text.Json;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class EncryptedStructuredCloudEventTests
{
    [Test]
    public async Task When_an_encrypted_message_is_sent_as_a_structured_cloud_event_should_round_trip()
    {
        //Arrange
        TransformPipelineBuilder.ClearPipelineCache();

        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        var mapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new MyEncryptedCloudEventCommandMessageMapper()),
            null);
        mapperRegistry.Register<MyEncryptedCloudEventCommand, MyEncryptedCloudEventCommandMessageMapper>();

        var pipelineBuilder = new TransformPipelineBuilder(mapperRegistry,
            new SimpleMessageTransformerFactory(transformType => transformType == typeof(EncryptPayloadTransformer)
                ? new EncryptPayloadTransformer(keyStore, keyStore, registry)
                : new CloudEventsTransformer()));

        using var wrapPipeline = pipelineBuilder.BuildWrapPipeline<MyEncryptedCloudEventCommand>();
        using var unwrapPipeline = pipelineBuilder.BuildUnwrapPipeline<MyEncryptedCloudEventCommand>();

        var command = new MyEncryptedCloudEventCommand { Name = "Ada" };
        var publication = new Publication
        {
            Topic = new RoutingKey("encryption-structured-cloud-event"), RequestType = typeof(MyEncryptedCloudEventCommand)
        };

        //Act
        var message = wrapPipeline.Wrap(command, new RequestContext(), publication);
        var bagBetweenPipelines = new Dictionary<string, object>(message.Header.Bag);
        var extensionAttributes = JsonSerializer.Deserialize<CloudEventsTransformer.JsonEvent>(message.Body.Bytes, JsonSerialisationOptions.Options)
            .AdditionalProperties ?? new Dictionary<string, object>();
        MyEncryptedCloudEventCommand request = null;
        var unwrapException = TestExceptionRecorder.Capture(() => request = unwrapPipeline.Unwrap(message, new RequestContext()));

        //Assert
        await Assert.That(unwrapException).IsNull();
        await Assert.That(request.Id).IsEqualTo(command.Id);
        await Assert.That(request.Name).IsEqualTo(command.Name);

        await Assert.That(bagBetweenPipelines.Keys).Contains("encryption_algorithm");
        await Assert.That(bagBetweenPipelines.Keys).Contains("encryption_key_id");
        await Assert.That(bagBetweenPipelines.Keys).Contains("encryption_key_version");
        await Assert.That(bagBetweenPipelines.Keys).Contains("encryption_wrapped_key");
        await Assert.That(bagBetweenPipelines.Keys).Contains("encryption_original_content_type");

        await Assert.That(extensionAttributes.Keys).DoesNotContain("encryption_algorithm");
        await Assert.That(extensionAttributes.Keys).DoesNotContain("encryption_key_id");
        await Assert.That(extensionAttributes.Keys).DoesNotContain("encryption_key_version");
        await Assert.That(extensionAttributes.Keys).DoesNotContain("encryption_wrapped_key");
        await Assert.That(extensionAttributes.Keys).DoesNotContain("encryption_original_content_type");
    }
}
