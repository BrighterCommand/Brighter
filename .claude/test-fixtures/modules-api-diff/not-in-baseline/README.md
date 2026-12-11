# not-in-baseline

The public type `Acme.Gadget` loses its public method `Whirr`, but the baseline does not hold `Acme.Gadget`, so the removal is not a candidate. `Acme.Sprocket` is in the baseline and does not change. The public type `Acme.Doohickey`, which the baseline also lacks, changes only by gaining `sealed`; its member texts are unchanged, and it is listed all the same. The identities of the types the baseline lacks are listed in `not_in_baseline`, whether they changed or not.

Expected candidates: none. Expected `not_in_baseline`: `Acme.Doohickey`, `Acme.Gadget`.

```json
```

```identities
"Acme.Doohickey"
"Acme.Gadget"
```
