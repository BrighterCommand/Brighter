# narrowing

In the public class `Acme.Dial`, the public method `Turn()` becomes `internal` and the protected method `Nudge()` becomes `private protected`. The public class `Acme.Hidden` becomes `internal`.

Expected candidates: exactly three, sorted by type then member. A member that narrows to an access that is not public API is still `member-modifiers-changed`, not `member-removed`. The type candidate carries the access-qualified type text before and after, and a null member.

```json
{"kind":"member-modifiers-changed","type":"Acme.Dial","member":"method Nudge()","before":"protected void Nudge()","after":"private protected void Nudge()","base":{"path":"src/Acme/Dial.cs","line":9},"head":{"path":"src/Acme/Dial.cs","line":9},"conditions":null}
{"kind":"member-modifiers-changed","type":"Acme.Dial","member":"method Turn()","before":"public void Turn()","after":"internal void Turn()","base":{"path":"src/Acme/Dial.cs","line":5},"head":{"path":"src/Acme/Dial.cs","line":5},"conditions":null}
{"kind":"type-visibility-narrowed","type":"Acme.Hidden","member":null,"before":"public class Hidden","after":"internal class Hidden","base":{"path":"src/Acme/Hidden.cs","line":3},"head":{"path":"src/Acme/Hidden.cs","line":3},"conditions":null}
```
