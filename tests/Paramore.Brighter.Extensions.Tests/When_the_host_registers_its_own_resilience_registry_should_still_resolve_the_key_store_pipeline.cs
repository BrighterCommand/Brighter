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
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Extensions.Tests;

public class HostResiliencePipelineRegistryTests
{
    [Test]
    public async Task When_the_host_registers_its_own_resilience_registry_should_still_resolve_the_key_store_pipeline()
    {
        //Arrange
        var keyStore = new InMemoryKeyStore();
        var services = new ServiceCollection();
        services.AddSingleton<IAmAKeyStore>(keyStore);
        services.AddSingleton<IAmAKeyStoreAsync>(keyStore);
        services.AddSingleton(new ResiliencePipelineRegistry<string>());
        services.AddBrighter();

        using var provider = services.BuildServiceProvider();
        using var transformerFactory = new ServiceProviderTransformerFactory(provider);

        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var originalContentType = new ContentType("application/json");
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-host-registry"), MessageType.MT_EVENT,
                contentType: new ContentType(originalContentType.ToString())),
            new MessageBody(plaintext, new ContentType(originalContentType.ToString())));

        //Act
        (byte[] EncryptedBody, Message Decrypted) roundTrip = default;
        var exception = TestExceptionRecorder.Capture(() => roundTrip = EncryptThenDecrypt(transformerFactory, message));

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(roundTrip.EncryptedBody).IsNotEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(roundTrip.Decrypted.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
        await Assert.That(roundTrip.Decrypted.Header.ContentType).IsEqualTo(originalContentType);
    }

    private static (byte[] EncryptedBody, Message Decrypted) EncryptThenDecrypt(
        ServiceProviderTransformerFactory transformerFactory, Message message)
    {
        var transformer = (EncryptPayloadTransformer)transformerFactory.Create(typeof(EncryptPayloadTransformer))!.Instance;
        transformer.InitializeWrapFromAttributeParams("orders");
        var encrypted = transformer.Wrap(message, new Publication());
        var encryptedBody = encrypted.Body.Memory.ToArray();
        return (encryptedBody, transformer.Unwrap(encrypted));
    }
}
