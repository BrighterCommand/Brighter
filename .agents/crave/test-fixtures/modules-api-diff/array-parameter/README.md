# array-parameter

The unmarked public class `Acme.Filler` declares two overloads, `Fill(string items)` and `Fill(string[] items)`, and the head removes the array overload.

A parameter's type keeps its array rank in the key, so the two overloads key as `method Fill(string)` and `method Fill(string[])` and do not collide. Only the array overload is removed.

Expected candidates: exactly one, a `member-removed` for `method Fill(string[])`.

```json
{"kind":"member-removed","type":"Acme.Filler","member":"method Fill(string[])","before":"public void Fill(string[] items)","after":null,"base":{"path":"src/Acme/Filler.cs","line":6},"head":null,"conditions":null}
```
