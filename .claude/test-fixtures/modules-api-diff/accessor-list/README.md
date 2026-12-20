# accessor-list

The unmarked public interface `Acme.IGauge` changes two properties. `int Count { get; }` gains a `set` accessor, which breaks every implementer. `string Label => Name;` is rewritten as `string Label { get => Name; }`, which declares the same `get` accessor with a default body.

Expected candidates: exactly one, a `member-signature-changed` for `property Count`, whose texts end with the accessor lists. `Label` reads `string Label { get; }` on both sides, so it gives none.

```json
{"kind":"member-signature-changed","type":"Acme.IGauge","member":"property Count","before":"int Count { get; }","after":"int Count { get; set; }","base":{"path":"src/Acme/IGauge.cs","line":7},"head":{"path":"src/Acme/IGauge.cs","line":7},"conditions":null}
```
