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

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Google.Api.Gax;
using Google.Api.Gax.Grpc;
using Google.Cloud.Firestore.V1;
using Google.Protobuf;
using Grpc.Core;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Firestore;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;
using Value = Google.Cloud.Firestore.V1.Value;

namespace Paramore.Brighter.Outbox.Firestore;

/// <summary>
/// Shares tripped topics between instances through a collection beside the outbox's in Firestore.
/// </summary>
/// <remarks>
/// The store keeps one document per topic, named by the base64url of the topic's UTF-8 bytes because a topic can contain a slash, keeps the later of the stored and written stamps, and marks a document ended
/// rather than deleting it. Every document carries an <c>EndedAt</c> field, an explicit null while unmarked, so that one
/// query on <c>EndedAt == null</c> finds the unmarked documents. Writes read the current stamps in a transaction.
/// Ending expired trips uses atomic commits conditioned on the document versions returned by the query.
/// </remarks>
public class FirestoreTrippedTopicStore : IAmATrippedTopicStore
{
    private const string TopicField = "Topic";
    private const string TripTimeField = "TripTime";
    private const string EndedAtField = "EndedAt";
    private const string TtlField = "Ttl";
    private const int BatchSize = 500;
    private const int MaxEndCommitAttempts = 5;
    private static readonly RetrySettings s_singleAttempt = RetrySettings.FromConstantBackoff(1, TimeSpan.Zero, _ => false);
    private static readonly TimeSpan s_rollbackTimeout = TimeSpan.FromSeconds(2);

    private readonly IAmAFirestoreConnectionProvider _connectionProvider;
    private readonly FirestoreConfiguration _configuration;
    private readonly string _collectionName;
    private readonly TimeSpan? _timeToLive;

    /// <summary>
    /// Creates a store over the trip collection a configuration names.
    /// </summary>
    /// <param name="connectionProvider">The Firestore connection provider, supplying the client.</param>
    /// <param name="configuration">The configuration whose <see cref="FirestoreConfiguration.TrippedTopics"/> names the trip collection.</param>
    /// <exception cref="ArgumentException">The configuration names no trip collection.</exception>
    /// <exception cref="ConfigurationException">The trip collection's name is not a safe identifier, or its time to live is under seven days.</exception>
    public FirestoreTrippedTopicStore(IAmAFirestoreConnectionProvider connectionProvider, FirestoreConfiguration configuration)
    {
        if (configuration.TrippedTopics == null || string.IsNullOrEmpty(configuration.TrippedTopics.Name))
            throw new ArgumentException("TrippedTopics collection can't be null or empty", nameof(configuration));
        BoxProvisioning.Identifiers.AssertSafe(configuration.TrippedTopics.Name, nameof(FirestoreConfiguration.TrippedTopics));
        TripTimeToLive.AssertAtLeastTheMinimum(configuration.TrippedTopics.Ttl, "collection");

        _connectionProvider = connectionProvider;
        _configuration = configuration;
        _collectionName = configuration.TrippedTopics.Name;
        _timeToLive = configuration.TrippedTopics.Ttl;
    }

    /// <summary>
    /// Creates a store over the trip collection a configuration names, with a new <see cref="FirestoreConnectionProvider"/>.
    /// </summary>
    /// <param name="configuration">The configuration whose <see cref="FirestoreConfiguration.TrippedTopics"/> names the trip collection.</param>
    /// <exception cref="ArgumentException">The configuration names no trip collection.</exception>
    /// <exception cref="ConfigurationException">The trip collection's name is not a safe identifier, or its time to live is under seven days.</exception>
    public FirestoreTrippedTopicStore(FirestoreConfiguration configuration)
        : this(new FirestoreConnectionProvider(configuration), configuration)
    {
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> EndExpiredAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var client = await _connectionProvider.GetFirestoreClientAsync(cancellationToken).ConfigureAwait(false);

        var unmarked = await QueryUnmarkedAsync(client, cancellationToken).ConfigureAwait(false);
        var runOut = unmarked.Where(trip => trip.TripTime <= window.Cutoff).ToList();

        var ended = new List<TopicTrip>();
        foreach (var batch in InBatches(runOut))
        {
            ended.AddRange(await EndBatchAsync(client, batch, window, cancellationToken).ConfigureAwait(false));
        }

        return ended;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TopicTrip>> ReadLiveAsync(TripWindow window, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var client = await _connectionProvider.GetFirestoreClientAsync(cancellationToken).ConfigureAwait(false);

        var unmarked = await QueryUnmarkedAsync(client, cancellationToken).ConfigureAwait(false);

        return unmarked.Where(trip => trip.TripTime > window.Cutoff).Select(trip => trip.ToTopicTrip()).ToList();
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<TripWriteResult>> WriteAsync(IReadOnlyList<TopicTrip> trips, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var inOrdinalTopicOrder = InOrdinalTopicOrder(trips);
        var client = await _connectionProvider.GetFirestoreClientAsync(cancellationToken).ConfigureAwait(false);

        var results = new List<TripWriteResult>(inOrdinalTopicOrder.Count);
        foreach (var batch in InBatches(inOrdinalTopicOrder))
        {
            results.AddRange(await WriteBatchRetryingOnceAsync(client, batch, cancellationToken).ConfigureAwait(false));
        }

        return results;
    }

    private async Task<List<TripWriteResult>> WriteBatchRetryingOnceAsync(
        FirestoreClient client, List<TopicTrip> batch, CancellationToken cancellationToken)
    {
        try
        {
            return await WriteBatchAsync(client, batch, cancellationToken).ConfigureAwait(false);
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.Aborted)
        {
            return await WriteBatchAsync(client, batch, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<List<TripWriteResult>> WriteBatchAsync(
        FirestoreClient client, List<TopicTrip> batch, CancellationToken cancellationToken)
    {
        var transaction = await BeginTransactionAsync(client, cancellationToken).ConfigureAwait(false);
        try
        {
            return await WriteInTransactionAsync(client, transaction, batch, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await TryRollbackAsync(client, transaction).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<List<TripWriteResult>> WriteInTransactionAsync(
        FirestoreClient client, ByteString transaction, List<TopicTrip> batch, CancellationToken cancellationToken)
    {
        var stored = await GetStoredAsync(
            client, transaction, batch.Select(trip => trip.Topic.Value), cancellationToken).ConfigureAwait(false);

        var results = new List<TripWriteResult>(batch.Count);
        var writes = new List<Write>();
        foreach (var trip in batch)
        {
            stored.TryGetValue(trip.Topic.Value, out var existing);
            var (result, write) = OutcomeOf(trip, existing);
            results.Add(result);
            if (write != null)
                writes.Add(write);
        }

        await CommitAsync(client, transaction, writes, CallSettings.FromCancellationToken(cancellationToken)).ConfigureAwait(false);

        return results;
    }

    private (TripWriteResult Result, Write? Write) OutcomeOf(TopicTrip trip, StoredTrip? existing)
    {
        if (existing is null)
            return (new TripWriteResult(trip.Topic, null, trip.TripTime, false), ToWrite(trip.Topic.Value, trip.TripTime));

        var wins = trip.TripTime > existing.TripTime;
        var leftEnded = existing.EndedAt != null && !wins;
        var prior = existing.EndedAt == null ? existing.TripTime : (DateTimeOffset?)null;
        var stored = wins ? trip.TripTime : existing.TripTime;

        return (
            new TripWriteResult(trip.Topic, prior, stored, leftEnded),
            wins ? ToWrite(trip.Topic.Value, trip.TripTime) : null);
    }

    private async Task<IReadOnlyList<TopicTrip>> EndBatchAsync(
        FirestoreClient client, List<StoredTrip> batch, TripWindow window, CancellationToken cancellationToken)
    {
        var retriedAbort = false;
        var commitSettings = CallSettings.FromCancellationToken(cancellationToken).WithRetry(s_singleAttempt);
        for (var attempt = 1; batch.Count > 0; attempt++)
        {
            var writes = batch.Select(trip => MarkEnded(trip, window.Now)).ToList();
            try
            {
                await CommitAsync(client, ByteString.Empty, writes, commitSettings).ConfigureAwait(false);
                return batch.Select(trip => trip.ToTopicTrip()).ToList();
            }
            catch (RpcException exception) when (attempt < MaxEndCommitAttempts &&
                (exception.StatusCode is StatusCode.FailedPrecondition or StatusCode.NotFound ||
                 (exception.StatusCode == StatusCode.Aborted && !retriedAbort)))
            {
                var current = await GetStoredAsync(client, null, batch.Select(trip => trip.Topic), cancellationToken)
                    .ConfigureAwait(false);
                if (exception.StatusCode == StatusCode.Aborted)
                    retriedAbort = true;
                else if (batch.All(trip => current.TryGetValue(trip.Topic, out var stored) && stored.UpdateTime == trip.UpdateTime))
                    throw;

                batch = current.Values.Where(trip => trip.EndedAt == null && trip.TripTime <= window.Cutoff).ToList();
            }
        }

        return [];
    }

    // Runs under its own deadline, not the caller's token, so it still reaches the server after the caller has cancelled.
    private async Task TryRollbackAsync(FirestoreClient client, ByteString transaction)
    {
        try
        {
            await client.RollbackAsync(
                new RollbackRequest { Database = _configuration.DatabasePath, Transaction = transaction },
                CallSettings.FromExpiration(Expiration.FromTimeout(s_rollbackTimeout))).ConfigureAwait(false);
        }
        catch (Exception)
        {
        }
    }

    private async Task<List<StoredTrip>> QueryUnmarkedAsync(FirestoreClient client, CancellationToken cancellationToken)
    {
        var request = new RunQueryRequest
        {
            Parent = $"{_configuration.DatabasePath}/documents",
            StructuredQuery = new StructuredQuery
            {
                From = { new StructuredQuery.Types.CollectionSelector { CollectionId = _collectionName } },
                Where = new StructuredQuery.Types.Filter
                {
                    UnaryFilter = new StructuredQuery.Types.UnaryFilter
                    {
                        Op = StructuredQuery.Types.UnaryFilter.Types.Operator.IsNull,
                        Field = new StructuredQuery.Types.FieldReference { FieldPath = EndedAtField }
                    }
                }
            }
        };

        var trips = new List<StoredTrip>();
        using var response = client.RunQuery(request, CallSettings.FromCancellationToken(cancellationToken));
        await foreach (var item in response.GetResponseStream().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (item.Document == null)
                continue;

            trips.Add(ToStoredTrip(item.Document));
        }

        return trips;
    }

    private async Task<ByteString> BeginTransactionAsync(FirestoreClient client, CancellationToken cancellationToken)
    {
        var response = await client.BeginTransactionAsync(
            new BeginTransactionRequest { Database = _configuration.DatabasePath },
            CallSettings.FromCancellationToken(cancellationToken)).ConfigureAwait(false);

        return response.Transaction;
    }

    private async Task<Dictionary<string, StoredTrip>> GetStoredAsync(
        FirestoreClient client, ByteString? transaction, IEnumerable<string> topics, CancellationToken cancellationToken)
    {
        var request = new BatchGetDocumentsRequest { Database = _configuration.DatabasePath };
        if (transaction != null)
            request.Transaction = transaction;
        request.Documents.AddRange(topics.Select(topic => _configuration.GetDocumentName(_collectionName, ToDocumentId(topic))));

        var stored = new Dictionary<string, StoredTrip>(StringComparer.Ordinal);
        using var response = client.BatchGetDocuments(request, CallSettings.FromCancellationToken(cancellationToken));
        await foreach (var item in response.GetResponseStream().WithCancellation(cancellationToken).ConfigureAwait(false))
        {
            if (item.Found == null)
                continue;

            var trip = ToStoredTrip(item.Found);
            stored[trip.Topic] = trip;
        }

        return stored;
    }

    private async Task CommitAsync(
        FirestoreClient client, ByteString transaction, List<Write> writes, CallSettings callSettings)
    {
        var request = new CommitRequest { Database = _configuration.DatabasePath, Transaction = transaction };
        request.Writes.AddRange(writes);

        await client.CommitAsync(request, callSettings).ConfigureAwait(false);
    }

    private Write MarkEnded(StoredTrip trip, DateTimeOffset endedAt) => new()
    {
        Update = new Document
        {
            Name = _configuration.GetDocumentName(_collectionName, ToDocumentId(trip.Topic)),
            Fields = { [EndedAtField] = new Value { TimestampValue = Timestamp.FromDateTimeOffset(endedAt) } }
        },
        UpdateMask = new DocumentMask { FieldPaths = { EndedAtField } },
        CurrentDocument = new Precondition { UpdateTime = trip.UpdateTime }
    };

    private Write ToWrite(string topic, DateTimeOffset tripTime)
    {
        var document = new Document
        {
            Name = _configuration.GetDocumentName(_collectionName, ToDocumentId(topic)),
            Fields =
            {
                [TopicField] = new Value { StringValue = topic },
                [TripTimeField] = new Value { TimestampValue = Timestamp.FromDateTimeOffset(tripTime) },
                [EndedAtField] = TimestampOrNull(null),
                [TtlField] = TimestampOrNull(tripTime + _timeToLive)
            }
        };

        return new Write { Update = document };
    }

    private static Value TimestampOrNull(DateTimeOffset? value) =>
        value is { } timestamp
            ? new Value { TimestampValue = Timestamp.FromDateTimeOffset(timestamp) }
            : new Value { NullValue = Google.Protobuf.WellKnownTypes.NullValue.NullValue };

    private static StoredTrip ToStoredTrip(Document document)
    {
        var endedAt = document.Fields.TryGetValue(EndedAtField, out var ended) && ended.ValueTypeCase == Value.ValueTypeOneofCase.TimestampValue
            ? ended.TimestampValue.ToDateTimeOffset()
            : (DateTimeOffset?)null;

        return new StoredTrip(
            document.Fields[TopicField].StringValue,
            document.Fields[TripTimeField].TimestampValue.ToDateTimeOffset(),
            endedAt,
            document.UpdateTime);
    }

    private static string ToDocumentId(string topic) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(topic)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static IEnumerable<List<T>> InBatches<T>(IReadOnlyList<T> items)
    {
        for (var start = 0; start < items.Count; start += BatchSize)
        {
            var end = Math.Min(start + BatchSize, items.Count);
            var batch = new List<T>(end - start);
            for (var index = start; index < end; index++)
                batch.Add(items[index]);
            yield return batch;
        }
    }

    private static List<TopicTrip> InOrdinalTopicOrder(IReadOnlyList<TopicTrip> trips)
    {
        var distinctTopics = new HashSet<string>(StringComparer.Ordinal);
        foreach (var trip in trips)
        {
            if (!distinctTopics.Add(trip.Topic.Value))
                throw new ArgumentException($"The topic {trip.Topic.Value} appears more than once in the write", nameof(trips));
        }

        return trips.OrderBy(trip => trip.Topic.Value, StringComparer.Ordinal).ToList();
    }

    private sealed record StoredTrip(string Topic, DateTimeOffset TripTime, DateTimeOffset? EndedAt, Timestamp UpdateTime)
    {
        public TopicTrip ToTopicTrip() => new(new RoutingKey(Topic), TripTime);
    }
}
