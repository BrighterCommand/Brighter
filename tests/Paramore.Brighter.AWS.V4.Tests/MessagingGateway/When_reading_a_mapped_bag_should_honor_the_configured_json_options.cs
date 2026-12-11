#region Licence

/* The MIT License (MIT)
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
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Amazon.SQS.Model;
using Paramore.Brighter.AWS.V4.Tests.Helpers;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Xunit;

namespace Paramore.Brighter.AWS.V4.Tests.MessagingGateway;

[CollectionDefinition(nameof(WireBagJsonOptionsCollection), DisableParallelization = true)]
public class WireBagJsonOptionsCollection;

[Collection(nameof(WireBagJsonOptionsCollection))]
[Trait("Category", "AWS")]
public class SqsMappedBagJsonOptionsTests
{
    [Fact]
    public async Task When_reading_a_mapped_bag_should_honor_the_configured_json_options()
    {
        //Arrange
        var previousOptions = JsonSerialisationOptions.Options;
        var connection = GatewayFactory.CreateFactory();
        var reaper = new AwsTestResourceReaper(connection);
        var queueName = reaper.TrackQueue($"Wire-Bag-{Guid.NewGuid():N}");
        using var sqs = new AWSClientFactory(connection).CreateSqsClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            JsonSerialisationOptions.Options = new JsonSerializerOptions(previousOptions)
            {
                AllowTrailingCommas = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 96
            };
            const string REFERENCE = "CCA9FFC1-201F-48C7-B924-7EB5711C614F";
            var nestedArray = new string('[', 70) + "0" + new string(']', 70);
            var bag = $$"""{"order-reference":"{{REFERENCE}}", /* partner metadata */ "nested":{{nestedArray}},}""";
            var queue = await sqs.CreateQueueAsync(queueName, timeout.Token);
            await sqs.SendMessageAsync(new SendMessageRequest
            {
                QueueUrl = queue.QueueUrl,
                MessageBody = "order",
                MessageAttributes = new Dictionary<string, MessageAttributeValue>
                {
                    [HeaderNames.Bag] = new() { DataType = "String", StringValue = bag },
                    [HeaderNames.Topic] = new() { DataType = "String", StringValue = queueName },
                    [HeaderNames.MessageType] = new() { DataType = "String", StringValue = "MT_EVENT" }
                }
            }, timeout.Token);
            var subscription = new SqsSubscription<Command>(channelName: new ChannelName(queue.QueueUrl),
                channelType: ChannelType.PointToPoint, findQueueBy: QueueFindBy.Url,
                queueAttributes: new SqsAttributes(rawMessageDelivery: true), makeChannels: OnMissingChannel.Assume,
                messagePumpType: MessagePumpType.Proactor)
            {
                WireMapping = new WireMessageMapping().Map(WireField.CorrelationId, WireTarget.Bag("order-reference"))
            };
            await using var consumer = new SqsMessageConsumerFactory(connection).CreateAsync(subscription);

            //Act
            var message = Assert.Single(await consumer.ReceiveAsync(TimeSpan.FromSeconds(5), timeout.Token));

            //Assert
            Assert.Equal(REFERENCE, message.Header.CorrelationId.Value);
            Assert.Equal(REFERENCE, message.Header.Bag["order-reference"]);
            Assert.True(message.Header.Bag.ContainsKey("nested"));
            await consumer.AcknowledgeAsync(message, timeout.Token);
        }
        finally
        {
            JsonSerialisationOptions.Options = previousOptions;
            await reaper.ReapAsync();
        }
    }
}
