# abstract-primary-constructor

The unmarked public class `Acme.Account(int id)` gains `abstract` at head.

A primary constructor has no modifier list. Its modifiers are `public`, or `protected` in an abstract type, as C# gives it, so making the type abstract also changes the constructor's modifiers. The constructor's text is its parameter list alone, `(int id)`, on both sides, because the change is in the modifiers alone.

Expected candidates: exactly two on `Acme.Account`: a `type-modifiers-changed`, and a `member-modifiers-changed` for `ctor .ctor(int)`, at the line of the `(`.

```json
{"kind":"type-modifiers-changed","type":"Acme.Account","member":null,"before":"class Account","after":"abstract class Account","base":{"path":"src/Acme/Account.cs","line":3},"head":{"path":"src/Acme/Account.cs","line":3},"conditions":null}
{"kind":"member-modifiers-changed","type":"Acme.Account","member":"ctor .ctor(int)","before":"(int id)","after":"(int id)","base":{"path":"src/Acme/Account.cs","line":3},"head":{"path":"src/Acme/Account.cs","line":3},"conditions":null}
```
