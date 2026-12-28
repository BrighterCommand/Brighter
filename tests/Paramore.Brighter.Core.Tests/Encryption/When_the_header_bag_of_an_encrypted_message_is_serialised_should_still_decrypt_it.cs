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
using System.Net.Mime;
using System.Text;
using System.Text.Json;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Transforms.Transformers;
using Polly.Registry;
using TUnit.Assertions.Enums;
using Paramore.Brighter.Core.Tests.TestDoubles;

namespace Paramore.Brighter.Core.Tests.Encryption;

public class SerialisedBagRoundTripTests
{
    [Test]
    [Arguments("0B8F6C1E-3A52-4D7B-9E21-5C4A7F60D3B9")]
    [Arguments("0b8f6c1e-3a52-4d7b-9e21-5c4a7f60d3b9")]
    [Arguments("2026-12-14T09:30:00Z")]
    public async Task When_the_header_bag_of_an_encrypted_message_is_serialised_should_still_decrypt_it(string keyId)
    {
        //Arrange
        var plaintext = Encoding.UTF8.GetBytes("{\"name\":\"Ada\"}");
        var keyStore = new InMemoryKeyStore();
        using var registry = DefaultResiliencePipelines.SkippingRetryDelays();
        using var transformer = new EncryptPayloadTransformer(keyStore, keyStore, registry);
        transformer.InitializeWrapFromAttributeParams(keyId);
        var encrypted = transformer.Wrap(CreateMessage(plaintext), new Publication());

        //Act - an outbox or a transport rebuilds the bag from JSON
        var json = JsonSerializer.Serialize(encrypted.Header.Bag, JsonSerialisationOptions.Options);
        var bag = JsonSerializer.Deserialize<Dictionary<string, object>>(json, JsonSerialisationOptions.Options)!;
        encrypted.Header.Bag.Clear();
        foreach (var entry in bag)
        {
            encrypted.Header.Bag[entry.Key] = entry.Value;
        }

        var decrypted = transformer.Unwrap(encrypted);

        //Assert
        await Assert.That(decrypted.Body.Memory.ToArray()).IsEquivalentTo(plaintext, CollectionOrdering.Matching);
    }

    private static Message CreateMessage(byte[] plaintext) => new(
        new MessageHeader(Id.Random(), new RoutingKey("encryption-serialised-bag"), MessageType.MT_EVENT,
            contentType: new ContentType("application/json")),
        new MessageBody(plaintext, new ContentType("application/json")));
}
