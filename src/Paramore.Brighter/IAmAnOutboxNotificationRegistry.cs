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

using System.Collections.Generic;

namespace Paramore.Brighter;

/// <summary>
/// Gives a subscriber the outbox notification channels, one for each publication.
/// </summary>
public interface IAmAnOutboxNotificationRegistry
{
    /// <summary>
    /// The key of each publication, made of its topic and type.
    /// </summary>
    IReadOnlyCollection<ProducerKey> Keys { get; }

    /// <summary>
    /// Finds the channel of a publication.
    /// </summary>
    /// <param name="topic">The topic of the publication.</param>
    /// <param name="type">The type of the publication, or null for none.</param>
    /// <returns>The channel whose key is the topic and the type.</returns>
    /// <exception cref="ConfigurationException">Thrown when no publication has the topic and type.</exception>
    IAmAnOutboxNotificationChannel LookupBy(RoutingKey topic, CloudEventsType? type = null);
}
