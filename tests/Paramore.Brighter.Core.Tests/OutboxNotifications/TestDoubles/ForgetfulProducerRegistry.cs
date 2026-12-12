#nullable enable

using System;
using System.Collections.Generic;

namespace Paramore.Brighter.Core.Tests.OutboxNotifications.TestDoubles;

/// <summary>
/// A producer registry that lists producers but finds none of them by lookup.
/// </summary>
public class ForgetfulProducerRegistry : IAmAProducerRegistry
{
    private readonly IAmAMessageProducer[] _producers;

    public ForgetfulProducerRegistry(params IAmAMessageProducer[] producers) => _producers = producers;

    public IEnumerable<IAmAMessageProducer> Producers => _producers;

    public IAmAMessageProducer LookupBy(RoutingKey topic, CloudEventsType? requestType = null, RequestContext? requestContext = null)
        => throw new ConfigurationException("No matching producers found in the registry");

    public IAmAMessageProducerAsync LookupAsyncBy(RoutingKey topic, CloudEventsType? requestType = null)
        => throw new ConfigurationException("No matching producers found in the registry");

    public IAmAMessageProducerSync LookupSyncBy(RoutingKey topic, CloudEventsType? requestType = null)
        => throw new ConfigurationException("No matching producers found in the registry");

    public void CloseAll() { }

    public void Dispose() { }
}
