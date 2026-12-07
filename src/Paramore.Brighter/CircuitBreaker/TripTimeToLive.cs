#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

#nullable enable
using System;

namespace Paramore.Brighter.CircuitBreaker;

/// <summary>
/// The floor under the time to live of a trip store that lets the database delete old trip rows.
/// </summary>
/// <remarks>
/// The circuit breaker accepts at most 24 hours each of cooldown and clock-skew leeway, so the longest a trip can last
/// is 48 hours. A time to live of 7 days leaves 5 days before the database could delete a row that is still a live trip
/// (ADR 0093, rule 3 of how trip rows are removed).
/// </remarks>
public static class TripTimeToLive
{
    /// <summary>
    /// The shortest time to live a trip store may use: 7 days.
    /// </summary>
    public static TimeSpan Minimum { get; } = TimeSpan.FromDays(7);

    /// <summary>
    /// Checks a time to live against <see cref="Minimum"/>.
    /// </summary>
    /// <param name="timeToLive">The configured time to live, or null when the store never expires rows.</param>
    /// <param name="storeKind">What the store keeps its trips in, such as "table" or "collection"; it names the store in the message.</param>
    /// <exception cref="ConfigurationException">The time to live is shorter than <see cref="Minimum"/>.</exception>
    public static void AssertAtLeastTheMinimum(TimeSpan? timeToLive, string storeKind)
    {
        if (timeToLive < Minimum)
            throw new ConfigurationException($"The trip {storeKind}'s time to live must be at least {Minimum.TotalDays} days, but is {timeToLive}");
    }
}
