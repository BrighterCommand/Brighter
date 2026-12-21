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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;
using Paramore.Brighter.MessagingGateway.AzureServiceBus.ClientProvider;
using Paramore.Brighter.MessageScheduler.Azure;
using Polly.Registry;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Property("Category", "ASB")]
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
        var mapped = new ConcurrentQueue<(object Reference, string ExpectedReference, string? NativeCorrelationId)>();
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
                        mapped.Enqueue((wire.ApplicationProperties["partner-reference"], brighter.Header.CorrelationId.Value, wire.CorrelationId));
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
                await Assert.That(retry.Body.Value).IsEqualTo($"order/{format}/{format}");
                await Assert.That(retry.Header.CorrelationId.Value).IsEqualTo("order-17-read-read");
                await Assert.That(retry.Header.Bag[Message.OriginalMessageIdHeaderName]).IsEqualTo(original.Id.Value);
                await channel.AcknowledgeAsync(retry);
            }

            await Assert.That(mapped).IsNotEmpty();
            foreach (var (reference, expectedReference, nativeCorrelationId) in mapped)
            {
                await Assert.That(reference).IsEqualTo(expectedReference);
                await Assert.That(string.IsNullOrEmpty(nativeCorrelationId)).IsTrue();
            }
        }
        finally
        {
            foreach (var (_, _, channel) in channels) await channel.DisposeAsync();
            foreach (var name in queues) await administration.DeleteQueueAsync(name);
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
        await Assert.That(first.Body.Value).IsEqualTo($"order/{format}");
        await Assert.That(first.Header.CorrelationId.Value).IsEqualTo("order-17-read");
        first.Header.UpdateHandledCount();
        await Assert.That(await channel.RequeueAsync(first, TimeSpan.Zero)).IsTrue();
        var retry = await channel.ReceiveAsync(TimeSpan.FromSeconds(5));
        return (original, retry);
    }
}
