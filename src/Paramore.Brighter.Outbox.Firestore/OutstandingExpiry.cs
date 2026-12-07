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

namespace Paramore.Brighter.Outbox.Firestore;

internal sealed class OutstandingExpiry
{
    private readonly IReadOnlyDictionary<RoutingKey, DateTimeOffset> _excludedCutoffs;
    private readonly DateTimeOffset? _onlyExpiredCutoff;

    private OutstandingExpiry(IReadOnlyDictionary<RoutingKey, DateTimeOffset> excludedCutoffs, bool readsNothing,
        RoutingKey? onlyExpiredTopic = null, DateTimeOffset? onlyExpiredCutoff = null)
    {
        _excludedCutoffs = excludedCutoffs;
        ReadsNothing = readsNothing;
        OnlyExpiredTopic = onlyExpiredTopic;
        _onlyExpiredCutoff = onlyExpiredCutoff;
    }

    public bool ReadsNothing { get; }

    public RoutingKey? OnlyExpiredTopic { get; }

    public static OutstandingExpiry From(Dictionary<string, object>? args, DateTimeOffset now)
    {
        var onlyExpired = MaxAgesUnder(OutboxMaxAges.OnlyExpiredArgsKey, args);
        if (onlyExpired?.ByTopic.Count > 1)
            throw new ArgumentException($"The {OutboxMaxAges.OnlyExpiredArgsKey} entry accepts only one topic.", nameof(args));

        var excludedCutoffs = CutoffsOf(MaxAgesUnder(OutboxMaxAges.ExcludeExpiredArgsKey, args), now);
        if (onlyExpired is null)
            return new OutstandingExpiry(excludedCutoffs, readsNothing: false);

        var onlyExpiredCutoffs = CutoffsOf(onlyExpired, now);
        if (onlyExpiredCutoffs.Count == 0)
            return new OutstandingExpiry(excludedCutoffs, readsNothing: true);

        var onlyExpiredCutoff = onlyExpiredCutoffs.Single();
        return new OutstandingExpiry(excludedCutoffs, readsNothing: false, onlyExpiredCutoff.Key, onlyExpiredCutoff.Value);
    }

    public DateTimeOffset CreatedBefore(DateTimeOffset olderThan) =>
        _onlyExpiredCutoff is { } cutoff && cutoff < olderThan ? cutoff : olderThan;

    public bool Excludes(Message message) =>
        _excludedCutoffs.TryGetValue(message.Header.Topic, out var cutoff) && message.Header.TimeStamp < cutoff;

    // A max age that would put the cutoff before DateTimeOffset.MinValue expires nothing.
    private static Dictionary<RoutingKey, DateTimeOffset> CutoffsOf(OutboxMaxAges? maxAges, DateTimeOffset now) =>
        maxAges?.ByTopic
            .Where(maxAge => maxAge.Value <= now - DateTimeOffset.MinValue)
            .ToDictionary(maxAge => maxAge.Key, maxAge => now - maxAge.Value)
        ?? new Dictionary<RoutingKey, DateTimeOffset>();

    private static OutboxMaxAges? MaxAgesUnder(string argsKey, Dictionary<string, object>? args) =>
        args is not null && args.TryGetValue(argsKey, out var maxAges) ? maxAges as OutboxMaxAges : null;
}
