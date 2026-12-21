# tuple-first-narrowing

The method `Pair()` of the unmarked public class `Acme.Pairer` returns a tuple, and the head narrows it from `public` to `internal`.

A member's signature is its declaration printed without its own modifier list, so the signature of `public (int, int) Pair()` and of `internal (int, int) Pair()` is `(int, int) Pair()` on both sides. Only the modifiers differ, and the change is one `member-modifiers-changed`, with no `member-signature-changed`.

Expected candidates: exactly one, a `member-modifiers-changed` for `method Pair()`.

```json
{"kind":"member-modifiers-changed","type":"Acme.Pairer","member":"method Pair()","before":"public (int, int) Pair()","after":"internal (int, int) Pair()","base":{"path":"src/Acme/Pairer.cs","line":5},"head":{"path":"src/Acme/Pairer.cs","line":5},"conditions":null}
```
