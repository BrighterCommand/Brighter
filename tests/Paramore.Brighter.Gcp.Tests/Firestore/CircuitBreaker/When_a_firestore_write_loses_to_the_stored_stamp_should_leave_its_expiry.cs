#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

#nullable enable
using System;
using System.Threading.Tasks;
using Google.Cloud.Firestore.V1;
using Paramore.Brighter.CircuitBreaker;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreLosingWriteExpiryTests
{
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(10);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_firestore_write_loses_to_the_stored_stamp_should_leave_its_expiry()
    {
        // Arrange
        const string documentId = "b3JkZXJz";
        var t1 = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 1, 16, 9, 30, 0, TimeSpan.Zero);
        var expected = new DateTimeOffset(2026, 1, 23, 9, 30, 0, TimeSpan.Zero);
        var store = _provider.CreateStoreWithTtl(TimeSpan.FromDays(7));
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), t2)]);

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), t1)]);

        // Assert
        var document = await _provider.ReadDocumentAsync(documentId);
        await Assert.That(document.Fields.TryGetValue("Ttl", out var ttl)).IsTrue();
        await Assert.That(ttl!.ValueTypeCase).IsEqualTo(Value.ValueTypeOneofCase.TimestampValue);
        await Assert.That(ttl.TimestampValue).IsEqualTo(Timestamp.FromDateTimeOffset(expected));
    }
}
