# if-directive-unchanged-branches

The public method `DisposeAsync()` of the unmarked public class `Acme.Widget` is declared as `public ValueTask DisposeAsync()` under `#if NETSTANDARD2_0` and as `public async ValueTask DisposeAsync()` under `#else`. Neither declaration changes. Only a comment elsewhere in the file changes, so the file is changed and is read on both sides.

The type is compared once per symbol set. Under each set, each side declares one `DisposeAsync()`, and the two are equal, so the branches that differ from each other never meet. The branches are not compared with each other, and no candidate is reported.

Expected candidates: none.

```json
```
