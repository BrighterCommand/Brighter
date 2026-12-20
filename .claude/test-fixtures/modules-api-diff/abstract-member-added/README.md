# abstract-member-added

`public abstract void Reset();` is added to the unmarked public class `Acme.Gadget`.

Expected candidates: exactly one.

```json
{"kind":"member-added-abstract","type":"Acme.Gadget","member":"method Reset()","before":null,"after":"public abstract void Reset()","base":null,"head":{"path":"src/Acme/Gadget.cs","line":7},"conditions":null}
```
