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
/// Supplies what a relational outbox needs to tell whether an outstanding message on a topic is past its max age.
/// </summary>
/// <remarks>
/// Optional companion to <see cref="IRelationDatabaseOutboxQueries"/>. <see cref="RelationDatabaseOutbox"/> needs it
/// to honour <see cref="OutboxMaxAges.ExcludeExpiredArgsKey"/> and <see cref="OutboxMaxAges.OnlyExpiredArgsKey"/>.
/// Without it, an outstanding-messages query given either key throws <see cref="NotSupportedException"/>.
/// </remarks>
public interface IRelationalDatabaseOutboxExpiryQueries
{
    /// <summary>
    /// A predicate that is true when the row is on the topic and its timestamp is earlier than the cutoff.
    /// </summary>
    /// <value>
    /// The predicate as a <see cref="string"/>, with {0} for the topic parameter and {1} for the cutoff parameter.
    /// It must be false, never null, for a row whose topic or timestamp is null, so that such a row is never treated
    /// as expired.
    /// </value>
    string ExpiredMessageFragment { get; }

    /// <summary>
    /// The earliest time the dialect's timestamp column holds.
    /// </summary>
    /// <value>
    /// The earliest <see cref="DateTimeOffset"/> the column can hold. A max age whose cutoff falls before it expires
    /// nothing.
    /// </value>
    DateTimeOffset EarliestTimestamp { get; }

    /// <summary>
    /// The command that reads a page of one topic's expired messages, oldest first by timestamp.
    /// </summary>
    /// <value>
    /// The command as a <see cref="string"/>, with {0} for the table name and {1} for the clause that selects the
    /// expired messages. It takes the parameters of
    /// <see cref="IRelationDatabaseOutboxQueries.PagedOutstandingCommand"/>.
    /// </value>
    string PagedExpiredCommand { get; }
}
