# type-removed

The only file of the unmarked public class `Acme.Gone` is deleted, and the file of `Acme.Kept` does not change.

Expected candidates: exactly one, a `type-removed` for `Acme.Gone`. Its null member, before and after, and a null head: the type has no declaration at the head. Its base location is the first declaration at the base. The type's members give no `member-removed` candidates of their own.

```json
{"kind":"type-removed","type":"Acme.Gone","member":null,"before":null,"after":null,"base":{"path":"src/Acme/Gone.cs","line":3},"head":null,"conditions":null}
```
