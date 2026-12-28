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
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class MissingKeyTests
{
    [Test]
    public async Task When_the_key_version_is_not_in_the_store_should_throw_key_not_found()
    {
        //Arrange
        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams("orders");

        var unknownVersion = transformer.Wrap(CreateMessage(), new Publication());
        unknownVersion.Header.Bag["encryption_key_version"] = "99";

        var unknownKeyId = transformer.Wrap(CreateMessage(), new Publication());
        unknownKeyId.Header.Bag["encryption_key_id"] = "unknown";

        //Act
        var unknownVersionException = TestExceptionRecorder.Capture(() => transformer.Unwrap(unknownVersion));
        var unknownKeyIdException = TestExceptionRecorder.Capture(() => transformer.Unwrap(unknownKeyId));

        //Assert
        var versionNotFound = await Assert.That(unknownVersionException).IsTypeOf<EncryptionKeyNotFoundException>();
        await Assert.That(versionNotFound.Message).Contains("'orders'");
        await Assert.That(versionNotFound.Message).Contains("'99'");

        var keyIdNotFound = await Assert.That(unknownKeyIdException).IsTypeOf<EncryptionKeyNotFoundException>();
        await Assert.That(keyIdNotFound.Message).Contains("'unknown'");
        await Assert.That(keyIdNotFound.Message).Contains("'1'");
    }

    private static Message CreateMessage() => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-missing-key"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}"), new ContentType("application/json")));
}
