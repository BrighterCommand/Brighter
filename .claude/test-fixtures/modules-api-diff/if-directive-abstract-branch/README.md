# if-directive-abstract-branch

The unmarked public interface `Acme.IWidget` gains `void M()`. The head declares it with a default body under `#if NET` and with no body under `#else`.

Whether an interface member is abstract is read from each declaration under each symbol set. Under the set that holds `NET` the new member has a default body, so it is not abstract and adds nothing an implementer must write. Under the empty set it has no body, so it is a `member-added-abstract`. The candidate holds only under the empty set, so its `conditions` name the symbol as undefined.

Expected candidates: exactly one, a `member-added-abstract` for `method M()` with `conditions` `["!NET"]`.

```json
{"kind":"member-added-abstract","type":"Acme.IWidget","member":"method M()","before":null,"after":"void M()","base":null,"head":{"path":"src/Acme/IWidget.cs","line":8},"conditions":["!NET"]}
```
