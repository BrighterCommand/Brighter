# multiline-signature

The second line of the three-line public method signature of `Acme.Sprocket.Turn` changes a parameter type from `int` to `long`. The third line declares a generic parameter, `IDictionary<string, int> labels`, on both sides.

Expected candidates: exactly one, reported at the signature's first line (line 5 on both sides). The `before` and `after` texts below show the normalised declaration in the form the script writes (one space before a word-like token that follows a word-like token or a `>`, `]` or `?`, and one after each comma); the kind, type, member key and lines are what the case pins.

```json
{"kind":"member-signature-changed","type":"Acme.Sprocket","member":"method Turn(int,IDictionary<string,int>)","before":"public void Turn(int degrees, IDictionary<string, int> labels)","after":"public void Turn(long degrees, IDictionary<string, int> labels)","base":{"path":"src/Acme/Sprocket.cs","line":5},"head":{"path":"src/Acme/Sprocket.cs","line":5},"conditions":null}
```
