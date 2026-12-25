# tuple-in-generic

The unmarked public class `Acme.Pairing` loses four public members whose types have a tuple inside a generic argument list: the method `Pair`, the property `Items` and the fields `Seen` and `Lookup`. `Lookup`'s tuple is a later generic argument. The unmarked public interface `Acme.IPairing` gains the property `Items` beside `Points`, which has the same tuple type. A `(` inside `<…>` is not the parameter list, so each member keys by its own kind and name, and the two interface properties keep distinct keys.

Expected candidates: exactly five.

```json
{"kind":"member-added-abstract","type":"Acme.IPairing","member":"property Items","before":null,"after":"List<(int, int)> Items { get; }","base":null,"head":{"path":"src/Acme/IPairing.cs","line":7},"conditions":null}
{"kind":"member-removed","type":"Acme.Pairing","member":"field Lookup","before":"public Dictionary<string, (int, int)> Lookup","after":null,"base":{"path":"src/Acme/Pairing.cs","line":11},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Pairing","member":"field Seen","before":"public HashSet<(int, int)> Seen","after":null,"base":{"path":"src/Acme/Pairing.cs","line":9},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Pairing","member":"method Pair(int)","before":"public Task<(int a, int b)> Pair(int x)","after":null,"base":{"path":"src/Acme/Pairing.cs","line":5},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Pairing","member":"property Items","before":"public List<(int, int)> Items { get; }","after":null,"base":{"path":"src/Acme/Pairing.cs","line":7},"head":null,"conditions":null}
```
