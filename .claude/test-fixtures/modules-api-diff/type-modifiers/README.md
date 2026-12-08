# type-modifiers

`sealed` is added to the unmarked public class `Acme.Sealer`, `static` to `Acme.Stater`, and `Acme.Shaper` changes from `class` to `struct`. The partial class `Acme.Parted` says `sealed` in its unchanged file `Parted.Core.cs`, and the change adds a redundant `sealed` to its other file `Parted.cs`.

Expected candidates: exactly three, sorted by type, each with a null member and the type's tracked modifiers and kind as its text. None for `Acme.Parted`, because the unchanged partial file is read whole on both sides.

```json
{"kind":"type-modifiers-changed","type":"Acme.Sealer","member":null,"before":"class Sealer","after":"sealed class Sealer","base":{"path":"src/Acme/Sealer.cs","line":3},"head":{"path":"src/Acme/Sealer.cs","line":3},"conditions":null}
{"kind":"type-modifiers-changed","type":"Acme.Shaper","member":null,"before":"class Shaper","after":"struct Shaper","base":{"path":"src/Acme/Shaper.cs","line":3},"head":{"path":"src/Acme/Shaper.cs","line":3},"conditions":null}
{"kind":"type-modifiers-changed","type":"Acme.Stater","member":null,"before":"class Stater","after":"static class Stater","base":{"path":"src/Acme/Stater.cs","line":3},"head":{"path":"src/Acme/Stater.cs","line":3},"conditions":null}
```
