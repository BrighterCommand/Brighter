# field-declarators

The unmarked public class `Acme.Registry` declares two fields in each of two declarations: `public const int A = 1, B = 2;` and `public int C, D;`. At head the first declaration keeps only `A` and the second keeps only `D`.

Each declarator of a field declaration is a member of its own, with its own key, and every declarator takes the line of its declaration. `field B` and `field C` are therefore removed, and `field A` and `field D` are unchanged. A `const` field's text holds its value, so `B` reads `public const int B = 2`. The text of `C` reads `public int C`.

Expected candidates: exactly two, both `member-removed`, sorted by member: `field B` at line 5 and `field C` at line 6.

```json
{"kind":"member-removed","type":"Acme.Registry","member":"field B","before":"public const int B = 2","after":null,"base":{"path":"src/Acme/Registry.cs","line":5},"head":null,"conditions":null}
{"kind":"member-removed","type":"Acme.Registry","member":"field C","before":"public int C","after":null,"base":{"path":"src/Acme/Registry.cs","line":6},"head":null,"conditions":null}
```
