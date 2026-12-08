# if-directive-many-symbols

The file of the unmarked public class `Acme.Widget` names five conditional symbols, `A` to `E`, in one `#if`. The head removes the public method `Gone()`, which no `#if` surrounds.

The type is compared under every subset of its five symbols, 32 symbol sets. The removal of `Gone()` arises under each of them, and the 32 candidates are equal in kind, type, member, texts and locations. They merge into one candidate. It holds under every symbol set of its type, so its `conditions` is `null`.

Expected candidates: exactly one, a `member-removed` for `method Gone()` with `conditions` `null`.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method Gone()","before":"public void Gone()","after":null,"base":{"path":"src/Acme/Widget.cs","line":5},"head":null,"conditions":null}
```
