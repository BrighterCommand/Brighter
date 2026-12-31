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

using System.Text.Json;
using Paramore.Brighter.Transforms.Attributes;

namespace Paramore.Brighter.Core.Tests.Validation.TestDoubles;

/// <summary>
/// A mapper that declares encryption but no compression.
/// </summary>
public class MyEncryptOnlyCommandMessageMapper : IAmAMessageMapper<MyEncryptOnlyCommand>
{
    public IRequestContext? Context { get; set; }

    [Encrypt(1, "test-key")]
    public Message MapToMessage(MyEncryptOnlyCommand request, Publication publication)
        => new(
            new MessageHeader(request.Id, publication.Topic!, MessageType.MT_COMMAND),
            new MessageBody(JsonSerializer.Serialize(request)));

    [Decrypt(1)]
    public MyEncryptOnlyCommand MapToRequest(Message message)
        => JsonSerializer.Deserialize<MyEncryptOnlyCommand>(message.Body.Value)!;
}
