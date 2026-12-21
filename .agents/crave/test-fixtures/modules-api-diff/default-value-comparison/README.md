# default-value-comparison

The unmarked public class `Acme.Valve` loses two public methods whose first parameter's default value is a comparison: `Open`'s is `1 < 2` and `Shut`'s is `2 > 1`. A `<` or `>` in a default value is not a generic argument list, so the parameter types still split at the comma after it. The text follows ADR 0096's spacing rule, which puts a space before a word-like token after a `>`, so `Shut`'s reads `on=2> 1`.

Expected candidates: exactly two `member-removed`.

```json
{"kind":"member-removed","type":"Acme.Valve","member":"method Open(bool,int)","before":"public void Open(bool on = 1 < 2, int limit = 0)","after":null,"base":{"path":"src/Acme/Valve.cs","line":5},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Valve","member":"method Shut(bool,int)","before":"public void Shut(bool on = 2 > 1, int limit = 0)","after":null,"base":{"path":"src/Acme/Valve.cs","line":7},"head":null,"conditions":null}
```
