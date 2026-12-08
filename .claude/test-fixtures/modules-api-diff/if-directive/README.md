# if-directive

The public method `Turn` of the unmarked public type `Acme.Sprocket` is declared differently in the two branches of an `#if` group: `Turn(int speed)` in the first and `Turn(long speed)` in the second. Each branch closes the class, so the brace structure after the group is the first branch's. The second branch changes to `Turn(long speed, bool fast)`.

Every branch is read, so the base holds the keys `method Turn(int)` and `method Turn(long)`, and the head holds `method Turn(int)` and `method Turn(long,bool)`. One key is removed and one is added, of the same kind and name, so they are paired.

Expected candidates: exactly one `member-signature-changed` for `method Turn(long)`, reported at the second branch's declaration (line 11 on both sides). The `before` and `after` texts show the normalised declaration in the form the script writes.

```json
{"kind":"member-signature-changed","type":"Acme.Sprocket","member":"method Turn(long)","before":"public void Turn(long speed)","after":"public void Turn(long speed, bool fast)","base":{"path":"src/Acme/Sprocket.cs","line":11},"head":{"path":"src/Acme/Sprocket.cs","line":11},"conditions":null}
```
