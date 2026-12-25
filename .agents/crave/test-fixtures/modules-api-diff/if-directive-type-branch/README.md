# if-directive-type-branch

The unmarked public classes `Acme.Widget` and `Acme.Gadget` share one file. At the head the base-list entry `IDisposable` of `Widget` moves inside `#if NET8_0_OR_GREATER`, and `Gadget` is wrapped in `#if NET8_0_OR_GREATER`.

The file names one symbol, so each type is compared under two symbol sets. Under the set that holds the symbol both sides declare both types, with `Widget`'s base list unchanged, so there is no candidate. Under the empty set `Widget` has lost the base-list entry `IDisposable`, and `Gadget` is not declared at the head: a type with no declaration under a symbol set is absent under it, and is compared as absent. Each candidate holds only under the empty set.

Expected candidates: exactly two, sorted by type: a `type-removed` for `Acme.Gadget` and a `type-base-removed` for `Acme.Widget` with `before` `IDisposable`. Each has `conditions` `["!NET8_0_OR_GREATER"]`.

```json
{"kind":"type-removed","type":"Acme.Gadget","member":null,"before":null,"after":null,"base":{"path":"src/Acme/Types.cs","line":12},"head":null,"conditions":["!NET8_0_OR_GREATER"]}
{"kind":"type-base-removed","type":"Acme.Widget","member":null,"before":"IDisposable","after":null,"base":{"path":"src/Acme/Types.cs","line":5},"head":{"path":"src/Acme/Types.cs","line":5},"conditions":["!NET8_0_OR_GREATER"]}
```
