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

namespace Paramore.Brighter;

/// <summary>
/// Holds the outbox notification channels, one for each publication of a producer registry.
/// </summary>
public sealed class OutboxNotificationRegistry
{
    /// <summary>
    /// Creates the registry.
    /// </summary>
    /// <param name="producerRegistry">The producers to keep a channel for.</param>
    /// <param name="options">The settings of the channels. When null, the defaults apply.</param>
    /// <exception cref="ConfigurationException">Thrown when the options are invalid.</exception>
    public OutboxNotificationRegistry(IAmAProducerRegistry producerRegistry, OutboxNotificationOptions? options = null)
    {
        (options ?? new OutboxNotificationOptions()).Validate();
    }
}
