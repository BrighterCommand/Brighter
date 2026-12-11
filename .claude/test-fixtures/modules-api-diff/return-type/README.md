# return-type

On the unmarked public class `Acme.Meter`, the method `Read()` changes its return type from `int` to `long`, the property `Size` changes its type from `int` to `long`, and the method `Reset()` gains `virtual`. Each member keeps its key, so these changes are found by comparing the texts of members whose keys match.

Expected candidates: exactly three, sorted by member. `Read` and `Size` are `member-signature-changed`. `Reset` differs only in its modifiers, so it is `member-modifiers-changed` alone.

```json
{"kind":"member-signature-changed","type":"Acme.Meter","member":"method Read()","before":"public int Read()","after":"public long Read()","base":{"path":"src/Acme/Meter.cs","line":5},"head":{"path":"src/Acme/Meter.cs","line":5},"conditions":null}
{"kind":"member-modifiers-changed","type":"Acme.Meter","member":"method Reset()","before":"public void Reset()","after":"public virtual void Reset()","base":{"path":"src/Acme/Meter.cs","line":9},"head":{"path":"src/Acme/Meter.cs","line":9},"conditions":null}
{"kind":"member-signature-changed","type":"Acme.Meter","member":"property Size","before":"public int Size { get; }","after":"public long Size { get; }","base":{"path":"src/Acme/Meter.cs","line":7},"head":{"path":"src/Acme/Meter.cs","line":7},"conditions":null}
```
