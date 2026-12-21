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
using System.Text.Json;
using System.Threading.Tasks;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.AzureServiceBus.Tests.TestDoubles;
using Paramore.Brighter.MessagingGateway.AzureServiceBus;

namespace Paramore.Brighter.AzureServiceBus.Tests.MessagingGateway;

public partial class AzureServiceBusWireMappingTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [Property("Category", "ASB")]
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
            await Assert.That(message.Header.CorrelationId.Value).IsEqualTo("order-17");
            await Assert.That(message.Header.Subject).IsEqualTo("purchase");
            await Assert.That(message.Header.Baggage.ToString()).IsEqualTo("customer=first");
            if (clearReference) message.Header.CorrelationId = Id.Empty;
            await Assert.That(await channel.RequeueAsync(message, TimeSpan.Zero)).IsTrue();

            var retry = await nativeReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(5));
            if (clearReference)
                await Assert.That(retry.ApplicationProperties.ContainsKey("reference")).IsFalse();
            else
                await Assert.That(retry.ApplicationProperties["reference"]).IsEqualTo("order-17");
            await Assert.That(retry.ApplicationProperties["order-subject"]).IsEqualTo("purchase");
            await Assert.That(string.IsNullOrEmpty(retry.CorrelationId)).IsTrue();
            await Assert.That(string.IsNullOrEmpty(retry.Subject)).IsTrue();
            await Assert.That(retry.ApplicationProperties.ContainsKey("cloudevents:baggage")).IsFalse();
            using var body = JsonDocument.Parse(retry.Body.ToMemory());
            await Assert.That(body.RootElement.GetProperty("meta").GetProperty("baggage").GetString()).IsEqualTo("customer=first");
            await nativeReceiver.CompleteMessageAsync(retry);
        }
        finally
        {
            await administration.DeleteQueueAsync(name);
        }
    }
}
