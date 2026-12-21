# property-field-event-removed

The unmarked public class `Acme.Meter` loses its public property `Size`, its public field `Count` and its public event `Changed`. Their keys carry no parameter list, so each has no `(` or `[`. `Read()` is unchanged.

Expected candidates: exactly three `member-removed`, one per removed key, in member order.

```json
{"kind":"member-removed","type":"Acme.Meter","member":"event Changed","before":"public event System.EventHandler Changed","after":null,"base":{"path":"src/Acme/Meter.cs","line":11},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Meter","member":"field Count","before":"public int Count","after":null,"base":{"path":"src/Acme/Meter.cs","line":9},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Meter","member":"property Size","before":"public int Size { get; }","after":null,"base":{"path":"src/Acme/Meter.cs","line":7},"head":null,"conditions":null}
```
