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

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestoreNoTtlWriteTests
{
    private const string Topic = "orders";
    private const string DocumentId = "b3JkZXJz";

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_a_firestore_store_with_no_ttl_writes_should_write_ttl_as_null()
    {
        // Arrange
        var t1 = new DateTimeOffset(2026, 10, 31, 11, 59, 0, TimeSpan.Zero);
        var store = await _provider.CreateStoreAsync();

        // Act
        await store.WriteAsync([new TopicTrip(new RoutingKey(Topic), t1)]);

        // Assert
        var document = await _provider.ReadDocumentAsync(DocumentId);
        await Assert.That(document.Fields.TryGetValue("Ttl", out var ttl)).IsTrue();
        await Assert.That(ttl!.ValueTypeCase).IsEqualTo(Value.ValueTypeOneofCase.NullValue);
    }

    [Test]
    public async Task When_a_firestore_store_with_no_ttl_revives_a_row_written_under_a_ttl_should_write_ttl_as_null()
    {
        // Arrange
        var t1 = new DateTimeOffset(2026, 10, 31, 11, 59, 0, TimeSpan.Zero);
        var now = new DateTimeOffset(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
        var t3 = new DateTimeOffset(2026, 11, 1, 6, 0, 0, TimeSpan.Zero);
        var withTtl = _provider.CreateStoreWithTtl(TimeSpan.FromDays(7));
        await withTtl.WriteAsync([new TopicTrip(new RoutingKey(Topic), t1)]);
        var ended = await withTtl.EndExpiredAsync(new TripWindow(now + TimeSpan.FromHours(1), TimeSpan.FromMinutes(10)));
        await Assert.That((await Assert.That(ended).HasSingleItem()).Topic.Value).IsEqualTo(Topic);
        var withoutTtl = _provider.CreateStoreOverTheSameTable();

        // Act
        await withoutTtl.WriteAsync([new TopicTrip(new RoutingKey(Topic), t3)]);

        // Assert
        var document = await _provider.ReadDocumentAsync(DocumentId);
        await Assert.That(document.Fields.TryGetValue("Ttl", out var ttl)).IsTrue();
        await Assert.That(ttl!.ValueTypeCase).IsEqualTo(Value.ValueTypeOneofCase.NullValue);
    }
}
