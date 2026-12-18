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

using System.Collections.Generic;
using System.Net.Mime;

#if RMQ_SYNC
namespace Paramore.Brighter.MessagingGateway.RMQ.Sync;
#else
namespace Paramore.Brighter.MessagingGateway.RMQ.Async;
#endif

internal sealed partial class RmqMessagePublisher
{
    private RmqWireMessage PreparePacket(Message delivery, RmqRetry.Instructions? retry)
    {
        var source = retry == null ? delivery : RmqRetry.ForWire(delivery, retry);
        Dictionary<string, string>? attributes = null;
        var message = _wireMapping?.Write(source, out attributes) ?? source;
        var headers = AddCloudEventsHeaders(message);
        AddUserDefinedHeaders(message.Header.Bag, headers);
        _wireMapping?.Gateway.ApplyHeaders(headers!, message.Header.Bag, attributes!, s_optionalHeaders);
        if (retry != null)
            headers[HeaderNames.HANDLED_COUNT] = retry.HandledCount;
        if (source.Header.Bag.ContainsKey(HeaderNames.DELIVERY_TAG))
            headers[HeaderNames.DELIVERY_TAG] = source.DeliveryTag.ToString();

        var contentType = message.Header.ContentType?.ToString() ?? MediaTypeNames.Text.Plain;
#if RMQ_SYNC
        var bodyContentType = message.Body.ContentType?.ToString() ?? contentType;
#else
        var bodyContentType = message.Body.ContentType?.ToString() ?? MediaTypeNames.Text.Plain;
#endif
        var properties = CreateBasicProperties(delivery.Id.Value, message.Header.TimeStamp,
            retry?.BodyContentType ?? bodyContentType, contentType, retry?.WireProperties,
            message.Header.ReplyTo?.Value ?? string.Empty, message.Persist, headers);
        var wire = new RmqWireMessage(properties, message.Body.Memory);
        if (_mapToWire == null)
            return wire;
        wire = _mapToWire(source, wire);
        return wire.Properties == null
            ? throw new WireMappingException("MapToWire must return RabbitMQ message properties.")
            : wire;
    }
}
