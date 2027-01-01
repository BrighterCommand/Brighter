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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using MongoDB.Bson;
using MongoDB.Driver;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
[NotInParallel]
public class When_the_mongodb_trip_ttl_is_changed_without_dropping_the_index_should_fail_resolution : IDisposable
{
    private static readonly TimeSpan s_oldTtl = TimeSpan.FromDays(7);
    private static readonly TimeSpan s_newTtl = TimeSpan.FromDays(8);
    private readonly string _databaseName = $"brighter_trip_ttl_change_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"trips_{Guid.NewGuid():N}";
    private readonly IMongoDatabase _database;
    private readonly ILoggerFactory _originalFactory = ApplicationLogging.LoggerFactory;
    private readonly WarningRecorder _recorder = new();

    public When_the_mongodb_trip_ttl_is_changed_without_dropping_the_index_should_fail_resolution()
    {
        _database = Const.Client.GetDatabase(_databaseName);
        ApplicationLogging.LoggerFactory = LoggerFactory.Create(builder => builder.AddProvider(_recorder));
    }

    [Test]
    public async Task When_the_ttl_is_changed_without_dropping_the_index_should_fail_resolution_and_leave_the_old_index()
    {
        // Arrange
        var indexName = $"brighter_ttl_{_collectionName}";
        await _database.CreateCollectionAsync(_collectionName);
        await _database.GetCollection<BsonDocument>(_collectionName).Indexes.CreateOneAsync(
            new CreateIndexModel<BsonDocument>(new BsonDocument("TimeStamp", 1),
                new CreateIndexOptions { Name = indexName, ExpireAfter = s_oldTtl }));
        var store = new MongoDbTrippedTopicStore(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration
            {
                Name = _collectionName,
                MakeCollection = OnResolvingACollection.CreateIfNotExists,
                TimeToLive = s_newTtl
            }
        });
        var breaker = new DistributedOutboxCircuitBreaker(store, timeProvider: new FakeTimeProvider());

        // Act
        var topics = await breaker.ReadTrippedTopicsAsync();

        // Assert
        await Assert.That(topics).IsEmpty();
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsTrue();
        await Assert.That(breaker.StoreStatus.LastFailure).IsEqualTo(nameof(MongoCommandException));
        var warning = await Assert.That(_recorder.Warnings.Where(entry => entry.Exception is MongoCommandException)).HasSingleItem();
        await Assert.That(warning.Exception!.Message).Contains(indexName);

        var indexes = await ListIndexesAsync();
        var oldIndex = await Assert.That(indexes.Where(index => index["name"].AsString == indexName)).HasSingleItem();
        await Assert.That(oldIndex["expireAfterSeconds"].ToInt64()).IsEqualTo((long)s_oldTtl.TotalSeconds);
    }

    private async Task<List<BsonDocument>> ListIndexesAsync()
    {
        using var cursor = await _database.GetCollection<BsonDocument>(_collectionName).Indexes.ListAsync();
        return await cursor.ToListAsync();
    }

    public void Dispose()
    {
        ApplicationLogging.LoggerFactory = _originalFactory;
        Const.Client.DropDatabase(_databaseName);
    }

    private sealed class WarningRecorder : ILoggerProvider
    {
        private readonly ConcurrentQueue<(string Message, Exception? Exception)> _warnings = new();

        public IReadOnlyList<(string Message, Exception? Exception)> Warnings => _warnings.ToList();

        public ILogger CreateLogger(string categoryName) => new Recorder(_warnings);

        public void Dispose() { }

        private sealed class Recorder(ConcurrentQueue<(string, Exception?)> warnings) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel == LogLevel.Warning)
                    warnings.Enqueue((formatter(state, exception), exception));
            }
        }
    }
}
