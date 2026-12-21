# operator-keys

The unmarked public class `Acme.Money` declares operators whose old keys collided: `==` and `!=`; unary `-` and `--`; `+` and `checked +`; the conversions `implicit operator Cents`, `explicit operator Euros` and `explicit operator checked Euros`, beside the methods `Cents(Money)` and `Euros(Money)`; and the compound assignment operators `+=` and `-=`. It also declares `operator true` and `operator false`. The head removes `operator --` and the method `Cents(Money)`. Everything else is unchanged.

An operator's key is `operator`, its symbol joined compactly, and its parameter types: `operator --(Money)`. A `checked` form is keyed `operator checked +(Money,Money)`. A conversion is keyed `operator implicit Cents(Money)` or `operator explicit checked Euros(Money)`. No two members share a key, so the unchanged ones give no candidate.

Expected candidates: exactly two `member-removed`, sorted by member.

```json
{"kind":"member-removed","type":"Acme.Money","member":"method Cents(Money)","before":"public Cents Cents(Money m)","after":null,"base":{"path":"src/Acme/Money.cs","line":27},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Money","member":"operator --(Money)","before":"public static Money operator --(Money a)","after":null,"base":{"path":"src/Acme/Money.cs","line":11},"head":null,"conditions":null}
```
