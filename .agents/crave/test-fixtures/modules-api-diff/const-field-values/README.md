# const-field-values

The unmarked public class `Acme.Settings` changes four fields. The `const int` `Max` changes its value from `5` to `6`, the plain field `Plain` gains an initialiser `= 1`, the `const string` `Name` changes its value from `"a"` to `"b"`, and the `static readonly` field `Ro` changes its value from `1` to `2`.

A field's text holds its value only when the field is `const`, and string and character contents are blanked to `"…"`. Only `Max` therefore changes its signature. The initialiser of `Plain` and of `Ro` is not part of their text, and `Name`'s two values read the same.

Expected candidates: exactly one, a `member-signature-changed` for `field Max`.

```json
{"kind":"member-signature-changed","type":"Acme.Settings","member":"field Max","before":"public const int Max = 5","after":"public const int Max = 6","base":{"path":"src/Acme/Settings.cs","line":5},"head":{"path":"src/Acme/Settings.cs","line":5},"conditions":null}
```
