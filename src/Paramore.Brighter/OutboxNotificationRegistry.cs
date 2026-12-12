#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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
using System.Linq;
using System.Runtime.CompilerServices;

namespace Paramore.Brighter;

/// <summary>
/// Holds the outbox notification channels, one for each publication of a producer registry.
/// </summary>
public sealed class OutboxNotificationRegistry : IAmAnOutboxNotificationRegistry, IDisposable
{
    private readonly Dictionary<ProducerKey, OutboxNotificationChannel> _channels = new();
    private readonly Dictionary<IAmAMessageProducer, OutboxNotificationChannel> _channelsByProducer =
        new(new ReferenceComparer());
    private readonly List<(OutboxNotificationChannel Channel, TimeSpan? MaxAge)> _fallbacks = new();
    private bool _attached;

    /// <summary>
    /// Creates the registry.
    /// </summary>
    /// <param name="producerRegistry">The producers to keep a channel for.</param>
    /// <param name="options">The settings of the channels. When null, the defaults apply.</param>
    /// <exception cref="ConfigurationException">
    /// Thrown when the options are invalid, or when the producer registry cannot find one of its own publications.
    /// </exception>
    /// <exception cref="ArgumentNullException">Thrown when the producer registry is null.</exception>
    public OutboxNotificationRegistry(IAmAProducerRegistry producerRegistry, OutboxNotificationOptions? options = null)
    {
        options ??= new OutboxNotificationOptions();
        options.Validate();
        if (producerRegistry is null)
        {
            throw new ArgumentNullException(nameof(producerRegistry));
        }

        foreach (var producer in producerRegistry.Producers)
        {
            var key = KeyOf(producerRegistry, producer);
            var channel = new OutboxNotificationChannel(key, options);
            _channels[key] = channel;
            _channelsByProducer[producer] = channel;
            _fallbacks.Add((channel, producer.Publication.MaxAge));
        }
    }

    private static ProducerKey KeyOf(IAmAProducerRegistry producerRegistry, IAmAMessageProducer producer)
    {
        var topic = producer.Publication.Topic ?? RoutingKey.Empty;
        var typed = new ProducerKey(topic, producer.Publication.Type);
        if (Finds(producerRegistry, typed, producer))
        {
            return typed;
        }

        var untyped = new ProducerKey(topic, CloudEventsType.Empty);
        if (Finds(producerRegistry, untyped, producer))
        {
            return untyped;
        }

        throw new ConfigurationException(
            $"The producer registry cannot find the publication for topic '{topic}' and type '{typed.Type}'.");
    }

    private static bool Finds(IAmAProducerRegistry producerRegistry, ProducerKey key, IAmAMessageProducer producer)
    {
        try
        {
            return ReferenceEquals(producerRegistry.LookupBy(key.RoutingKey, key.Type), producer);
        }
        catch (ConfigurationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Closes every channel, which ends the reads waiting on them.
    /// </summary>
    public void Dispose() => Close();

    internal void Close()
    {
        foreach (var channel in _channels.Values)
        {
            channel.Close();
        }
    }

    internal void Attach(IAmAProducerRegistry producerRegistry, TimeProvider timeProvider)
    {
        if (_attached)
        {
            throw new ConfigurationException("The outbox notification registry is already attached to a mediator.");
        }

        foreach (var producer in producerRegistry.Producers)
        {
            if (!_channelsByProducer.ContainsKey(producer))
            {
                throw new ConfigurationException("The outbox notification registry was not built from the mediator's producer registry.");
            }
        }

        foreach (var channel in _channels.Values)
        {
            channel.UseClock(timeProvider);
        }

        _attached = true;
    }

    internal OutboxNotificationChannel? ChannelFor(IAmAMessageProducer producer)
        => _channelsByProducer.TryGetValue(producer, out var channel) ? channel : null;

    internal void RaiseExpired(Message message, TimeSpan appliedAge, DateTimeOffset occurredAt)
    {
        var channel = _channels.TryGetValue(new ProducerKey(message.ProducerLookupTopic(), message.ProducerLookupType() ?? message.Header.Type), out var typed)
            ? typed
            : FallbackFor(message.Header.Topic, appliedAge);
        channel?.Raise(message.Id, message.Header.Topic, OutboxNotificationKind.Expired, null, occurredAt);
    }

    private OutboxNotificationChannel? FallbackFor(RoutingKey storedTopic, TimeSpan appliedAge) =>
        _fallbacks
            .Where(entry => entry.Channel.Key.RoutingKey == storedTopic && entry.MaxAge == appliedAge)
            .Select(entry => entry.Channel)
            .OrderBy(channel => channel.Key.ToString(), StringComparer.Ordinal)
            .FirstOrDefault();

    /// <inheritdoc />
    public IReadOnlyCollection<ProducerKey> Keys => _channels.Keys;

    /// <inheritdoc />
    /// <exception cref="ConfigurationException">Thrown when no channel is kept for the topic and type.</exception>
    public IAmAnOutboxNotificationChannel LookupBy(RoutingKey topic, CloudEventsType? type = null)
    {
        var key = new ProducerKey(topic, type);
        if (_channels.TryGetValue(key, out var channel))
        {
            return channel;
        }

        throw new ConfigurationException(
            $"No outbox notification channel for topic '{key.RoutingKey}' and type '{key.Type}'.");
    }

    private sealed class ReferenceComparer : IEqualityComparer<IAmAMessageProducer>
    {
        public bool Equals(IAmAMessageProducer? x, IAmAMessageProducer? y) => ReferenceEquals(x, y);

        public int GetHashCode(IAmAMessageProducer producer) => RuntimeHelpers.GetHashCode(producer);
    }
}
