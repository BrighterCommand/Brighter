---
allowed-tools: Read
description: Retired — the fix is now part of /bugfix:test
argument-hint: (no arguments)
---

## Your Task

`/bugfix:fix` is retired. `/bugfix:test` now writes the regression test, takes it through the
approval gate and makes it pass, so approving the test approves the fix.

Tell the user to run `/bugfix:test`. If the active bug's `bugfix.md` already has Status `Tested`,
it resumes from GREEN with the approved test. Do nothing else.
