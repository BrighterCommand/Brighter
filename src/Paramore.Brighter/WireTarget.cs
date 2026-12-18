#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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
using System.Linq;

namespace Paramore.Brighter;

/// <summary>The wire location where a rule writes and reads a string.</summary>
public sealed class WireTarget
{
    internal enum Location { Attribute, Bag, Body }
    internal Location Kind { get; }
    internal string[] Path { get; }

    private WireTarget(Location kind, string[] path)
    {
        if (path == null || path.Length == 0 || path.Any(string.IsNullOrWhiteSpace))
            throw new ConfigurationException("A wire target requires a non-empty name for each path component.");
        Kind = kind;
        Path = (string[])path.Clone();
    }

    /// <summary>Selects a broker header, application property or message attribute.</summary>
    /// <param name="name">Case-sensitive name of the header or attribute.</param>
    /// <returns>The location to use in a mapping rule.</returns>
    public static WireTarget Attribute(string name) => new(Location.Attribute, [name]);

    /// <summary>A named entry in the gateway's representation of the Brighter bag.</summary>
    /// <param name="name">Application bag key used on the wire.</param>
    /// <returns>The location to use in a mapping rule.</returns>
    public static WireTarget Bag(string name)
    {
        WireField.ValidateBagKey(name);
        return new WireTarget(Location.Bag, [name]);
    }

    /// <summary>A string property of a JSON object. Pass each nested property name separately.</summary>
    /// <param name="path">An ordered sequence of literal property names starting at the JSON root.</param>
    /// <returns>The location to use in a mapping rule.</returns>
    public static WireTarget Body(params string[] path) => new(Location.Body, path);

    internal bool Overlaps(WireTarget other)
        => Kind == other.Kind && Path.Take(Math.Min(Path.Length, other.Path.Length))
            .SequenceEqual(other.Path.Take(Math.Min(Path.Length, other.Path.Length)), StringComparer.Ordinal);
}
