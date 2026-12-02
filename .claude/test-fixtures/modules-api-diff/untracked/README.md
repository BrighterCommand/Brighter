# untracked

`Acme.Widget` is a partial abstract class. A new file, `src/Acme/Widget.Extra.cs`, adds the abstract member `Reset` to it. The file is left untracked in the working tree.

Expected files, with no `--head`: `src/Acme/Widget.Extra.cs` with `added`.

Expected candidates: exactly one, a `member-added-abstract` for `Reset` on `Acme.Widget`.
