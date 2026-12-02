# multiline-signature

The second line of the three-line public method signature of `Acme.Sprocket.Turn` changes a parameter type from `int` to `long`.

Expected candidates: exactly one, reported at the signature's first line (line 5 on both sides). The `before` and `after` texts below show the normalised declaration in the form the script writes (tokens joined by a space only between two word-like tokens); the kind, type, member key and lines are what the case pins.

```json
{"kind":"member-signature-changed","type":"Acme.Sprocket","member":"method Turn(int,string)","before":"public void Turn(int degrees,string label)","after":"public void Turn(long degrees,string label)","base":{"path":"src/Acme/Sprocket.cs","line":5},"head":{"path":"src/Acme/Sprocket.cs","line":5}}
```
