# static-constructor

The unmarked public class `Acme.Widget` declares `static Widget()` before `public Widget()`, and the head removes `public Widget()`. The unmarked public interface `Acme.IWidget` declares `static IWidget()`, and the head removes it.

A static constructor has a key of its own, `ctor .cctor()`, so it cannot share the key `ctor .ctor()` with the public constructor, and the removal of the public constructor is seen. A static constructor is never public API, in a class or in an interface, so removing `static IWidget()` gives no candidate.

Expected candidates: exactly one, a `member-removed` for `ctor .ctor()` of `Acme.Widget`.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"ctor .ctor()","before":"public Widget()","after":null,"base":{"path":"src/Acme/Widget.cs","line":6},"head":null,"conditions":null}
```
