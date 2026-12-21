# operator-greater-than

The unmarked public class `Acme.Money` declares the operators `<`, `>`, `<<`, `>>` and `>>>`, each with a non-generic return type. The head removes `>>>`. A `>` just before an operator's parameter list ends the operator's symbol, not a generic argument list, so the scan reads every member and exits 0.

Expected candidates: exactly one `member-removed`, keyed with the full symbol.

```json
{"kind":"member-removed","type":"Acme.Money","member":"operator >>>(Money,int)","before":"public static Money operator >>>(Money a, int b)","after":null,"base":{"path":"src/Acme/Money.cs","line":13},"head":null,"conditions":null}
```
