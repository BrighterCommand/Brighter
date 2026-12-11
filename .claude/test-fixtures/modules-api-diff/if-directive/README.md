# if-directive

The public method `Turn` of the unmarked public type `Acme.Sprocket` is declared differently in the two branches of an `#if` group: `Turn(int speed)` under `NET8_0_OR_GREATER` and `Turn(long speed)` otherwise. Each branch closes the class, so the brace structure after the group is the first branch's. The `#else` branch changes to `Turn(long speed, bool fast)`.

The file names one symbol, `NET8_0_OR_GREATER`, so the type is compared under two symbol sets, the empty set and the set that holds the symbol. Under the set that holds it, both sides read `Turn(int speed)`, so there is no candidate. Under the empty set, the base holds `method Turn(long)` and the head holds `method Turn(long,bool)`. One key is removed and one is added, of the same kind and name, so they are paired.

Expected candidates: exactly one `member-signature-changed` for `method Turn(long)`, reported at the `#else` branch's declaration (line 11 on both sides). The `before` and `after` texts show the normalised declaration in the form the script writes. The candidate holds only under the empty symbol set, so its `conditions` name the symbol as undefined: `["!NET8_0_OR_GREATER"]`.

```json
{"kind":"member-signature-changed","type":"Acme.Sprocket","member":"method Turn(long)","before":"public void Turn(long speed)","after":"public void Turn(long speed, bool fast)","base":{"path":"src/Acme/Sprocket.cs","line":11},"head":{"path":"src/Acme/Sprocket.cs","line":11},"conditions":["!NET8_0_OR_GREATER"]}
```
