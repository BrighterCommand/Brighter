# if-directive-obsolete-branch

The public method `M()` of the unmarked public class `Acme.Widget` gains `[Obsolete("x", true)]` at the head, inside `#if NETSTANDARD2_0`.

Obsolete-as-error is read from each declaration under each symbol set, and an attribute is not part of a member's text. Under the set that holds `NETSTANDARD2_0` the head's `M()` is obsolete as an error, and the base's is not, so there is a `member-obsolete-error`. Under the empty set the attribute is disabled text, so nothing differs. The signature is the same under both sets, so there is no `member-signature-changed`. The candidate holds only under the set that holds the symbol.

Expected candidates: exactly one, a `member-obsolete-error` for `method M()` with `conditions` `["NETSTANDARD2_0"]`.

```json
{"kind":"member-obsolete-error","type":"Acme.Widget","member":"method M()","before":null,"after":"public void M()","base":{"path":"src/Acme/Widget.cs","line":7},"head":{"path":"src/Acme/Widget.cs","line":10},"conditions":["NETSTANDARD2_0"]}
```
