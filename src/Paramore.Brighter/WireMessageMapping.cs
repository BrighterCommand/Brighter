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

    private WireMessageMapping((WireField Field, WireTarget Target)[] rules)
    {
        _rules = rules;
        Gateway = new WireMappingPlan(rules);
        HasBodyTargets = rules.Any(rule => rule.Target.Kind == WireTarget.Location.Body);
        _legacyPlan = new Lazy<WireMessageMapping>(() => new WireMessageMapping(
            rules.Where(rule => rule.Target.Kind != WireTarget.Location.Body).ToArray()));
    }

    private readonly Lazy<WireMessageMapping> _legacyPlan;

    /// <summary>Protocol operations for the gateway encoding or decoding this mapping.</summary>
    /// <value>The compiled operations shared by all gateways using these rules.</value>
    public WireMappingPlan Gateway { get; }

    /// <summary>Whether these rules place metadata in the application JSON payload.</summary>
    /// <value>True when encoding and decoding these rules requires an application JSON object.</value>
    public bool HasBodyTargets { get; }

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
        if (setAttribute == null) Gateway.ForEachAttribute(UnsupportedAttribute);
        try
        {
            return Project(source, setAttribute);
        }
        catch (Exception ex) when (ex is JsonException or ConfigurationException)
        {
            throw new WireMappingException($"Cannot encode message {source.Id} on {source.Header.Topic}: {ex.Message}", ex);
        }
    }

    private Message Project(Message source, Action<string, string>? setAttribute)
    {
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
                    try
                    {
                        bodyChanged |= WritePath(body!, target.Path, value);
                    }
                    catch (ArgumentException ex)
                    {
                        throw new JsonException($"Cannot write '{string.Join(".", target.Path)}' into a JSON object with duplicate properties.", ex);
                    }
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
        if (getAttribute == null) Gateway.ForEachAttribute(UnsupportedAttribute);
        var result = decoded.CopyForDelivery();
        JsonObject? body = null;
        var plan = this;
        if (allowLegacyBody && HasBodyTargets)
        {
            try { body = ParseBody(decoded.Body); }
            catch (Exception ex) when (ex is JsonException or ConfigurationException) { plan = _legacyPlan.Value; }
        }
        foreach (var (field, target) in plan._rules)
        {
            var value = target.Kind switch
            {
                WireTarget.Location.Attribute => getAttribute!(target.Path[0]),
                WireTarget.Location.Bag => WireField.ReadBagAlias(decoded.Header, target.Path[0]),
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
            return _legacyPlan.Value;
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
        return node switch
        {
            null => null,
            JsonValue value when value.TryGetValue<string>(out var text) => text,
            _ => node.ToJsonString()
        };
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
