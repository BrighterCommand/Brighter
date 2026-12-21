# base-list

The public class `Acme.Holder` drops `IDisposable` from its base list, and the public interface `Acme.IWidget` gains `IDisposable` in its base list.

Expected candidates: exactly two, sorted by type, each with a null member. The removed entry is the candidate's before text and its after is null; the added entry is the candidate's after text and its before is null.

```json
{"kind":"type-base-removed","type":"Acme.Holder","member":null,"before":"IDisposable","after":null,"base":{"path":"src/Acme/Holder.cs","line":3},"head":{"path":"src/Acme/Holder.cs","line":3},"conditions":null}
{"kind":"interface-base-added","type":"Acme.IWidget","member":null,"before":null,"after":"IDisposable","base":{"path":"src/Acme/IWidget.cs","line":3},"head":{"path":"src/Acme/IWidget.cs","line":3},"conditions":null}
```
