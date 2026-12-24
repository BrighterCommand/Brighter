# event-declarators

The unmarked public class `Acme.Notifier` declares the field-like events `A` and `B` in one declaration, `public event Action A, B;`, and the field-like event `E`. At head the first declaration keeps only `B`, and `E` is rewritten with `add` and `remove` accessors.

Each declarator of a field-like event is a member of its own, so `event A` is removed and `event B` is unchanged. An accessor event is one member, `event E`, and its text is its modifiers, `event`, type and name with the accessor list removed, so it reads the same as the field-like form. `event E` therefore gives no candidate.

Expected candidates: exactly one, a `member-removed` for `event A` at line 7.

```json
{"kind":"member-removed","type":"Acme.Notifier","member":"event A","before":"public event Action A","after":null,"base":{"path":"src/Acme/Notifier.cs","line":7},"head":null,"conditions":null}
```
