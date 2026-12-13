# if-directive-nested

The unmarked public class `Acme.Widget` has an `#if !NETSTANDARD` group. Its `#else` branch holds a nested `#if NET8_0_OR_GREATER`, and the nested branch declares `M()`. At the head `M()` is removed from the nested branch.

With no symbols defined the nested `#if` sits inside the inactive `#else` branch, but its symbol still counts: every symbol named by any `#if` or `#elif` of the type's files, active or not, is in the type's symbol universe. The type is therefore compared under every subset of `NETSTANDARD` and `NET8_0_OR_GREATER`. Only the set that holds both reads the nested branch, so only there is `M()` removed. The candidate's `conditions` name every symbol of the universe, in ordinal order, joined with `+`.

Expected candidates: exactly one, a `member-removed` for `method M()` with `conditions` `["NET8_0_OR_GREATER+NETSTANDARD"]`.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method M()","before":"public void M()","after":null,"base":{"path":"src/Acme/Widget.cs","line":11},"head":null,"conditions":["NET8_0_OR_GREATER+NETSTANDARD"]}
```
