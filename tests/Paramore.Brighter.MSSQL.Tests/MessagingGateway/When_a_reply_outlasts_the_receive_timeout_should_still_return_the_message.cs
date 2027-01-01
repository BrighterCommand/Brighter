#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Paramore.Brighter.MessagingGateway.MsSql;
using Paramore.Brighter.MessagingGateway.MsSql.SqlQueues;
using Paramore.Brighter.MsSql;
using Paramore.Brighter.MSSQL.Tests.MessagingGateway.TestDoubles;

namespace Paramore.Brighter.MSSQL.Tests.MessagingGateway;

[Property("Category", "MSSQL")]
public class MsSqlReceiveFaultTests : IDisposable
{
    private static readonly TimeSpan s_receiveTimeout = TimeSpan.FromMilliseconds(100);

    private readonly RoutingKey _topic = new($"receive-fault-{Guid.NewGuid()}");
    private readonly MsSqlMessageQueue<Message> _queue;
    private readonly SqlServerFaultProxy _proxy;
    private readonly MsSqlMessageConsumer _consumer;
    private readonly Message _message;

    public MsSqlReceiveFaultTests()
    {
        var testHelper = new MsSqlTestHelper();
        testHelper.SetupQueueDb();
        var configuration = testHelper.QueueConfiguration;

        _queue = new MsSqlMessageQueue<Message>(configuration, new MsSqlConnectionProvider(configuration));
        _proxy = new SqlServerFaultProxy(configuration.ConnectionString);
        _consumer = new MsSqlMessageConsumer(
            new RelationalDatabaseConfiguration(_proxy.ConnectionString, queueStoreTable: configuration.QueueStoreTable), _topic);
        _message = new Message(
            new MessageHeader(Guid.NewGuid().ToString(), _topic, MessageType.MT_COMMAND), new MessageBody("test content"));
    }

    [Test]
    public async Task When_a_reply_outlasts_the_receive_timeout_should_still_return_the_message()
    {
        //Arrange
        await OpenPooledConnectionAsync();
        _queue.Send(_message, _topic);
        _proxy.HoldReplies();

        //Act
        var receive = _consumer.ReceiveAsync(s_receiveTimeout);
        await WaitUntilServerHasDeletedTheMessageAsync();
        await Task.Delay(s_receiveTimeout * 5);
        _proxy.ReleaseReplies();
        var received = await receive;

        //Assert
        await Assert.That((await Assert.That(received).HasSingleItem()).Id).IsEqualTo(_message.Id);
    }

    [Test]
    public async Task When_a_caller_cancels_after_the_message_is_deleted_should_still_return_it()
    {
        //Arrange
        await OpenPooledConnectionAsync();
        _queue.Send(_message, _topic);
        _proxy.HoldReplies();
        using var cancellation = new CancellationTokenSource();

        //Act
        var receive = _consumer.ReceiveAsync(TimeSpan.FromMinutes(1), cancellation.Token);
        await WaitUntilServerHasDeletedTheMessageAsync();
        cancellation.Cancel();
        _proxy.ReleaseReplies();
        var received = await receive;

        //Assert
        await Assert.That((await Assert.That(received).HasSingleItem()).Id).IsEqualTo(_message.Id);
    }

    [Test]
    public async Task When_a_caller_cancels_while_connecting_should_throw_the_cancellation()
    {
        //Arrange
        _proxy.HoldReplies();
        using var cancellation = new CancellationTokenSource(s_receiveTimeout);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => _consumer.ReceiveAsync(TimeSpan.FromMinutes(1), cancellation.Token));

        //Assert
        await Assert.That(exception).IsAssignableTo<OperationCanceledException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_database_is_unavailable_should_report_a_channel_failure_and_then_recover(bool useAsync)
    {
        //Arrange
        await OpenPooledConnectionAsync();
        _queue.Send(_message, _topic);
        _proxy.GoDown();

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() => ReceiveAsync(useAsync));
        _proxy.ComeBack();
        var received = await ReceiveAsync(useAsync);

        //Assert
        var channelFailure = await Assert.That(exception).IsTypeOf<ChannelFailureException>();
        await Assert.That(channelFailure.InnerException).IsTypeOf<SqlException>();
        await Assert.That((await Assert.That(received).HasSingleItem()).Id).IsEqualTo(_message.Id);
    }

    public void Dispose()
    {
        _consumer.Dispose();
        _proxy.Dispose();
    }

    private async Task OpenPooledConnectionAsync() => await _consumer.ReceiveAsync(TimeSpan.FromSeconds(10));

    private async Task<Message[]> ReceiveAsync(bool useAsync) =>
        useAsync ? await _consumer.ReceiveAsync(s_receiveTimeout) : _consumer.Receive(s_receiveTimeout);

    private async Task WaitUntilServerHasDeletedTheMessageAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (_queue.IsMessageReady(_topic.Value))
            await Task.Delay(TimeSpan.FromMilliseconds(10), deadline.Token);
    }
}
