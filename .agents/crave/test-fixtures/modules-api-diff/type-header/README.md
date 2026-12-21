# type-header

The constraint of the unmarked public generic class `Acme.Box<T>` changes from `where T : class` to `where T : class, new()`, and the parameter type of the public delegate `Acme.Handler` changes from `int` to `string`. `Acme.Pair<T>` keeps its base list and constraint, and the delegate `Acme.Steady` is unchanged.

Expected candidates: exactly two, sorted by type, each with a null member. The before and after texts are the type-parameter list and constraints, or the delegate's signature.

```json
{"kind":"type-header-changed","type":"Acme.Box`1","member":null,"before":"<T> where T : class","after":"<T> where T : class, new()","base":{"path":"src/Acme/Box.cs","line":3},"head":{"path":"src/Acme/Box.cs","line":3},"conditions":null}
{"kind":"type-header-changed","type":"Acme.Handler","member":null,"before":"void Handler(int count)","after":"void Handler(string count)","base":{"path":"src/Acme/Handler.cs","line":3},"head":{"path":"src/Acme/Handler.cs","line":3},"conditions":null}
```
