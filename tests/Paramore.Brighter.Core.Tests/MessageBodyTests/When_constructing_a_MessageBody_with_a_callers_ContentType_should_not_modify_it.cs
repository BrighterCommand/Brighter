#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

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

namespace Paramore.Brighter.Core.Tests.MessageBodyTests;

public class MessageBodyCallersContentTypeTests
{
    private const string PAYLOAD = "{\"key\":\"value\"}";

    [Test]
    [Arguments("string")]
    [Arguments("bytes")]
    [Arguments("memory")]
    public async Task When_constructing_a_MessageBody_with_a_callers_ContentType_should_not_modify_it(string constructor)
    {
        // Arrange
        var callersContentType = new ContentType("application/json");

        // Act
        var body = Construct(constructor, callersContentType);

        // Assert
        await Assert.That(callersContentType.ToString()).IsEqualTo("application/json");
        await Assert.That(body.ContentType?.ToString()).IsEqualTo("application/json; charset=utf-8");
    }

    private static MessageBody Construct(string constructor, ContentType contentType) => constructor switch
    {
        "string" => new MessageBody(PAYLOAD, contentType, CharacterEncoding.UTF8),
        "bytes" => new MessageBody(Encoding.UTF8.GetBytes(PAYLOAD), contentType, CharacterEncoding.UTF8),
        "memory" => new MessageBody(new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(PAYLOAD)), contentType, CharacterEncoding.UTF8),
        _ => throw new ArgumentOutOfRangeException(nameof(constructor), constructor, null)
    };
}
