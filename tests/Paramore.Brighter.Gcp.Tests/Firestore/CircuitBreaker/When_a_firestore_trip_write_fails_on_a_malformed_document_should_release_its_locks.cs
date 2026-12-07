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
using System.Net.Http;
using System.Threading.Tasks;
using Google.Cloud.Firestore.V1;
using Google.Protobuf.WellKnownTypes;
using Paramore.Brighter.CircuitBreaker;
using Value = Google.Cloud.Firestore.V1.Value;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreMalformedDocumentRollbackTests : IAsyncLifetime
{
    private static readonly DateTimeOffset s_firstTrip = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset s_secondTrip = s_firstTrip.AddMinutes(1);
    private static readonly DateTimeOffset s_thirdTrip = s_firstTrip.AddMinutes(2);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    public Task InitializeAsync() => Task.CompletedTask;

    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Fact]
    public async Task When_a_firestore_trip_write_fails_on_a_malformed_document_should_release_its_locks()
    {
        // Arrange
        var healthy = new RoutingKey($"a-orders-{Uuid.NewAsString()}");
        var malformed = new RoutingKey($"b-orders-{Uuid.NewAsString()}");
        var store = await _provider.CreateStoreAsync();
        await store.WriteAsync([new TopicTrip(healthy, s_firstTrip)]);
        await PlantWithoutTripTimeAsync(malformed);

        // Act
        await Assert.ThrowsAnyAsync<Exception>(() => store.WriteAsync(
            [new TopicTrip(healthy, s_secondTrip), new TopicTrip(malformed, s_secondTrip)]));

        // Assert
        var followUp = Assert.Single(await (await _provider.CreateStoreAsync()).WriteAsync([new TopicTrip(healthy, s_thirdTrip)]));
        Assert.Equal(s_firstTrip, followUp.PriorTripTime);
        Assert.Equal(s_thirdTrip, followUp.StoredTripTime);
    }

    private async Task PlantWithoutTripTimeAsync(RoutingKey topic)
    {
        var client = await _provider.CreateClientOverAsync(new SocketsHttpHandler());
        var document = new Document
        {
            Name = $"{_provider.DatabasePath}/documents/{_provider.Collection}/{DocumentId(topic)}",
            Fields =
            {
                ["Topic"] = new Value { StringValue = topic.Value },
                ["EndedAt"] = new Value { TimestampValue = Timestamp.FromDateTimeOffset(s_firstTrip) }
            }
        };
        await client.CommitAsync(new CommitRequest { Database = _provider.DatabasePath, Writes = { new Write { Update = document } } });
    }

    private static string DocumentId(RoutingKey topic) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(topic.Value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
