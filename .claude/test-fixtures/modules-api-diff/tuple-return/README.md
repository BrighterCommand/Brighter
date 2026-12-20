# tuple-return

The unmarked public class `Acme.Pairing` loses its public method `Pair`, whose return type is the tuple `(int a, int b)`. The header starts with the tuple's `(`, which is not the parameter list, so the scan reads the member and exits 0. The text follows ADR 0096's spacing rule, which puts no space before or after a `(` or `)`.

Expected candidates: exactly one `member-removed`.

```json
{"kind":"member-removed","type":"Acme.Pairing","member":"method Pair(int)","before":"public (int a, int b) Pair(int x)","after":null,"base":{"path":"src/Acme/Pairing.cs","line":5},"head":null,"conditions":null}
```
