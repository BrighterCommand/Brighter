#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili <a.ushikishvili@gmail.com>
Copyright © 2026 Irakli Gabisonia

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

using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using RabbitMQ.Client;
using Xunit;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeDelay;

[Trait("Category", "RMQRestart")]
public class RmqRestartRecoveryTests
{
    [RestartTheory]
    [InlineData(QueueType.Classic)]
    [InlineData(QueueType.Quorum)]
    public async Task When_a_waiting_retry_loses_its_destination_should_survive_a_broker_restart(QueueType queueType)
    {
        //Arrange
        var uri = new Uri(Environment.GetEnvironmentVariable("RMQ_NATIVE_DELAY_URI") ?? "amqp://guest:guest@localhost:5673/%2f");
        var factory = new ConnectionFactory { Uri = uri };
        var connection = new RmqMessagingGatewayConnection
        {
            AmpqUri = new AmqpUriSpecification(uri),
            Exchange = new Exchange("brighter.restart-test", durable: true)
        };
        var queue = new ChannelName(Guid.NewGuid().ToString());
        var topic = new RoutingKey("invoices");
        var message = new DefaultMessageBuilder().SetTopic(topic).Build();
        await using (var original = new RmqMessageConsumer(connection, queue, topic, isDurable: true, queueType: queueType, loggerFactory: NullLoggerFactory.Instance))
        await using (var producer = new RmqMessageProducer(connection, loggerFactory: NullLoggerFactory.Instance))
        {
            await original.PurgeAsync();
            await producer.SendAsync(message);
            var received = Assert.Single(await original.ReceiveAsync(TimeSpan.FromSeconds(5)));
            Assert.Equal(message.Id, received.Id);
            await using var broker = await factory.CreateConnectionAsync();
            await using var admin = await broker.CreateChannelAsync();
            await admin.QueueUnbindAsync(queue.Value, connection.RequeueTopologyPrefix + ".delivery",
                "#." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(queue.Value))));
            Assert.True(await original.RequeueAsync(received, TimeSpan.FromSeconds(1)));
            Assert.True(Assert.Single(await original.ReceiveAsync(TimeSpan.FromSeconds(2))).IsEmpty);
        }

        //Act
        var container = Environment.GetEnvironmentVariable("RMQ_RESTART_TEST_CONTAINER")!;
        await DockerAsync("restart", container);
        await using var cleanup = await ConnectWhenReadyAsync(factory);

        //Assert
        await using var recovery = new RmqMessageConsumer(connection, queue, topic, isDurable: true, queueType: queueType, loggerFactory: NullLoggerFactory.Instance);
        var wait = Stopwatch.StartNew();
        Message retry;
        do
        {
            retry = Assert.Single(await recovery.ReceiveAsync(TimeSpan.FromSeconds(2)));
        } while (retry.IsEmpty && wait.Elapsed < TimeSpan.FromMinutes(4));
        Assert.False(retry.IsEmpty);
        Assert.True(retry.Persist);
        new RmqMessageAssertion().Assert(message, retry);
        await recovery.AcknowledgeAsync(retry);
        await using var channel = await cleanup.CreateChannelAsync();
        await channel.QueueDeleteAsync(queue.Value);
    }

    private static async Task<IConnection> ConnectWhenReadyAsync(ConnectionFactory factory)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        while (true)
        {
            try
            { return await factory.CreateConnectionAsync(timeout.Token); }
            catch (RabbitMQ.Client.Exceptions.BrokerUnreachableException) when (!timeout.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
        }
    }

    private static async Task DockerAsync(params string[] arguments)
    {
        var start = new ProcessStartInfo("docker") { UseShellExecute = false };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        await process.WaitForExitAsync(timeout.Token);
        Assert.Equal(0, process.ExitCode);
    }

    private sealed class RestartTheoryAttribute : TheoryAttribute
    {
        public RestartTheoryAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RMQ_RESTART_TEST_CONTAINER")))
                Skip = "Requires a dedicated RabbitMQ container explicitly designated for restart.";
        }
    }
}
