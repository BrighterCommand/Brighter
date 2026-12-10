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
using System.Net.Http;
using System.Threading.Tasks;
using Google.Api.Gax.Grpc;
using Google.Cloud.Firestore.V1;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Firestore;
using Paramore.Brighter.Gcp.Tests.CircuitBreaker.Firestore.TrippedTopics;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Paramore.Brighter.Outbox.Firestore;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

public sealed class FirestoreTrippedTopicStoreProvider : IAmATrippedTopicStoreProvider
{
    private readonly string _collection = $"trips_{Guid.NewGuid():N}";
    private readonly FirestoreConfiguration _configuration;
    private readonly FirestoreConnectionProvider _connectionProvider;

    public FirestoreTrippedTopicStoreProvider()
    {
        _configuration = Configuration.CreateTrippedTopics(_collection);
        _connectionProvider = new FirestoreConnectionProvider(_configuration);
    }

    public Task<IAmATrippedTopicStore> CreateStoreAsync() =>
        Task.FromResult<IAmATrippedTopicStore>(new FirestoreTrippedTopicStore(_connectionProvider, _configuration));

    public IAmATrippedTopicStore CreateStoreWithTtl(TimeSpan timeToLive)
    {
        var configuration = Configuration.CreateTrippedTopics(_collection, timeToLive);
        return new FirestoreTrippedTopicStore(new FirestoreConnectionProvider(configuration), configuration);
    }

    public IAmATrippedTopicStore CreateStoreOverTheSameTable() =>
        new FirestoreTrippedTopicStore(new FirestoreConnectionProvider(_configuration), _configuration);

    /// <inheritdoc />
    public Task<IAmATrippedTopicStore> CreateCountingStoreAsync(TrippedTopicStoreOperationCounter counter) =>
        Task.FromResult(CreateStoreOver(new CountingRequestHandler(counter)));

    /// <summary>Creates a trip store that sends Firestore RPCs through the supplied handler.</summary>
    /// <param name="handler">The HTTP handler for the store's gRPC channel.</param>
    /// <returns>A store over this provider's trip collection.</returns>
    public IAmATrippedTopicStore CreateStoreOver(HttpMessageHandler handler) =>
        new FirestoreTrippedTopicStore(CreateConfigurationOver(handler));

    public string DatabasePath => _configuration.DatabasePath;

    public string Collection => _collection;

    public string DocumentIdOf(RoutingKey topic) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(topic.Value)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Creates a Firestore client that sends RPCs through the supplied handler.</summary>
    /// <param name="handler">The HTTP handler for the client's gRPC channel.</param>
    /// <returns>The configured <see cref="FirestoreClient"/>.</returns>
    public Task<FirestoreClient> CreateClientOverAsync(HttpMessageHandler handler) =>
        new FirestoreConnectionProvider(CreateConfigurationOver(handler)).GetFirestoreClientAsync();

    public async Task<int> CountRowsAsync() => (await ListDocumentNamesAsync()).Count;

    /// <inheritdoc />
    public async Task<TrippedTopicStoreCancellationSetup> PrepareCancellationAsync(TimeSpan holdFor)
    {
        var store = await CreateStoreAsync();
        await store.WriteAsync([new TopicTrip(new RoutingKey("expired"), DateTimeOffset.UnixEpoch)]);

        var counter = new TrippedTopicStoreOperationCounter();
        var hold = new HoldingFirestoreRequestHandler();
        var configuration = CreateConfigurationOver(
            new CountingRequestHandler(counter, hold), throwOperationCanceledOnCancellation: true);

        return new TrippedTopicStoreCancellationSetup(
            new FirestoreTrippedTopicStore(configuration),
            storeHeld: true,
            release: hold.ReleaseAsync,
            counter,
            holdFor: holdFor,
            callHeld: hold.CallHeld);
    }

    public async Task DeleteStoreAsync()
    {
        try
        {
            var names = await ListDocumentNamesAsync();
            var client = await _connectionProvider.GetFirestoreClientAsync();
            foreach (var batch in names.Chunk(500))
            {
                var request = new CommitRequest { Database = _configuration.DatabasePath };
                request.Writes.AddRange(batch.Select(name => new Write { Delete = name }));
                await client.CommitAsync(request);
            }
        }
        catch (Exception)
        {
        }
    }

    private FirestoreConfiguration CreateConfigurationOver(HttpMessageHandler handler, bool throwOperationCanceledOnCancellation = false)
    {
        var configuration = Configuration.CreateTrippedTopics(_collection);
        var configure = configuration.Configure;
        configuration.Configure = builder =>
        {
            configure?.Invoke(builder);
            builder.GrpcAdapter = GrpcNetClientAdapter.Default.WithAdditionalOptions(options =>
            {
                options.HttpHandler = handler;
                options.ThrowOperationCanceledOnCancellation = throwOperationCanceledOnCancellation;
            });
        };

        return configuration;
    }

    public async Task<Document> ReadDocumentAsync(string documentId)
    {
        var client = await _connectionProvider.GetFirestoreClientAsync();
        return await client.GetDocumentAsync(new GetDocumentRequest
        {
            Name = _configuration.GetDocumentName(_collection, documentId)
        });
    }

    public async Task<System.Collections.Generic.List<string>> ListDocumentNamesAsync()
    {
        var client = await _connectionProvider.GetFirestoreClientAsync();
        var request = new RunQueryRequest
        {
            Parent = $"{_configuration.DatabasePath}/documents",
            StructuredQuery = new StructuredQuery
            {
                From = { new StructuredQuery.Types.CollectionSelector { CollectionId = _collection } }
            }
        };

        var names = new System.Collections.Generic.List<string>();
        using var response = client.RunQuery(request);
        await foreach (var item in response.GetResponseStream())
        {
            if (item.Document != null)
                names.Add(item.Document.Name);
        }

        return names;
    }
}
