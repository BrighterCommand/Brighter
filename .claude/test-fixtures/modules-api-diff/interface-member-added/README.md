# interface-member-added

`void Spin(int times);`, `void Stop() { }`, `int Count { get; }` and `string Label { get => Name; }` are added to the unmarked public interface `Acme.IWidget`. `Spin` has no body and `Count`'s only accessor has none; `Stop` has a default body and `Label`'s accessor has one.

Expected candidates: exactly two, for `Spin` and `Count`. A property's text ends with its accessor list, bodies left out.

```json
{"kind":"member-added-abstract","type":"Acme.IWidget","member":"method Spin(int)","before":null,"after":"void Spin(int times)","base":null,"head":{"path":"src/Acme/IWidget.cs","line":7},"conditions":null}
{"kind":"member-added-abstract","type":"Acme.IWidget","member":"property Count","before":null,"after":"int Count { get; }","base":null,"head":{"path":"src/Acme/IWidget.cs","line":11},"conditions":null}
```
