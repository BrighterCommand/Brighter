# if-directive-many-symbols

The file of the unmarked public class `Acme.Widget` names five conditional symbols, `A` to `E`, in one `#if`. The head removes the public method `Gone()`, which no `#if` surrounds.

The removal of `Gone()` arises under every symbol set the type is compared under, and the candidates are equal in kind, type, member, texts and locations. They merge into one candidate. It holds under every symbol set of its type, so its `conditions` is `null`.

With five symbols the type is above the bound of four, so it is not compared under every combination. It is compared under 12 symbol sets: the empty set, the full set, each symbol alone, and each set with one symbol left out. The type passes the baseline filter and is public, so the script writes one warning at the class's declaration at the head.

Expected candidates: exactly one, a `member-removed` for `method Gone()` with `conditions` `null`, and one warning.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method Gone()","before":"public void Gone()","after":null,"base":{"path":"src/Acme/Widget.cs","line":5},"head":null,"conditions":null}
```

```warnings
src/Acme/Widget.cs:3: Acme.Widget: 5 conditional symbols; compared under 12 symbol sets, not every combination
```
