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
using System.Linq;
using System.Net.Mime;
using Azure.Messaging.ServiceBus;
using Paramore.Brighter.Extensions;

namespace Paramore.Brighter.MessagingGateway.AzureServiceBus;

/// <summary>
/// Maps a Brighter <see cref="Message"/> to an Azure Service Bus <see cref="ServiceBusMessage"/>.
/// </summary>
public class AzureServiceBusMessagePublisher
{
    private static readonly (WireField Field, string Header)[] s_optionalHeaders =
    [
        (WireField.TraceParent, ASBConstants.TraceParent),
        (WireField.TraceState, ASBConstants.TraceState),
        (WireField.Baggage, ASBConstants.Baggage),
        (WireField.Subject, ASBConstants.CloudEventsSubject),
        (WireField.DataSchema, ASBConstants.CloudEventsSchema),
        (WireField.DataRef, ASBConstants.CloudEventDataRef),
        (WireField.ReplyTo, ASBConstants.ReplyToHeaderBagKey),
    ];

    /// <summary>
    /// Map a Brighter <see cref="Message"/> to an Azure Service Bus <see cref="ServiceBusMessage"/>.
    /// </summary>
    /// <remarks>
    /// Non-empty subjects and partition keys are written to the native fields and CloudEvents application properties.
    /// SessionId takes precedence over the native partition key; the CloudEvents partition key is preserved.
    /// </remarks>
    /// <param name="message">The Azure Service Bus <see cref="ServiceBusMessage"/> to map to a  Brighter <see cref="Message"/></param>
    /// <returns></returns>
    public static ServiceBusMessage ConvertToServiceBusMessage(Message message)
        => ConvertToServiceBusMessage(message, null);

    internal static ServiceBusMessage ConvertToServiceBusMessage(Message source, AzureServiceBusPublication? publication,
        bool requeue = false)
    {
        Dictionary<string, string>? attributes = null;
        var mapping = publication?.WireMapping;
        var message = mapping?.Write(source, out attributes) ?? source;
        var wire = requeue
            ? new ServiceBusMessage(new BinaryData(message.Body.Memory))
            : new ServiceBusMessage(message.Body.Value);
        if (!requeue && publication?.TimeToLive is { } timeToLive)
            wire.TimeToLive = timeToLive;

        AddBrighterHeaders(message, wire);
        AddCloudEventHeaders(message, wire);
        AddOtelHeaders(message, wire);
        if (mapping != null)
        {
            foreach (var (field, key) in s_optionalHeaders)
            {
                if (mapping.MapsBag(key) && message.Header.Bag.TryGetValue(key, out var bagValue))
                    wire.ApplicationProperties[key] = bagValue;
                else if (mapping.IsMapped(field))
                    wire.ApplicationProperties.Remove(key);
            }
            foreach (var key in wire.ApplicationProperties.Keys.Where(key => mapping.MapsAttribute(key) && !attributes!.ContainsKey(key)).ToArray())
                wire.ApplicationProperties.Remove(key);
            foreach (var attribute in attributes!)
                wire.ApplicationProperties[attribute.Key] = attribute.Value;
        }

        return publication?.MapToWire is { } map
            ? map(source, wire) ?? throw new InvalidOperationException("MapToWire returned a null Service Bus message.")
            : wire;
    }

    private static void AddBrighterHeaders(Message message, ServiceBusMessage azureServiceBusMessage)
    {
        //Add Brighter message properties to the Azure Service Bus message
        azureServiceBusMessage.MessageId = message.Header.MessageId;
        azureServiceBusMessage.ContentType = message.Header.ContentType is not null ? message.Header.ContentType.ToString() : MediaTypeNames.Text.Plain;
        if(!string.IsNullOrEmpty(message.Header.CorrelationId))
            azureServiceBusMessage.CorrelationId = message.Header.CorrelationId;
        if (!string.IsNullOrEmpty(message.Header.ReplyTo!))
            azureServiceBusMessage.ReplyTo = message.Header.ReplyTo?.Value;
        if (!string.IsNullOrEmpty(message.Header.Subject))
            azureServiceBusMessage.Subject = message.Header.Subject;
        // Set PartitionKey before SessionId so the SDK can apply session precedence.
        if (!PartitionKey.IsNullOrEmpty(message.Header.PartitionKey))
            azureServiceBusMessage.PartitionKey = message.Header.PartitionKey.Value;
        //Brighter's Outbox serializes bag keys with the configured JsonNamingPolicy, so a key written as
        //"SessionId" returns transformed (e.g. "sessionId" or "session_id") after a round-trip. Resolve the
        //SessionId using the same policy so we stay correct whatever policy is configured (see ASBConstants.IsBagKey).
        var sessionId = message.Header.Bag
            .FirstOrDefault(h => ASBConstants.IsBagKey(h.Key, ASBConstants.SessionIdKey))
            .Value;
        if (sessionId is not null)
            azureServiceBusMessage.SessionId = sessionId.ToString();

        foreach (var header in message.Header.Bag.Where(h =>
                     !ASBConstants.IsReservedHeader(h.Key)
                     && !MessageHeader.IsLocalHeader(h.Key)))
        {
            azureServiceBusMessage.ApplicationProperties[header.Key] = header.Value;
        }
            
#pragma warning disable CS0618 // Preserve the legacy message type for transport compatibility.
        azureServiceBusMessage.ApplicationProperties[ASBConstants.MessageTypeHeaderBagKey] = message.Header.MessageType.ToString();
#pragma warning restore CS0618
        azureServiceBusMessage.ApplicationProperties[ASBConstants.HandledCountHeaderBagKey] = message.Header.HandledCount;
        azureServiceBusMessage.ApplicationProperties[ASBConstants.ReplyToHeaderBagKey] = message.Header.ReplyTo?.Value;
        
   }
    
    private static void AddCloudEventHeaders(Message message, ServiceBusMessage azureServiceBusMessage)
    {
        //required Cloud Event headers
        azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsSource] = message.Header.Source?.ToString() ?? string.Empty;
        azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsId] = message.Id.ToString();
        azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsSpecVersion] = message.Header.SpecVersion;
        azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsType] = message.Header.Type.Value;
        azureServiceBusMessage.ApplicationProperties[ASBConstants.Baggage] = message.Header.Baggage.ToString();

        //optional Cloud Event headers
        if (message.Header.ContentType is not null)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsContentType] = message.Header.ContentType.ToString();
       
        // The Service Bus SDK serialises a Uri application property via Uri.AbsoluteUri, which throws
        // for a relative URI, so write the dataschema as a string exactly as the source is written above
        if(message.Header.DataSchema is not null)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsSchema] = message.Header.DataSchema.ToString();
        
        if (!string.IsNullOrEmpty(message.Header.Subject))
            azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsSubject] = message.Header.Subject;
       
        if (message.Header.TimeStamp != default)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsTime] = message.Header.TimeStamp.ToRfc3339();
        
        //extension Cloud Event headers
        if (message.Header.DataRef is not null)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventDataRef] = message.Header.DataRef;

        if (!TraceParent.IsNullOrEmpty(message.Header.TraceParent))
        {
            azureServiceBusMessage.ApplicationProperties[ASBConstants.TraceParent] = message.Header.TraceParent.Value;
        }
        
        if (!TraceState.IsNullOrEmpty(message.Header.TraceState))
        {
            azureServiceBusMessage.ApplicationProperties[ASBConstants.TraceState] = message.Header.TraceState.Value;
        }
        
        azureServiceBusMessage.ApplicationProperties[ASBConstants.CloudEventsParitionKey] = message.Header.PartitionKey.Value;
    }
    
    private static void AddOtelHeaders(Message message, ServiceBusMessage azureServiceBusMessage)
    {
        if(message.Header.TraceParent is not null)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.OtelTraceParent] = message.Header.TraceParent.Value;
        
        if(message.Header.TraceState is not null)
            azureServiceBusMessage.ApplicationProperties[ASBConstants.OtelTraceState] = message.Header.TraceState.Value;
        
        azureServiceBusMessage.ApplicationProperties[ASBConstants.Baggage] = message.Header.Baggage.ToString();
    }
}
