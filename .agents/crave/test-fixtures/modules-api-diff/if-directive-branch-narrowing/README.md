# if-directive-branch-narrowing

The public method `M()` of the unmarked public class `Acme.Widget` has no `#if` at the base. At the head it is `internal` under `#if NETSTANDARD2_0` and `public` under `#else`.

The head's file names one symbol, so the type is compared under two symbol sets. Under the empty set both sides declare `public void M()`, so there is no candidate. Under the set that holds `NETSTANDARD2_0` the head's `M()` is `internal`: only its modifiers differ, so the change is a `member-modifiers-changed` and not a `member-signature-changed`. The candidate holds only under that set, so its `conditions` name the symbol as defined.

Expected candidates: exactly one, a `member-modifiers-changed` for `method M()` with `conditions` `["NETSTANDARD2_0"]`.

```json
{"kind":"member-modifiers-changed","type":"Acme.Widget","member":"method M()","before":"public void M()","after":"internal void M()","base":{"path":"src/Acme/Widget.cs","line":5},"head":{"path":"src/Acme/Widget.cs","line":6},"conditions":["NETSTANDARD2_0"]}
```
