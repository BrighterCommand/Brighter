# interface-member-added

`void Spin(int times);` and `void Stop() { }` are added to the unmarked public interface `Acme.IWidget`. The first has no body; the second has a default body.

Expected candidates: exactly one, for the member with no body.

```json
{"kind":"member-added-abstract","type":"Acme.IWidget","member":"method Spin(int)","before":null,"after":"void Spin(int times);","base":null,"head":{"path":"src/Acme/IWidget.cs","line":7}}
```
