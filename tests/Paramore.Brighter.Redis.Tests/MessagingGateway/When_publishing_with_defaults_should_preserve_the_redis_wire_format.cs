#region Licence
/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Text.Json;
using System.IO;
using Paramore.Brighter.MessagingGateway.Redis;
using Xunit;

namespace Paramore.Brighter.Redis.Tests.MessagingGateway;

[Collection("Redis Shared Pool")]
public class DefaultRedisWireFormatTests
{
    [Fact]
    public void When_publishing_with_defaults_should_preserve_the_redis_wire_format()
    {
        var message = new Message(new MessageHeader(new Id("order-42"), new RoutingKey("orders"), MessageType.MT_EVENT,
            correlationId: "batch-7"), new MessageBody("order placed"));
        using var encoder = new RedisMessagePublisher();
        using var wire = new StringReader(encoder.Create(message));

        Assert.Equal("<HEADER ", wire.ReadLine());
        using var json = JsonDocument.Parse(wire.ReadLine()!);
        Assert.Equal("order-42", json.RootElement.GetProperty("Id").GetString());
        Assert.Equal("batch-7", json.RootElement.GetProperty("CorrelationId").GetString());
        Assert.Equal(" HEADER/>", wire.ReadLine());
        Assert.Equal("<BODY", wire.ReadLine());
        Assert.Equal("order placed", wire.ReadLine());
        Assert.Equal("BODY/>", wire.ReadLine());
        Assert.Null(wire.ReadLine());
    }
}
