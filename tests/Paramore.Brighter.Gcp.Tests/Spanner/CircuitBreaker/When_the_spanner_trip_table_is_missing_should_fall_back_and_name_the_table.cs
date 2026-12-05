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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.Cloud.Spanner.Data;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Base.Test.CircuitBreaker;
using Paramore.Brighter.CircuitBreaker;
using Paramore.Brighter.Logging;
using Paramore.Brighter.Outbox.Spanner;
using Paramore.Brighter.Spanner;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Spanner.CircuitBreaker;

[Trait("Category", "Spanner")]
[Collection("Spanner")]
public class SpannerMissingTripTableTests
{
    private static readonly TimeSpan s_bound = TimeSpan.FromSeconds(5);
    private const string READ_FAILED = "Reading tripped topics from the store failed with";
    private const string READ_STILL_FAILING = "Reading tripped topics from the store is still failing with";

    [Fact]
    public async Task When_the_spanner_trip_table_is_missing_should_fall_back_and_name_the_table()
    {
        // Arrange
        var tableName = $"missing_trips_{Guid.NewGuid():N}";
        var connectionProvider = new SpannerConnectionProvider(new SpannerTestHelper().Configuration);
        var store = new SpannerTrippedTopicStore(connectionProvider, tableName);
        var orders = new RoutingKey("orders");
        var logs = new CapturingLoggerProvider();
        using var loggerFactory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Debug).AddProvider(logs));
        var previousLoggerFactory = ApplicationLogging.LoggerFactory;
        ApplicationLogging.LoggerFactory = loggerFactory;

        try
        {
            var breaker = new DistributedOutboxCircuitBreaker(store);

            // Act
            var firstThrown = await Record.ExceptionAsync(() => breaker.ReadTrippedTopicsAsync());
            var firstReadFailures = logs.Entries.Where(IsReadFailure).ToList();

            breaker.TripTopic(orders);
            IReadOnlyCollection<RoutingKey>? secondRead = null;
            Exception? secondThrown = null;
            var deadline = DateTime.UtcNow + s_bound;
            while (!logs.Entries.Any(e => e.Message.Contains(READ_STILL_FAILING)) && DateTime.UtcNow < deadline)
            {
                secondThrown = await Record.ExceptionAsync(async () => secondRead = await breaker.ReadTrippedTopicsAsync());
                await Task.Delay(5);
            }

            var writeLogged = SpinWait.SpinUntil(
                () => logs.Entries.Any(e => e.Level == LogLevel.Warning && e.Message.Contains("Writing trips to the store failed")), s_bound);

            // Assert
            Assert.Null(firstThrown);
            var firstFailure = Assert.Single(firstReadFailures);
            Assert.Equal(LogLevel.Warning, firstFailure.Level);
            Assert.IsType<SpannerException>(firstFailure.Exception);
            Assert.Contains(tableName, firstFailure.Exception!.InnerException?.Message);

            Assert.Null(secondThrown);
            Assert.NotNull(secondRead);
            Assert.Contains(orders, secondRead!);
            var stillFailing = logs.Entries.First(e => e.Message.Contains(READ_STILL_FAILING));
            Assert.Equal(LogLevel.Debug, stillFailing.Level);
            Assert.Contains(nameof(SpannerException), stillFailing.Message);
            Assert.Single(logs.Entries, IsReadFailure);
            Assert.True(writeLogged, "The failed trip write was not logged");
            Assert.True(breaker.StoreStatus.IsUsingFallback);
            Assert.Equal(nameof(SpannerException), breaker.StoreStatus.LastFailure);
        }
        finally
        {
            ApplicationLogging.LoggerFactory = previousLoggerFactory;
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
