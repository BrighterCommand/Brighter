# enum-members

The unmarked public enum `Acme.Colour` changes four ways. Every enum member is public API, and a member's text runs to its separating comma or the closing brace, including any `= value`:

- `Red = 1` is removed.
- `Green`'s value changes from `2` to `3`.
- `[Obsolete("x", true)]` is added to `Cyan`, whose value stays `8`.
- `Magenta = 16` is added.

The base's last member has a trailing comma and the head's does not. The unmarked public class `Acme.Palette`, declared after the enum in the same file, loses its public property `Size`.

Expected candidates: exactly four, sorted by type, then member. Each enum member is keyed `enum-member {Name}`. `Magenta` is an added non-abstract member, so it gives no candidate. `Blue` is unchanged. The trailing comma adds no member. `Palette`'s `member-removed` shows that the scan carries on past an enum whose members have values.

```json
{"kind":"member-obsolete-error","type":"Acme.Colour","member":"enum-member Cyan","before":null,"after":"Cyan = 8","base":{"path":"src/Acme/Colour.cs","line":10},"head":{"path":"src/Acme/Colour.cs","line":10},"conditions":null}
{"kind":"member-signature-changed","type":"Acme.Colour","member":"enum-member Green","before":"Green = 2","after":"Green = 3","base":{"path":"src/Acme/Colour.cs","line":8},"head":{"path":"src/Acme/Colour.cs","line":7},"conditions":null}
{"kind":"member-removed","type":"Acme.Colour","member":"enum-member Red","before":"Red = 1","after":null,"base":{"path":"src/Acme/Colour.cs","line":7},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Palette","member":"property Size","before":"public int Size { get; }","after":null,"base":{"path":"src/Acme/Colour.cs","line":15},"head":null,"conditions":null}
```
