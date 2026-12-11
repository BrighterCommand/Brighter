using System;
using System.Collections.Generic;
using Azure.Core.Amqp;
using Azure.Messaging.ServiceBus;

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus.AzureServiceBusWrappers
{
    internal sealed class BrokeredMessageWrapper : IBrokeredMessageWithSubject, IBrokeredMessageWithPartitionKey
    {
        private readonly ServiceBusReceivedMessage _brokeredMessage;

        public BrokeredMessageWrapper(ServiceBusReceivedMessage brokeredMessage)
        {
            _brokeredMessage = brokeredMessage;
        }

        internal static ServiceBusMessage CreateEditableCopy(IBrokeredMessageWrapper delivery)
        {
            if (delivery is BrokeredMessageWrapper wrapper)
                return new ServiceBusMessage(wrapper._brokeredMessage);

            var message = new ServiceBusMessage(new BinaryData(delivery.MessageBodyMemory))
            {
                ContentType = delivery.ContentType,
                Subject = (delivery as IBrokeredMessageWithSubject)?.Subject,
                PartitionKey = (delivery as IBrokeredMessageWithPartitionKey)?.PartitionKey
            };
            if (!string.IsNullOrEmpty(delivery.Id)) message.MessageId = delivery.Id;
            if (!string.IsNullOrEmpty(delivery.CorrelationId)) message.CorrelationId = delivery.CorrelationId;
            foreach (var property in delivery.ApplicationProperties)
                message.ApplicationProperties[property.Key] = property.Value;
            return message;
        }

        // AMQP value and sequence bodies have no binary data section, so preserve their native encoding.
        internal static ReadOnlyMemory<byte> GetFailurePayload(IBrokeredMessageWrapper delivery)
        {
            if (delivery is BrokeredMessageWrapper wrapper)
            {
                var amqp = wrapper._brokeredMessage.GetRawAmqpMessage();
                if (amqp.Body.BodyType != AmqpMessageBodyType.Data)
                    return amqp.ToBytes().ToMemory();
            }
            return delivery.MessageBodyMemory;
        }

        public byte[] MessageBodyValue => _brokeredMessage.Body.ToArray();

        public ReadOnlyMemory<byte> MessageBodyMemory => _brokeredMessage.Body.ToMemory();

        public IReadOnlyDictionary<string, object> ApplicationProperties => _brokeredMessage.ApplicationProperties;

        public string LockToken => _brokeredMessage.LockToken;

        public long SequenceNumber => _brokeredMessage.SequenceNumber;

        public string Id => _brokeredMessage.MessageId;

        public string CorrelationId
        {
            get
            {
                return string.IsNullOrEmpty(_brokeredMessage.CorrelationId)
                    ? string.Empty
                    : _brokeredMessage.CorrelationId;
            }
        }

        public string ContentType => _brokeredMessage.ContentType;

        public string Subject => _brokeredMessage.Subject ?? string.Empty;

        public string PartitionKey => _brokeredMessage.PartitionKey ?? string.Empty;

        internal string? SessionId => _brokeredMessage.SessionId;
    }
}
