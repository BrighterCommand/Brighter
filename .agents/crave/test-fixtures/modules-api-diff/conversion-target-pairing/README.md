# conversion-target-pairing

The unmarked public class `Acme.Money` replaces two conversion operators with conversions to other targets: `implicit operator (int, int)` becomes `implicit operator (string, string)`, and `explicit operator int[]` becomes `explicit operator int`. A conversion's target is its name, and a target may hold a `(` or `[`, so pairing reads the name up to the conversion's parameter list. Each old conversion has no same-named conversion in head, so none pairs, and an added conversion that is not abstract gives no candidate.

Expected candidates: exactly two `member-removed`.

```json
{"kind":"member-removed","type":"Acme.Money","member":"operator explicit int[](Money)","before":"public static explicit operator int[](Money m)","after":null,"base":{"path":"src/Acme/Money.cs","line":7},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Money","member":"operator implicit (int,int)(Money)","before":"public static implicit operator (int, int)(Money m)","after":null,"base":{"path":"src/Acme/Money.cs","line":5},"head":null,"conditions":null}
```
