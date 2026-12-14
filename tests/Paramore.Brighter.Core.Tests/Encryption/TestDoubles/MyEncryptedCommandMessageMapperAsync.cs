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
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Transforms.Attributes;

namespace Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

public class MyEncryptedCommandMessageMapperAsync : IAmAMessageMapperAsync<MyEncryptedCommand>
{
    public IRequestContext Context { get; set; }

    [Encrypt(step: 1, keyId: "orders")]
    public Task<Message> MapToMessageAsync(MyEncryptedCommand request, Publication publication, CancellationToken cancellationToken = default)
    {
        var contentType = new ContentType(MediaTypeNames.Application.Json);
        return Task.FromResult(new Message(
            new MessageHeader(request.Id, publication.Topic, request.RequestToMessageType(), contentType: contentType),
            new MessageBody(JsonSerializer.Serialize(request, JsonSerialisationOptions.Options), contentType)));
    }

    [Decrypt(step: 1)]
    public Task<MyEncryptedCommand> MapToRequestAsync(Message message, CancellationToken cancellationToken = default)
        => Task.FromResult(JsonSerializer.Deserialize<MyEncryptedCommand>(message.Body.Value, JsonSerialisationOptions.Options));
}
