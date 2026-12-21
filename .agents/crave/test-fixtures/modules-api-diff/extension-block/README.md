# extension-block

The unmarked public static class `Acme.StringExtensions` holds an `extension(string text)` block with two public members, `Words()` and `Letters()`. The head removes `Words()`.

A member of an extension block belongs to the enclosing type. Its key starts with `extension`, then the receiver's compact type in parentheses, without the receiver's name, then one space and the member's own key. The text is the member's own declaration. C# 14 syntax parses without a diagnostic, so no warning is written.

Expected candidates: exactly one, a `member-removed` for `extension(string) method Words()`, and no warning.

```json
{"kind":"member-removed","type":"Acme.StringExtensions","member":"extension(string) method Words()","before":"public int Words()","after":null,"base":{"path":"src/Acme/StringExtensions.cs","line":7},"head":null,"conditions":null}
```
