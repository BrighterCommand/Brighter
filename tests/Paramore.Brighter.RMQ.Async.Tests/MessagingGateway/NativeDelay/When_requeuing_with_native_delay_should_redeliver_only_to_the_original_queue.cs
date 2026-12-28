#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili <a.ushikishvili@gmail.com>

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

using System.Collections.Generic;
using System.Data.Common;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.MessagingGateway.RMQ.Async;
using Paramore.Brighter.Outbox.Sqlite;
using Polly.Registry;
using RabbitMQ.Client;
using Paramore.Brighter.RMQ.Async.Tests.TestDoubles;
using DeferredPump = Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeQuorum.ConformanceDeferredPump;

namespace Paramore.Brighter.RMQ.Async.Tests.MessagingGateway.NativeDelay;

[Property("Category", "RMQNativeDelay")]
[NotInParallel("RMQNativeDelay")]
public class RmqNativeDelayTests
{
    private static readonly Uri s_brokerUri = new(
        Environment.GetEnvironmentVariable("RMQ_NATIVE_DELAY_URI") ?? "amqp://guest:guest@localhost:5673/%2f");
    private bool _privateTopology;
    private readonly string _exchangeName = $"brighter.native-delay.{Guid.NewGuid():N}";
    private readonly ChannelName _queueName = new(Guid.NewGuid().ToString());
    private readonly ChannelName _otherQueueName = new(Guid.NewGuid().ToString());
    private readonly RoutingKey _topic = new("native.delay.original");
    private IConnection _broker = null!;

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        _broker = await new ConnectionFactory { Uri = s_brokerUri }.CreateConnectionAsync();
    }

    [Test]
    [Arguments("cloudEvents:source", "cloudEvents:id")]
    [Arguments("cloudEvents_source", "cloudEvents_id")]
    public async Task When_sources_share_an_event_id_should_retry_each_payload(string sourceHeader, string idHeader)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.UseRequeueOutbox(new InMemoryOutbox(TimeProvider.System), _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        foreach (var tenant in new[] { "A", "B" })
        {
            var properties = new BasicProperties();
            properties.ContentType = properties.Type = "text/plain";
            properties.Headers = new Dictionary<string, object> { [sourceHeader] = "urn:tenant:" + tenant, [idHeader] = "shared-id" };
            await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, Encoding.UTF8.GetBytes(tenant));
        }

        //Act
        await using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume))
        {
            foreach (var tenant in new[] { "A", "B" })
            {
                var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
                await Assert.That(received.Header.Source.ToString()).IsEqualTo("urn:tenant:" + tenant);
                await Assert.That(await consumer.RequeueAsync(received, TimeSpan.Zero)).IsTrue();
            }
        }

        //Assert
        await admin.WaitForReadyMessagesAsync(_queueName.Value, expectedCount: 2);
        var retryIds = new HashSet<string>();
        foreach (var tenant in new[] { "A", "B" })
        {
            var retry = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
            await Assert.That(retry).IsNotNull();
            await Assert.That(Encoding.UTF8.GetString(retry.Body.ToArray())).IsEqualTo(tenant);
            await Assert.That(retryIds.Add(retry.BasicProperties.MessageId!)).IsTrue();
            foreach (var key in new[] { "cloudEvents:source", "cloudEvents_source" })
                await Assert.That(Encoding.UTF8.GetString((byte[])retry.BasicProperties.Headers![key]!)).IsEqualTo("urn:tenant:" + tenant);
        }
    }

    [Test]
    [Arguments(false, null, null, null)]
    [Arguments(false, null, null, "gzip")]
    [Arguments(true, null, null, null)]
    [Arguments(true, "invoice.created", "brighter-correlation", "gzip")]
    [Arguments(false, "invoice.created", null, "gzip", 1)]
    [Arguments(true, "invoice.created", null, "gzip", 1)]
    public async Task When_retrying_an_external_message_should_preserve_its_wire_metadata(
        bool useOutbox, string? amqpType, string? brighterCorrelation, string? contentEncoding, int delaySeconds = 0)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var database = new SqliteConnection();
        if (useOutbox)
            connection.UseRequeueOutbox(await OpenRetryOutboxAsync(database, binaryStorage: false), _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = new BasicProperties();
        properties.MessageId = "invoice-42";
        properties.ContentType = "application/json";
        properties.ContentEncoding = contentEncoding;
        properties.Type = amqpType;
        if (contentEncoding != null)
        {
            properties.Priority = 8;
            properties.AppId = "billing";
        }
        properties.CorrelationId = "amqp-correlation";
        byte[] opaque = [0xff, 0x80];
        properties.Headers = new Dictionary<string, object> { ["opaque"] = opaque, ["null-field"] = null!, ["label"] = "invoice" };
        var eventTime = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.FromHours(5)).AddTicks(7891234);
        properties.Headers[HeaderNames.CLOUD_EVENTS_TIME] = eventTime.ToString("O");
        if (brighterCorrelation != null)
            properties.Headers["CorrelationId"] = brighterCorrelation;
        var payload = Encoding.UTF8.GetBytes("{\"value\":1}");
        if (contentEncoding == "gzip")
        {
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                gzip.Write(payload);
            payload = compressed.ToArray();
        }
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, payload);

        //Act
        await using (var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Create))
        {
            var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
            await Assert.That(received.DeliveryTag > 0).IsTrue();
            await Assert.That(received.Header.TimeStamp).IsEqualTo(eventTime);
            await Assert.That(received.Body.ToByteArray()).IsEquivalentTo(payload, TUnit.Assertions.Enums.CollectionOrdering.Matching);
            await Assert.That(received.Body.ContentType?.MediaType).IsEqualTo("application/json");
            await Assert.That(received.Header.Bag["label"]).IsEqualTo("invoice");
            await Assert.That(received.Header.CorrelationId?.Value).IsEqualTo(brighterCorrelation ?? properties.CorrelationId);
            await Assert.That(await consumer.RequeueAsync(received, TimeSpan.FromSeconds(delaySeconds))).IsTrue();
            var redelivered = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
            await Assert.That(redelivered.Header.TimeStamp).IsEqualTo(eventTime);
        }

        //Assert
        await admin.WaitForReadyMessagesAsync(_queueName.Value);
        var retry = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
        await Assert.That(retry).IsNotNull();
        await Assert.That(retry.Body.ToArray()).IsEquivalentTo(payload, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(retry.BasicProperties.Type).IsEqualTo(amqpType);
        await Assert.That(retry.BasicProperties.ContentType).IsEqualTo("application/json");
        await Assert.That(retry.BasicProperties.ContentEncoding).IsEqualTo(contentEncoding);
        await Assert.That(retry.BasicProperties.AppId).IsEqualTo(properties.AppId);
        await Assert.That(retry.BasicProperties.IsPriorityPresent()).IsEqualTo(properties.IsPriorityPresent());
        await Assert.That(retry.BasicProperties.Priority).IsEqualTo(properties.Priority);
        await Assert.That(retry.BasicProperties.Timestamp.UnixTime).IsEqualTo(eventTime.ToUnixTimeSeconds());
        await Assert.That(retry.BasicProperties.CorrelationId).IsEqualTo(properties.CorrelationId);
        await Assert.That(await Assert.That(retry.BasicProperties.Headers!["opaque"]).IsTypeOf<byte[]>()).IsEquivalentTo(opaque, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(retry.BasicProperties.Headers["null-field"]).IsNull();
        if (brighterCorrelation != null)
            await Assert.That(Encoding.UTF8.GetString((byte[])retry.BasicProperties.Headers["CorrelationId"]!)).IsEqualTo(brighterCorrelation);
    }

    [Test]
    public async Task When_an_outbox_retry_has_no_stable_id_should_stop_the_pump_and_release_the_original()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        connection.UseRequeueOutbox(outbox, _topic);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var body = DeferredPump.CommandBody();
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, new BasicProperties(), body);
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, makeChannels: OnMissingChannel.Assume);
        var channel = DeferredPump.CreateRecordingChannelAsync(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateProactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));

        //Act
        var running = Task.Run(pump.Run);
        try
        {
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            channel.Stop(_topic);
            await running.WaitAsync(TimeSpan.FromSeconds(5));
        }

        //Assert
        await admin.WaitForReadyMessagesAsync(_queueName.Value);
        var original = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
        await Assert.That(original).IsNotNull();
        await Assert.That(original.Body.ToArray()).IsEquivalentTo(body, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext())).IsEmpty();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task When_a_quorum_retry_route_is_unavailable_should_keep_the_original_until_recovery(bool stopDuringOutage, bool useGlobalScheduler)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        var stage = _exchangeName + ".0";
        var binding = string.Concat(Enumerable.Repeat("*.", 15)) + "1.#";
        await using var admin = await _broker.CreateChannelAsync();
        await using (var setup = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true, queueType: QueueType.Quorum))
            await setup.PurgeAsync();
        await admin.QueueUnbindAsync(stage, stage, binding, null);
        var original = new DefaultMessageBuilder().SetTopic(_topic).SetBody(DeferredPump.CommandBody()).Build();
        await using var producer = new RmqMessageProducer(connection);
        await producer.SendAsync(original);
        var consumingConnection = CreateConnection(ExchangeType.Direct);
        consumingConnection.RequeueTopologyPrefix = _exchangeName;
        if (useGlobalScheduler)
            consumingConnection.RequeueScheduler = RequeueSchedulerMode.Global;
        await using var consumer = new RmqMessageConsumer(consumingConnection, _queueName, _topic, isDurable: true,
            makeChannels: OnMissingChannel.Assume, scheduler: useGlobalScheduler ? producer : null);
        var channel = DeferredPump.CreateRecordingChannelAsync(_queueName, _topic, consumer);
        var pump = DeferredPump.CreateProactor(channel, requeueCount: 2, timeOut: TimeSpan.FromMilliseconds(50));
        pump.RequeueDelay = TimeSpan.FromSeconds(1);
        pump.DontAckDelay = TimeSpan.FromMilliseconds(15);
        var running = Task.Run(pump.Run);
        var key = DeferredPump.KeyOf(original);

        try
        {
            //Act
            await Assert.That(SpinWait.SpinUntil(() => DeferredPump.GetRequeueCount(key) >= 24, TimeSpan.FromSeconds(10))).IsTrue();
            await Assert.That(DeferredPump.GetDispatchCount(key)).IsEqualTo(1);
            if (!stopDuringOutage)
            {
                await admin.QueueBindAsync(stage, stage, binding);
                await Assert.That(SpinWait.SpinUntil(() => DeferredPump.GetDispatchCount(key) == 2, TimeSpan.FromSeconds(10))).IsTrue();
            }
        }
        finally
        {
            channel.Stop(_topic);
            await running.WaitAsync(TimeSpan.FromSeconds(10));
        }

        //Assert
        if (stopDuringOutage)
        {
            await admin.WaitForReadyMessagesAsync(_queueName.Value);
            var retained = await admin.BasicGetAsync(_queueName.Value, autoAck: true);
            await Assert.That(retained).IsNotNull();
            await Assert.That(retained.BasicProperties.MessageId).IsEqualTo(original.Id.Value);
            await Assert.That(retained.Body.ToArray()).IsEquivalentTo(original.Body.ToByteArray(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        }
        else
        {
            await Assert.That(DeferredPump.GetHandledCountLog(key)).IsEquivalentTo(new[] { 0, 1 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
            await Assert.That(await admin.BasicGetAsync(_queueName.Value, autoAck: true)).IsNull();
        }
    }

    [Test]
    public async Task When_an_insert_loses_a_race_should_publish_the_stored_delay()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        var outbox = new ContendedRetryOutbox();
        connection.UseRequeueOutbox(outbox, _topic);
        await using var producer = new RmqMessageProducer(connection);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        await admin.ExchangeDeclareAsync($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();
        await Assert.That(async () => await producer.RequeueAsync(original, _queueName, TimeSpan.FromSeconds(1))).ThrowsExactly<RabbitMQ.Client.Exceptions.PublishReturnException>();

        //Act - the other writer observed a miss just before the first writer committed.
        outbox.MissNextRead = true;
        await Assert.That(async () => await producer.RequeueAsync(original, _queueName, TimeSpan.Zero)).ThrowsExactly<RabbitMQ.Client.Exceptions.PublishReturnException>();

        //Assert
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext())).HasSingleItem();
        await Assert.That(await admin.MessageCountAsync(_queueName.Value)).IsEqualTo(0u);
    }

    [Test]
    public async Task When_the_delivery_channel_closes_should_leave_recovery_to_the_broker()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var admin = await _broker.CreateChannelAsync();
        await admin.QueueDeclareAsync(_queueName.Value, durable: true, exclusive: false, autoDelete: false);
        var properties = new BasicProperties();
        properties.MessageId = "delivery";
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        await using var consumer = new InterruptedDeliveryConsumer(connection, _queueName, _topic);
        var original = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(original.IsEmpty).IsFalse();

        //Act
        await consumer.CloseDeliveryChannelAsync();
        await Assert.That(async () => await consumer.RequeueAsync(original, TimeSpan.Zero)).ThrowsExactly<ChannelFailureException>();
        await Assert.That(async () => await consumer.NackAsync(original)).ThrowsExactly<ChannelFailureException>();

        //Assert
        await Assert.That(async () => await admin.ExchangeDeclarePassiveAsync(_exchangeName)).ThrowsExactly<RabbitMQ.Client.Exceptions.OperationInterruptedException>();
        var redelivery = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(redelivery.Redelivered).IsTrue();
        await Assert.That(async () => await consumer.AcknowledgeAsync(original)).ThrowsExactly<ChannelFailureException>();
        await Assert.That(async () => await consumer.RejectAsync(original)).ThrowsExactly<ChannelFailureException>();
        await Assert.That(async () => await consumer.RequeueAsync(original, TimeSpan.Zero)).ThrowsExactly<ChannelFailureException>();
        await consumer.AcknowledgeAsync(redelivery);
    }

    [Test]
    [Arguments("amqp-id", "cloudEvents_id", true)]
    [Arguments("amqp-id", "cloudEvents:id", true)]
    [Arguments("amqp-id", "cloudEvents_id", false)]
    [Arguments("amqp-id", "cloudEvents:id", false)]
    [Arguments("amqp-id", "cloudEvents:id", true, true)]
    [Arguments("amqp-id", "cloudEvents_id", true, true)]
    [Arguments(null, "cloudEvents_id", true)]
    [Arguments(null, "cloudEvents:id", true)]
    [Arguments(null, null, true)]
    [Arguments(null, null, false)]
    public async Task When_an_external_delivery_needs_a_retry_should_require_a_stable_id_only_for_outbox_storage(
        string? amqpId, string? eventIdHeader, bool useOutbox, bool otherHeaderHasAmqpId = false)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        var outbox = new InMemoryOutbox(TimeProvider.System);
        if (useOutbox)
            connection.UseRequeueOutbox(outbox, _topic);
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true);
        await consumer.PurgeAsync();
        await using var admin = await _broker.CreateChannelAsync();
        var properties = new BasicProperties();
        properties.Type = "text/plain";
        properties.ContentType = "text/plain";
        properties.MessageId = amqpId;
        if (eventIdHeader != null)
            properties.Headers = new Dictionary<string, object> { [eventIdHeader] = "external-event" };
        if (otherHeaderHasAmqpId)
            properties.Headers![eventIdHeader == "cloudEvents:id" ? "cloudEvents_id" : "cloudEvents:id"] = amqpId!;
        await admin.BasicPublishAsync(string.Empty, _queueName.Value, false, properties, new byte[] { 1 });
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(received.IsEmpty).IsFalse();

        //Act
        if (useOutbox && amqpId == null && eventIdHeader == null)
        {
            await Assert.That(() => consumer.RequeueAsync(received, TimeSpan.Zero)).ThrowsExactly<ConfigurationException>();
            await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext())).IsEmpty();
            await consumer.NackAsync(received);
            var redelivered = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
            await Assert.That(redelivered.Redelivered).IsTrue();
            await consumer.AcknowledgeAsync(redelivered);
            return;
        }

        if (amqpId != null || eventIdHeader != null)
            await Assert.That(received.Id.Value).IsEqualTo(amqpId ?? "external-event");
        await Assert.That(await consumer.RequeueAsync(received, TimeSpan.Zero)).IsTrue();

        //Assert
        var retry = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(retry.IsEmpty).IsFalse();
        await Assert.That(retry.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(received.Id.Value);
        await Assert.That(retry.Id).IsNotEqualTo(received.Id);
        var eventId = eventIdHeader == null ? received.Id.Value : "external-event";
        await Assert.That(retry.Header.Bag["cloudEvents:id"]).IsEqualTo(eventId);
        await Assert.That(retry.Header.Bag["cloudEvents_id"]).IsEqualTo(eventId);

        await Assert.That(await consumer.RequeueAsync(retry, TimeSpan.Zero)).IsTrue();
        var next = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(next.Id).IsNotEqualTo(retry.Id);
        await Assert.That(next.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(received.Id.Value);
        await Assert.That(next.Header.Bag["cloudEvents:id"]).IsEqualTo(eventId);
        await Assert.That(next.Header.Bag["cloudEvents_id"]).IsEqualTo(eventId);
        await consumer.AcknowledgeAsync(next);
    }

    [Test]
    [Arguments(QueueType.Classic, ExchangeType.Direct, 3)]
    [Arguments(QueueType.Classic, ExchangeType.Direct, 0)]
    [Arguments(QueueType.Classic, ExchangeType.Topic, 3)]
    [Arguments(QueueType.Classic, ExchangeType.Fanout, 3)]
    [Arguments(QueueType.Quorum, ExchangeType.Direct, 3)]
    [Arguments(QueueType.Quorum, ExchangeType.Topic, 3)]
    [Arguments(QueueType.Quorum, ExchangeType.Fanout, 3)]
    public async Task When_requeuing_with_native_delay_should_redeliver_only_to_the_original_queue(
        QueueType queueType, string exchangeType, int delaySeconds)
    {
        //Arrange
        await using var consumer = new RmqMessageConsumer(
            CreateConnection(exchangeType), _queueName, _topic, isDurable: true, queueType: queueType);
        await using var otherConsumer = new RmqMessageConsumer(
            CreateConnection(exchangeType), _otherQueueName, OtherRoutingKey(exchangeType), isDurable: true,
            queueType: queueType);
        await using var producer = new RmqMessageProducer(CreateConnection(exchangeType));
        await consumer.PurgeAsync();
        await otherConsumer.PurgeAsync();

        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        message.Header.Bag["CC"] = new List<object> { _otherQueueName.Value };
        await producer.SendAsync(message);
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(received.IsEmpty).IsFalse();
        var otherReceived = await Assert.That(await otherConsumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(otherReceived.IsEmpty).IsFalse();
        await otherConsumer.AcknowledgeAsync(otherReceived);
        received.Header.Bag["BCC"] = new List<object> { _otherQueueName.Value };
        var delay = TimeSpan.FromSeconds(delaySeconds);

        //Act
        var elapsed = Stopwatch.StartNew();
        await Assert.That(await consumer.RequeueAsync(received, delay)).IsTrue();

        //Assert
        if (delay > TimeSpan.Zero)
        {
            var beforeDelay = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1))).HasSingleItem();
            await Assert.That(beforeDelay.IsEmpty).IsTrue();
        }

        var redelivered = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(redelivered.IsEmpty).IsFalse();
        await Assert.That(redelivered.Header.Bag.ContainsKey("CC")).IsFalse();
        await Assert.That(received.Header.Bag.ContainsKey("CC")).IsTrue();
        await Assert.That(received.Header.Bag.ContainsKey("BCC")).IsTrue();
        await Assert.That(elapsed.Elapsed >= delay).IsTrue().Because($"Redelivered after {elapsed.Elapsed}, before {delay} elapsed.");
        await new RmqMessageAssertion().AssertAsync(message, redelivered);
        redelivered.Header.UpdateHandledCount();
        await Assert.That(await consumer.RequeueAsync(redelivered, TimeSpan.FromSeconds(1))).IsTrue();
        var repeated = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        message.Header.UpdateHandledCount();
        await new RmqMessageAssertion().AssertAsync(message, repeated);
        await Assert.That(repeated.Header.Bag["cloudEvents:id"]).IsEqualTo(message.Id.Value);
        await consumer.AcknowledgeAsync(repeated);

        var otherRetry = await Assert.That(await otherConsumer.ReceiveAsync(TimeSpan.FromMilliseconds(500))).HasSingleItem();
        await Assert.That(otherRetry.IsEmpty).IsTrue();
    }

    [Test]
    public async Task When_sending_with_delay_without_a_scheduler_should_reject_configuration()
    {
        //Arrange
        await using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct));
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() => producer.SendWithDelayAsync(message, TimeSpan.FromSeconds(1)));

        //Assert
        await Assert.That(error).IsTypeOf<ConfigurationException>();
    }

    [Test]
    [Arguments(QueueType.Classic, ExchangeType.Direct)]
    [Arguments(QueueType.Classic, ExchangeType.Topic)]
    [Arguments(QueueType.Classic, ExchangeType.Fanout)]
    [Arguments(QueueType.Quorum, ExchangeType.Direct)]
    [Arguments(QueueType.Quorum, ExchangeType.Topic)]
    [Arguments(QueueType.Quorum, ExchangeType.Fanout)]
    public async Task When_reusing_native_exchange_settings_should_allow_producer_and_consumer_to_connect(
        QueueType queueType, string exchangeType)
    {
        //Arrange
        var connection = CreateConnection(exchangeType);
        await using var consumer = new RmqMessageConsumer(
            connection, _queueName, _topic, isDurable: true, queueType: queueType);
        await using var producer = new RmqMessageProducer(connection);
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(async () =>
        {
            await consumer.PurgeAsync();
            await producer.SendAsync(message);
        });

        //Assert
        await Assert.That(exception).IsNull();
        await Assert.That(connection.Exchange!.Type).IsEqualTo(exchangeType);
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(received.IsEmpty).IsFalse();
        await new RmqMessageAssertion().AssertAsync(message, received);
        await consumer.AcknowledgeAsync(received);
    }

    [Test]
    [Arguments(OnMissingChannel.Validate)]
    [Arguments(OnMissingChannel.Assume)]
    public async Task When_using_preprovisioned_retry_topology_should_honor_native_delay(OnMissingChannel makeChannels)
    {
        //Arrange
        await using (var setup = new RmqMessageConsumer(CreateConnection(ExchangeType.Direct), _queueName, _topic, isDurable: true))
        {
            await setup.PurgeAsync();
        }
        await using var consumer = new RmqMessageConsumer(CreateConnection(ExchangeType.Direct), _queueName, _topic,
            isDurable: true, makeChannels: makeChannels);
        await using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct));
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();
        await producer.SendAsync(message);
        var received = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(received.IsEmpty).IsFalse();

        //Act
        await Assert.That(await consumer.RequeueAsync(received, TimeSpan.FromSeconds(3))).IsTrue();

        //Assert
        await Assert.That((await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1))).HasSingleItem()).IsEmpty).IsTrue();
        var redelivered = await Assert.That(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(redelivered.IsEmpty).IsFalse();
        await new RmqMessageAssertion().AssertAsync(message, redelivered);
        await consumer.AcknowledgeAsync(redelivered);
    }

    [Test]
    [Arguments(OnMissingChannel.Validate)]
    [Arguments(OnMissingChannel.Assume)]
    public async Task When_retry_topology_is_missing_should_not_create_it_without_permission(OnMissingChannel makeChannels)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        _privateTopology = true;
        connection.RequeueTopologyPrefix = _exchangeName;
        await using (var setup = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true))
        {
            await setup.PurgeAsync();
        }
        await using var inspection = await _broker.CreateChannelAsync();
        await inspection.ExchangeDeleteAsync($"{_exchangeName}.delivery");
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic,
            isDurable: true, makeChannels: makeChannels);

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(async () => await consumer.ReceiveAsync(TimeSpan.FromMilliseconds(100)));

        //Assert
        if (makeChannels == OnMissingChannel.Validate)
            await Assert.That(exception).IsTypeOf<ChannelFailureException>();
        else
            await Assert.That(exception).IsNull();
        await Assert.That(async () =>
            await inspection.ExchangeDeclarePassiveAsync($"{_exchangeName}.delivery")).ThrowsExactly<RabbitMQ.Client.Exceptions.OperationInterruptedException>();
    }

    [Test]
    [Arguments(-1)]
    [Arguments(65535001)]
    public async Task When_delay_is_outside_the_supported_range_should_reject_it(int milliseconds)
    {
        //Arrange
        await using var producer = new RmqMessageProducer(CreateConnection(ExchangeType.Direct));
        var message = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() => producer.RequeueAsync(message, _queueName, TimeSpan.FromMilliseconds(milliseconds)));

        //Assert
        await Assert.That(error).IsTypeOf<ArgumentOutOfRangeException>();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_a_retry_is_returned_should_keep_it_for_queue_targeted_outbox_replay(bool binaryStorage)
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Fanout);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        var replayTopic = new RoutingKey("accounting-retry");
        await using var database = new SqliteConnection();
        var outbox = await OpenRetryOutboxAsync(database, binaryStorage);
        connection.UseRequeueOutbox(outbox, replayTopic);
        var context = new RequestContext();
        var original = new DefaultMessageBuilder().SetTopic(_topic).SetBody([0, 255, 128, 1]).Build();
        original.Header.UpdateHandledCount();
        original.Header.Bag["cloudEvents_id"] = "event-for-replay";
        original.Header.Bag["attempt-limit"] = ushort.MaxValue;
        original.Header.Bag["attachment"] = new BinaryTableValue([0, 255, 128]);
        original.Header.Bag["audit"] = new Dictionary<string, object>
        {
            ["attachments"] = new List<object> { new byte[] { 0, 255, 128 }, (long)int.MaxValue + 1 },
            ["queued-at"] = new AmqpTimestamp(123456789)
        };
        await using var admin = await _broker.CreateChannelAsync();
        await admin.ExchangeDeclareAsync($"{_exchangeName}.0", ExchangeType.Topic, durable: true);
        using var producer = new RmqMessageProducer(connection);
        using var registry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            [replayTopic] = new RmqMessageProducer(connection, new RmqPublication { Topic = replayTopic })
        });
        using var mappers = new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => throw new InvalidOperationException()), null);
        using var mediator = new OutboxProducerMediator<Message, DbTransaction>(
            registry, new ResiliencePipelineRegistry<string>().AddBrighterDefault(), mappers,
            new EmptyMessageTransformerFactory(), new EmptyMessageTransformerFactoryAsync(), null,
            new FindPublicationByPublicationTopicOrRequestType(), outbox);

        //Act
        var error = await TestExceptionRecorder.CaptureAsync(() => producer.RequeueAsync(original, _queueName, TimeSpan.FromTicks(1)));
        await Assert.That(error).IsTypeOf<RabbitMQ.Client.Exceptions.PublishReturnException>();
        var pending = await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).HasSingleItem();
        await Assert.That(pending.Header.Topic).IsEqualTo(_topic);
        await Assert.That(pending.Header.Bag[Message.ProducerTopicHeaderName]).IsEqualTo(replayTopic.Value);
        await Assert.That(pending.Id).IsNotEqualTo(original.Id);
        await Assert.That(original.Header.Bag.ContainsKey(Message.ProducerTopicHeaderName)).IsFalse();

        await using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true);
        await using var other = new RmqMessageConsumer(connection, _otherQueueName, _topic, isDurable: true);
        await target.PurgeAsync();
        await other.PurgeAsync();
        var clock = Stopwatch.StartNew();
        var sweeper = new OutboxSweeper(TimeSpan.Zero, mediator, new InMemoryRequestContextFactory());
        await sweeper.SweepAsync();

        //Assert
        var delivered = await Assert.That(await target.ReceiveAsync(TimeSpan.FromSeconds(5))).HasSingleItem();
        await Assert.That(delivered.IsEmpty).IsFalse();
        await Assert.That(clock.Elapsed >= TimeSpan.FromSeconds(1)).IsTrue();
        await Assert.That(delivered.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(original.Id.Value);
        await Assert.That(delivered.Header.Bag["cloudEvents:id"]).IsEqualTo("event-for-replay");
        await Assert.That(delivered.Header.Bag["cloudEvents_id"]).IsEqualTo("event-for-replay");
        await new RmqMessageAssertion().AssertAsync(original, delivered);
        await Assert.That(delivered.Body.Memory.ToArray()).IsEquivalentTo(original.Body.Memory.ToArray(), TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(await Assert.That(delivered.Header.Bag["attempt-limit"]).IsTypeOf<ushort>()).IsEqualTo(ushort.MaxValue);
        await Assert.That((await Assert.That(delivered.Header.Bag["attachment"]).IsTypeOf<BinaryTableValue>()).Bytes).IsEquivalentTo(new byte[] { 0, 255, 128 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(delivered.Header.Bag["audit"]).IsAssignableTo<IDictionary<string, object>>();
        var audit = (IDictionary<string, object>)delivered.Header.Bag["audit"];
        await Assert.That(audit["attachments"]).IsAssignableTo<System.Collections.IList>();
        var attachments = (System.Collections.IList)audit["attachments"];
        await Assert.That(await Assert.That(attachments[0]).IsTypeOf<byte[]>()).IsEquivalentTo(new byte[] { 0, 255, 128 }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
        await Assert.That(await Assert.That(attachments[1]).IsTypeOf<long>()).IsEqualTo((long)int.MaxValue + 1);
        await Assert.That((await Assert.That(audit["queued-at"]).IsTypeOf<AmqpTimestamp>()).UnixTime).IsEqualTo(123456789L);
        await target.AcknowledgeAsync(delivered);
        await Assert.That((await Assert.That(await other.ReceiveAsync(TimeSpan.FromMilliseconds(300))).HasSingleItem()).IsEmpty).IsTrue();
        await Assert.That(outbox.OutstandingMessages(TimeSpan.Zero, context)).IsEmpty();
    }

    [Test]
    public async Task When_a_short_retry_follows_a_long_retry_should_deliver_the_short_retry_first()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        await using var target = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true);
        await using var producer = new RmqMessageProducer(connection);
        await target.PurgeAsync();
        var first = new DefaultMessageBuilder().SetTopic(_topic).Build();
        var second = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        await producer.RequeueAsync(first, _queueName, TimeSpan.FromSeconds(4));
        var elapsed = Stopwatch.StartNew();
        await producer.RequeueAsync(second, _queueName, TimeSpan.FromTicks(1));

        //Assert
        var shortRetry = await Assert.That(await target.ReceiveAsync(TimeSpan.FromSeconds(8))).HasSingleItem();
        await Assert.That(shortRetry.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(second.Id.Value);
        await Assert.That(elapsed.Elapsed >= TimeSpan.FromSeconds(1)).IsTrue();
        await target.AcknowledgeAsync(shortRetry);
        var longRetry = await Assert.That(await target.ReceiveAsync(TimeSpan.FromSeconds(8))).HasSingleItem();
        await Assert.That(longRetry.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(first.Id.Value);
        await target.AcknowledgeAsync(longRetry);
    }

    [Test]
    public async Task When_the_delay_is_at_the_limit_should_route_to_the_highest_waiting_queue()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        connection.RequeueTopologyPrefix = _exchangeName;
        _privateTopology = true;
        await using var consumer = new RmqMessageConsumer(connection, _queueName, _topic, isDurable: true);
        await consumer.PurgeAsync();
        await using var producer = new RmqMessageProducer(connection);
        var original = new DefaultMessageBuilder().SetTopic(_topic).Build();

        //Act
        await producer.RequeueAsync(original, _queueName, TimeSpan.FromSeconds(65535));

        //Assert
        await using var admin = await _broker.CreateChannelAsync();
        await Assert.That(await admin.MessageCountAsync($"{_exchangeName}.15")).IsEqualTo(1u);
    }

    [Test]
    public async Task When_global_scheduler_lacks_the_requeue_capability_should_reject_configuration()
    {
        //Arrange
        var connection = CreateConnection(ExchangeType.Direct);
        using var scheduler = new Classic.ConformanceHarnessMessageScheduler(_ => null);
        var factory = new RmqMessageConsumerFactory(connection, scheduler)
        {
            Publication = new RmqPublication { RequeueScheduler = RequeueSchedulerMode.Global }
        };
        var subscription = new RmqSubscription(new SubscriptionName("missing-scheduler"), _queueName, _topic,
            requestType: typeof(Command), messagePumpType: MessagePumpType.Proactor, makeChannels: OnMissingChannel.Assume);

        //Act
        var error = TestExceptionRecorder.Capture(() => factory.CreateAsync(subscription));

        //Assert
        await Assert.That((await Assert.That(error).IsTypeOf<ConfigurationException>()).Message).Contains(nameof(IAmAMessageRequeueSchedulerAsync));
    }

    private static async Task<SqliteOutbox> OpenRetryOutboxAsync(SqliteConnection database, bool binaryStorage)
    {
        database.ConnectionString = $"Data Source={Guid.NewGuid():N};Mode=Memory;Cache=Shared;Pooling=False";
        await database.OpenAsync();
        await using var schema = database.CreateCommand();
        schema.CommandText = SqliteOutboxBuilder.GetDDL("Retries", hasBinaryMessagePayload: binaryStorage);
        await schema.ExecuteNonQueryAsync();
        return new SqliteOutbox(new RelationalDatabaseConfiguration(
            database.ConnectionString, outBoxTableName: "Retries", binaryMessagePayload: binaryStorage));
    }

    private RmqMessagingGatewayConnection CreateConnection(string exchangeType) => new()
    {
        AmpqUri = new AmqpUriSpecification(s_brokerUri),
        Exchange = new Exchange(_exchangeName, exchangeType, durable: true, supportDelay: true)
    };

    private RoutingKey OtherRoutingKey(string exchangeType) => exchangeType switch
    {
        ExchangeType.Topic => new RoutingKey("#"),
        ExchangeType.Fanout => new RoutingKey("another.topic"),
        _ => _topic
    };

    [After(HookType.Test)]
    public async Task DisposeAsync()
    {
        if (_broker == null)
            return;

        await using (_broker)
        {
            await using var channel = await _broker.CreateChannelAsync();
            await channel.QueueDeleteAsync(_queueName.Value);
            await channel.QueueDeleteAsync(_otherQueueName.Value);
            await channel.ExchangeDeleteAsync(_exchangeName);
            if (_privateTopology)
            {
                await channel.ExchangeDeleteAsync($"{_exchangeName}.delivery");
                for (var level = 0; level < 16; level++)
                {
                    var stage = $"{_exchangeName}.{level}";
                    await channel.QueueDeleteAsync(stage);
                    await channel.ExchangeDeleteAsync(stage);
                }
            }
        }
    }
}
