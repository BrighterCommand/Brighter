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

namespace Paramore.Brighter.Outbox.DynamoDB.V4;

internal sealed class OutstandingExpiry
{
    private readonly OutboxMaxAges? _excluded;
    private readonly OutboxMaxAges? _onlyExpired;

    private OutstandingExpiry(OutboxMaxAges? excluded, OutboxMaxAges? onlyExpired)
    {
        _excluded = excluded;
        _onlyExpired = onlyExpired;
    }

    public bool ReadsOnlyExpired => _onlyExpired is not null;

    public string? OnlyExpiredTopic => _onlyExpired?.ByTopic.Keys.SingleOrDefault()?.Value;

    public static OutstandingExpiry From(Dictionary<string, object>? args)
    {
        var onlyExpired = MaxAgesUnder(OutboxMaxAges.OnlyExpiredArgsKey, args);
        if (onlyExpired?.ByTopic.Count > 1)
            throw new ArgumentException($"The {OutboxMaxAges.OnlyExpiredArgsKey} entry accepts only one topic.", nameof(args));

        return new OutstandingExpiry(MaxAgesUnder(OutboxMaxAges.ExcludeExpiredArgsKey, args), onlyExpired);
    }

    public bool Excludes(MessageItem message, DateTimeOffset now) =>
        _excluded is not null
        && TryGetCutoff(_excluded, message.Topic ?? string.Empty, now, out var cutoff)
        && message.OutstandingCreatedTime < cutoff.Ticks;

    // False when the topic's page is empty without a query.
    public bool TryGetKeyExpression(string topic, DateTimeOffset now, DateTimeOffset olderThan,
        out TopicQueryKeyExpression keyExpression, out DateTimeOffset createdBefore)
    {
        if (_onlyExpired is not null)
        {
            keyExpression = new KeyTopicOutstandingCreatedTimeRangeExpression(DateTimeOffset.MinValue);
            return TryGetCutoff(_onlyExpired, topic, now, out createdBefore);
        }

        createdBefore = olderThan;
        if (_excluded is not null && TryGetCutoff(_excluded, topic, now, out var cutoff))
        {
            keyExpression = new KeyTopicOutstandingCreatedTimeRangeExpression(cutoff);
            return cutoff < olderThan;
        }

        keyExpression = new KeyTopicOutstandingCreatedTimeExpression();
        return true;
    }

    private static bool TryGetCutoff(OutboxMaxAges maxAges, string topic, DateTimeOffset now, out DateTimeOffset cutoff)
    {
        cutoff = default;
        if (!maxAges.ByTopic.TryGetValue(new RoutingKey(topic), out var maxAge) || maxAge > now - DateTimeOffset.MinValue)
            return false;

        cutoff = now - maxAge;
        return true;
    }

    private static OutboxMaxAges? MaxAgesUnder(string argsKey, Dictionary<string, object>? args) =>
        args is not null && args.TryGetValue(argsKey, out var maxAges) ? maxAges as OutboxMaxAges : null;
}
