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

namespace Paramore.Brighter.Test.Generator.Configuration;

/// <summary>
/// Represents the configuration for generating the trip store tests of one trip table.
/// </summary>
public class TrippedTopicStoreConfiguration
{
    /// <summary>
    /// Gets or sets the namespace segment prefix the templates append after <c>CircuitBreaker</c>.
    /// </summary>
    public string Prefix { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full name of the trip store type the suite tests.
    /// </summary>
    public string StoreType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the full name of the hand-written provider that implements the generated provider interface.
    /// </summary>
    public string StoreProvider { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the namespace for the generated trip store test code. If null, uses the parent configuration's namespace.
    /// </summary>
    public string? Namespace { get; set; }

    /// <summary>
    /// Gets or sets the test category to apply to generated test classes.
    /// </summary>
    public string? Category { get; set; }

    /// <summary>
    /// Gets or sets the not-in-parallel constraint key to apply to generated test classes.
    /// </summary>
    public string? CollectionName { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in keeping the later stamp on a write.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? LaterStampGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in reviving an ended trip only with a later stamp.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? ReviveGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in ending an expired trip for exactly one racing caller.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? RacingEndGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in the live read.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? LiveReadGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in keeping trips across a recreated store.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? RestartGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in the read cost over many ended trips.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? ReadCostGap { get; set; }

    /// <summary>
    /// Gets or sets the issue number that tracks the store's gap in cancellation.
    /// When set, the case renders with a deferred skip naming the issue.
    /// </summary>
    public int? CancellationGap { get; set; }

    /// <summary>
    /// Returns a copy of this configuration carrying <paramref name="prefix"/>.
    /// </summary>
    /// <param name="prefix">The prefix the copy should carry.</param>
    /// <returns>A copy; this instance is unchanged.</returns>
    /// <remarks>
    /// The copy is a <see cref="object.MemberwiseClone"/>, which is a deep copy only because every
    /// property here is a string or a value type.
    /// </remarks>
    internal TrippedTopicStoreConfiguration WithPrefix(string prefix)
    {
        var copy = (TrippedTopicStoreConfiguration)MemberwiseClone();
        copy.Prefix = prefix;
        return copy;
    }

    /// <summary>
    /// Returns a copy of this configuration with values it does not set taken from the root
    /// <paramref name="configuration"/>.
    /// </summary>
    /// <param name="configuration">The root configuration to inherit unset values from.</param>
    /// <returns>A copy; this instance is unchanged.</returns>
    /// <remarks>
    /// The copy is a <see cref="object.MemberwiseClone"/>, which is a deep copy only because every
    /// property here is a string or a value type.
    /// </remarks>
    internal TrippedTopicStoreConfiguration WithDefaultsFrom(TestConfiguration configuration)
    {
        var copy = (TrippedTopicStoreConfiguration)MemberwiseClone();

        if (string.IsNullOrEmpty(copy.Namespace))
        {
            copy.Namespace = configuration.Namespace;
        }

        return copy;
    }
}
