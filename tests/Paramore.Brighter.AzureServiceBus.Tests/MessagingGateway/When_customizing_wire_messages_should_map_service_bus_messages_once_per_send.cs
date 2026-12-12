#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Azure.Core.Amqp;
using Azure.Messaging.ServiceBus;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.AzureServiceBus.Tests.Fakes;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Paramore.Brighter.MessagingGateway.AzureServiceBus.ClientProvider;
using Paramore.Brighter.MessageScheduler.Azure;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public class AzureServiceBusWireMappingTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void When_targeting_a_required_header_should_only_allow_its_own_field(bool bag)
    {
        //Arrange
        var target = bag ? WireTarget.Bag("cloudEvents:type") : WireTarget.Attribute("cloudEvents:type");
        var invalid = new WireMessageMapping().Map(WireField.Subject, target);
        var valid = new WireMessageMapping().Map(WireField.Type, target);

        //Act
        var invalidError = Record.Exception(() => new AzureServiceBusPublication { WireMapping = invalid });
        var publication = new AzureServiceBusPublication { WireMapping = valid };

        //Assert
        Assert.IsType<ConfigurationException>(invalidError);
        Assert.Same(valid, publication.WireMapping);
    }

    [Fact]
    public void When_mapping_a_bag_and_attribute_to_the_same_native_header_should_reject_the_configuration()
    {
        //Arrange
        var mapping = new WireMessageMapping().Map(WireField.Subject, WireTarget.Bag("alias"))
            .Map(WireField.CorrelationId, WireTarget.Attribute("alias"));

        //Act
        var error = Record.Exception(() => new AzureServiceBusPublication { WireMapping = mapping });

        //Assert
        Assert.IsType<ConfigurationException>(error);
    }

    [Theory]
    [InlineData("LockToken")]
    [InlineData("SequenceNumber")]
    public void When_mapping_settlement_metadata_should_reject_the_configuration(string key)
    {
        //Arrange
        var attribute = new WireMessageMapping().Map(WireField.Subject, WireTarget.Attribute(key));
        var bag = new WireMessageMapping().Map(WireField.Bag(key), WireTarget.Body("token"));

        //Act
        var attributeError = Record.Exception(() => new AzureServiceBusPublication { WireMapping = attribute });
        var bagError = Record.Exception(() => new AzureServiceBusSubscription<ASBTestCommand>(
            new SubscriptionName("reader"), new ChannelName("orders"), new RoutingKey("orders")) { WireMapping = bag });

        //Assert
        Assert.IsType<ConfigurationException>(attributeError);
        Assert.IsType<ConfigurationException>(bagError);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task When_customizing_wire_messages_should_map_service_bus_messages_once_per_send(bool bulk)
    {
        //Arrange
        var calls = 0;
        var publication = new AzureServiceBusPublication
        {
            MakeChannels = OnMissingChannel.Assume,
            WireMapping = new WireMessageMapping().Map(WireField.TraceParent, WireTarget.Attribute("external-trace")),
            MapToWire = (message, wire) =>
            {
                calls++;
                wire.ApplicationProperties["external-id"] = message.Id.Value;
                Assert.Equal(message.Header.TraceParent.Value, wire.ApplicationProperties["external-trace"]);
                wire.Body = BinaryData.FromString("foreign body");
                return wire;
            }
        };
        using var source = new ActivitySource("AzureServiceBusWireMappingTests");
        using var tracing = Sdk.CreateTracerProviderBuilder().AddSource(source.Name).Build();
        using var span = source.StartActivity("send");
        var sender = new FakeServiceBusSenderWrapper { TryAddMessageCallBack = _ => false };
        using var producer = new AzureServiceBusQueueMessageProducer(new FakeAdministrationClient(),
            new FakeServiceBusSenderProvider(sender), publication) { Span = span };
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT),
            new MessageBody("order"));

        //Act
        if (bulk)
        {
            var batches = await producer.CreateBatchesAsync([message], default);
            await producer.SendAsync(Assert.Single(batches), default);
        }
        else
        {
            await producer.SendAsync(message);
        }

        //Assert
        var sent = Assert.Single(sender.SentMessages);
        Assert.Equal(1, calls);
        Assert.Equal(message.Id.Value, sent.ApplicationProperties["external-id"]);
        Assert.Equal("foreign body", sent.Body.ToString());
        Assert.Equal(span!.Id, sent.ApplicationProperties["external-trace"]);
        Assert.False(sent.ApplicationProperties.ContainsKey("cloudevents:traceparent"));
    }

    public enum MappingFailure
    {
        None,
        Exception,
        InvalidContentType
    }

    [Theory]
    [InlineData(MappingFailure.None)]
    [InlineData(MappingFailure.Exception)]
    [InlineData(MappingFailure.InvalidContentType)]
    public void When_normalizing_a_foreign_message_should_preserve_broker_settlement_metadata(MappingFailure failure)
    {
        //Arrange
        var subscription = new AzureServiceBusSubscription(new SubscriptionName("reader"), new ChannelName("orders"),
            new RoutingKey("orders"), typeof(ASBTestEvent), messagePumpType: MessagePumpType.Proactor)
        {
            MapFromWire = wire =>
            {
                wire.ApplicationProperties["LockToken"] = "foreign token";
                wire.ApplicationProperties["SequenceNumber"] = -1L;
                wire.SessionId = "foreign session";
                if (failure == MappingFailure.Exception)
                    throw new FormatException("Unknown message format");
                if (failure == MappingFailure.InvalidContentType)
                    wire.ContentType = "invalid mime type";
                wire.Body = BinaryData.FromString((string)wire.ApplicationProperties["payload"]);
                return wire;
            }
        };
        var foreign = new BrokeredMessage
        {
            Id = Id.Random().Value, ContentType = "text/plain", CorrelationId = string.Empty,
            MessageBodyValue = [0, 255, 2], ApplicationProperties = new Dictionary<string, object> { ["payload"] = "order" },
            LockToken = Guid.NewGuid().ToString(), SequenceNumber = 17
        };

        //Act
        var message = new AzureServiceBusMessageCreator(subscription).MapToBrighterMessage(foreign);

        //Assert
        if (failure != MappingFailure.None)
        {
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
            Assert.Equal(MessageType.MT_UNACCEPTABLE, message.Header.MessageType);
#pragma warning restore CS0618
            Assert.True(message.Body.Memory.Span.SequenceEqual(foreign.MessageBodyValue));
        }
        else
            Assert.Equal("order", message.Body.Value);
        Assert.Equal(foreign.Id, message.Id.Value);
        Assert.Equal(foreign.LockToken, message.Header.Bag["LockToken"]);
        Assert.Equal(foreign.SequenceNumber, message.Header.Bag["SequenceNumber"]);
        Assert.False(message.Header.Bag.ContainsKey("SessionId"));
    }

    [Fact]
    public async Task When_the_mapper_rejects_an_amqp_value_should_retain_its_native_encoding()
    {
        //Arrange
        var raw = new AmqpAnnotatedMessage(AmqpMessageBody.FromValue("legacy AMQP value"));
        var delivery = ServiceBusReceivedMessage.FromAmqpMessage(raw, new BinaryData(Guid.NewGuid().ToByteArray()));
        await using var client = new InMemoryServiceBusClient(delivery);
        var subscription = new AzureServiceBusSubscription<ASBTestCommand>(new SubscriptionName("reader"),
            new ChannelName("orders"), new RoutingKey("orders"), makeChannels: OnMissingChannel.Assume)
        {
            MapFromWire = _ => throw new FormatException("Unsupported value")
        };
        await using var consumer = new AzureServiceBusConsumerFactory(client).CreateAsync(subscription);

        //Act
        var failure = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(1)));

        //Assert
#pragma warning disable CS0618 // The legacy message type identifies application messages and pump control signals.
        Assert.Equal(MessageType.MT_UNACCEPTABLE, failure.Header.MessageType);
#pragma warning restore CS0618
        Assert.Equal(delivery.LockToken, failure.Header.Bag["LockToken"]);
        var body = AmqpAnnotatedMessage.FromBytes(new BinaryData(failure.Body.Memory)).Body;
        Assert.True(body.TryGetValue(out var value));
        Assert.Equal("legacy AMQP value", value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "ASB")]
    public async Task When_round_tripping_a_custom_wire_message_should_map_retries_and_settle_the_original_deliveries(bool global)
    {
        //Arrange
        var clientProvider = ASBCreds.ASBClientProvider;
        await using var client = clientProvider.GetServiceBusClient();
        var administration = clientProvider.GetServiceBusAdministrationClient();
        IAmAMessageScheduler scheduler = null;
        if (global)
        {
            var processor = new CommandProcessor(new SubscriberRegistry(),
                new SimpleHandlerFactoryAsync(_ => throw new InvalidOperationException()),
                new InMemoryRequestContextFactory(), new DefaultPolicy(), new ResiliencePipelineRegistry<string>(),
                new InMemorySchedulerFactory());
            scheduler = new AzureServiceBusSchedulerFactory(clientProvider, new RoutingKey("scheduler")).Create(processor);
        }

        var queues = new List<string>();
        var channels = new List<(string Format, AzureServiceBusPublication Publication, IAmAChannelAsync Channel)>();
        try
        {
            foreach (var format in global ? new[] { "first", "second" } : new[] { "native" })
            {
                var name = $"wire-{Guid.NewGuid():N}";
                await administration.CreateQueueAsync(name);
                queues.Add(name);
                var mapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Attribute("partner-reference"));
                var publication = new AzureServiceBusPublication<ASBTestCommand>
                {
                    Topic = new RoutingKey(name),
                    RequeueScheduler = global ? RequeueSchedulerMode.Global : RequeueSchedulerMode.Native,
                    UseServiceBusQueue = true,
                    WireMapping = mapping,
                    MakeChannels = OnMissingChannel.Assume,
                    MapToWire = (brighter, wire) =>
                    {
                        Assert.Equal(brighter.Header.CorrelationId.Value, wire.ApplicationProperties["partner-reference"]);
                        Assert.True(string.IsNullOrEmpty(wire.CorrelationId));
                        wire.ApplicationProperties["external-payload"] = brighter.Body.Value;
                        wire.Body = BinaryData.FromString(format);
                        return wire;
                    }
                };
                var subscription = new AzureServiceBusSubscription<ASBTestCommand>(
                    new SubscriptionName(name), new ChannelName(name), new RoutingKey(name), makeChannels: OnMissingChannel.Assume,
                    messagePumpType: MessagePumpType.Proactor,
                    subscriptionConfiguration: new AzureServiceBusSubscriptionConfiguration { UseServiceBusQueue = true })
                {
                    WireMapping = mapping,
                    MapFromWire = wire =>
                    {
                        wire.ApplicationProperties["partner-reference"] += "-read";
                        wire.Body = BinaryData.FromString($"{wire.ApplicationProperties["external-payload"]}/{wire.Body}");
                        return wire;
                    }
                };
                var factory = new AzureServiceBusChannelFactory(new AzureServiceBusConsumerFactory(clientProvider, publication))
                    { Scheduler = scheduler };
                channels.Add((format, publication, await factory.CreateAsyncChannelAsync(subscription)));
            }

            foreach (var (format, publication, channel) in channels)
            {
                //Act
                var (original, retry) = await SendAndRequeueAsync(clientProvider, publication, channel, format);

                //Assert
                Assert.Equal($"order/{format}/{format}", retry.Body.Value);
                Assert.Equal("order-17-read-read", retry.Header.CorrelationId.Value);
                Assert.Equal(original.Id.Value, retry.Header.Bag[Message.OriginalMessageIdHeaderName]);
                await channel.AcknowledgeAsync(retry);
            }
        }
        finally
        {
            foreach (var (_, _, channel) in channels) await channel.DisposeAsync();
            foreach (var name in queues) await administration.DeleteQueueAsync(name);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Category", "ASB")]
    public async Task When_only_a_subscription_declares_a_mapping_should_republish_in_the_foreign_format(bool clearReference)
    {
        //Arrange
        var provider = ASBCreds.ASBClientProvider;
        await using var client = provider.GetServiceBusClient();
        var administration = provider.GetServiceBusAdministrationClient();
        var name = $"wire-{Guid.NewGuid():N}";
        var subscription = new AzureServiceBusSubscription<ASBTestCommand>(
            new SubscriptionName(name), new ChannelName(name), new RoutingKey(name), makeChannels: OnMissingChannel.Assume,
            messagePumpType: MessagePumpType.Proactor,
            subscriptionConfiguration: new AzureServiceBusSubscriptionConfiguration { UseServiceBusQueue = true })
        {
            WireMapping = new WireMessageMapping()
                .Map(WireField.CorrelationId, WireTarget.Attribute("reference"))
                .Map(WireField.Subject, WireTarget.Bag("order-subject"))
                .Map(WireField.Baggage, WireTarget.Body("meta", "baggage"))
        };
        await administration.CreateQueueAsync(name);
        try
        {
            await using var sender = client.CreateSender(name);
            await using var nativeReceiver = client.CreateReceiver(name);
            await using var channel = await new AzureServiceBusChannelFactory(new AzureServiceBusConsumerFactory(provider))
                .CreateAsyncChannelAsync(subscription);
            var incoming = new ServiceBusMessage("""{"order":17,"meta":{"baggage":"customer=first"}}""")
                { MessageId = "foreign-order" };
            incoming.ApplicationProperties["reference"] = "order-17";
            incoming.ApplicationProperties["order-subject"] = "purchase";
            incoming.ApplicationProperties["cloudevents:baggage"] = "customer=old";
            await sender.SendMessageAsync(incoming);

            //Act
            var message = await channel.ReceiveAsync(TimeSpan.FromSeconds(5));

            //Assert
            Assert.Equal("order-17", message.Header.CorrelationId.Value);
            Assert.Equal("purchase", message.Header.Subject);
            Assert.Equal("customer=first", message.Header.Baggage.ToString());
            if (clearReference) message.Header.CorrelationId = Id.Empty;
            Assert.True(await channel.RequeueAsync(message, TimeSpan.Zero));

            var retry = await nativeReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(5));
            if (clearReference)
                Assert.False(retry.ApplicationProperties.ContainsKey("reference"));
            else
                Assert.Equal("order-17", retry.ApplicationProperties["reference"]);
            Assert.Equal("purchase", retry.ApplicationProperties["order-subject"]);
            Assert.True(string.IsNullOrEmpty(retry.CorrelationId));
            Assert.True(string.IsNullOrEmpty(retry.Subject));
            Assert.False(retry.ApplicationProperties.ContainsKey("cloudevents:baggage"));
            using var body = JsonDocument.Parse(retry.Body.ToMemory());
            Assert.Equal("customer=first", body.RootElement.GetProperty("meta").GetProperty("baggage").GetString());
            await nativeReceiver.CompleteMessageAsync(retry);
        }
        finally
        {
            await administration.DeleteQueueAsync(name);
        }
    }

    private static async Task<(Message Original, Message Retry)> SendAndRequeueAsync(IServiceBusClientProvider clientProvider, AzureServiceBusPublication publication,
        IAmAChannelAsync channel, string format)
    {
        await using var producer = (IAmAMessageProducerAsync)new AzureServiceBusMessageProducerFactory(
            clientProvider, [publication], 10).Create().Values.Single();
        var original = new Message(new MessageHeader(Id.Random(), publication.Topic, MessageType.MT_EVENT), new MessageBody("order"));

        original.Header.CorrelationId = new Id("order-17");

        await producer.SendAsync(original);
        var first = await channel.ReceiveAsync(TimeSpan.FromSeconds(5));
        Assert.Equal($"order/{format}", first.Body.Value);
        Assert.Equal("order-17-read", first.Header.CorrelationId.Value);
        first.Header.UpdateHandledCount();
        Assert.True(await channel.RequeueAsync(first, TimeSpan.Zero));
        var retry = await channel.ReceiveAsync(TimeSpan.FromSeconds(5));
        return (original, retry);
    }
}
