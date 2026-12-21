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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Google.Cloud.Firestore.V1;
using Google.Protobuf.WellKnownTypes;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Value = Google.Cloud.Firestore.V1.Value;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Property("Category", "Firestore")]
public class FirestorePurgeTests
{
    private static readonly DateTimeOffset s_midday = new(2026, 10, 31, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan s_tripLength = TimeSpan.FromSeconds(50);

    private readonly FirestoreTrippedTopicStoreProvider _provider = new();

    [Before(HookType.Test)]
    public Task InitializeAsync() => Task.CompletedTask;

    [After(HookType.Test)]
    public Task DisposeAsync() => _provider.DeleteStoreAsync();

    [Test]
    public async Task When_the_firestore_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff()
    {
        // Arrange
        var store = await _provider.CreateStoreAsync();
        var endedLongAgo = new RoutingKey($"ended-long-ago-{Uuid.NewAsString()}");
        var alsoEndedLongAgo = new RoutingKey($"also-ended-long-ago-{Uuid.NewAsString()}");
        var endedRecently = new RoutingKey($"ended-recently-{Uuid.NewAsString()}");
        var neverEnded = new RoutingKey($"never-ended-{Uuid.NewAsString()}");
        var longAgo = s_midday;
        var recently = s_midday.AddMinutes(30);
        var cutoff = s_midday.AddMinutes(15);

        await store.WriteAsync([new TopicTrip(endedLongAgo, longAgo), new TopicTrip(alsoEndedLongAgo, longAgo)]);
        await store.EndExpiredAsync(new TripWindow(longAgo.AddMinutes(1), s_tripLength));
        await store.WriteAsync([new TopicTrip(endedRecently, recently)]);
        await store.EndExpiredAsync(new TripWindow(recently.AddMinutes(1), s_tripLength));
        await store.WriteAsync([new TopicTrip(neverEnded, longAgo.AddHours(-1))]);
        var client = await _provider.CreateClientOverAsync(new CountingRequestHandler());

        // Act
        await PurgeEndedBeforeAsync(client, _provider.DatabasePath, _provider.Collection, cutoff);
        var remaining = await _provider.ListDocumentNamesAsync();

        // Assert
        await Assert.That(remaining).DoesNotContain(name => name.EndsWith(_provider.DocumentIdOf(endedLongAgo)));
        await Assert.That(remaining).DoesNotContain(name => name.EndsWith(_provider.DocumentIdOf(alsoEndedLongAgo)));
        await Assert.That(remaining).Contains(name => name.EndsWith(_provider.DocumentIdOf(endedRecently)));
        await Assert.That(remaining).Contains(name => name.EndsWith(_provider.DocumentIdOf(neverEnded)));
        await Assert.That(remaining.Count).IsEqualTo(2);
    }

    [Test]
    public async Task When_a_firestore_row_is_revived_during_the_purge_should_keep_it()
    {
        // Arrange
        var store = await _provider.CreateStoreAsync();
        var revived = new RoutingKey($"revived-{Uuid.NewAsString()}");
        var longAgo = s_midday;
        var cutoff = s_midday.AddMinutes(15);
        await store.WriteAsync([new TopicTrip(revived, longAgo)]);
        await store.EndExpiredAsync(new TripWindow(longAgo.AddMinutes(1), s_tripLength));
        var reviver = _provider.CreateStoreOverTheSameTable();
        var handler = new ReviveBeforeFirstTransactionHandler(
            () => reviver.WriteAsync([new TopicTrip(revived, s_midday.AddHours(1))]));
        var client = await _provider.CreateClientOverAsync(handler);

        // Act
        await PurgeEndedBeforeAsync(client, _provider.DatabasePath, _provider.Collection, cutoff);

        // Assert
        var remaining = await _provider.ListDocumentNamesAsync();
        await Assert.That(remaining).Contains(name => name.EndsWith(_provider.DocumentIdOf(revived)));
        var live = await store.ReadLiveAsync(new TripWindow(s_midday.AddHours(1), s_tripLength));
        await Assert.That((await Assert.That(live).HasSingleItem()).Topic).IsEqualTo(revived);
    }

    private static async Task PurgeEndedBeforeAsync(
        FirestoreClient client, string databasePath, string collection, DateTimeOffset cutoff)
    {
        var endedBefore = Timestamp.FromDateTimeOffset(cutoff);
        var query = new RunQueryRequest
        {
            Parent = $"{databasePath}/documents",
            StructuredQuery = new StructuredQuery
            {
                From = { new StructuredQuery.Types.CollectionSelector { CollectionId = collection } },
                Where = new StructuredQuery.Types.Filter
                {
                    FieldFilter = new StructuredQuery.Types.FieldFilter
                    {
                        Field = new StructuredQuery.Types.FieldReference { FieldPath = "EndedAt" },
                        Op = StructuredQuery.Types.FieldFilter.Types.Operator.LessThan,
                        Value = new Value { TimestampValue = endedBefore }
                    }
                }
            }
        };

        var names = new List<string>();
        using (var rows = client.RunQuery(query))
        {
            await foreach (var row in rows.GetResponseStream())
                if (row.Document != null)
                    names.Add(row.Document.Name);
        }

        foreach (var name in names)
        {
            var transaction = (await client.BeginTransactionAsync(new BeginTransactionRequest { Database = databasePath })).Transaction;
            var read = new BatchGetDocumentsRequest { Database = databasePath, Transaction = transaction, Documents = { name } };
            var stillEnded = false;
            using (var reread = client.BatchGetDocuments(read))
            {
                await foreach (var item in reread.GetResponseStream())
                    stillEnded |= item.Found != null
                        && item.Found.Fields.TryGetValue("EndedAt", out var endedAt)
                        && endedAt.ValueTypeCase == Value.ValueTypeOneofCase.TimestampValue
                        && endedAt.TimestampValue.CompareTo(endedBefore) < 0;
            }

            if (stillEnded)
            {
                var commit = new CommitRequest { Database = databasePath, Transaction = transaction, Writes = { new Write { Delete = name } } };
                await client.CommitAsync(commit);
            }
            else
            {
                await client.RollbackAsync(new RollbackRequest { Database = databasePath, Transaction = transaction });
            }
        }
    }
}
