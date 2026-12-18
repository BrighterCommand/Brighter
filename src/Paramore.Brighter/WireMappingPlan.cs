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
using System.Collections.Generic;
using System.Text.Json;

namespace Paramore.Brighter;

/// <summary>Helps a gateway validate <see cref="WireMessageMapping"/> rules and apply them to broker headers.</summary>
public sealed class WireMappingPlan
{
    private readonly (WireField Field, WireTarget Target)[] _rules;
    private readonly HashSet<string> _fields = new(StringComparer.Ordinal);
    private readonly HashSet<string> _attributes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bags = new(StringComparer.Ordinal);

    internal WireMappingPlan((WireField Field, WireTarget Target)[] rules)
    {
        _rules = rules;
        foreach (var (field, target) in rules)
        {
            _fields.Add(field.Name);
            if (target.Kind == WireTarget.Location.Attribute) _attributes.Add(target.Path[0]);
            if (target.Kind == WireTarget.Location.Bag) _bags.Add(target.Path[0]);
        }
    }

    /// <summary>Checks for duplicate header names and protects the headers the gateway requires for routing or acknowledgement.</summary>
    /// <param name="gateway">The gateway name to include in configuration errors.</param>
    /// <param name="isReserved">Identifies names the gateway reserves for delivery information.</param>
    /// <param name="requiredField">Returns the <see cref="WireField"/> required for a header name, or <see langword="null"/> if any field can use it.</param>
    public void ValidateHeaders(string gateway, Func<string, bool> isReserved, Func<string, WireField?> requiredField)
    {
        ValidateDistinctBagAndAttributeTargets();
        ValidateBagKeys(ValidateKey);
        ForEachBagTarget(ValidateTarget);
        ForEachAttribute((field, key) =>
        {
            ValidateKey(key);
            ValidateTarget(field, key);
        });

        void ValidateKey(string key)
        {
            if (MessageHeader.IsLocalHeader(key) || isReserved(key))
                throw new ConfigurationException($"'{key}' is reserved for {gateway} delivery.");
        }

        void ValidateTarget(WireField field, string key)
        {
            if (requiredField(key) is { } owner && owner != field)
                throw new ConfigurationException($"The wire header '{key}' is required by the gateway.");
        }
    }

    /// <summary>Sets the configured broker headers and removes optional headers whose values moved elsewhere.</summary>
    /// <param name="headers">The outgoing broker headers to update.</param>
    /// <param name="bag">The <see cref="MessageHeader.Bag"/> on the copy returned by <c>WireMessageMapping.Write</c>.</param>
    /// <param name="attributes">The broker attributes that <c>WireMessageMapping.Write</c> collected.</param>
    /// <param name="optionalHeaders">The header names the gateway normally uses for optional fields.</param>
    public void ApplyHeaders(IDictionary<string, object?> headers, Dictionary<string, object> bag,
        Dictionary<string, string> attributes, (WireField Field, string Header)[] optionalHeaders)
    {
        foreach (var (field, key) in optionalHeaders)
        {
            if (MapsBag(key) && bag.TryGetValue(key, out var value))
                headers[key] = value;
            else if (IsMapped(field))
                headers.Remove(key);
        }
        foreach (var key in _attributes)
        {
            if (attributes.TryGetValue(key, out var value)) headers[key] = value;
            else headers.Remove(key);
        }
    }

    /// <summary>Restores the original JSON strings of mapped bag keys after the gateway has inferred their CLR types.</summary>
    /// <param name="bag">The decoded application bag to update.</param>
    /// <param name="wireBag">The JSON object that supplied the bag entries.</param>
    public void RestoreBagStrings(Dictionary<string, object> bag, JsonElement wireBag)
    {
        if (wireBag.ValueKind != JsonValueKind.Object)
            return;
        foreach (var (field, target) in _rules)
        {
            if (field.BagKey is { } source)
                Restore(source);
            if (target.Kind == WireTarget.Location.Bag)
                Restore(target.Path[0]);
        }

        void Restore(string name)
        {
            if (wireBag.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String)
                bag[name] = value.GetString()!;
        }
    }

    /// <summary>Whether a named broker attribute is consumed by this mapping.</summary>
    /// <param name="name">The case-sensitive broker attribute name.</param>
    /// <returns>True if a rule targets this broker attribute.</returns>
    public bool MapsAttribute(string name) => _attributes.Contains(name);

    /// <summary>Whether a named Brighter bag entry is a wire destination.</summary>
    /// <param name="name">The case-sensitive bag key.</param>
    /// <returns>True if a rule targets this bag entry.</returns>
    public bool MapsBag(string name) => _bags.Contains(name);

    /// <summary>Checks that bag entries and broker attributes use distinct header names.</summary>
    /// <exception cref="ConfigurationException">Two rules write to the same broker header.</exception>
    public void ValidateDistinctBagAndAttributeTargets()
    {
        foreach (var (_, target) in _rules)
        {
            if (target.Kind == WireTarget.Location.Attribute && MapsBag(target.Path[0]))
                throw new ConfigurationException($"'{target.Path[0]}' is mapped twice in the broker's header table.");
        }
    }

    /// <summary>Removes old values before the gateway copies bag entries into broker headers.</summary>
    /// <param name="projectedBag">The <see cref="MessageHeader.Bag"/> on the copy returned by <c>WireMessageMapping.Write</c>.</param>
    /// <param name="optionalHeaders">The header names the gateway normally uses for optional fields.</param>
    public void RemoveStaleFlattenedBagEntries(Dictionary<string, object> projectedBag,
        params (WireField Field, string Name)[] optionalHeaders)
    {
        if (projectedBag == null) throw new ArgumentNullException(nameof(projectedBag));
        if (optionalHeaders == null) throw new ArgumentNullException(nameof(optionalHeaders));

        foreach (var (_, target) in _rules)
        {
            if (target.Kind == WireTarget.Location.Attribute)
                projectedBag.Remove(target.Path[0]);
        }
        foreach (var (field, name) in optionalHeaders)
        {
            if (IsMapped(field) && !MapsBag(name))
                projectedBag.Remove(name);
        }
    }

    /// <summary>Whether the plan maps a particular Brighter field.</summary>
    /// <param name="field">The <see cref="WireField"/> to look up.</param>
    /// <returns>True if the rules include the specified field.</returns>
    public bool IsMapped(WireField field) => _fields.Contains(field.Name);

    /// <summary>Lets a gateway reserve the bag keys it uses for delivery and acknowledgement.</summary>
    /// <param name="validate">A gateway validator invoked for every bag source and destination.</param>
    public void ValidateBagKeys(Action<string> validate)
    {
        if (validate == null) throw new ArgumentNullException(nameof(validate));
        foreach (var (field, target) in _rules)
        {
            if (field.BagKey is { } key) validate(key);
            if (target.Kind == WireTarget.Location.Bag) validate(target.Path[0]);
        }
    }

    /// <summary>Visits each application bag destination in declaration order.</summary>
    /// <param name="visit">An action invoked with each source field and its bag destination key.</param>
    public void ForEachBagTarget(Action<WireField, string> visit)
    {
        if (visit == null) throw new ArgumentNullException(nameof(visit));
        foreach (var (field, target) in _rules)
            if (target.Kind == WireTarget.Location.Bag)
                visit(field, target.Path[0]);
    }

    /// <summary>Visits the broker attributes in the order the application added the rules.</summary>
    /// <param name="visit">An action invoked with each source field and its broker attribute name.</param>
    public void ForEachAttribute(Action<WireField, string> visit)
    {
        if (visit == null) throw new ArgumentNullException(nameof(visit));
        foreach (var (field, target) in _rules)
            if (target.Kind == WireTarget.Location.Attribute)
                visit(field, target.Path[0]);
    }

}
