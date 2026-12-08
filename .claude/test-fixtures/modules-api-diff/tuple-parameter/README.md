# tuple-parameter

The unmarked public class `Acme.Grid` loses two public methods whose parameter types hold a tuple: `Place` takes the tuple `(int a, int b)` and `Plot` takes `List<(int x, int y)>`. A tuple's element names are not part of its type, so a member key writes the tuple as its element types alone, with no spaces. The text follows ADR 0096's spacing rule, which puts no space after a `)`, so `Place`'s reads `(int a, int b)at`.

Expected candidates: exactly two `member-removed`.

```json
{"kind":"member-removed","type":"Acme.Grid","member":"method Place((int,int))","before":"public void Place((int a, int b) at)","after":null,"base":{"path":"src/Acme/Grid.cs","line":5},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Grid","member":"method Plot(List<(int,int)>)","before":"public void Plot(List<(int x, int y)> points)","after":null,"base":{"path":"src/Acme/Grid.cs","line":7},"head":null,"conditions":null}
```
