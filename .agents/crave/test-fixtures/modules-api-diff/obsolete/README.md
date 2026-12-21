# obsolete

`[Obsolete("x", true)]` is added to the public class `Acme.Old`, `[Obsolete("x", error: true)]` is added to the public method `Retire()` of `Acme.Gadget`, and a plain `[Obsolete("x")]` is added to its public method `Soften()`.

Expected candidates: exactly two, sorted by type. Adding an attribute changes neither a member's key nor its normalised text, so nothing else fires, and the plain `[Obsolete]` gives no candidate. Each candidate has a null before and carries the head's declaration text as its after; the type candidate has a null member. Locations are the line of the first token after the attributes.

```json
{"kind":"member-obsolete-error","type":"Acme.Gadget","member":"method Retire()","before":null,"after":"public void Retire()","base":{"path":"src/Acme/Gadget.cs","line":5},"head":{"path":"src/Acme/Gadget.cs","line":8},"conditions":null}
{"kind":"type-obsolete-error","type":"Acme.Old","member":null,"before":null,"after":"public class Old","base":{"path":"src/Acme/Old.cs","line":3},"head":{"path":"src/Acme/Old.cs","line":6},"conditions":null}
```
