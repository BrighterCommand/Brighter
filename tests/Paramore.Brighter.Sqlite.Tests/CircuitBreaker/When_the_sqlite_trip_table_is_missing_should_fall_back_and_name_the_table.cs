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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

[Property("Category", "Sqlite")]
public class SqliteMissingTripTableTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(5);
    private const string READ_FAILED = "Reading tripped topics from the store failed with";
    private const string READ_STILL_FAILING = "Reading tripped topics from the store is still failing with";

    [Test]
    public async Task When_the_sqlite_trip_table_is_missing_should_fall_back_and_name_the_table()
    {
        // Arrange
        var tableName = $"missing_trips_{Guid.NewGuid():N}";
        var databasePath = Path.Combine(Path.GetTempPath(), $"brighter_sqlite_missing_{Guid.NewGuid():N}.db");
        var connectionProvider = new SqliteConnectionProvider(
            new RelationalDatabaseConfiguration($"Data Source={databasePath};Pooling=False"));
        var store = new SqliteTrippedTopicStore(connectionProvider, tableName);
        var orders = new RoutingKey("orders");
        var logs = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        var previousLoggerFactory = ApplicationLogging.LoggerFactory;
        ApplicationLogging.LoggerFactory = loggerFactory;

        try
        {
            var breaker = new DistributedOutboxCircuitBreaker(store);

            // Act
            var firstThrown = await TestExceptionRecorder.CaptureAsync(() => breaker.ReadTrippedTopicsAsync());
            var firstReadFailures = logs.Entries.Where(IsReadFailure).ToList();

            breaker.TripTopic(orders);
            IReadOnlyCollection<RoutingKey>? secondRead = null;
            Exception? secondThrown = null;
            var deadline = DateTime.UtcNow + s_bound;
            while (!logs.Entries.Any(e => e.Message.Contains(READ_STILL_FAILING)) && DateTime.UtcNow < deadline)
            {
                secondThrown = await TestExceptionRecorder.CaptureAsync(async () => secondRead = await breaker.ReadTrippedTopicsAsync());
                await Task.Delay(5);
            }

            var writeLogged = SpinWait.SpinUntil(
                () => logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Writing trips to the store failed")), s_bound);

            // Assert
            await Assert.That(firstThrown).IsNull();
            var firstFailure = await Assert.That(firstReadFailures).HasSingleItem();
            await Assert.That(firstFailure.Level).IsEqualTo(LogLevel.Warning);
            await Assert.That(firstFailure.Exception).IsTypeOf<SqliteException>();
            await Assert.That(firstFailure.Exception!.Message).Contains($"no such table: {tableName}");

            await Assert.That(secondThrown).IsNull();
            await Assert.That(secondRead).IsNotNull();
            await Assert.That(secondRead!).Contains(orders);
            var stillFailing = logs.Entries.First(e => e.Message.Contains(READ_STILL_FAILING));
            await Assert.That(stillFailing.Level).IsEqualTo(LogLevel.Debug);
            await Assert.That(stillFailing.Message).Contains(nameof(SqliteException));
            await Assert.That(logs.Entries.Where(IsReadFailure)).HasSingleItem();
            await Assert.That(writeLogged).IsTrue().Because("The failed trip write was not logged");
            await Assert.That(breaker.StoreStatus.IsUsingFallback).IsTrue();
            await Assert.That(breaker.StoreStatus.LastFailure).IsEqualTo(nameof(SqliteException));
        }
        finally
        {
            ApplicationLogging.LoggerFactory = previousLoggerFactory;
            SqliteConnection.ClearAllPools();
            try { File.Delete(databasePath); } catch (IOException) { }
        }
    }

    private static bool IsReadFailure(CapturedEntry entry) => entry.Message.Contains(READ_FAILED);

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
