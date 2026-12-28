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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
[NotInParallel]
public class MongoDbMissingTripCollectionTests : IDisposable
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(5);
    private const string READ_FAILED = "Reading tripped topics from the store failed with";
    private const string READ_STILL_FAILING = "Reading tripped topics from the store is still failing with";
    private readonly string _databaseName = $"brighter_trip_missing_{Guid.NewGuid():N}";
    private readonly string _collectionName = $"missing_trips_{Guid.NewGuid():N}";
    private readonly ILoggerFactory _originalFactory = ApplicationLogging.LoggerFactory;
    private readonly CapturingLoggerProvider _logs = new();

    public MongoDbMissingTripCollectionTests()
    {
        ApplicationLogging.LoggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(_logs));
    }

    [Test]
    public async Task When_the_mongodb_trip_collection_is_missing_under_validate_should_fall_back_and_name_it()
    {
        // Arrange
        var store = CreateStore(OnResolvingACollection.Validate);
        var orders = new RoutingKey("orders");
        var breaker = new DistributedOutboxCircuitBreaker(store);

        // Act
        var firstThrown = await TestExceptionRecorder.CaptureAsync(() => breaker.ReadTrippedTopicsAsync());
        var firstReadFailures = _logs.Entries.Where(IsReadFailure).ToList();

        breaker.TripTopic(orders);
        IReadOnlyCollection<RoutingKey>? secondRead = null;
        Exception? secondThrown = null;
        var deadline = DateTime.UtcNow + s_bound;
        while (!_logs.Entries.Any(e => e.Message.Contains(READ_STILL_FAILING)) && DateTime.UtcNow < deadline)
        {
            secondThrown = await TestExceptionRecorder.CaptureAsync(async () => secondRead = await breaker.ReadTrippedTopicsAsync());
            await Task.Delay(5);
        }

        var writeLogged = SpinWait.SpinUntil(
            () => _logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Writing trips to the store failed")), s_bound);

        // Assert
        await Assert.That(firstThrown).IsNull();
        var firstFailure = await Assert.That(firstReadFailures).HasSingleItem();
        await Assert.That(firstFailure.Level).IsEqualTo(LogLevel.Warning);
        await Assert.That(firstFailure.Exception).IsTypeOf<InvalidOperationException>();
        await Assert.That(firstFailure.Exception!.Message).Contains(_collectionName);

        await Assert.That(secondThrown).IsNull();
        await Assert.That(secondRead).IsNotNull();
        await Assert.That(secondRead!).Contains(orders);
        var stillFailing = _logs.Entries.First(e => e.Message.Contains(READ_STILL_FAILING));
        await Assert.That(stillFailing.Level).IsEqualTo(LogLevel.Debug);
        await Assert.That(stillFailing.Message).Contains(nameof(InvalidOperationException));
        await Assert.That(_logs.Entries.Where(IsReadFailure)).HasSingleItem();
        await Assert.That(writeLogged).IsTrue().Because("The failed trip write was not logged");
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsTrue();
        await Assert.That(breaker.StoreStatus.LastFailure).IsEqualTo(nameof(InvalidOperationException));
    }

    [Test]
    public async Task When_the_mongodb_trip_collection_is_missing_under_assume_should_read_no_trips_and_fail_nothing()
    {
        // Arrange
        var store = CreateStore(OnResolvingACollection.Assume);
        var breaker = new DistributedOutboxCircuitBreaker(store);

        // Act
        var topics = await breaker.ReadTrippedTopicsAsync();

        // Assert
        await Assert.That(topics).IsEmpty();
        await Assert.That(breaker.StoreStatus.IsUsingFallback).IsFalse();
        await Assert.That(_logs.Entries.Where(e => e.Level >= LogLevel.Warning)).IsEmpty();
    }

    private MongoDbTrippedTopicStore CreateStore(OnResolvingACollection makeCollection) =>
        new(new MongoDbConfiguration(Const.Client, _databaseName)
        {
            TrippedTopics = new MongoDbCollectionConfiguration { Name = _collectionName, MakeCollection = makeCollection }
        });

    private static bool IsReadFailure(CapturedEntry entry) => entry.Message.Contains(READ_FAILED);

    public void Dispose()
    {
        ApplicationLogging.LoggerFactory = _originalFactory;
        Const.Client.DropDatabase(_databaseName);
    }

    private sealed record CapturedEntry(LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ConcurrentQueue<CapturedEntry> _entries = new();

        public CapturedEntry[] Entries => _entries.ToArray();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<CapturedEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new CapturedEntry(logLevel, formatter(state, exception), exception));
        }
    }
}
