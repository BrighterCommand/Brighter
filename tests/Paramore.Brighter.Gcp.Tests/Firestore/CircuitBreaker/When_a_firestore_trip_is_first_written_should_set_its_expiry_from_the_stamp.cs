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
using Xunit;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreFirstTripExpiryTests : IAsyncLifetime
{
    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_trip_is_first_written_should_set_its_expiry_from_the_stamp()
    {
        // Arrange
        const string documentId = "b3JkZXJz";
        var stamp = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);
        var expected = new DateTimeOffset(2026, 1, 22, 8, 0, 0, TimeSpan.Zero);
        var store = _provider.CreateStoreWithTtl(TimeSpan.FromDays(7));

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey("orders"), stamp)]);

        // Assert
        var document = await _provider.ReadDocumentAsync(documentId);
        Assert.True(document.Fields.TryGetValue("Ttl", out var ttl));
        Assert.Equal(Value.ValueTypeOneofCase.TimestampValue, ttl!.ValueTypeCase);
        Assert.Equal(Timestamp.FromDateTimeOffset(expected), ttl.TimestampValue);
    }
}
