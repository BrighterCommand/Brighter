# moves

`Acme.Moved` moves to another file in its module (`src/Acme/Inner/Moved.cs`). `Acme.Shifted` moves to another module's directory (`src/Other/Shifted.cs`). The member `Second` of the partial class `Acme.Parted` moves from `Parted.cs` to `Parted.Extra.cs`. A file under `tests/` and a Markdown file under `docs/` change as well.

Expected files, with no `--head`: the six `src/` paths that the change touches, and neither the `tests/` file nor the `.md` file.

Expected candidates: exactly one, a `type-module-changed` for `Acme.Shifted`.
