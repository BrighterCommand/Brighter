# parse-diagnostics

The head's `Acme.Widget` holds a syntax error in the body of `Keep()`: the statement `var x = 1` has no `;`. The head also removes the public method `Gone()`.

An error-severity diagnostic of a parse is not a fault. The script exits `0`, writes one warning line that names the path and the line of the error, with Roslyn's diagnostic id and its message in the invariant culture, and reads candidates from the recovered tree. `Gone()` is removed, and `Keep()`, whose text does not include its body, is unchanged.

Expected candidates: exactly one, a `member-removed` for `method Gone()`, and one warning.

```json
{"kind":"member-removed","type":"Acme.Widget","member":"method Gone()","before":"public void Gone()","after":null,"base":{"path":"src/Acme/Widget.cs","line":10},"head":null,"conditions":null}
```

```warnings
src/Acme/Widget.cs:7: CS1002: ; expected
```
