---
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*), Bash(dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*), Bash(mkdir -p .work/modules), Bash(git status:*), Bash(git rev-parse:*), Bash(git merge-base:*), Bash(git diff:*), Bash(git log:*), Bash(git show:*), Bash(diff:*), Bash(grep:*), Bash(test:*), Bash(shasum:*), Bash(sha256sum:*), Bash(date:*), Bash(cat:*), Bash(ls:*), Read, Write, Edit, Grep, Glob, AskUserQuestion, Skill
description: Re-measure a modules spec, compare it with its baseline and targets, flag module smells, run /refactor:smells and schedule follow-ups
argument-hint: [base-ref | base..head | path...]
---

# Modules Check

`{command}` is `/refactor:modules-check`. When the resolver cannot run or prints no parseable route report, print `{command} could not run the route resolver (.claude/commands/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` and create or modify no file.

The flow check:

<!-- routing-text:modules-flow-check:begin -->
1. Read `flow.name` from the route report. It is `feature` for a legacy spec with no `.flow`.
2. When `flow.name` is `refactor-modules`, continue to the next rung.
3. Otherwise create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec` and `{flow}` the value of `flow.name`:

`Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules spec with /refactor:modules-suggest.`
<!-- routing-text:modules-flow-check:end -->

The check ladder. `{command}` is `/refactor:modules-check`. Check is a detour from the hand-off, so it carries its own resolver step and not the route instructions: it prints an invalid slip's violations before a tampered slip's message, the reverse of the precedence that `stop.message` gives. Apply these rungs in order. The first rung that fails prints its message and stops the command, and a stop at K1 to K7 creates or modifies no file.

1. **K1.** Run `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --current`. When the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, print the resolver tooling-fault sentence at the head of this file, with `{state}` as the failure, and stop. Otherwise hold that JSON object as the route report.
2. **K2.** When `stop` is not `null` and `stop.reason` begins `current-spec-`, print `stop.message`, which recommends `/spec:switch`, and stop.
3. **K3.** When `valid` is `false`, print each `violations[].message`, in order, and stop. This comes before K4.
4. **K4.** When `tampered.value` is `true`, print `stop.message`, the tamper case, and stop.
5. **K5.** Apply the flow check above. When `flow.name` is not `refactor-modules`, print the flow-mismatch message and stop.
6. **K6.** Run `test -f "{spec}/baseline.json"`, with `{spec}` the route report's `spec`. When it fails, print `Spec {dir} has no baseline record. Run /refactor:modules-evaluate first.` and stop.
7. **K7.** Read `{spec}/evaluation.md` and find its `## Targets` section. A target row is a table row of five cells, in the form of the target row below, whose Metric is one of `Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`, `% public`, `hooks`, `test-constructions`, `edges`, `CT`, `cycles` or `InternalsVisibleTo`, whose Comparator is `=`, `<=` or `>=`, and which is not the header or delimiter row. When the file or the section is absent, or the section holds no target row, print `Spec {dir}'s evaluation lists no targets. Run /refactor:modules-evaluate first.` and stop.
8. **K8.** Otherwise hand over to the check procedure below, which begins at P1.

`{dir}` is the last path segment of the route report's `spec`. A stop at K1 to K7 writes nothing.

The check procedure. After K8, apply these steps in order. A step that stops prints its message and runs no later step. P1 to P5 read and resolve, and write nothing: a stop at any of them leaves `git status --porcelain` unchanged. `{dir}` is the last path segment of the route report's `spec`, and `{spec}` is the route report's `spec`.

1. **P1. Read the evaluation.**
   1. Read `{spec}/evaluation.md` with Read, and take from it, by Grep where a search is shorter:
      - the `## Targets` rows;
      - every card's Allowed dependencies under `## Module cards`;
      - the `## Moves` rows;
      - the `**Commit**` and `**Record**` lines of `## Baseline`;
      - the `**Verdict**` line of `## Verdict`.
   2. Run `test -f "{spec}/.evaluation-approved"`, to learn whether the verdict was bypassed at the gate. This is the input to `## Inputs`' **Verdict** field.
   3. When the verdict is not `GO` and `{spec}/requirements.md` exists, Grep the date on its `**Evaluation verdict**` line. When `requirements.md` is absent, read no date.
2. **P2. Compare the baseline's digest, then its schema version.**
   1. Compute the SHA-256 of `{spec}/baseline.json` with `shasum -a 256 "{spec}/baseline.json"`, or with `sha256sum` where `shasum` is absent.
   2. Compare it with the `**Record**` digest. When they differ, or the line is absent, print the following and stop, with `{recorded}` the digest on the `**Record**` line, or `none` when the line is absent, and `{current}` the computed digest:

`Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate before checking. Nothing was written.`

   3. Only when they match, Grep `schema_version` in `{spec}/baseline.json`. When it is not `1`, print the following, with `{file}` as `baseline.json` and `{version}` the value found, and stop:

`Spec {dir}'s {file} is a measurement record of schema version {version}, and /refactor:modules-check reads version 1. Nothing was written to check.md.`

3. **P3. Resolve the scope** to a scope base, a scope head and paths, with the table below, and map each scope path to its pathspec by the `src/` rule. Resolve each ref to a commit sha with `git merge-base` and `git rev-parse --verify`, because the API diff script takes shas and never parses a range. When git rejects the argument, print the following, with `{argument}` the argument as given and `{git's first error line}` the first line of git's error, and stop:

`Could not resolve the scope {argument}: {git's first error line}. Nothing was written.`

   | Argument | Scope base | Scope head | Paths |
   | --- | --- | --- | --- |
   | none | `git merge-base HEAD master` | the working tree | none |
   | a ref | the ref's commit | the working tree | none |
   | a range `{base}..{head}` | `{base}`'s commit | `{head}`'s commit | none |
   | one or more paths | `git merge-base HEAD master` | the working tree | the paths; the API diff script gets only the pathspecs of those that lie under `src/` |

   Tell the forms apart in this order. An argument containing `..` is a range. Otherwise a single argument that `git rev-parse --verify --quiet {arg}^{commit}` resolves, and that is not an existing path, is a ref. Otherwise the arguments are paths. When a single argument both resolves to a commit and is an existing path, ask which is meant with `AskUserQuestion` before running anything. `/refactor:smells` states no such rule, and this command does not change it.

   These are the four forms of `/refactor:smells`' scope table (`.claude/commands/refactor/smells.md`). When the scope head is the working tree, the review includes uncommitted and untracked files under `src/`. The measurement is of the working tree in every row. For a paths scope, apply the **`src/` rule** to each path, after making it relative to the repository root and removing a leading `./`:
   - `src`, `src/` and `./src` normalise to `src/`, which is the pathspec.
   - A path inside `src/`, such as `src/Paramore.Brighter/` or `./src/Paramore.Brighter/CommandProcessor.cs`, passes as given, normalised the same way.
   - A path that is an ancestor of `src/`, such as `.`, maps to the pathspec `src/`.
   - Any other path, such as `tests/` or `docs/`, is dropped from the API diff, and still goes to `/refactor:smells`.

   A scope path **lies under `src/`** when the rule gives it a pathspec. Hold those pathspecs for the API diff script's `--path` values, and hold every path, unchanged, for `/refactor:smells`, which takes the same argument. When no scope path lies under `src/`, hold that fact too: P6 then does not run, and `## Inputs` carries the MS-8 caveat.
4. **P4. Read the interim state.** Run `test -f "{spec}/tasks.md"`. When the file exists, count `{m}` with `grep -cE '^- \[[ xX!]\]' "{spec}/tasks.md"`, the top-level task lines in the form `/spec:tasks` writes, and `{n}` with `grep -cE '^- \[[ !]\]' "{spec}/tasks.md"`, the unchecked and `[!]` ones. The counts include any phase that `/refactor:smells` or an earlier check appended, because those are tasks too.
5. **P5. Record the tree state.** Run `git status --porcelain -- src tests` and hold its line count, and run `git rev-parse HEAD` and hold the sha. Both are taken before the measurement, which is why P5 comes before P6 and P7.

No step in P1 to P5 writes a file, edits a file under `src/` or `tests/`, or commits.

6. **P6. Run the API diff.** The API diff runs before the measurement, so that a failure of either script leaves the tracked tree unchanged.
   1. When P3 held that no scope path lies under `src/`, skip this step: the script does not run, `.work/modules/api-candidates.json` is not written, MS-8 has no candidates, and `## Inputs` carries the line `- **MS-8 caveat**: No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates.` Go on to P7.
   2. Prepare `.work/modules/` by the two preparation steps of the measurement run block below: `mkdir -p .work/modules`, then, if `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.
   3. From the repository root, run the following, with `{dir}` as above, `{sha}` after `--base` the scope base from P3, `--head {sha}` given only when P3's scope head is a commit (a range) and omitted when it is the working tree, and one `--path {path}` for each pathspec P3's `src/` rule gave, and none when the scope has no paths:

`dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline "specs/{dir}/baseline.json" --base {sha} [--head {sha}] [--path {path}]...`

   4. Map the outcome. Exit `0`, with or without candidates, writes `.work/modules/api-candidates.json`: verify that its `schema` is `refactor-modules-api-candidates` and its `schema_version` is `2`, hold it, and read it with Grep, one candidate at a time, at P9. Hold every line of the script's output that begins `modules-api-diff: warning `, because P9 lists each of them. Any other exit, a candidates file that does not parse, or a `schema` or `schema_version` other than those prints the following and stops, with `{outcome}` as below:

`/refactor:modules-check could not run the API diff script (.claude/commands/refactor/modules_api_diff.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script, git or the .NET SDK.`

   5. `{outcome}` is `usage error` for `2`, `internal fault` for `70`, `candidates do not parse` for an unreadable file, `candidates are not schema version 2` for any other `schema` or `schema_version`, and `exited {n}` otherwise, including `127` for a missing `dotnet`. The script writes nothing on any of these, and a stop at P6 leaves the tracked tree unchanged. `--out` comes first and is the literal path above, so the command matches the allow-list entry.
7. **P7. Measure the working tree into `after.json`.**
   1. Apply the measurement run block below with `{out}` as `"specs/{dir}/after.json"`, `{command}` as `/refactor:modules-check`, and the block's no-modules and tooling-fault messages as written there. Neither writes `after.json`, because the script's write is atomic, so a stop here leaves any earlier `after.json` as it was.
   2. On exit `0`, compute the SHA-256 of `specs/{dir}/after.json` with `shasum -a 256`, or with `sha256sum` where `shasum` is absent, as P2 does, and hold it for `check.md`'s `## Inputs`.
   3. Then Grep `schema_version` in `specs/{dir}/after.json`. When it is not `1`, print the following, with `{file}` as `after.json` and `{version}` the value found, and stop. `after.json` is kept, and no `check.md` is written:

`Spec {dir}'s {file} is a measurement record of schema version {version}, and /refactor:modules-check reads version 1. Nothing was written to check.md.`

P7 is the first step that writes a tracked file, and it writes only `after.json`, on exit `0`. No step edits a file under `src/` or `tests/`, and no step commits.

8. **P8. Compare the records, then judge the targets.**
   1. **Read the records.** Never read a whole record. Read two things:
      1. The record diff, `diff "specs/{dir}/baseline.json" "specs/{dir}/after.json"`. Both records are sorted and written one entry per line, so every `<` line is a baseline entry that changed or went, and every `>` line is an after entry that changed or arrived. An unchanged entry never appears.
      2. One entry at a time, by Grep: `"name":"{module}"` in `modules[]`, `"identity":"{identity}"` in `types[]`, `seams[]` and `test_constructions[]`, `"from":"{module}"` in `edges[]`, and the `totals` line.
   2. **Take each value from ADR 0093's metric map**, copied exactly as the record writes it. The agent compares values and subtracts them, and never recounts anything:

      | Metric | Subject | Record field |
      | --- | --- | --- |
      | `Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`, `% public` | a module name | `modules[name].ce`, `.ca`, `.ca_tests`, `.i`, `.public`, `.internal`, `.percent_public` |
      | `hooks` | a type identity | `seams[identity].hooks` |
      | `test-constructions` | a type identity | `test_constructions[identity].count` |
      | `edges`, `CT`, `cycles`, `InternalsVisibleTo` | `total` | `totals.edges`, `totals.ct`, `totals.cycles`, `totals.internals_visible_to` |

   3. **Derive the `## Comparison` rows.** `## Comparison` has one row for each comparable metric and subject whose value differs between the two records, and one row for each target's metric and subject, whether or not it differs. Each row holds subject, metric, baseline, after and delta.
      - A module present in one record only gives a row for each of its seven module metrics, with `absent` on the other side.
      - A seam present in one record only gives a `hooks` row with `absent` on the other side.
      - For `test-constructions`, an absent entry and a count of 0 compare as equal. A class that the refactoring creates and that no test constructs therefore gives no row.
      - A declaration that only moved to another file or line changes `types[].declarations` and no comparable metric, so it gives no row.
      - **Delta** is the after value minus the baseline value, signed and in the record's number format, for example `-6`, `+0.12` or `-1.5`. It is `0` for an equal target row, and `—` when either side is `absent` or `null`.
   4. **Order the rows.** Module subjects by name ordinally, each in FR-19's metric order (`Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`, `% public`); then type subjects by identity ordinally, `hooks` before `test-constructions`; then the `total` rows as `edges`, `CT`, `cycles`, `InternalsVisibleTo`. The order and every cell are functions of the two records and the targets, so two checks of the same records give the same table.
   5. **Judge the targets.** Each target row of `evaluation.md`'s `## Targets` gives one row of check's `## Targets`, in the same order, with its metric, subject, comparator and value copied exactly. The first rung that applies decides the outcome:

      | # | Condition | Outcome | After cell |
      | --- | --- | --- | --- |
      | J1 | The metric is not one of FR-19's thirteen, or the subject is the wrong kind for the metric under ADR 0093's map | `FAULT` | as read, or `—` |
      | J2 | A type subject has no value in the baseline record: no `seams[]` entry for `hooks`, or no `test_constructions[]` entry for `test-constructions` | `FAULT` | as read |
      | J3 | A `hooks` subject has more than one `seams[]` entry in either record | `FAULT` | as read |
      | J4 | A module subject is absent from the after record | `MISSED` | `absent` |
      | J5 | A module metric's after value is `null` | `MISSED` | `null` |
      | J6 | A type subject has a baseline value and no after value | judged as 0 by J7 | `absent, judged 0` |
      | J7 | Otherwise | `MET` when the after value satisfies the comparator against the target value, else `MISSED` | the value |
      | J8 | Then: `tasks.md` is absent, or has any top-level task in state `[ ]` or `[!]` | every `MET` and `MISSED` becomes `INTERIM`. A `FAULT` stays `FAULT` | unchanged |

      A module subject absent from the baseline record is allowed, because a target may name a new module. Its baseline cell is `absent`, and J7 judges it on the after value. J6 follows the removed, hidden or sealed type: it has no after value, and a `hooks` target such as `<= 10` is then met. J3 applies the risk that one identity can name two seams. A target that cannot say which seam it means cannot be judged.
   6. **Apply J8 with the counts P4 took.** When J8 applies, the first line under `## Targets` is exactly one of these, with `{n}` and `{m}` from P4:

`Interim check: {n} of {m} tasks not complete`

`Interim check: no tasks.md`

   7. The comparison and the judgement read the two records and the targets only. They write nothing: `check.md` is drafted at P10 and written at P11.

9. **P9. Apply the module smells.** Apply MS-1 to MS-7 to the two records and to `evaluation.md`'s `## Moves` and `## Module cards`, and classify each API candidate under FR-16. There is no sub-agent: the main agent reads the records, reads each candidate's declaration, and judges, as `/refactor:smells` does. Read the records as P8 reads them, by `diff` and one entry at a time by Grep, and never recount.
   1. **The smells.** Each finding takes its Location from the row, and its Kind from the row:

      | Id | Rule, on the records and `evaluation.md` | Location | Kind |
      | --- | --- | --- | --- |
      | MS-1 | `totals.internals_visible_to` in `after.json` is above 0. One finding per `internals_visible_to[]` entry | the entry's `path:line` | structural |
      | MS-2 | an identity whose every baseline `types[]` entry is `internal` has an after entry that is `public` | the after entry's first declaration | structural |
      | MS-3 | an after edge (A, B) where A has a card under `evaluation.md`'s `## Module cards` and B is not in that card's Allowed dependencies | the `references[]` line in A's after `modules[]` entry whose target is B | structural |
      | MS-4 | an after `graph_faults[]` entry of kind `cycle`. It is pre-existing when a baseline `cycle` entry has exactly the same sorted `modules` list | the reference line from the cycle's first module to the next | structural |
      | MS-5 | an after edge (A, B) that the baseline lacks, where after `I(B)` is greater than after `I(A)` | the reference line that makes the edge | structural |
      | MS-6 | for each identity that a `type move` row moves, or that a `visibility/marker change` row makes `internal` or `marked`, after `test_constructions[identity].count` is above 0 | the after entry's first declaration; the files are listed under Evidence | structural |
      | MS-7 | a baseline identity with no after `types[]` entry. It is a namespace change when the after record holds a type with the same `name` and `arity` in another namespace, and that type's identity is absent from the baseline record | the baseline entry's first declaration | `public API change` when the baseline entry is `public` and not `marked`, else structural |
      | MS-8 | an API candidate that the main agent classifies as `unmarked-break` under FR-16, citing the declaration's `file:line` | the candidate's head location, or its base location for a removal | `public API change` |

   2. **What each rule reads.** MS-1 to MS-7 read the records and `evaluation.md` only, so they are mechanical and the scope does not affect them. MS-3 and MS-6 read `evaluation.md` whatever the ADRs say, because the evaluation is the only authority for cards and moves. MS-8 reads the scope's API candidates, and is the one judged smell.
   3. **Classify each API candidate.** For each candidate in `.work/modules/api-candidates.json`, Grep it, read its declaration at the `file:line` of its `base` and `head`, and classify it as one of FR-16's seven classes: `none`, `forwarded-move`, `addition`, `marking`, `deprecation`, `marked-change` and `unmarked-break`. A type marked in this refactoring is still unmarked for classification. A candidate classified `unmarked-break` is an MS-8 finding, with the declaration's `file:line` as its evidence. A candidate classified otherwise goes to **Worth a look**, naming its class and its evidence. When a candidate's `conditions` is not `null`, its Evidence quotes `conditions` and names the target frameworks of the type's project that its entries select, or says that they select none. The type's project is the `.csproj` in the declaration's `src/{module}/` directory, read through its `<TargetFrameworks>`, `src/Directory.Build.props` and the SDK's implicit symbols. The mapping is judgement, and no checklist rule verifies it. When P6 was skipped there are no candidates, and MS-8 has no findings.
   4. **Keep the list free of duplicates and silent drops.**
      - A cycle whose module set differs from every baseline cycle is new. When it shares modules with a baseline cycle, its Evidence says so.
      - A type that MS-7 reports and that also has a `type-removed` API candidate gets one finding. Its title names both ids, and its Evidence carries the candidate's classification.
      - Each API candidate is accounted for exactly once: as an MS-8 finding, inside an MS-7 finding, or as one line of **Worth a look** naming its FR-16 class and its evidence. Candidates whose type the baseline record does not hold, listed in the candidate file's `not_in_baseline`, appear in **Worth a look** as one line listing them.
      - Each line that P6 held, beginning `modules-api-diff: warning `, appears in **Worth a look** as one item that quotes the text after the prefix.
   5. **A planned break keeps its finding.** An `unmarked-break` that `evaluation.md`'s `## Public API impact` already lists is still an MS-8 finding. Its Evidence names the evaluation row, so a reviewer sees that the break was planned and approved, possibly against the verdict.
   6. P9 reads and judges only. It writes nothing: `check.md` is drafted at P10 and written at P11.

10. **P10. Draft `check.md`, then run the checklist.** The main agent drafts `check.md` itself. There is no sub-agent to send a draft back to (NFR-5).
   1. **Draft the document in the forms below.** The skeleton is `# Check`, then the four H2s in this order and no other H2: `## Comparison`, `## Targets`, `## Module smells`, `## Inputs`. `## Comparison` and `## Targets` come from P8, `## Module smells` from P9, and `## Inputs` from what P1, P2, P3, P5 and P7 read. Every count is a field of `baseline.json` or `after.json` (NFR-1), and every claim cites a `file:line` or a record field (NFR-10).

The check forms:

```markdown
# Check

## Comparison

| Subject | Metric | Baseline | After | Delta |
| --- | --- | --- | --- | --- |
| `Paramore.Brighter.Extensions.DependencyInjection` | Ca | 16 | 10 | -6 |
| `Paramore.Brighter.Outbox.MsSql` | Ce | 3 | 2 | -1 |
| total | edges | 149 | 143 | -6 |
| total | CT | 298 | 286 | -12 |
| total | cycles | 0 | 0 | 0 |
| total | InternalsVisibleTo | 0 | 0 | 0 |

## Targets

| Metric | Subject | Comparator | Value | Baseline | After | Outcome |
| --- | --- | --- | --- | --- | --- | --- |
| Ca | `Paramore.Brighter.Extensions.DependencyInjection` | = | 10 | 16 | 10 | MET |
| edges | total | = | 143 | 149 | 143 | MET |
| InternalsVisibleTo | total | = | 0 | 0 | 0 | MET |
| cycles | total | = | 0 | 0 | 0 | MET |

## Module smells

*Judgement: the MS-8 classifications and prose in this section read the cited evidence; every count is a field of baseline.json or after.json.*

No module smells.

**Worth a look**: none

## Inputs

- **Commit**: {40-hex sha of HEAD}
- **Working tree**: clean
- **Scope**: none — base `{sha}`, head the working tree
- **Baseline**: `baseline.json`, SHA-256 `{64-hex digest}`, measured at commit `{evaluation.md's Commit}`
- **After**: `after.json`, SHA-256 `{64-hex digest}`
- **Verdict**: GO
```

A finding in `## Module smells` takes `/refactor:smells`' finding format (`.claude/commands/refactor/smells.md`, Phase 3):

```markdown
### 1. MS-8 Public API change on an unmarked type — `src/Acme/IWidget.cs:12`
**Evidence**: `Acme.IWidget` is public and unmarked (`baseline.json#types[Acme.IWidget].marked`). The member `void Spin(int times)` is removed (API candidate `member-removed`, `method Spin(int)`). FR-16 class: unmarked-break.
**Refactoring**: Restore the member, or decide the break in an ADR before the next release.
**Kind**: public API change
**Size**: small
```

The example is abridged: a real `## Comparison` has the rows that P8 derives. The fields:

| Section | Field | Form | Read by | Rule |
| --- | --- | --- | --- | --- |
| skeleton | H1, H2s | `# Check`, then the four H2s in this order and no other H2 | C1 | FR-24 |
| `## Comparison` | a row | Subject, Metric, Baseline, After, Delta | C2, C3 | P8. Names follow ADR 0095's code-span convention, and `total` is bare |
| `## Targets` | the interim line | one of the two lines, alone, before the table | C6 | only when J8 applies |
| `## Targets` | a row | the evaluation row's four cells unchanged, then Baseline, After, Outcome | C4, C5 | the target judgement ladder |
| `## Targets` | **Fault** lines | `- **Fault**: {metric} {subject}: {reason}` below the table, one per `FAULT` row | C5 | the reason names the rung |
| `## Module smells` | judgement line | the line above, first in the section | C7 | NFR-1 |
| `## Module smells` | a finding | `### {n}. {id} {name} — `{path:lines}``, then **Evidence**, **Refactoring**, **Kind**, **Size** | C7, C8, C9; the scheduling question | ordered by smell id, then subject ordinally. Kind is `structural` or `public API change`. Size is `small`, `medium` or `large` |
| `## Module smells` | empty | `No module smells.` | — | — |
| `## Module smells` | **Worth a look** | `none`, or one list item per entry, each naming the candidate, its FR-16 class, its evidence and the question that would settle it, and one item per held `modules-api-diff: warning ` line, quoting the text after the prefix | C9 | — |
| `## Inputs` | **Commit** | 40 hexadecimal digits | C11 | `git rev-parse HEAD` at P5 |
| `## Inputs` | **Working tree** | `clean`, or `dirty — {n} paths under src or tests` | C11 | `git status --porcelain -- src tests` at P5, before the measurement |
| `## Inputs` | **Scope** | the argument, or `none`, then the scope base sha and the scope head | C11 | P3 |
| `## Inputs` | **MS-8 caveat** | `No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates.` | C9; C11 | only for a paths scope in which no path lies under `src/` |
| `## Inputs` | **Range caveat** | `The measurement is of the working tree; MS-8 and /refactor:smells review the range.` | C11 | only for a range scope |
| `## Inputs` | **Baseline**, **After** | the file name, its SHA-256 digest; for the baseline, the commit on ADR 0095's `**Commit**` line | C11 | the baseline digest is P2's and the after digest is P7's. The digests make a stale pair visible |
| `## Inputs` | **Verdict** | `{verdict}`; `{verdict} — bypassed at the gate on {date}`; `{verdict} — bypassed at the gate`; or `{verdict} — not yet approved at the gate` | C11 | the verdict is ADR 0095's `**Verdict**` value. It is bypassed when it is not `GO` and `.evaluation-approved` exists. The date is the one on `requirements.md`'s `**Evaluation verdict**` line. When that file is absent the date is left out, which gives the third form |

The judgement line belongs to `## Module smells` only. The other three sections carry no judgement line.

   2. **Run the checklist.** The main agent runs every check, C1 to C12, on the draft and collects every failure, as the failing check's id and its detail, before it acts:

| # | Check | Fails when |
| --- | --- | --- |
| C1 | Skeleton | the first line is not `# Check`, or the H2 headings are not exactly the four, in order |
| C2 | Comparison rows | a comparable metric and subject that differs in the record diff has no row; a target's metric and subject has no row; a row's values are equal and it is no target's; a row is duplicated; the order breaks the P8 ordering |
| C3 | Comparison values | a Baseline or After cell differs from its record field by ADR 0093's map; `absent` is written where an entry exists, or the reverse; a Delta is wrong or in the wrong format |
| C4 | Target rows | the rows are not one per `evaluation.md` target row, in order, with Metric, Subject, Comparator and Value copied exactly |
| C5 | Target outcomes | an Outcome is not exactly one of `MET`, `MISSED`, `FAULT` and `INTERIM`; it disagrees with the ladder; a `FAULT` became `INTERIM`; a `FAULT` row has no **Fault** line |
| C6 | Interim line | the line is present when J8 does not apply, or absent when it does; its text differs from the two forms; `{n}` or `{m}` differs from the two counts |
| C7 | Smell form | the judgement line is missing or not first; a finding breaks smells' format; a Kind or Size is not a fixed value; **Worth a look** is missing |
| C8 | Mechanical smells | a firing of MS-1 to MS-7 that the records and `evaluation.md` support is missing; a finding has no such support; MS-4's pre-existing label or MS-7's namespace-change label or Kind disagrees with its rule |
| C9 | API candidates | when P6 ran, a candidate in the `api-candidates.json` that P6 wrote is not accounted for exactly once; P6 was skipped and the draft accounts for any API candidate, such as one in an `api-candidates.json` left by an earlier run; an MS-8 finding's class is not `unmarked-break`; a **Worth a look** entry for a candidate names no FR-16 class; when P6 ran, the file P6 wrote has a non-empty `not_in_baseline` and **Worth a look** does not list it; a line that P6 held, beginning `modules-api-diff: warning `, is not an item of **Worth a look** |
| C10 | Citations and counts | a cited path does not exist or has fewer lines than the cited line; a cited record field does not resolve; a count in the document is not a record field (NFR-10) |
| C11 | Inputs | the commit, the working-tree state, the scope, either digest or the verdict differs from what P1, P2, P3, P5 and P7 read; the bypass text disagrees with what P1 read, including a date given when P1 read none; the range caveat is missing for a range or present otherwise; the MS-8 caveat is missing for a paths scope in which no path lies under `src/`, or present otherwise |
| C12 | Scope of claims | a finding names an id other than MS-1 to MS-8; a finding's title names a smell from `/refactor:smells`' catalogue |

   3. **Redraft once.** When any check failed, redraft `check.md` once, correcting every failure collected, and run C1 to C12 again on the redraft. There is one redraft and no second.
   4. **The checklist stop.** When a check still fails on the redraft, print the following, with `{ids}` the ids of the checks that still fail, and write no `check.md`:

`Check stopped: the drafted check.md still fails checks {ids} after one revision, so check.md was not written. after.json was replaced; re-run /refactor:modules-check.`

   After the checklist stop, `/refactor:smells` does not run and the scheduling question is not asked. `after.json`, which P7 wrote, is kept.
11. **P11. Write `check.md`.** Only when the draft passes C1 to C12, write `specs/{dir}/check.md`, replacing any previous one. `check.md` is written only after `after.json` is complete, and it records the SHA-256 of the `after.json` it describes, so a stop at P10 shows as a digest mismatch between the new `after.json` and the old `check.md`.

12. **P12. Run `/refactor:smells`.** Only after `check.md` is written, invoke `/refactor:smells` through the Skill tool, with check's argument exactly as given, or no argument when check was given none. The Skill tool runs smells under its own name, instructions and allowed tools, so smells' report and its own scheduling run unmodified. Whatever smells writes, including an edit of `tasks.md` the user approves, is smells' own write and not check's (NFR-3). Check does not repeat, summarise or second-guess smells' findings.
13. **P13. Ask the scheduling question.** Only when `## Module smells` of the `check.md` just written lists at least one finding, and only after `/refactor:smells` has returned, ask with `AskUserQuestion` which of the module-smell findings to schedule and how. When it lists none (`No module smells.`), end here and ask nothing. **Worth a look** entries are not findings and are never scheduled. Offer `/refactor:smells`' four options, as `.claude/commands/refactor/smells.md`'s Phase 4 offers them, for the module-smell findings only:
   1. **Run now with `/refactor:tidy-first`.** Print the exact `/refactor:tidy-first` command for each small or medium structural finding. Run none of them: the user starts each, so each refactoring gets its own `refactor:` commit.
   2. **Add to `tasks.md`.** Offer this option only when `test -f "{spec}/tasks.md"` succeeds. When the file is absent, offer the other three, and never create it.
   3. **Record only.** The findings stay in `check.md` and nothing else changes.
   4. **Skip** individual findings the user disagrees with. Do not argue them again.

   Two statements go in the question:
   - When `test -f "{spec}/.tasks-approved"` succeeds, say that a phase appended to `tasks.md` is not covered by the earlier approval of the tasks (C-12), and that appending needs the user's explicit consent.
   - Mark a finding `already scheduled in Phase {k}` when its title already appears in an earlier `Module refactoring` phase of `tasks.md`, with `{k}` that phase's number, so the user does not schedule it twice.

   On option 2:
   1. **Re-read `tasks.md`**, because `/refactor:smells` may have appended a phase after P4 read it. Find the last phase number and the last task number in the file as it now is.
   2. **Draft `## Phase {N}: Module refactoring`**, with `{N}` one above the last phase, and under it the provenance line, then one task per chosen finding, numbered on from the last task in the file, including any that smells added:

      ```markdown
      ## Phase {N}: Module refactoring

      *Scheduled by `/refactor:modules-check` against {scope} on {date}.*

      - [ ] **{M}. STRUCTURAL: {refactoring} to remove {smell} in {subject}**
        - Smell: {id} {name} — `{path:lines}`
        - Refactoring: {the finding's Refactoring}
        - Run with: `/refactor:tidy-first {description}`
      ```

      `{scope}` is the argument as given, or `the current branch` when there was none, and `{date}` is today's, from `date`. Follow the file's existing heading and label conventions. A finding whose Kind is `public API change` is a `DOC` task, not a `STRUCTURAL` one: it decides the change, and writes an ADR if one is needed, before any code moves. It carries a `- Decision:` line naming the decision to take, in place of `Run with`, which only a `STRUCTURAL` task carries. Every other finding is a `STRUCTURAL` task.
   3. **Show the exact text** to the user, and append it with one Edit only after the user approves that text. Edit nothing if the user declines.
   4. **Never commit.** The user commits the append as `docs:`.

   Check never edits a file under `src/` or `tests/`, and appends to `tasks.md` only here.

The measurement run:

<!-- routing-text:modules-measure-run:begin -->
1. When `{out}` lies under `.work/modules/`, prepare the working directory before the script runs:
   1. `mkdir -p .work/modules`
   2. If `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.
2. Run `dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out {out}` from the repository root.
3. Map the outcome:
   - Exit `0`: read the record with Grep, one entry per line.
   - Exit `3`: print `No src modules found: ./src/*/*.csproj matched nothing.` and stop.
   - Any other exit, or a record that does not parse: print the following and stop, with `{command}` the command's name and `{outcome}` as below:

`{command} could not run the measurement script (.claude/commands/refactor/modules_measure.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script or the .NET SDK.`

4. `{outcome}` is `usage error` for `2`, `internal fault` for `70`, `record does not parse` for an unreadable record, and `exited {n}` otherwise, including `127` for a missing `dotnet`.
5. Every `{out}` is a literal relative path, so the command text matches the allow-list entry with no variable to expand.
<!-- routing-text:modules-measure-run:end -->

The evaluation forms:

<!-- routing-text:modules-evaluation-forms:begin -->
#### The document's skeleton

```markdown
# Evaluation

## Suggestion
## Baseline
## Moves
## Dependencies
## Public API impact
## Package dependency impact
## Tests that pin implementation
## Module cards
## Targets
## Verdict
```

These conventions bind every section:

- **Names.** Every module name and type identity is a code span that holds the name exactly as the record spells it. An identity with a backtick uses a double-backtick span with one padding space, for example ``` `` Paramore.Brighter.OutboxProducerMediator`2 `` ```. A reader takes the span's content without the padding. A name is never abbreviated, so `Paramore.Brighter.Extensions.DependencyInjection` is always written in full. Card headings are the one exception: they hold the bare module name.
- **Three empty words.** `none` means the field, list or table has no entries, and replaces the whole table on its own line. `—` in a table cell means that the column does not apply to that row's kind. `absent` means the record holds no entry for the subject.
- **Citations.** A source citation is a code span of a repository-relative path with a line or range, for example `` `src/Paramore.Brighter/CommandProcessorBuilder.cs:82` ``. A record citation is a code span of `baseline.json#` followed by the record array, the subject in brackets and the field, for example `` `baseline.json#modules[Paramore.Brighter.Extensions.DependencyInjection].ca` ``.
- **The judgement line.** `## Dependencies`, `## Public API impact`, `## Tests that pin implementation`, `## Module cards` and `## Verdict` each open with this line, and no other section carries it:

```markdown
*Judgement: the classifications and prose in this section read the cited evidence; every count is a field of baseline.json.*
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| H1 | `# Evaluation` | E1 | the first line |
| H2 set | the ten headings above, in order | E1; every reader, by heading text | no other H2. Approval state is never written here (FR-15) |
| citation | source or record form | E12 | every claim in sections 4 to 8 carries one |

#### `## Suggestion`

```markdown
- **Statement**: Remove the ProjectReference to Paramore.Brighter.Extensions.DependencyInjection from the six outbox modules that do not use it.
- **Kind**: spurious-reference
- **Source**: free text
- **Modules**: `Paramore.Brighter.Outbox.MsSql` (origin, existing); `Paramore.Brighter.Outbox.MySql` (origin, existing); `Paramore.Brighter.Outbox.PostgreSql` (origin, existing); `Paramore.Brighter.Outbox.Sqlite` (origin, existing); `Paramore.Brighter.Outbox.DynamoDB` (origin, existing); `Paramore.Brighter.Outbox.DynamoDB.V4` (origin, existing); `Paramore.Brighter.Extensions.DependencyInjection` (affected, existing)
- **Decision hidden**: Unstated — evaluate must propose one
- **Evidence**: none
```

This is the **field form** of a suggestion. `suggestion.md` holds its fields in this form, and so does a reshaped suggestion in `## Verdict`.

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| six field lines | FR-14's fields, in its order, one list item each | E3; Accept reshape (ADR 0094) | copied verbatim from `suggestion.md`, without its `## History`. On Accept reshape, copied from the reshaped fields, because `suggestion.md` is written only after the draft passes |
| Modules entry | `` `{name}` ({origin, destination or affected}, {existing or new}) ``, entries joined by `; ` | the touched-module rule; FR-14's module checks | names are full module names |
| a listed group | in the Statement, the group's name, a colon, then its types joined by `, ` | `## Moves`' group expansion | a group with no list is expanded by the sub-agent |

#### `## Baseline`

```markdown
**Commit**: {40-hex sha of HEAD}

**Record**: `baseline.json`, SHA-256 `{64-hex digest}`

| Module | Ce | Ca | Ca_tests | I | public | internal | % public |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `Paramore.Brighter.Extensions.DependencyInjection` | {ce} | 16 | {ca_tests} | {i} | {public} | {internal} | {percent_public} |
| `Paramore.Brighter.Outbox.MsSql` | 3 | {ca} | {ca_tests} | {i} | {public} | {internal} | {percent_public} |

| Type | Module | hooks | test-constructions |
| --- | --- | --- | --- |
| `Paramore.Brighter.RelationDatabaseOutbox` | `Paramore.Brighter` | 73 | {count} |

| edges | CT | cycles | InternalsVisibleTo | graph faults |
| --- | --- | --- | --- | --- |
| 149 | 298 | 0 | 0 | 0 |

No graph faults.
```

Values in braces stand for the record's values. The other figures are the ones the requirements state for the current tree.

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| `**Commit**` | 40 hexadecimal digits | E4; ADR 0096's `## Inputs` | the `git rev-parse HEAD` taken with the measurement. The sha lives here, not in the record (NFR-1) |
| `**Record**` | the file name, then its SHA-256 digest | E4; the gate's row 5b (ADR 0094); any reader that must know the evaluation describes this record | a stale evaluation beside a re-measured record shows as a digest mismatch, and the gate stops before its first question. The digest lives here, not in the record (NFR-1) |
| module table | the columns above, named by FR-19's metric names | E4; E11 | exactly one row per touched module. A new module has `absent` in every value cell |
| type table | Type, Module, `hooks`, `test-constructions` | E4; E11 | one row per type that `## Moves`, `## Public API impact`, `## Tests that pin implementation` or `## Targets` names, or `none`. `absent` where the record has no `seams[]` or `test_constructions[]` entry |
| totals | the five columns above | E4 | from `totals` |
| graph faults | `No graph faults.`, or one list item per `graph_faults[]` entry | E4 | the survey's wording (ADR 0094) |

The sub-agent computes the touched modules by the Definitions' rule. They are each origin and destination of a move; each module whose project file's references change, including the origin of a forwarded move; each referenced module of a `reference change`; each module that is a target's subject or declares a target's type subject; and each module with a public API impact other than `none`.

#### `## Moves`

```markdown
| Kind | Subject | From | To | Change | Forwarded | Visibility | Marked |
| --- | --- | --- | --- | --- | --- | --- | --- |
| reference change | — | `Paramore.Brighter.Outbox.MsSql` | `Paramore.Brighter.Extensions.DependencyInjection` | removed | — | — | — |
| type move | `Paramore.Brighter.FeatureSwitch.Providers.FluentConfigRegistry` | `Paramore.Brighter` | `Paramore.Brighter.FeatureSwitch` | moved | yes | public -> public | unmarked -> unmarked |
| create | `Paramore.Brighter.FeatureSwitch` | — | — | created | — | — | — |
| visibility/marker change | `Paramore.Brighter.AmbientScopeSuppression` | `Paramore.Brighter` | — | changed | — | public -> internal | unmarked -> marked |

- **Group expansion**: the JSON converter stacks — every public class in `baseline.json#types` of module `{module}` whose name ends in `JsonConverter`.
- **Fault**: `{identity}` is listed in the Statement and is not in the baseline record.
```

The example rows come from three suggestions, so that it shows each kind. A real table holds the rows of one suggestion. The first column is always Kind (FR-15).

| Kind | Subject | From | To | Change | Forwarded | Visibility | Marked |
| --- | --- | --- | --- | --- | --- | --- | --- |
| `type move` | the identity | origin | destination | `moved` | `yes` or `no` | before `->` after | before `->` after |
| `reference change` | `—` | the referencing module | the referenced module | `added` or `removed` | `—` | `—` | `—` |
| `visibility/marker change` | the identity | its module | `—` | `changed` | `—` | before `->` after | before `->` after |
| `create` | the new module | `—` | `—` | `created` | `—` | `—` | `—` |
| `merge` | the module that remains | the modules merged into it, joined by `, ` | `—` | `merged` | `—` | `—` | `—` |
| `seam replacement` | the seam's identity | its module | `—` | `replaced by {what replaces it}` | `—` | `—` | `—` |

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| a row | one move outcome | the gate's FR titles and V4 (one FR per row); MS-6 (ADR 0096); `#### Type forwards` | a reference that a move requires is its own `reference change` row, except the forwarding reference of a forwarded `type move`, which the type move's row carries (C-4) |
| `create` rows | exactly one per new destination | E5 | however many types move to it |
| Visibility | `public` or `internal`, before and after | E5; `## Tests that pin implementation` | "before" equals the record's `visibility` |
| Marked | `marked` or `unmarked`, before and after | E5; FR-16 | "before" equals the record's `marked` |
| **Group expansion** line | one list item per group the sub-agent expanded, directly below the table | E5; the reviewer at the gate | names the group and the rule, and the record field the rule reads |
| **Fault** line | one list item per type the Statement lists, alone or in a group, that `types[]` does not hold | the verdict ladder; the gate's warning | a listed type with a fault has no row |

#### `## Dependencies`

```markdown
*Judgement: …*

### `Paramore.Brighter.FeatureSwitch.Providers.FluentConfigRegistry`

| Direction | Type | Module after | Evidence |
| --- | --- | --- | --- |
| uses | `Paramore.Brighter.FeatureSwitch.IAmAFeatureSwitchRegistry` | `Paramore.Brighter` | `src/Paramore.Brighter/FeatureSwitch/Providers/FluentConfigRegistry.cs:30` |

**Reference removals**: none

**Cycle findings**: none

**InternalsVisibleTo findings**: none

**Frameworks and signing**:

| Destination | Kind | Origin frameworks | Destination frameworks | Signing | Evidence | Finding |
| --- | --- | --- | --- | --- | --- | --- |
| `Paramore.Brighter.FeatureSwitch` | new | `$(BrighterTargetFrameworks)` | requirement: at least the origin's | requirement: `Brighter.snk`, as the origin | `src/Paramore.Brighter/Paramore.Brighter.csproj:5`, `src/Directory.Build.props:42`, `src/Directory.Build.props:16-18` | none |
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| per-move block | an H3 holding the moved identity, then a use table, or `none` when no `type move` row exists | E6 | Direction is `uses` or `used by`. Module after is where the other type lives after the refactoring |
| **Reference removals** | one list item per removed reference: `` `{A}` -> `{B}` `` and its evidence | E6; E12 | the evidence of no use is the record's `spurious-reference` candidate. Evidence of a use is a `file:line`, and the sub-agent records a judged finding for it |
| **Cycle findings** | `none`, or `` - `{A}` -> `{B}` -> `{A}`: {why the move needs the closing reference}, `{file:line}` `` | the verdict ladder | a cycle that a required reference would close with the forwarding reference (C-5) |
| **InternalsVisibleTo findings** | `none`, or `` - `{module}` would reach `{identity}`, internal after the refactoring, at `{file:line}` ``, or `- the Statement asks for InternalsVisibleTo from `{A}` to `{B}`` | the verdict ladder | C-2 |
| **Frameworks and signing** | one row per destination of a `type move` | the verdict ladder | Kind is `existing` or `new`. Finding is `none`, `narrower frameworks` or `requirement unmet` |

For an existing destination, the row compares the two project files' frameworks, resolving a property from the `Directory.Build.props` that defines it. A narrower destination is `narrower frameworks`. For a new destination, the row states the requirement on the design (C-4) and names where the origin's value comes from. That row is `requirement unmet` only when the suggestion itself states frameworks that fall short. Signing is recorded as a fact in the Signing cell, for an existing or a new destination. It is never a finding: no detection-table row reads it, and the sub-agent adds no judged finding for it.

#### `## Public API impact`

```markdown
*Judgement: …*

| Subject | Change | Class | Baseline-marked | Evidence |
| --- | --- | --- | --- | --- |
| `Paramore.Brighter.AmbientScopeSuppression` | `[EditorBrowsable(EditorBrowsableState.Never)]` added | marking | no | `src/Paramore.Brighter/AmbientScopeSuppression.cs:55`, `baseline.json#types[Paramore.Brighter.AmbientScopeSuppression].marked` |
| `Paramore.Brighter.AmbientScopeSuppression` | public -> internal | unmarked-break | no | `src/Paramore.Brighter/AmbientScopeSuppression.cs:55`, `baseline.json#types[Paramore.Brighter.AmbientScopeSuppression].visibility` |
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| Subject | a type identity, or `{identity}::{member}` for a member | the gate's summary (non-`none` rows); FR-21's API NFR | one row per affected public type or member. One type may have several rows (FR-16's last example) |
| Class | one of `none`, `forwarded-move`, `addition`, `marking`, `deprecation`, `marked-change`, `unmarked-break` | the verdict ladder; E7 | FR-16's table. A type marked in this refactoring is still unmarked for classification |
| Baseline-marked | `yes` or `no` | E7 | the record's `marked`. `marked-change` requires `yes`, and `unmarked-break` requires `no` |
| Evidence | the declaration's `file:line`, and the record field the class depends on | E12 | — |
| empty section | `none` | AC-30 | when no public type or member is affected |

The sub-agent finds impacts in two passes.

1. **The record pass.** Each `## Moves` row implies some type-level impacts, read from the type's `types[]` entry. A `type move` of a public type with Forwarded `yes` is `forwarded-move`. With `no`, it is removal from the origin assembly: `unmarked-break`, or `marked-change` for a baseline-marked type. A public type made internal is the same pair by marked state. A type that becomes marked is `marking`. A `merge` applies these rules to each public type of each merged module. E7 recomputes this pass, so a missing or misclassed row is a check failure.
2. **The source pass.** Member-level impacts need reading. The sub-agent reads each named type's declarations, at the paths in `types[].declarations`, for members that the move adds, removes or changes, abstract or interface members added, `[Obsolete]`, sealing, static and base-list changes. For a `seam replacement` it also reads each deriving class in `seams[].deriving_modules`. For a type made internal, it searches for public signatures elsewhere that name the type, each of which is an impact on that signature's type.

#### `## Package dependency impact`

```markdown
| Package | Reference | Change | Packable | Note |
| --- | --- | --- | --- | --- |
| `Paramore.Brighter.Outbox.MsSql` | `Paramore.Brighter.Extensions.DependencyInjection`, `src/Paramore.Brighter.Outbox.MsSql/Paramore.Brighter.Outbox.MsSql.csproj:16` | removed | yes — no file sets IsPackable | release note required |
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| a row | one reference added or removed in a packable module | the gate's release-note NFR (V5); FR-21 | rows come from `reference change` rows, from the forwarding reference of a forwarded move when the edge is new, and from a new module's own references |
| Package | the module name | — | the package id is the module name. A project that sets `PackageId` is cited with that id |
| Packable | `yes — {file:line}` or `yes — no file sets IsPackable` | E8; E12 | the setting that decides it, from the project file or the nearest `Directory.Build.props`. A module whose effective value is `false` has no row (AC-71), for example `src/Paramore.Brighter.Analyzer/Paramore.Brighter.Analyzer.csproj:8` |
| Note | `release note required` | E8 | fixed |
| empty section | `none` | the gate | the gate adds the release-note NFR only when the section is not `none` |

#### `## Tests that pin implementation`

```markdown
*Judgement: …*

### `` Paramore.Brighter.OutboxProducerMediator`2 ``

- **Change**: made internal
- **Constructing files**: {count} (`` baseline.json#test_constructions[Paramore.Brighter.OutboxProducerMediator`2].count ``)
- **Retargeting group**: yes
- **Facade path**: `Paramore.Brighter.CommandProcessorBuilder` (`src/Paramore.Brighter/CommandProcessorBuilder.cs:82`)
- **Test doubles**: none
- **Files**:
  - `Paramore.Brighter.Core.Tests` ({n}):
    - `tests/Paramore.Brighter.Core.Tests/{path}.cs`
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| an entry | an H3 holding the identity, then six fields in this order | E9; FR-23 | one entry per type that a `## Moves` row moves, makes internal or marks, or `none` |
| **Change** | `moved`, `made internal` or `marked`, joined by ` and ` when several apply | the verdict ladder | from the `## Moves` row |
| **Constructing files** | the count, then its record citation | E9 | `test_constructions[identity].count` |
| **Retargeting group** | `yes` or `no` | the gate's FR titles and V4 (one FR per `yes`); FR-21 | `yes` exactly when the count is above 0 (FR-18) |
| **Facade path** | the facade type with a citation, or `No facade path — design gap` | the verdict ladder | a gap on a `made internal` entry is a finding |
| **Test doubles** | `none`, or one sub-item per double: `` `{file:line}` replaces `{identity}` `` | FR-23's port rule | only doubles of types that are not another module's port |
| **Files** | one sub-item per test project with its count, then one sub-sub-item per path | FR-23 (each path in exactly one task) | equal to `test_constructions[identity].files`, grouped by the `tests/{project}/` prefix. `none` when the count is 0 |

#### `## Verdict`

```markdown
## Verdict

*Judgement: …*

**Verdict**: RESHAPE

**Findings that rule out GO**:

| Finding | Subject | Section |
| --- | --- | --- |
| unmarked-break | `Paramore.Brighter.RelationDatabaseOutbox`: public -> internal | Public API impact |

**Rationale**: The class is public, abstract and unmarked, and four or more outbox modules derive from it (`## Baseline`, `## Dependencies`). Making it internal is an unmarked-break (`## Public API impact`). Moving it with a forward keeps its identity and its public API.

**Reshaped suggestion**:

- **Statement**: Move Paramore.Brighter.RelationDatabaseOutbox to a new Paramore.Brighter.Outbox.Relational with a forward, introduce a narrow dialect port, and keep the abstract base as an [Obsolete] shim.
- **Kind**: other
- **Source**: free text
- **Modules**: `Paramore.Brighter` (origin, existing); `Paramore.Brighter.Outbox.Relational` (destination, new)
- **Decision hidden**: How a relational outbox maps outbox operations onto one SQL dialect.
- **Evidence**: `src/Paramore.Brighter/RelationDatabaseOutbox.cs:17`

**Reshape clears**:

- unmarked-break, `Paramore.Brighter.RelationDatabaseOutbox`: the class stays public and keeps its identity through `[TypeForwardedTo]`, so no visibility narrows.
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| `**Verdict**` | `GO`, `NO-GO` or `RESHAPE` | the gate's warning; V3; FR-26's "Replaced the previous evaluation" line; ADR 0096's `## Inputs` | the ladder's result |
| `**Findings that rule out GO**` | `none`, or the table | the gate's warning; V9's `Bypassed findings` | Finding is a detection-table value. Section is the H2 heading's text without the `## ` marker, such as `Public API impact`: the detection table's Section with `## ` removed, or for a judged finding the section its evidence is in. The gate renders each row as `{Finding}: {Subject} ({Section})` |
| `**Rationale**` | two to five sentences, each naming the sections it relies on | the reviewer at the gate | FR-15 |
| `**Reshaped suggestion**` | the six fields in the field form | Accept reshape (ADR 0094) | `RESHAPE` only. Source equals the current `suggestion.md`'s, so V2's Linked Issue keeps its origin |
| `**Reshape clears**` | one list item per finding row, opening with that row's Finding and Subject | E13 | `RESHAPE` only |

`GO` has `**Findings that rule out GO**: none` and neither reshape block. `NO-GO` has the findings table and neither reshape block.
<!-- routing-text:modules-evaluation-forms:end -->

The module card form:

<!-- routing-text:modules-card-form:begin -->
#### The module card

```markdown
### Paramore.Brighter.Outbox.MsSql

- **Decision hidden**: How the outbox stores and queries messages in SQL Server's dialect (`src/Paramore.Brighter.Outbox.MsSql/MsSqlQueries.cs:3`).
- **Exports**: facade `Paramore.Brighter.Outbox.MsSql.MsSqlOutbox`; others `Paramore.Brighter.Outbox.MsSql.MsSqlQueries`, `Paramore.Brighter.Outbox.MsSql.SqlOutboxBuilder`
- **Ports**: `Paramore.Brighter.IAmATopicCountingOutbox` — from `Paramore.Brighter`, provided here (`src/Paramore.Brighter.Outbox.MsSql/MsSqlOutbox.cs:40`); `Paramore.Brighter.IRelationDatabaseOutboxQueries` — from `Paramore.Brighter`, provided here (`src/Paramore.Brighter.Outbox.MsSql/MsSqlQueries.cs:3`)
- **Allowed dependencies**: `Paramore.Brighter`, `Paramore.Brighter.MsSql`
- **Test project**: `Paramore.Brighter.MSSQL.Tests`; integration none
- **Rules**: No InternalsVisibleTo. Public API of unmarked types is frozen.
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| heading | the bare module name | MS-3 (ADR 0096); FR-23's card lookup | readers find a card by this heading text under `## Module cards` or `#### Module cards`, never by its level. H3 in `evaluation.md`'s `## Module cards`. In an ADR's `#### Module cards` (FR-22), the same card sits under an H5 heading, so that the ADR template's H3 structure stays intact. The fields do not change |
| **Decision hidden** | one sentence, then a citation | NFR-1 (judgement) | FR-17 field 1 |
| **Exports** | `facade` and identities joined by `, `; then `others` and identities, or `others {n} (` and a record citation of the module's `public` count `)` | E10 | the facade types first |
| **Ports** | `none`, or entries joined by `; `: `` `{identity}` — declared here, provided by `{modules}` ``, or `` — from `{module}`, provided here ``, or `` — from `{module}`, consumed here ``, each with a citation | FR-23's double rule | a port belongs to the module that declares it |
| **Allowed dependencies** | module names joined by `, `, or `none` | MS-3; FR-21's reference NFR; FR-22 (restated unchanged) | exhaustive. Each is in `modules[]` or is a `create` row's Subject (NFR-10) |
| **Test project** | the facade test project, then `integration` and a project or `none` | FR-23 | names from `test_projects[]` |
| **Rules** | sentences ending in `.` | — | always opens with the two fixed sentences, then any module-specific rule with a citation |
<!-- routing-text:modules-card-form:end -->

The target form:

<!-- routing-text:modules-target-form:begin -->
#### The target row

```markdown
| Metric | Subject | Comparator | Value | Rationale |
| --- | --- | --- | --- | --- |
| Ca | `Paramore.Brighter.Extensions.DependencyInjection` | = | 10 | 16 at baseline minus six spurious edges |
| edges | total | = | 143 | 149 at baseline minus six removed references |
| InternalsVisibleTo | total | = | 0 | invariant: InternalsVisibleTo is never acceptable (C-2) |
| cycles | total | = | 0 | invariant: MSBuild refuses ProjectReference cycles (C-5) |
```

The one-line rendering of a row joins Metric, Subject without its code span, Comparator and Value with single spaces: `Ca Paramore.Brighter.Extensions.DependencyInjection = 10`. Prose, the gate's summary and `requirements.md` use the rendering. ADRs restate the rows (FR-22, AC-65).

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| Metric | one of `Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`, `% public`, `hooks`, `test-constructions`, `edges`, `CT`, `cycles`, `InternalsVisibleTo` | K7 (ADR 0094); ADR 0096 | the record field for each name is ADR 0093's metric map |
| Subject | a module name, a type identity, or the bare word `total`, as ADR 0093's map pairs it with the metric | E11 | never abbreviated |
| Comparator | `=`, `<=` or `>=` | ADR 0096 | ASCII only |
| Value | an integer; `I` with exactly two decimals; `% public` with exactly one | ADR 0096 | the record's number formats, so a comparison never reformats |
| Rationale | one line with no `\|`. A relative target states the baseline value, the change and its cause | E11 | a stated baseline value equals the record's |
| order | suggestion-specific rows first, then the two invariant rows as shown | E11; K7 | at least one suggestion-specific row |

Evaluate may write a target only under these rules:

- A relative target is written as the absolute value it implies (FR-19).
- A module subject is a module in `modules[]` or the Subject of a `create` row, whose baseline values are `absent`. A target on a new module is allowed (FR-19, FR-24), as in the requirements' option C example, `Ca Paramore.Brighter.Outbox.Relational >= 1`. Its rationale says the module is absent at baseline, and check reports its baseline value as `absent`. A module that a `merge` row merges away is never a subject, because the after record cannot hold it.
- A type subject has a value for that metric in the record: an entry in `seams[]` for `hooks`, an entry in `test_constructions[]` for `test-constructions`. A target on a type that the refactoring creates is never written (FR-19).
- Targets anticipate the forwarding reference. A forwarded move adds an origin-to-destination edge when none exists, which raises the origin's Ce and the destination's Ca (C-4).
- No two rows share metric, subject and comparator (FR-19).
<!-- routing-text:modules-target-form:end -->
