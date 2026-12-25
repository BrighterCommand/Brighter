---
allowed-tools: Bash(dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out :*), Bash(mkdir -p .work/modules), Bash(test:*), Read, Write, Grep, Glob
description: Survey the repository's modules and list refactoring candidates from the measurement script's record
---

# Modules Survey

<!-- routing-text:modules-measure-run:begin -->
1. When `{out}` lies under `.work/modules/`, prepare the working directory before the script runs:
   1. `mkdir -p .work/modules`
   2. If `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.
2. Run `dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out {out}` from the repository root.
3. Map the outcome:
   - Exit `0`: read the record with Grep, one entry per line.
   - Exit `3`: print `No src modules found: ./src/*/*.csproj matched nothing.` and stop.
   - Any other exit, or a record that does not parse: print the following and stop, with `{command}` the command's name and `{outcome}` as below:

`{command} could not run the measurement script (.agents/crave/scripts/refactor/modules_measure.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script or the .NET SDK.`

4. `{outcome}` is `usage error` for `2`, `internal fault` for `70`, `record does not parse` for an unreadable record, and `exited {n}` otherwise, including `127` for a missing `dotnet`.
5. Every `{out}` is a literal relative path, so the command text matches the allow-list entry with no variable to expand.
<!-- routing-text:modules-measure-run:end -->

# Procedure

`{command}` is `/refactor:modules-survey`. Survey takes no argument, is not on the route and runs no resolver. It creates or modifies no tracked file and removes nothing on any path, so `git status --porcelain` is identical before and after.

1. Apply the measurement run above, with `{out}` `.work/modules/survey-record.json`. When it stops, with the no-modules message or the measurement tooling-fault message, survey stops with it.
2. Present the record without a sub-agent. The main agent reads the record and reports it; it counts nothing, because the measurement script counts and the record's `candidates` are the script's, not the agent's judgement. The report has these parts, in this order:
   1. **Shape.** A table with one row per entry of `modules[]` and the columns name, Ce, Ca, Ca_tests, I, public, internal, % public and lines, taken from `name`, `ce`, `ca`, `ca_tests`, `i`, `public`, `internal`, `percent_public` and `lines`. Sort the rows by `ca` descending, then by `name` ordinally. Print a `null` `i` or `percent_public` as it is recorded, never as a computed value.
   2. **Totals.** The module count, the test project count, the edge count and CT, from `totals.modules`, `totals.test_projects`, `totals.edges` and `totals.ct`.
   3. **Graph faults.** Each entry of `graph_faults[]`, in the record's order, naming its `kind` and what the entry holds: the `modules` of a cycle, or the `project`, `line` and `include` of any other kind. When `graph_faults` is empty, print `No graph faults.`
   4. **Candidate suggestions.** Each entry of `candidates[]`, in the record's order, which is FR-13's kind order: `hub-module`, `public-by-necessity`, `inheritance-seam`, `test-pinning`, `spurious-reference`, `duplicated-module`. Print the `id`, which a person can pass to `/refactor:modules-suggest`, and the entry's `evidence`. Do not reorder, filter, add or drop a candidate. When `candidates` is empty, say so.
   5. **The rules applied.** The thresholds and lists from `candidate_rules`: the hub-module `min_ca` and `min_percent_public`, the public-by-necessity `phrases`, the inheritance-seam `min_hooks` and the test-pinning `min_files` and `base_prefixes`. Print the values the record holds, so the report states what the run used.
   6. **Use rules U1 to U4.** Quote them from the refactor README, `.claude/commands/refactor/README.md`, in its section *The modules flow*. Quote that text as it stands there, and do not restate it from memory or add to it.
3. Write the same text to `.work/modules/survey.md` with Write. Together with `.work/modules/survey-record.json`, and `.work/.gitignore` when the measurement run wrote it, these are the only files survey writes, and all are ignored. A re-run overwrites both files. Survey runs no `rm`, `git add` or `git commit`.
