# accessor-narrowing

The unmarked public class `Acme.Counter` changes two properties. `Count` narrows its setter, from `{ get; set; }` to `{ get; private set; }`. `P` drops `ref readonly` from its type, from `public ref readonly int P` to `public int P`.

A member's signature is its declaration printed without its own modifier list. An accessor's modifiers and the `ref readonly` of a return type are not the declaration's own modifiers, so they stay in the signature. Each property therefore changes its signature, and neither changes its modifiers. A property that is expression-bodied reads `{ get; }`.

Expected candidates: exactly two, both `member-signature-changed`, sorted by member: `property Count` and `property P`.

```json
{"kind":"member-signature-changed","type":"Acme.Counter","member":"property Count","before":"public int Count { get; set; }","after":"public int Count { get; private set; }","base":{"path":"src/Acme/Counter.cs","line":7},"head":{"path":"src/Acme/Counter.cs","line":7},"conditions":null}
{"kind":"member-signature-changed","type":"Acme.Counter","member":"property P","before":"public ref readonly int P { get; }","after":"public int P { get; }","base":{"path":"src/Acme/Counter.cs","line":9},"head":{"path":"src/Acme/Counter.cs","line":9},"conditions":null}
```
