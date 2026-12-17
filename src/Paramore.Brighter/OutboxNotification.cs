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

namespace Paramore.Brighter;

/// <summary>
/// Reports one outbox event for a publication.
/// </summary>
/// <param name="MessageId">The message, or <see cref="Id.Empty"/> when a confirmation carries no id.</param>
/// <param name="Topic">The message's stored topic, or <see cref="RoutingKey.Empty"/> when a confirmation carries none.</param>
/// <param name="Kind">The one kind of event this notification reports.</param>
/// <param name="Exception">The exception behind the event, or null when the event has none.</param>
/// <param name="OccurredAt">When the event was raised.</param>
public sealed record OutboxNotification(
    Id MessageId,
    RoutingKey Topic,
    OutboxNotificationKind Kind,
    Exception? Exception,
    DateTimeOffset OccurredAt);
