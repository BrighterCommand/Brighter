#region Licence
/* The MIT License (MIT)
Copyright © 2022 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.IO;
using System.Linq;
using Amazon.SQS.Model;

#if AWS_SDK_V4
namespace Paramore.Brighter.MessagingGateway.AWSSQS.V4
#else
namespace Paramore.Brighter.MessagingGateway.AWSSQS
#endif
{
    internal interface ISqsMessageCreator
    {
        Message CreateMessage(Amazon.SQS.Model.Message sqsMessage);
    }

    internal class SqsMessageCreatorBase
    {
        protected static Message DecodeCustom(Amazon.SQS.Model.Message received, SqsSubscription subscription,
            Func<string, string?> readAttribute)
        {
            var input = new Amazon.SQS.Model.Message
            {
                MessageId = received.MessageId,
                Body = received.Body,
                MessageAttributes = received.MessageAttributes?.ToDictionary(pair => pair.Key, pair => CopyAttribute(pair.Value)),
                Attributes = received.Attributes == null ? null : new Dictionary<string, string>(received.Attributes),
                ReceiptHandle = received.ReceiptHandle,
                MD5OfBody = received.MD5OfBody,
                MD5OfMessageAttributes = received.MD5OfMessageAttributes
            };
            var decoded = subscription.MapFromWire!(input) ?? throw new ConfigurationException("MapFromWire returned a null Brighter message.");
            if (received.Attributes?.TryGetValue("MessageGroupId", out var group) == true)
                decoded.Header.PartitionKey = new PartitionKey(group);
            var message = subscription.WireMapping?.Read(decoded, readAttribute) ?? decoded;
            var bag = message.Header.Bag;
            if (!string.IsNullOrEmpty(received.ReceiptHandle))
                bag["ReceiptHandle"] = received.ReceiptHandle;
            if (received.Attributes?.TryGetValue("MessageDeduplicationId", out var deduplication) == true)
                bag[HeaderNames.DeduplicationId] = deduplication;
            int? count = received.Attributes?.TryGetValue("ApproximateReceiveCount", out var raw) == true
                && int.TryParse(raw, out var parsed) ? parsed : null;
            message.Header.HandledCount = DeliveryCount.Resolve(message.Header.HandledCount, count, bag);
            return message;
        }

        private static MessageAttributeValue CopyAttribute(MessageAttributeValue value) => new()
        {
            DataType = value.DataType,
            StringValue = value.StringValue,
            StringListValues = value.StringListValues?.ToList(),
            BinaryValue = value.BinaryValue == null ? null : CopyStream(value.BinaryValue),
            BinaryListValues = value.BinaryListValues?.Select(CopyStream).ToList()
        };

        private static MemoryStream CopyStream(MemoryStream stream)
            => new(stream.ToArray()) { Position = stream.Position };

        protected static Message FailureMessage(Amazon.SQS.Model.Message received, RoutingKey? topic, Id? id, SqsSubscription? subscription)
        {
            var mapped = subscription?.MapFromWire != null || subscription?.WireMapping != null;
            if (mapped && !string.IsNullOrEmpty(received.MessageId))
                id = new Id(received.MessageId);

            var failure = Message.FailureMessage(topic, id);
            if (mapped)
                failure.Body = new MessageBody(received.Body);

            if (!string.IsNullOrEmpty(received.ReceiptHandle))
                failure.Header.Bag["ReceiptHandle"] = received.ReceiptHandle;

            return failure;
        }

        protected static HeaderResult<string> ReadReceiptHandle(Amazon.SQS.Model.Message sqsMessage)
        {
            if (sqsMessage.ReceiptHandle != null)
            {
                return new HeaderResult<string>(sqsMessage.ReceiptHandle, true);
            }
            return new HeaderResult<string>(string.Empty, true);
        }
    }
}
