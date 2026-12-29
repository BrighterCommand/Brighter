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

using System.Net.Mime;
using System.Threading.Tasks;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class EncryptAttributeRoundTripTests
{
    private readonly InMemoryKeyStore _keyStore = new();
    private readonly ResiliencePipelineRegistry<string> _registry = DefaultResiliencePipelines.SkippingRetryDelays();
    private readonly Publication _publication = new() { Topic = new RoutingKey("encryption-attributes"), RequestType = typeof(MyEncryptedCommand) };

    [Test]
    public async Task When_a_mapper_uses_encrypt_and_decrypt_attributes_should_round_trip_the_request()
    {
        //Arrange
        TransformPipelineBuilder.ClearPipelineCache();
        TransformPipelineBuilderAsync.ClearPipelineCache();

        var mapperRegistry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => new MyEncryptedCommandMessageMapper()),
            new SimpleMessageMapperFactoryAsync(_ => new MyEncryptedCommandMessageMapperAsync()));
        mapperRegistry.Register<MyEncryptedCommand, MyEncryptedCommandMessageMapper>();
        mapperRegistry.RegisterAsync<MyEncryptedCommand, MyEncryptedCommandMessageMapperAsync>();

        var pipelineBuilder = new TransformPipelineBuilder(mapperRegistry,
            new SimpleMessageTransformerFactory(_ => new EncryptPayloadTransformer(_keyStore, _keyStore, _registry)));
        var pipelineBuilderAsync = new TransformPipelineBuilderAsync(mapperRegistry,
            new SimpleMessageTransformerFactoryAsync(_ => new EncryptPayloadTransformer(_keyStore, _keyStore, _registry)),
            InstrumentationOptions.All);

        using var wrapPipeline = pipelineBuilder.BuildWrapPipeline<MyEncryptedCommand>();
        using var unwrapPipeline = pipelineBuilder.BuildUnwrapPipeline<MyEncryptedCommand>();
        using var wrapPipelineAsync = pipelineBuilderAsync.BuildWrapPipeline<MyEncryptedCommand>();
        using var unwrapPipelineAsync = pipelineBuilderAsync.BuildUnwrapPipeline<MyEncryptedCommand>();

        var command = new MyEncryptedCommand { Name = "Ada" };

        //Act
        var message = wrapPipeline.Wrap(command, new RequestContext(), _publication);
        var wrappedContentType = message.Header.ContentType;
        var request = unwrapPipeline.Unwrap(message, new RequestContext());

        var messageAsync = await wrapPipelineAsync.WrapAsync(command, new RequestContext(), _publication);
        var wrappedContentTypeAsync = messageAsync.Header.ContentType;
        var requestAsync = await unwrapPipelineAsync.UnwrapAsync(messageAsync, new RequestContext());

        //Assert
        await Assert.That(wrappedContentType).IsEqualTo(new ContentType("application/octet-stream"));
        await Assert.That(request.Id).IsEqualTo(command.Id);
        await Assert.That(request.Name).IsEqualTo(command.Name);

        await Assert.That(wrappedContentTypeAsync).IsEqualTo(new ContentType("application/octet-stream"));
        await Assert.That(requestAsync.Id).IsEqualTo(command.Id);
        await Assert.That(requestAsync.Name).IsEqualTo(command.Name);
    }
}
