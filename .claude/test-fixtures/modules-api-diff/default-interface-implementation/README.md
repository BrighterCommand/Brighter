# default-interface-implementation

The method `M()` of the unmarked public interface `Acme.IGauge` gains a default implementation, `int M() => 5;`. The body is not part of a member's text, so `int M();` and `int M() => 5;` both read `int M()`, and the member does not change.

Expected candidates: none.

```json
```
