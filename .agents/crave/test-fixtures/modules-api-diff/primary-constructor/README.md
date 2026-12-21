# primary-constructor

The unmarked public class `Acme.Account` changes its primary constructor from `(int id, string owner)` to `(int id)`, and the unmarked public struct `Acme.Point` loses its primary constructor `(int x, int y)`. A primary-constructor parameter list is the member `ctor .ctor(…)`, and its text is the parameter list alone; the type's header is not part of it. `Account`'s two constructors are the only `ctor .ctor` in base and head, so they pair.

Expected candidates: exactly two, sorted by type.

```json
{"kind":"member-signature-changed","type":"Acme.Account","member":"ctor .ctor(int,string)","before":"(int id, string owner)","after":"(int id)","base":{"path":"src/Acme/Account.cs","line":3},"head":{"path":"src/Acme/Account.cs","line":3},"conditions":null}
{"kind":"member-removed","type":"Acme.Point","member":"ctor .ctor(int,int)","before":"(int x, int y)","after":null,"base":{"path":"src/Acme/Point.cs","line":3},"head":null,"conditions":null}
```
