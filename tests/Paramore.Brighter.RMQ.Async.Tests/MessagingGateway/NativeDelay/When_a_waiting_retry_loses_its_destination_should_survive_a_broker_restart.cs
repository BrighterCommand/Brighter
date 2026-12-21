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

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using RabbitMQ.Client;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeDelay;

[Property("Category", "RMQRestart")]
[NotInParallel]
public class RmqRestartRecoveryTests
{
    [Test]
    [Arguments(QueueType.Classic)]
    [Arguments(QueueType.Quorum)]
    public async Task When_a_waiting_retry_loses_its_destination_should_survive_a_broker_restart(QueueType queueType)
    {
        Skip.When(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("RMQ_RESTART_TEST_CONTAINER")),
            "Requires a dedicated RabbitMQ container explicitly designated for restart.");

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
        await using (var original = new RmqMessageConsumer(connection, queue, topic, isDurable: true, queueType: queueType))
        await using (var producer = new RmqMessageProducer(connection))
        {
            await original.PurgeAsync();
            await producer.SendAsync(message);
            var received = await Assert.That(await original.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
            await Assert.That(received.Id).IsEqualTo(message.Id);
            await using var broker = await factory.CreateConnectionAsync();
            await using var admin = await broker.CreateChannelAsync();
            await admin.QueueUnbindAsync(queue.Value, connection.RequeueTopologyPrefix + ".delivery",
                "#." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(queue.Value))));
            await Assert.That(await original.RequeueAsync(received, TimeSpan.FromSeconds(1))).IsTrue();
            await Assert.That((await Assert.That(await original.ReceiveAsync(TimeSpan.FromSeconds(2))).HasSingleItem()).IsEmpty).IsTrue();
        }

        //Act
        var container = Environment.GetEnvironmentVariable("RMQ_RESTART_TEST_CONTAINER")!;
        await DockerAsync("restart", container);
        await using var cleanup = await ConnectWhenReadyAsync(factory);

        //Assert
        await using var recovery = new RmqMessageConsumer(connection, queue, topic, isDurable: true, queueType: queueType);
        var wait = Stopwatch.StartNew();
        Message retry;
        do
        {
            retry = await Assert.That(await recovery.ReceiveAsync(TimeSpan.FromSeconds(2))).HasSingleItem();
        } while (retry.IsEmpty && wait.Elapsed < TimeSpan.FromMinutes(4));
        await Assert.That(retry.IsEmpty).IsFalse();
        await Assert.That(retry.Persist).IsTrue();
        await new RmqMessageAssertion().AssertAsync(message, retry);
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
        await Assert.That(process.ExitCode).IsEqualTo(0);
    }

}
