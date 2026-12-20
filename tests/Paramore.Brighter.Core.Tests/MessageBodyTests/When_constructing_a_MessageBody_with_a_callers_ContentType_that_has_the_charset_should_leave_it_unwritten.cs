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
using Xunit;

namespace Paramore.Brighter.Core.Tests.MessageBodyTests;

public class MessageBodyCallersCharSetTests
{
    private const string PAYLOAD = "{\"key\":\"value\"}";

    [Theory]
    [InlineData("string", "utf-8")]
    [InlineData("bytes", "utf-8")]
    [InlineData("memory", "utf-8")]
    [InlineData("string", "UTF-8")]
    [InlineData("bytes", "UTF-8")]
    [InlineData("memory", "UTF-8")]
    public void When_constructing_a_MessageBody_with_a_callers_ContentType_that_has_the_charset_should_leave_it_unwritten(string constructor, string charSet)
    {
        // Arrange
        var callersContentType = new ContentType($"application/json; charset={charSet}");
        var parameters = callersContentType.Parameters.GetEnumerator();

        // Act
        var body = Construct(constructor, callersContentType);

        // Assert
        Assert.Null(Record.Exception(() => parameters.MoveNext()));
        Assert.Equal($"application/json; charset={charSet}", body.ContentType?.ToString());
    }

    private static MessageBody Construct(string constructor, ContentType contentType) => constructor switch
    {
        "string" => new MessageBody(PAYLOAD, contentType, CharacterEncoding.UTF8),
        "bytes" => new MessageBody(Encoding.UTF8.GetBytes(PAYLOAD), contentType, CharacterEncoding.UTF8),
        "memory" => new MessageBody(new ReadOnlyMemory<byte>(Encoding.UTF8.GetBytes(PAYLOAD)), contentType, CharacterEncoding.UTF8),
        _ => throw new ArgumentOutOfRangeException(nameof(constructor), constructor, null)
    };
}
