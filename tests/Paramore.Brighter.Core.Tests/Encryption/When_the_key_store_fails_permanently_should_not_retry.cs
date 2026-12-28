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

using System;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Threading;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class PermanentKeyStoreFailureTests
{
    private readonly ResiliencePipelineRegistry<string> _registry = DefaultResiliencePipelines.SkippingRetryDelays();

    [Test]
    public async Task When_the_key_store_fails_permanently_should_not_retry()
    {
        //Arrange
        var keyStore = new CountingKeyStore(new InMemoryKeyStore());
        using var transformer = CreateEncryptor(keyStore);
        var encrypted = transformer.Wrap(CreateMessage(), new Publication());
        encrypted.Header.Bag["encryption_key_version"] = "99";

        //Act
        var exception = TestExceptionRecorder.Capture(() => transformer.Unwrap(encrypted));

        //Assert
        await Assert.That(exception).IsTypeOf<EncryptionKeyNotFoundException>();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(1);
    }

    [Test]
    public async Task When_the_key_store_throws_a_cryptographic_exception_should_not_retry()
    {
        //Arrange
        var keyStore = new ThrowingUnwrapKeyStore(new InMemoryKeyStore(), () => new CryptographicException("The wrapped key failed to unwrap"));
        using var transformer = CreateEncryptor(keyStore);
        var encrypted = transformer.Wrap(CreateMessage(), new Publication());

        //Act
        var exception = TestExceptionRecorder.Capture(() => transformer.Unwrap(encrypted));

        //Assert
        await Assert.That(exception).IsTypeOf<CryptographicException>();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(1);
    }

    [Test]
    public async Task When_the_caller_cancels_the_key_store_call_should_not_retry()
    {
        //Arrange
        using var cancellation = new CancellationTokenSource();
        var keyStore = new ThrowingUnwrapKeyStore(new InMemoryKeyStore(), () =>
        {
            cancellation.Cancel();
            return new OperationCanceledException(cancellation.Token);
        });
        using var transformer = CreateEncryptor(keyStore);
        var encrypted = transformer.Wrap(CreateMessage(), new Publication());

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => transformer.UnwrapAsync(encrypted, cancellation.Token));

        //Assert
        await Assert.That(exception).IsAssignableTo<OperationCanceledException>();
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(1);
    }

    private EncryptPayloadTransformer CreateEncryptor<TKeyStore>(TKeyStore keyStore)
        where TKeyStore : IAmAKeyStore, IAmAKeyStoreAsync
    {
        var encryptor = new EncryptPayloadTransformer(keyStore, keyStore, _registry);
        encryptor.InitializeWrapFromAttributeParams("orders");
        return encryptor;
    }

    private static Message CreateMessage() => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-permanent-failure"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));
}
