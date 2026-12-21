# if-directive-branch-removal

The public method `M()` of the unmarked public class `Acme.Widget` has no `#if` at the base. At the head it is wrapped in `#if NET8_0_OR_GREATER`.

The head's file names one symbol, so the type is compared under two symbol sets. Under the set that holds `NET8_0_OR_GREATER` both sides declare `M()`, so there is no candidate. Under the empty set the head has lost the member, so `M()` is removed. The candidate holds only under the empty set, so its `conditions` name the symbol as undefined.

Expected candidates: exactly one, a `member-removed` for `method M()` with `conditions` `["!NET8_0_OR_GREATER"]`.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method M()","before":"public void M()","after":null,"base":{"path":"src/Acme/Widget.cs","line":5},"head":null,"conditions":["!NET8_0_OR_GREATER"]}
```
