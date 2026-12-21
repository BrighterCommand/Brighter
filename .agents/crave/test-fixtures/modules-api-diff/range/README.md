# range

`void Spin(int times);` is removed from the unmarked public interface `Acme.IWidget` by the head commit. The working tree then restores it, so it matches the base.

Expected files, with `--head`: `src/Acme/IWidget.cs` with `modified`. With no `--head`: none.

Expected candidates, with `--head`: exactly one.

```json
{"kind":"member-removed","type":"Acme.IWidget","member":"method Spin(int)","before":"void Spin(int times)","after":null,"base":{"path":"src/Acme/IWidget.cs","line":12},"head":null,"conditions":null}
```

With no `--head`: none.
