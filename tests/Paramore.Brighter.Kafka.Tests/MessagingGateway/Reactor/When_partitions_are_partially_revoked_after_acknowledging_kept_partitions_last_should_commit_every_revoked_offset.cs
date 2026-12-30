#region Licence
/* The MIT License (MIT)
Copyright © 2026 Brighter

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
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Confluent.Kafka;
using Paramore.Brighter.MessagingGateway.Kafka;

namespace Paramore.Brighter.Kafka.Tests.MessagingGateway.Reactor;

[Property("Category", "Kafka")]
public class CooperativeRevokeCommitTests : IDisposable
{
    private const int PartitionCount = 4;
    private const int MessagesPerPartition = 3;

    private readonly string _topic = Guid.NewGuid().ToString();
    private readonly string _groupId = Guid.NewGuid().ToString();
    private readonly IProducer<string, byte[]> _mockClusterProducer;
    private readonly string _bootstrapServers;

    public CooperativeRevokeCommitTests()
    {
        var producerConfig = new ProducerConfig { BootstrapServers = "unused-with-a-mock-cluster" };
        producerConfig.Set("test.mock.num.brokers", "1");
        _mockClusterProducer = new ProducerBuilder<string, byte[]>(producerConfig).Build();

        using var admin = new DependentAdminClientBuilder(_mockClusterProducer.Handle).Build();
        var broker = admin.GetMetadata(TimeSpan.FromSeconds(5)).Brokers[0];
        _bootstrapServers = $"{broker.Host}:{broker.Port}";
    }

    [Test]
    public async Task When_partitions_are_partially_revoked_after_acknowledging_kept_partitions_last_should_commit_every_revoked_offset()
    {
        //Arrange
        await Assert.That(AutoCreateTopic()).IsEqualTo(PartitionCount);
        await ProduceToEveryPartition();

        using var consumerA = CreateCooperativeConsumer();
        var received = ReceiveAll(consumerA, PartitionCount * MessagesPerPartition);
        await Assert.That(received.Count).IsEqualTo(PartitionCount * MessagesPerPartition);

        AcknowledgeInPartitionOrder(consumerA, received);
        var lastAcknowledgedPartition = PartitionCount - 1;

        //Act
        using var consumerB = JoinGroupAndTakePartitions(consumerA);
        var revoked = consumerB.Assignment.Select(tp => tp.Partition.Value).ToList();
        await Assert.That(revoked).DoesNotContain(lastAcknowledgedPartition);

        //Assert
        var committed = consumerB.Committed(consumerB.Assignment, TimeSpan.FromSeconds(5));
        foreach (var offset in committed)
            await Assert.That(offset.Offset.Value).IsEqualTo(MessagesPerPartition);

        var keptPartitionCount = PartitionCount - revoked.Count;
        await Assert.That(consumerA.StoredOffsets()).IsEqualTo(keptPartitionCount * MessagesPerPartition);

        consumerA.Close();
        consumerB.Close();
    }

    private int AutoCreateTopic()
    {
        using var admin = new DependentAdminClientBuilder(_mockClusterProducer.Handle).Build();
        return admin.GetMetadata(_topic, TimeSpan.FromSeconds(5)).Topics[0].Partitions.Count;
    }

    private async Task ProduceToEveryPartition()
    {
        for (var offset = 0; offset < MessagesPerPartition; offset++)
        for (var partition = 0; partition < PartitionCount; partition++)
            await _mockClusterProducer.ProduceAsync(
                new TopicPartition(_topic, new Partition(partition)),
                new Message<string, byte[]> { Key = $"key-{partition}", Value = [1] });
    }

    private KafkaMessageConsumer CreateCooperativeConsumer()
    {
        return new KafkaMessageConsumer(
            new KafkaMessagingGatewayConfiguration
            {
                Name = "Kafka Cooperative Revoke Test",
                BootStrapServers = [_bootstrapServers]
            },
            new RoutingKey(_topic),
            _groupId,
            commitBatchSize: 1000,
            sweepUncommittedOffsetsInterval: TimeSpan.FromMinutes(10),
            partitionAssignmentStrategy: PartitionAssignmentStrategy.CooperativeSticky,
            makeChannels: OnMissingChannel.Assume);
    }

    private static List<Message> ReceiveAll(KafkaMessageConsumer consumer, int expected)
    {
        var received = new List<Message>();
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (received.Count < expected && DateTime.UtcNow < deadline)
            received.AddRange(consumer.Receive(TimeSpan.FromMilliseconds(500))
                .Where(m => m.Header.MessageType != MessageType.MT_NONE));
        return received;
    }

    private IConsumer<Ignore, Ignore> JoinGroupAndTakePartitions(KafkaMessageConsumer consumerA)
    {
        var consumerB = new ConsumerBuilder<Ignore, Ignore>(new ConsumerConfig
        {
            BootstrapServers = _bootstrapServers,
            GroupId = _groupId,
            EnableAutoCommit = false,
            PartitionAssignmentStrategy = PartitionAssignmentStrategy.CooperativeSticky
        }).Build();
        consumerB.Subscribe(_topic);

        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (consumerB.Assignment.Count == 0 && DateTime.UtcNow < deadline)
        {
            consumerA.Receive(TimeSpan.FromMilliseconds(100));
            consumerB.Consume(TimeSpan.FromMilliseconds(100));
        }

        return consumerB;
    }

    private static void AcknowledgeInPartitionOrder(KafkaMessageConsumer consumer, List<Message> received)
    {
        foreach (var message in received.OrderBy(PartitionOf))
            consumer.Acknowledge(message);
    }

    private static int PartitionOf(Message message)
    {
        return ((TopicPartitionOffset)message.Header.Bag[HeaderNames.PARTITION_OFFSET]).Partition.Value;
    }

    public void Dispose()
    {
        _mockClusterProducer.Dispose();
    }
}
