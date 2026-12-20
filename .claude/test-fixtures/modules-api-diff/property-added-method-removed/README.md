# property-added-method-removed

The unmarked public class `Acme.Meter` loses its public method `Reset()` and gains the public property `Size`. The added key carries no parameter list, so it has no `(` or `[`, and it is not abstract.

Expected candidates: exactly one, a `member-removed` for `Reset()`. The added property gives none.

```json
{"kind":"member-removed","type":"Acme.Meter","member":"method Reset()","before":"public void Reset()","after":null,"base":{"path":"src/Acme/Meter.cs","line":5},"head":null,"conditions":null}
```
