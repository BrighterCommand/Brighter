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
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Paramore.Brighter;

/// <summary>Immutable rules for writing and reading one partner's message metadata.</summary>
public sealed class WireMessageMapping
{
    private readonly (WireField Field, WireTarget Target)[] _rules;

    /// <summary>Starts with the gateway's default mapping.</summary>
    public WireMessageMapping() : this([]) { }

    private WireMessageMapping((WireField, WireTarget)[] rules) => _rules = rules;

    /// <summary>Whether these rules place metadata in the application JSON payload.</summary>
    /// <value>True when encoding and decoding these rules requires an application JSON object.</value>
    public bool HasBodyTargets => _rules.Any(rule => rule.Target.Kind == WireTarget.Location.Body);

    /// <summary>Returns a new mapping with a bidirectional field rule.</summary>
    /// <param name="field">The Brighter header or application bag entry to map.</param>
    /// <param name="target">The location to write on send and inspect on receive.</param>
    /// <returns>A new mapping containing the existing rules and this binding.</returns>
    /// <exception cref="ConfigurationException">The field is already mapped or the target overlaps an existing binding.</exception>
    public WireMessageMapping Map(WireField field, WireTarget target)
    {
        if (field == null) throw new ArgumentNullException(nameof(field));
        if (target == null) throw new ArgumentNullException(nameof(target));
        if (_rules.Any(rule => rule.Field.Name == field.Name || rule.Target.Overlaps(target)))
            throw new ConfigurationException($"Duplicate field or overlapping wire target for {field.Name} at '{string.Join(".", target.Path)}'.");

        return new WireMessageMapping([.._rules, (field, target)]);
    }

    internal bool MapsBodyRoot(string name) => _rules.Any(rule =>
        rule.Target.Kind == WireTarget.Location.Body && rule.Target.Path[0] == name);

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
    /// <param name="name">The case-sensitive native attribute name.</param>
    /// <returns>True if a rule targets this native attribute.</returns>
    public bool MapsAttribute(string name) => _rules.Any(rule =>
        rule.Target.Kind == WireTarget.Location.Attribute && rule.Target.Path[0] == name);

    /// <summary>Whether a named Brighter bag entry is a wire destination.</summary>
    /// <param name="name">The case-sensitive bag key.</param>
    /// <returns>True if a rule targets this bag entry.</returns>
    public bool MapsBag(string name) => _rules.Any(rule =>
        rule.Target.Kind == WireTarget.Location.Bag && rule.Target.Path[0] == name);

    /// <summary>Checks that bag and native attribute rules can share one broker header table.</summary>
    /// <exception cref="ConfigurationException">Two bindings use the same physical header name.</exception>
    public void ValidateDistinctBagAndAttributeTargets()
    {
        foreach (var (_, target) in _rules)
        {
            if (target.Kind == WireTarget.Location.Attribute && MapsBag(target.Path[0]))
                throw new ConfigurationException($"'{target.Path[0]}' is mapped twice in the broker's header table.");
        }
    }

    /// <summary>Removes stale copies of mapped values before a gateway flattens the projected bag into broker headers.</summary>
    /// <param name="projectedBag">The private outbound bag returned by the mapping's write operation.</param>
    /// <param name="optionalHeaders">The optional canonical header names used by this gateway for each field.</param>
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
    /// <param name="field">The source field in a binding.</param>
    /// <returns>True if the rules include the specified field.</returns>
    public bool IsMapped(WireField field) => _rules.Any(rule => rule.Field.Name == field.Name);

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

    /// <summary>Lets a gateway check bag destinations that share a namespace with native attributes.</summary>
    /// <param name="validate">A gateway validator invoked with each source field and its bag destination key.</param>
    public void ValidateBagTargets(Action<WireField, string> validate)
    {
        if (validate == null) throw new ArgumentNullException(nameof(validate));
        foreach (var (field, target) in _rules)
            if (target.Kind == WireTarget.Location.Bag)
                validate(field, target.Path[0]);
    }

    /// <summary>Lets a gateway validate attribute names when the mapping is configured.</summary>
    /// <param name="validate">A gateway validator invoked with each source field and its native attribute name.</param>
    public void ValidateAttributes(Action<WireField, string> validate)
    {
        if (validate == null) throw new ArgumentNullException(nameof(validate));
        foreach (var (field, target) in _rules)
            if (target.Kind == WireTarget.Location.Attribute)
                validate(field, target.Path[0]);
    }

    /// <summary>Projects a private copy for the default encoder and collects native attributes.</summary>
    /// <param name="source">The Brighter message after producer trace propagation.</param>
    /// <param name="attributes">Receives the native string attributes to add to the outbound packet.</param>
    /// <returns>A private projection for the gateway encoder.</returns>
    public Message Write(Message source, out Dictionary<string, string> attributes)
    {
        attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        return Write(source, attributes.Add);
    }

    /// <summary>Projects a private copy for the default encoder after trace propagation.</summary>
    /// <param name="source">The Brighter message after producer trace propagation.</param>
    /// <param name="setAttribute">Writer for native attributes. Optional for plans containing only bag or body rules.</param>
    /// <returns>A private projection for the gateway encoder.</returns>
    public Message Write(Message source, Action<string, string>? setAttribute = null)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (setAttribute == null) ValidateAttributes(UnsupportedAttribute);
        var wire = source.CopyForDelivery();
        var body = HasBodyTargets ? ParseBody(source.Body) : null;
        var bodyChanged = false;
        foreach (var (field, _) in _rules)
            if (!field.KeepOnWire)
                field.Set(wire.Header, null);

        foreach (var (field, target) in _rules)
        {
            var value = field.WireValue(field.Get(source.Header));
            switch (target.Kind)
            {
                case WireTarget.Location.Attribute:
                    if (value != null)
                        setAttribute!(target.Path[0], value);
                    break;
                case WireTarget.Location.Bag:
                    if (value == null)
                        wire.Header.Bag.Remove(target.Path[0]);
                    else
                        wire.Header.Bag[target.Path[0]] = value;
                    break;
                case WireTarget.Location.Body:
                    bodyChanged |= WritePath(body!, target.Path, value);
                    break;
            }
        }

        if (bodyChanged)
            wire.Body = new MessageBody(JsonSerializer.SerializeToUtf8Bytes(body), wire.Body.ContentType, wire.Body.CharacterEncoding);
        return wire;
    }

    /// <summary>Restores fields from a received message. Missing aliases retain the default decoded values.</summary>
    /// <param name="decoded">The message produced by the gateway decoder.</param>
    /// <param name="getAttribute">Reads a native attribute by name, returning null when absent. Optional for bag and body rules.</param>
    /// <returns>A private copy of the decoded message with its mapped fields restored.</returns>
    public Message Read(Message decoded, Func<string, string?>? getAttribute = null)
        => Read(decoded, getAttribute, allowLegacyBody: false);

    internal Message Read(Message decoded, Func<string, string?>? getAttribute, bool allowLegacyBody)
    {
        if (decoded == null) throw new ArgumentNullException(nameof(decoded));
        if (getAttribute == null) ValidateAttributes(UnsupportedAttribute);
        var result = decoded.CopyForDelivery();
        JsonObject? body = null;
        var plan = allowLegacyBody ? ForLegacyBody(decoded.Body) : this;
        foreach (var (field, target) in plan._rules)
        {
            var value = target.Kind switch
            {
                WireTarget.Location.Attribute => getAttribute!(target.Path[0]),
                WireTarget.Location.Bag => WireField.ReadBag(decoded.Header, target.Path[0]),
                _ => ReadPath(body ??= ParseBody(decoded.Body), target.Path)
            };
            if (field.WireValue(value) is { } restored)
                field.Set(result.Header, restored);
        }
        return result;
    }

    // Previously stored text and binary envelopes can still carry bag rules on redelivery.
    internal WireMessageMapping ForLegacyBody(MessageBody body)
    {
        if (!HasBodyTargets)
            return this;
        try
        {
            ParseBody(body);
            return this;
        }
        catch (Exception e) when (e is JsonException or ConfigurationException)
        {
            return new WireMessageMapping(_rules.Where(rule => rule.Target.Kind != WireTarget.Location.Body).ToArray());
        }
    }

    private static void UnsupportedAttribute(WireField field, string name)
        => throw new ConfigurationException($"The gateway does not support native attribute '{name}' for {field.Name}. Use a JSON body or bag target.");

    private static JsonObject ParseBody(MessageBody body)
    {
        if (body.CharacterEncoding is not (CharacterEncoding.UTF8 or CharacterEncoding.ASCII))
            throw new ConfigurationException("A body mapping requires a UTF-8 or ASCII JSON object.");
        return JsonNode.Parse(body.Memory.Span) as JsonObject
            ?? throw new JsonException("A body mapping requires a JSON object.");
    }

    private static string? ReadPath(JsonObject root, string[] path)
    {
        JsonNode? node = root;
        foreach (var part in path)
        {
            if (node == null) return null;
            if (node is not JsonObject parent)
                throw new JsonException($"The parent of '{part}' must be a JSON object.");
            node = parent[part];
        }
        return node?.GetValue<string>();
    }

    private static bool WritePath(JsonObject root, string[] path, string? value)
    {
        var parent = root;
        for (var i = 0; i < path.Length - 1; i++)
        {
            var child = parent[path[i]];
            if (child == null)
            {
                if (value == null) return false;
                parent[path[i]] = child = new JsonObject();
            }
            parent = child as JsonObject ?? throw new JsonException($"'{path[i]}' must be a JSON object.");
        }
        var name = path[path.Length - 1];
        if (value == null) return parent.Remove(name);
        parent[name] = value;
        return true;
    }
}
