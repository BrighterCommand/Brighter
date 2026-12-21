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
using System.Linq;
using System.Threading.Tasks;
using Google.Cloud.Firestore.V1;
using Paramore.Brighter.CircuitBreaker;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreReviveEndedAtTests
{
    private static readonly DateTimeOffset s_now = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripTime = TimeSpan.FromMinutes(10);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_an_ended_firestore_trip_is_revived_should_write_ended_at_as_null()
    {
        // Arrange
        const string topic = "orders";
        const string documentId = "b3JkZXJz";
        var store = await _provider.CreateStoreAsync();
        await store.WriteAsync([new TopicTrip(new RoutingKey(topic), s_now - TimeSpan.FromMinutes(1))]);
        var ended = await store.EndExpiredAsync(new TripWindow(s_now + TimeSpan.FromHours(1), s_tripTime));
        await Assert.That((await Assert.That(ended).HasSingleItem()).Topic.Value).IsEqualTo(topic);
        var revivedAt = s_now + TimeSpan.FromHours(2);

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey(topic), revivedAt)]);

        // Assert
        var document = await _provider.ReadDocumentAsync(documentId);
        await Assert.That(document.Fields.TryGetValue("EndedAt", out var endedAt)).IsTrue();
        await Assert.That(endedAt!.ValueTypeCase).IsEqualTo(Value.ValueTypeOneofCase.NullValue);
        var live = await store.ReadLiveAsync(new TripWindow(revivedAt, s_tripTime));
        await Assert.That((await Assert.That(live).HasSingleItem()).Topic.Value).IsEqualTo(topic);
    }
}
