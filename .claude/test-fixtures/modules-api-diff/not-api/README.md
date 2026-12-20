# not-api

Four changes, none of them public API of an unmarked public type. The public type `Acme.Cog`, which the baseline marks, loses its public method `Spin`. The internal type `Acme.Washer` loses its public method `Flatten`. The public unmarked type `Acme.Sprocket` changes its private method `Oil`, and changes its explicit interface implementation `IGear.Mesh` to take a parameter; an explicit implementation is named with a qualifier and is never public API.

Expected candidates: none.

```json
```
