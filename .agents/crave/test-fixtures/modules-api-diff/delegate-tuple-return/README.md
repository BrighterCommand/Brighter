# delegate-tuple-return

The parameter type of two public delegates changes from `int` to `string`. `Acme.Probe` returns `Task<(int, int)>`, a tuple inside a generic argument list. `Acme.Pairer` returns the tuple `(int, int)`, whose `(` is the signature's first token. Neither `(` is the parameter list, so each delegate is named from the token before its real parameter list.

Expected candidates: exactly two, sorted by type, each with a null member. The texts are the delegates' signatures under ADR 0096's spacing rule, which puts no space before or after a `(` or `)`.

```json
{"kind":"type-header-changed","type":"Acme.Pairer","member":null,"before":"(int, int) Pairer(int x)","after":"(int, int) Pairer(string x)","base":{"path":"src/Acme/Pairer.cs","line":3},"head":{"path":"src/Acme/Pairer.cs","line":3},"conditions":null}
{"kind":"type-header-changed","type":"Acme.Probe","member":null,"before":"Task<(int, int)> Probe(int x)","after":"Task<(int, int)> Probe(string x)","base":{"path":"src/Acme/Probe.cs","line":3},"head":{"path":"src/Acme/Probe.cs","line":3},"conditions":null}
```
