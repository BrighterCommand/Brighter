#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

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
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using MongoDB.Driver;
using MongoDB.Driver.Core.Events;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.MongoDb;
using Xunit;

namespace Paramore.Brighter.MongoDb.Tests.Outbox;

[Trait("Category", "MongoDB")]
public class MongoWriteCancellationTracingTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_cancelling_a_mongo_write_should_export_a_cancelled_database_span(bool bulk)
    {
        // Arrange
        var collection = $"Outbox{Uuid.New():N}";
        var server = new MongoUrl(Const.ConnectionString).Server;
        using var proxy = new HeldReplyProxy(server.Host, server.Port);
        proxy.Start();
        var settings = MongoClientSettings.FromConnectionString(Const.ConnectionString);
        settings.Server = new MongoServerAddress("127.0.0.1", proxy.Port);
        settings.DirectConnection = true;
        var insertStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        settings.ClusterConfigurator = cluster => cluster.Subscribe<CommandStartedEvent>(command =>
        {
            if (command.CommandName == "insert")
                insertStarted.TrySetResult();
        });
        var client = new MongoClient(settings);
        using var tracer = new BrighterTracer();
        var spans = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source == tracer.ActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = spans.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        var outbox = new MongoDbOutbox(new MongoDbConfiguration(client, Const.DatabaseName)
        {
            Outbox = new MongoDbCollectionConfiguration { Name = collection }
        });
        using var caller = new CancellationTokenSource();
        var context = new RequestContext();
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("mongo-cancel"), MessageType.MT_EVENT), new MessageBody("event"));

        try
        {
            await outbox.GetAsync(message.Id, context);
            outbox.Tracer = tracer;
            proxy.HoldReplies();

            // Act
            var write = bulk
                ? outbox.AddAsync([message], context, cancellationToken: caller.Token)
                : outbox.AddAsync(message, context, cancellationToken: caller.Token);
            await insertStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            caller.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => write.WaitAsync(TimeSpan.FromSeconds(10)));

            // Assert
            var span = Assert.Single(spans);
            Assert.Equal(ActivityKind.Client, span.Kind);
            Assert.Equal(ActivityStatusCode.Unset, span.Status);
            Assert.Single(span.Events, e => e.Name == "paramore.brighter.cancelled");
            Assert.DoesNotContain(span.Events, e => e.Name == "exception");
            Assert.Null(span.GetTagItem("error.type"));
        }
        finally
        {
            caller.Cancel();
            proxy.Dispose();
            var cluster = client.Cluster;
            client.Dispose();
            ClusterRegistry.Instance.UnregisterAndDisposeCluster(cluster);
            await Const.Client.GetDatabase(Const.DatabaseName).DropCollectionAsync(collection);
        }
    }
}
