# stray-directive

The head's `Acme.Widget` holds a stray `#endif`, with no open `#if`, before the unchanged public method `N()`. The head also removes the public method `M()`.

A stray `#endif`, `#else` or `#elif` is a Roslyn error diagnostic, so it gives one warning line naming the path and the line of the directive. The script exits `0`, and the members after the directive are still read from the recovered tree: `N()` is unchanged and gives no candidate, and `M()` is removed.

Expected candidates: exactly one, a `member-removed` for `method M()`, and one warning.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method M()","before":"public void M()","after":null,"base":{"path":"src/Acme/Widget.cs","line":5},"head":null,"conditions":null}
```

```warnings
src/Acme/Widget.cs:5: CS1028: Unexpected preprocessor directive
```
