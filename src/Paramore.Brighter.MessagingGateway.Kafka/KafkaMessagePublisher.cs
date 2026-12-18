#region Licence
/* The MIT License (MIT)
Copyright © 2024 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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
using System.Threading;
using System.Threading.Tasks;
using Confluent.Kafka;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Logging;

using KafkaRecord = Confluent.Kafka.Message<string, byte[]>;

namespace Paramore.Brighter.MessagingGateway.Kafka
{
    internal sealed partial class KafkaMessagePublisher(
        IProducer<string, byte[]> producer,
        IKafkaMessageHeaderBuilder headerBuilder)
    {
        private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<KafkaMessagePublisher>();

        public void PublishMessage(Message message, RoutingKey destination, Action<DeliveryReport<string, byte[]>> deliveryReport,
            KafkaPublication? publication)
        {
            var kafkaMessage = BuildMessage(message, publication);
            
            producer.Produce(destination, kafkaMessage, deliveryReport);
        }

        public async Task PublishMessageAsync(Message message, RoutingKey destination, Action<DeliveryResult<string, byte[]>> deliveryReport,
            KafkaPublication? publication, CancellationToken cancellationToken = default)
        {
            var kafkaMessage = BuildMessage(message, publication);

            try
            { 
                var deliveryResult = await producer.ProduceAsync(destination, kafkaMessage, cancellationToken);
                deliveryReport(deliveryResult);
            }
            catch (ProduceException<string, byte[]> pe)
            {
                //unlike the sync path, async will throw if it can't write. We want to capture that exception and raise the event
                //so that our flows match. Log the broker reason/code at Warning (it is a delivery
                //outcome we surface, not a fatal producer error) and continue with the synthetic flow.
                Log.ProduceFailed(s_logger, pe.Error.Code, pe.Error.Reason);
                DeliveryResult<string, byte[]> deliveryResult = new();
                deliveryResult.Status = PersistenceStatus.NotPersisted;
                deliveryResult.Message = new KafkaRecord();
                deliveryResult.Message.Headers = [];
                deliveryResult.Headers.Add(HeaderNames.MESSAGE_ID, message.Id.Value.ToByteArray());
                deliveryReport(deliveryResult);
            }

        }

        private KafkaRecord BuildMessage(Message message, KafkaPublication? publication)
        {
            var projected = message;
            Dictionary<string, string>? attributes = null;
            var mapping = publication?.WireMapping;
            if (mapping != null)
            {
                projected = mapping.Write(message, out attributes);
                HeaderNames.RemoveStaleBagEntries(mapping, projected.Header.Bag);
            }

            var headers = headerBuilder.Build(projected);
            if (mapping != null)
            {
                mapping.Gateway.ForEachBagTarget((_, key) =>
                {
                    headers.Remove(key);
                    if (projected.Header.Bag.TryGetValue(key, out var value))
                        headers.Add(key, ((string)value).ToByteArray());
                });
                mapping.Gateway.ForEachAttribute((_, key) =>
                {
                    headers.Remove(key);
                    if (attributes!.TryGetValue(key, out var value))
                        headers.Add(key, value.ToByteArray());
                });
            }

            var kafkaMessage = new KafkaRecord
            {
                Headers = headers,
                Key = projected.Header.PartitionKey.Value,
                Value = projected.Body.ToByteArray()
            };

            if (publication?.MapToWire is { } mapToWire)
                return mapToWire(message, kafkaMessage) ?? throw new WireMappingException("MapToWire must return a Kafka message.");

            return kafkaMessage;
        }

        private static partial class Log
        {
            [LoggerMessage(LogLevel.Warning, "Failed to produce message to Kafka. Code: {ErrorCode}, Reason: {ErrorReason}")]
            public static partial void ProduceFailed(ILogger logger, ErrorCode errorCode, string errorReason);
        }
    }
}
