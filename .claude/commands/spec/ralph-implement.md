---
allowed-tools: Read
description: Retired — unattended implementation is now /spec:gear review-after, then /spec:implement --batch …
argument-hint: [count]
---

## Your Task

`/spec:ralph-implement` is retired ([ADR 0099](../../../docs/adr/0099-one-implementation-driver.md)).
`/spec:implement` is the one driver of `tasks.md`: the review gear, set with `/spec:gear`, decides
per task whether it runs gated or unattended, and `--batch` decides how far a run goes.

Tell the user the two commands to run instead, and do nothing else:

1. Set the gear, unless `specs/{current-spec}/.current-gear` already reads `gear: review-after`:
   `/spec:gear review-after ["section"] --because "…"`
2. Run the tasks: `/spec:implement --batch N` with the old `count` N, or `/spec:implement --batch all`
   without one.

`RALPH_STOP` still stops an unattended run.
