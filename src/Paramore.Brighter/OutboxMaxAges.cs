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
using System.Collections.ObjectModel;
using System.Linq;

namespace Paramore.Brighter;

/// <summary>
/// The max age of each stored topic, reduced from the <see cref="Publication.MaxAge"/> of its publications.
/// </summary>
public sealed class OutboxMaxAges
{
    /// <summary>
    /// The <c>args</c> key whose value, an <see cref="OutboxMaxAges"/>, asks an outstanding-messages query to leave
    /// expired messages out.
    /// </summary>
    public const string ExcludeExpiredArgsKey = "paramore.brighter.ExcludeExpired";

    /// <summary>
    /// The <c>args</c> key whose value, an <see cref="OutboxMaxAges"/> with one topic, asks an outstanding-messages
    /// query to return only that topic's expired messages.
    /// </summary>
    public const string OnlyExpiredArgsKey = "paramore.brighter.OnlyExpired";

    private OutboxMaxAges(IReadOnlyDictionary<RoutingKey, TimeSpan> byTopic) => ByTopic = byTopic;

    /// <summary>
    /// The max age of each topic.
    /// </summary>
    /// <value>A read-only map from each topic's <see cref="RoutingKey"/> to its max age as a <see cref="TimeSpan"/>.</value>
    public IReadOnlyDictionary<RoutingKey, TimeSpan> ByTopic { get; }

    /// <summary>
    /// Whether no topic has a max age.
    /// </summary>
    /// <value>A <see cref="bool"/> that is true when <see cref="ByTopic"/> has no entries.</value>
    public bool IsEmpty => ByTopic.Count == 0;

    /// <summary>
    /// Reduces <paramref name="publications"/> to the smallest positive max age of each <see cref="Publication.Topic"/>.
    /// </summary>
    /// <param name="publications">The <see cref="Publication"/>s whose <see cref="Publication.MaxAge"/> set the ages.</param>
    /// <returns>
    /// An <see cref="OutboxMaxAges"/> with one entry per topic that has a positive age. A null, zero or negative age is no
    /// limit, so it never lifts a topic's age. A publication without a topic is skipped.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="publications"/> is null.</exception>
    public static OutboxMaxAges From(IEnumerable<Publication> publications) =>
        new(new ReadOnlyDictionary<RoutingKey, TimeSpan>(publications
            .Where(publication => !RoutingKey.IsNullOrEmpty(publication.Topic) && publication.MaxAge > TimeSpan.Zero)
            .GroupBy(publication => publication.Topic!)
            .ToDictionary(
                topic => topic.Key,
                topic => topic.Min(publication => publication.MaxAge!.Value))));
}
