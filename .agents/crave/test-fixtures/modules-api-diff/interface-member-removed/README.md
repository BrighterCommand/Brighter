# interface-member-removed

`void Spin(int times);`, declared with no access modifier, is removed from the unmarked public interface `Acme.IWidget`.

Expected candidates: exactly one.

```json
{"kind":"member-removed","type":"Acme.IWidget","member":"method Spin(int)","before":"void Spin(int times)","after":null,"base":{"path":"src/Acme/IWidget.cs","line":12},"head":null,"conditions":null}
```
