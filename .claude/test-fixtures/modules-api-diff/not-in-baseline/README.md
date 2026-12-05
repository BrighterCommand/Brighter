# not-in-baseline

The public type `Acme.Gadget` loses its public method `Whirr`, but the baseline does not hold `Acme.Gadget`, so the removal is not a candidate. `Acme.Sprocket` is in the baseline and does not change. The identity of the type the baseline lacks is listed in `not_in_baseline`.

Expected candidates: none. Expected `not_in_baseline`: `Acme.Gadget`.

```json
```

```identities
"Acme.Gadget"
```
