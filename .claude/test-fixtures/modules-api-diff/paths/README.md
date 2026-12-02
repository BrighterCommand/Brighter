# paths

`Alpha.IAlpha` and `Beta.IBeta` are unmarked public interfaces in two directories under `src/`. The working tree removes `void Spin(int times);` from each.

Expected files, with `--path src/Alpha`: `src/Alpha/IAlpha.cs` with `modified`, and nothing from `src/Beta`. `scope.paths` is `["src/Alpha"]`.

Expected candidates, with `--path src/Alpha`: exactly one, a `member-removed` for `Spin` on `Alpha.IAlpha`.
