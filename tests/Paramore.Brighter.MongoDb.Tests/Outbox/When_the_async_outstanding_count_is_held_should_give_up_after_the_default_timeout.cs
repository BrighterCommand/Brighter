#region Licence
/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel <guilhermeaappel@gmail.com>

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
using System.Diagnostics;
using System.Threading.Tasks;
using MongoDB.Driver;
using Paramore.Brighter.MongoDb.Tests.TestDoubles;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.Outbox;

[Property("Category", "MongoDB")]
public class OutstandingCountHeldReplyAsyncTests : IDisposable
{
    private readonly HeldReplyProxy _proxy;
    private readonly MongoClient _client;
    private readonly MongoDbOutbox _outbox;

    public OutstandingCountHeldReplyAsyncTests()
    {
        var server = new MongoUrl(Const.ConnectionString).Server;
        _proxy = new HeldReplyProxy(server.Host, server.Port);
        _proxy.Start();
        _client = new MongoClient(new MongoUrlBuilder(Const.ConnectionString)
        {
            Server = new MongoServerAddress("127.0.0.1", _proxy.Port),
            DirectConnection = true
        }.ToMongoUrl());
        _outbox = new MongoDbOutbox(new MongoDbConfiguration(_client, Const.DatabaseName)
        {
            Outbox = new MongoDbCollectionConfiguration { Name = $"Outbox{Uuid.New():N}" }
        });
    }

    [Test]
    public async Task When_the_async_outstanding_count_is_held_should_give_up_after_the_default_timeout()
    {
        //Arrange
        await _outbox.GetOutstandingMessageCountAsync(TimeSpan.FromMinutes(5), new RequestContext(), 100, null);
        _proxy.HoldReplies();
        var stopwatch = Stopwatch.StartNew();

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() =>
            _outbox.GetOutstandingMessageCountAsync(TimeSpan.FromMinutes(5), new RequestContext(), 100, null));
        stopwatch.Stop();

        //Assert
        await Assert.That(stopwatch.Elapsed).IsBetween(TimeSpan.FromSeconds(14), TimeSpan.FromSeconds(18));
        await Assert.That(exception).IsAssignableTo<OperationCanceledException>();
    }

    public void Dispose()
    {
        _proxy.Dispose();
        var cluster = _client.Cluster;
        _client.Dispose();
        ClusterRegistry.Instance.UnregisterAndDisposeCluster(cluster);
    }
}
