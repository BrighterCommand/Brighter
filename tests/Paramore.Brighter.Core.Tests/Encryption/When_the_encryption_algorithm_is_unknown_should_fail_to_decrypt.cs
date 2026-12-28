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
using System.Text;
using Paramore.Brighter.Core.Tests.Encryption.TestDoubles;
using Paramore.Brighter.Core.Tests.TestDoubles;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class UnknownEncryptionAlgorithmTests
{
    [Test]
    public async Task When_the_encryption_algorithm_is_unknown_should_fail_to_decrypt()
    {
        //Arrange
        var message = new Message(
            new MessageHeader(Id.Random(), new RoutingKey("encryption-unknown-algorithm"), MessageType.MT_EVENT,
                contentType: new ContentType("application/json")),
            new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));

        var keyStore = new CountingKeyStore(new InMemoryKeyStore());
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");

        var encrypted = transformer.Wrap(message, new Publication());
        encrypted.Header.Bag["encryption_algorithm"] = "A128GCM";

        //Act
        var exception = TestExceptionRecorder.Capture(() => transformer.Unwrap(encrypted));

        //Assert
        var notSupported = await Assert.That(exception).IsTypeOf<NotSupportedException>();
        await Assert.That(notSupported.Message).Contains("A128GCM");
        await Assert.That(keyStore.UnwrapDataKeyCalls).IsEqualTo(0);
    }
}
