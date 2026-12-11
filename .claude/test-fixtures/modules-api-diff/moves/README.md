# moves

`Acme.Moved` moves to another file in its module (`src/Acme/Inner/Moved.cs`). `Acme.Shifted` moves to another module's directory (`src/Other/Shifted.cs`). The member `Second` of the partial class `Acme.Parted` moves from `Parted.cs` to `Parted.Extra.cs`. A file under `tests/` and a Markdown file under `docs/` change as well.

Expected files, with no `--head`: the six `src/` paths that the change touches, and neither the `tests/` file nor the `.md` file.

Expected candidates: exactly one, a `type-module-changed` for `Acme.Shifted`. Its null member and its `before` and `after` hold the type's `src/{module}/` directories at each side, sorted and joined by commas; its locations are those of the first declaration at each side. The move within `Acme` and the member moved between the partial files give nothing.

```json
{"kind":"type-module-changed","type":"Acme.Shifted","member":null,"before":"Acme","after":"Other","base":{"path":"src/Acme/Shifted.cs","line":3},"head":{"path":"src/Other/Shifted.cs","line":3},"conditions":null}
```
