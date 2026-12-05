---
id: 0096-modules-check
title: "Modules Check: Comparison, Target Judgement, Module Smells and Follow-ups"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-11-25
summary: "/refactor:modules-check lists MS-8 candidates with a new lexical API diff script (modules_api_diff.cs, whose candidates the main agent classifies under FR-16), measures the working tree into after.json, and judges the comparison, targets (MET/MISSED/FAULT, then INTERIM) and MS-1 to MS-7 from the two records through ADR 0093's map. check.md is written only after its draft passes checklist C1 to C12; then /refactor:smells runs unmodified through the Skill tool and the module smells are scheduled with smells' four options."
tags:
  - "meta"
  - "workflow"
  - "testing"
---

# 0096. Modules Check: Comparison, Target Judgement, Module Smells and Follow-ups

Date: 2026-11-25

## Status

Accepted

## Context

A maintainer who has carried out a module refactoring needs to know three things: did the numbers move as the evaluation said they would, did the change break a public API that users implement, and what is left to do. `/refactor:modules-check` answers them. Today nothing does. `/refactor:smells` reads a diff for Fowler's smells but knows nothing about module boundaries or the public-API rule. An agent that reads a diff by eye misses the API breaks that matter most: a method removed from an interface has no `public` on its line, and a signature that spans three lines shows only one changed line in a hunk. Two megabyte-sized measurement records cannot be compared by reading them either. So a check written as free prose would report "no breaks" and "targets met" on evidence nobody could reproduce.

**Parent Requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**Scope**: This ADR decides one thing — **what `/refactor:modules-check` does once its route checks pass: how it compares the after record with the baseline record and the targets, how it finds module smells MS-1 to MS-8 (with a new API diff script for MS-8), what `check.md` holds, and how it schedules follow-ups**. It discharges these requirements:

- FR-24, except the route half — the stale-baseline and schema stops (P2 and P7), scope resolution to a scope base and scope head, the single measurement into `after.json`, the four sections of `check.md` and their forms, target judgement with `MET`, `MISSED`, `FAULT` and `INTERIM`, the run of `/refactor:smells` through the Skill tool, and the scheduling question with its `tasks.md` append.
- FR-25 — the detection rule for each of MS-1 to MS-8, the matching of a pre-existing cycle (MS-4) and of a namespace change (MS-7), and MS-8's API diff script with the main agent's FR-16 classification.
- FR-26, check's row — `check.md` and `after.json` are overwritten in place, and `tasks.md` is appended to only on approval.
- FR-19, judgement half — how each target row is judged against the two records through ADR 0093's metric map.
- NFR-1, contributing — `## Comparison` and `## Targets` as deterministic functions of the records, and the judgement line on `## Module smells`.
- NFR-3, contributing — check's writes on every path.
- NFR-5, contributing — MS-8's classification and the report run in the main agent, with no sub-agent.
- NFR-6, contributing — check's front matter, and the API diff script's one allow-list entry, the third of the three that NFR-6 and AC-59 allow.
- NFR-10, contributing — every count in `check.md` is a field of a named record, checked by C3 and C10.
- C-12 — the appended phase's consent and its statement that the earlier approval does not cover it.
- Acceptance criteria AC-37 (the `## Inputs` part), AC-45, AC-46, AC-47, AC-48, AC-54, AC-55 (check's part), AC-64 (the `check.md` half), AC-65 (check's part), AC-66, AC-69, AC-79 (check's part) and AC-80.

This ADR deliberately does not decide these things:

- Check's resolver handling and preconditions, rungs K1 to K7, and the hand-over at K8. ADR 0094 decides them, along with the measurement-run block that check copies and its `{out}` of `"specs/{dir}/after.json"`.
- The measurement record's schema, the measurement script's CLI and exit statuses, and the map from target metric names to record fields. ADR 0093 decides them. This ADR reads the record and adds nothing to it.
- The target row's grammar, the module card form and the `## Moves` form, and the `**Commit**`, `**Record**` and `**Verdict**` lines. ADR 0095 decides them. MS-3 reads the cards' Allowed dependencies, MS-6 reads `## Moves`, and `## Inputs` reads the three lines.
- `/refactor:smells` itself. Check runs it unmodified (FR-24, NFR-4).

### Terms

These words have the meanings that [requirements § Definitions](../../specs/0039-refactor-modules/requirements.md#definitions) gives them: **baseline record**, **after record**, **measurement record**, **target**, **module smell**, **module card**, **marked type**, **baseline-marked**, **unmarked type**, **public API**, **edge**, **I** and **modules spec**. FR-24 defines **comparable metrics**. [0094 § Terms](0094-refactor-modules-flow-commands-and-gate.md#terms) defines **flow check** and **working record**. [0095 § Terms](0095-modules-evaluation-document.md#terms) defines **citation**, **agent checklist** and **judgement line**. This ADR adds these words:

- **Scope base** and **scope head**: the two trees that the scope's diff compares. *The scope* states how each scope form sets them.
- **API candidate**: one changed declaration of a public, unmarked type that the API diff script reports. *The candidate kinds* lists them.
- **API diff script**: the new file-based app that finds API candidates. *The API diff script* states its contract.
- **Record diff**: the output of `diff baseline.json after.json`. *Reading the records* states how check uses it.
- **Check checklist**: checks C1 to C12, which the main agent runs on its draft of `check.md`. *The check checklist* states them.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0093 | the measurement script and the record it emits: CLI, outcomes and exit statuses, the lexical rules for every measured quantity and candidate, the JSON record schema, its test script and fixtures |
| 0094 | the `refactor-modules` flow, its seven command files and the gate: the slip, how each command resolves the route, `/refactor:modules-approve`'s run contract, re-run effects, and the generation of `requirements.md` |
| 0095 | the evaluation document: `evaluation.md`'s section set, module cards, the target grammar and the verdict rules |
| **0096** *(this one)* | `/refactor:modules-check`: comparing the after record with the baseline and targets, module smells MS-1…MS-8 (including MS-8's public-API change detection) and follow-up scheduling |

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### A check read by eye misses the breaks it exists to catch

| What check must answer | Reading by eye, as an agent reads a hunk | What goes wrong | What this ADR does |
| --- | --- | --- | --- |
| Did `Paramore.Brighter.Extensions.DependencyInjection`'s Ca fall from 16 to 10? | open two records of one to three megabytes each | no agent holds both, so a value is guessed or recounted | the record diff lists only the changed entries, and each value is read by ADR 0093's map |
| Is every target met while three tasks are still open? | compare the after value with the target | a half-done refactoring reads as `MISSED`, or as `MET` by chance | every `MET` and `MISSED` becomes `INTERIM`, and the line says how many tasks are open |
| Was a method removed from an unmarked interface? | the hunk shows `-    void Spin(int times);` | the line has no access modifier, so a search for `public` misses it | the API diff script compares each type's members by token, and interface members are public by default |
| Did a three-line signature change? | the hunk shows one changed line, `long times,` | the declaration's name is not on any changed line | the script joins each declaration into one token sequence |
| Was an abstract member added to a public class? | the hunk shows `+    public abstract void Reset();` | it reads as an addition, which FR-16 permits | the script reports it as an abstract addition, which FR-16 forbids |
| Did a type only move to another file? | the hunk shows a deleted file and an added file | it reads as a removal | the script merges declarations by type identity, so a file move is no change |
| Is the review about the tree that was measured? | assume so | a range scope reviews the range, while the measurement is always of the working tree | `## Inputs` says so (AC-54) |

Three consequences follow from the table:

- The numbers must be read from the records by a rule, and only the entries that changed are worth reading.
- MS-8 must compare declarations, not lines. That needs a lexer, and a lexer is a script, not a prompt.
- A judgement about an API break needs a person-readable classification with evidence. The script can find every candidate, but only the agent can say which ones FR-16 forbids.

The mechanism behind the failures is the diff hunk. A hunk shows changed lines, not changed declarations, and a record is too large to read except by search.

### The forces

- **The measurement record holds nothing else.** FR-3 limits the record to FR-4 to FR-13's quantities, and ADR 0093 fixes its CLI, so MS-8's detection cannot live in the measurement script.
- **The scope decides the review, never the measurement.** FR-24 measures the working tree for every scope form, and MS-8 and `/refactor:smells` review the scope's changes.
- **The breaks hide from line searches.** AC-47 names an interface member with no access modifier and a multi-line signature as cases that must fire.
- **No Roslyn and no analyzer.** C-8 rules out Roslyn, and the Out of Scope list rules out `Microsoft.CodeAnalysis.PublicApiAnalyzers`.
- **MS-8's classification and the report run in the main agent** (NFR-5), as `/refactor:smells` runs. Check launches no sub-agent.
- **`/refactor:smells` runs unmodified, in a fixed order.** `check.md` is written first, smells runs second, and the module-smell question comes last (AC-54).
- **Check writes three things.** NFR-3 allows `after.json`, `check.md` and an approved `tasks.md` append. Files under `.work/` are not writes in that sense.
- **The records are large and line-per-entry.** ADR 0093 writes one entry per line so that agents read by search, and the record is deterministic and sorted.
- **`dotnet run` owns exit status 1 and may write to standard output.** A recompile writes compiler warnings there (`show_me_facts.cs:356-375` writes its ledger to a file for this reason, ADR 0072).
- **File-based apps cannot share code** without a project file (ADR 0092), so a second script cannot call the measurement script's lexer.
- **`.tasks-approved` freezes `tasks.md`** (C-12). An append needs the user's consent and a statement that the earlier approval does not cover it.

## Decision

**`/refactor:modules-check` measures once into `after.json`, runs a new deterministic API diff script over the scope's diff to list public-API candidates, judges the comparison, the targets and module smells MS-1 to MS-8 from the two records and the candidates, writes `check.md` only after its draft passes a numbered checklist, then runs `/refactor:smells` unmodified and schedules the module smells with smells' four options.**

Check is a pipeline in the main agent. Two scripts count and find. The measurement script measures the working tree. The new API diff script compares each changed type's declarations between the scope base and the scope head and reports every change to a public, unmarked type's surface. It reports and never classifies. The main agent reads only the changed entries of the records, by `diff` and by search, applies one rule per metric, per target and per smell, and classifies each API candidate under FR-16 with `file:line` evidence. `check.md` has four fixed sections with forms given by example, after ADR 0078. The agent checks its own draft against twelve checks and writes nothing that fails. Then `/refactor:smells` runs through the Skill tool, and last of all the user schedules the module smells.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant U as User
    participant CK as modules-check, main agent
    participant AD as modules_api_diff.cs
    participant MS as modules_measure.cs
    participant SD as spec directory
    participant WK as .work/modules
    participant SM as refactor smells
    Note over CK: ADR 0094's K1 to K7 passed, K8 hands over
    CK->>SD: read evaluation.md targets, cards, moves, Commit, Record, Verdict
    CK->>SD: SHA-256 of baseline.json against the Record line
    CK->>CK: resolve the scope to a scope base and scope head
    opt unless a paths scope has no path that lies under src/
        CK->>AD: --out, --baseline, --base, optional --head, a --path per scope path under src/
        AD->>WK: api-candidates.json
    end
    CK->>MS: the measurement-run block, out after.json
    MS->>SD: after.json
    CK->>SD: diff baseline.json after.json, then Grep each entry
    CK->>CK: comparison, targets, MS-1 to MS-7, classify each API candidate
    CK->>CK: run C1 to C12 on the draft, redraft once
    CK->>SD: write check.md
    CK->>SM: Skill refactor smells, with the same argument
    SM-->>U: its own report and scheduling question
    CK->>U: module-smell scheduling question
    U-->>CK: add to tasks.md
    CK->>U: the exact text of the new phase
    CK->>SD: append the phase to tasks.md, no commit
```

#### The check procedure

After ADR 0094's K8, check applies these steps in order. A step that stops prints its message and runs no later step.

| # | Step | Stops with | Writes |
| --- | --- | --- | --- |
| P1 | Read `evaluation.md`: the `## Targets` rows, every card's Allowed dependencies under `## Module cards`, the `## Moves` rows, the `**Commit**` and `**Record**` lines of `## Baseline`, and the `**Verdict**` line of `## Verdict`. Then, for the bypass text of `## Inputs`' **Verdict** field, `test -f` whether `.evaluation-approved` exists, and, when the verdict is not `GO` and `requirements.md` exists, Grep the date on its `**Evaluation verdict**` line. When `requirements.md` is absent, no date is read | — | nothing |
| P2 | First compute the SHA-256 of `baseline.json` with `shasum -a 256`, or `sha256sum` where `shasum` is absent, and compare it with the `**Record**` digest. Only when they match, Grep the record's `schema_version` | the stale-baseline message, or the schema message | nothing |
| P3 | Resolve the scope to a scope base, a scope head and paths, and map each scope path to its pathspec by *The scope*'s `src/` rule | the scope message | nothing |
| P4 | Read the interim state: whether `tasks.md` exists, and its counts of open and all top-level tasks | — | nothing |
| P5 | Record the working-tree state, `git status --porcelain -- src tests`, and `git rev-parse HEAD` | — | nothing |
| P6 | Prepare `.work/modules/` by the measurement-run block's two preparation steps, then run the API diff script into `.work/modules/api-candidates.json`, with one `--path` per pathspec that P3's `src/` rule gave. For a paths scope in which no path lies under `src/`, skip this step: the script does not run, and MS-8 has no candidates | the API diff tooling-fault message | `.work/modules/api-candidates.json`, and `.work/.gitignore` when absent; nothing when the step is skipped |
| P7 | Run the measurement-run block with `{out}` as `"specs/{dir}/after.json"`. On exit 0, compute the SHA-256 of `after.json` with `shasum -a 256`, or `sha256sum` where `shasum` is absent, as P2 does, then Grep `after.json`'s `schema_version` | the block's no-modules or tooling-fault message, or the schema message | `after.json`, only on exit 0 |
| P8 | Build `## Comparison` and `## Targets` from the record diff and the target rows | — | nothing |
| P9 | Apply MS-1 to MS-7 to the records and `## Moves`. Classify each API candidate under FR-16 by reading its declaration | — | nothing |
| P10 | Draft `check.md`. Run C1 to C12. On any failure, redraft once and run them again | the checklist stop | nothing |
| P11 | Write `check.md`, replacing any previous one | — | `check.md` |
| P12 | Run `/refactor:smells` through the Skill tool, with check's argument exactly as given | — | whatever smells writes, which is smells' own write (NFR-3) |
| P13 | When `## Module smells` lists at least one finding, re-read `tasks.md`, and ask the scheduling question. Otherwise end | — | on approval, the `tasks.md` append |

The API diff runs before the measurement so that a failure of either script leaves the tracked tree unchanged. P6's file is ignored, and P7 writes nothing on any exit other than 0, as ADR 0093's atomic write guarantees.

These invariants read off the procedure:

- No step before P7 writes a tracked file, so every stop before P7 leaves `git status --porcelain` unchanged.
- `check.md` is written only after its draft passes C1 to C12, and only after `after.json` is complete. `check.md` records the SHA-256 of the `after.json` it describes, so a stop at P10 shows as a digest mismatch between the new `after.json` and the old `check.md`.
- `/refactor:smells` runs only after `check.md` is written, and the module-smell question is asked only after smells returns (AC-54).
- No step edits a file under `src/` or `tests/`, and no step commits.

The stop messages are:

```
Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate before checking. Nothing was written.
```

```
Spec {dir}'s {file} is a measurement record of schema version {version}, and /refactor:modules-check reads version 1. Nothing was written to check.md.
```

```
Could not resolve the scope {argument}: {git's first error line}. Nothing was written.
```

```
/refactor:modules-check could not run the API diff script (.claude/commands/refactor/modules_api_diff.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script, git or the .NET SDK.
```

```
Check stopped: the drafted check.md still fails checks {ids} after one revision, so check.md was not written. after.json was replaced; re-run /refactor:modules-check.
```

`{outcome}` follows ADR 0094's mapping: `usage error` for `2`, `internal fault` for `70`, `candidates do not parse` for an unreadable file, and `exited {n}` otherwise. `{recorded}` is `none` when the `**Record**` line is absent. The schema message names `baseline.json` at P2 and `after.json` at P7.

#### The scope

The argument grammar is `/refactor:smells`' four forms (FR-24). Check resolves each form to commit shas with `git merge-base` and `git rev-parse --verify`, because the API diff script takes shas and never parses a range.

| Argument | Scope base | Scope head | Paths |
| --- | --- | --- | --- |
| none | `git merge-base HEAD master` | the working tree | — |
| a ref | the ref's commit | the working tree | — |
| a range `{base}..{head}` | `{base}`'s commit | `{head}`'s commit | — |
| one or more paths | `git merge-base HEAD master` | the working tree | the paths; the API diff script gets only the pathspecs of those that lie under `src/` |

Check tells the forms apart in this order. An argument containing `..` is a range. Otherwise a single argument that `git rev-parse --verify --quiet {arg}^{commit}` resolves, and that is not an existing path, is a ref. Otherwise the arguments are paths. When a single argument both resolves to a commit and is an existing path, check asks which is meant before it runs anything. `/refactor:smells` states no such rule, and this spec does not edit it (NFR-4).

When the scope head is the working tree, the review includes uncommitted and untracked files under `src/`. For a paths scope, check applies the **`src/` rule** to each path, after making it relative to the repository root and removing a leading `./`:

- `src`, `src/` and `./src` normalise to `src/`, which is the pathspec.
- A path inside `src/`, such as `src/Paramore.Brighter/` or `./src/Paramore.Brighter/CommandProcessor.cs`, passes as given, normalised the same way.
- A path that is an ancestor of `src/`, such as `.`, maps to the pathspec `src/`.
- Any other path, such as `tests/` or `docs/`, is dropped from the API diff, and still goes to `/refactor:smells`.

A scope path **lies under `src/`** when the rule gives it a pathspec. Check passes those pathspecs, and only those, to the API diff script as `--path` values, and passes every path, unchanged, to `/refactor:smells`, which takes the same argument. When no scope path lies under `src/`, check does not run the API diff script, MS-8 has no candidates, and `## Inputs` carries the line `- **MS-8 caveat**: No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates.` The script's path check stays as a guard, and accepts exactly the pathspecs the rule produces. A paths scope with no changes gives no API candidates. `/refactor:smells` then reads the files themselves, as its own Phase 1 says, and MS-8 has nothing to review. The measurement is of the working tree in every row.

#### Reading the records

The main agent never reads a whole record. It reads two things:

1. The record diff, `diff "specs/{dir}/baseline.json" "specs/{dir}/after.json"`. Both records are sorted and written one entry per line (ADR 0093), so every `<` line is a baseline entry that changed or went, and every `>` line is an after entry that changed or arrived. An unchanged entry never appears.
2. One entry at a time, by Grep: `"name":"{module}"` in `modules[]`, `"identity":"{identity}"` in `types[]`, `seams[]` and `test_constructions[]`, `"from":"{module}"` in `edges[]`, and the `totals` line.

A value is always the field that ADR 0093's metric map names, copied exactly as the record writes it. The main agent compares values and subtracts them, and it never recounts anything.

#### The comparison

`## Comparison` has one row for each comparable metric and subject whose value differs between the two records, and one row for each target's metric and subject, whether or not it differs. Each row holds subject, metric, baseline, after and delta.

- A module present in one record only gives a row for each of its seven module metrics, with `absent` on the other side.
- A seam present in one record only gives a `hooks` row with `absent` on the other side.
- For `test-constructions`, an absent entry and a count of 0 compare as equal. A class that the refactoring creates and that no test constructs therefore gives no row.
- A declaration that only moved to another file or line changes `types[].declarations` and no comparable metric, so it gives no row.
- Delta is the after value minus the baseline value, signed and in the record's number format, for example `-6`, `+0.12` or `-1.5`. It is `0` for an equal target row, and `—` when either side is `absent` or `null`.

The rows are ordered: module subjects by name ordinally, each in FR-19's metric order; then type subjects by identity ordinally, `hooks` before `test-constructions`; then `total` rows as `edges`, `CT`, `cycles`, `InternalsVisibleTo`. The order and every cell are functions of the two records and the targets, so two checks of the same records give the same table (NFR-1).

#### The target judgement ladder

Each target row of `evaluation.md`'s `## Targets` gives one row of check's `## Targets`, in the same order, with its metric, subject, comparator and value copied exactly (AC-65). The first rung that applies decides the outcome.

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

A module subject absent from the baseline record is allowed, because a target may name a new module (FR-19). Its baseline cell is `absent`, and J7 judges it on the after value (AC-79). J6 follows FR-24: a type that the refactoring removed, hid or sealed has no after value, and a `hooks` target such as `<= 10` is then met. J3 applies ADR 0093's risk that one identity can name two seams. A target that cannot say which seam it means cannot be judged.

The interim counts come from two searches. `{m}` is `grep -cE '^- \[[ xX!]\]'` over `tasks.md`, the top-level task lines in the form `/spec:tasks` writes. `{n}` is `grep -cE '^- \[[ !]\]'`. The counts include any phase that `/refactor:smells` or an earlier check appended, because those are tasks too. When J8 applies, the first line under `## Targets` is exactly one of these:

```
Interim check: {n} of {m} tasks not complete
```

```
Interim check: no tasks.md
```

#### The module smells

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

MS-1 to MS-7 read the records and `evaluation.md` only, so they are mechanical and the scope does not affect them. MS-3 and MS-6 read `evaluation.md` whatever the ADRs say, because the evaluation is the only authority for cards and moves (AC-66). MS-8 reads the scope's API candidates and is the one judged smell.

Three rules keep the list free of duplicates and silent drops:

- A cycle whose module set differs from every baseline cycle is new. When it shares modules with a baseline cycle, its Evidence says so.
- A type that MS-7 reports and that also has a `type-removed` API candidate gets one finding. Its title names both ids, and its Evidence carries the candidate's classification.
- Each API candidate is accounted for exactly once: as an MS-8 finding, inside an MS-7 finding, or as one line of **Worth a look** naming its FR-16 class and its evidence. Candidates whose type the baseline record does not hold appear in **Worth a look** as one line listing them.

An `unmarked-break` that `evaluation.md`'s `## Public API impact` already lists is still an MS-8 finding. Its Evidence names the evaluation row, so a reviewer sees that the break was planned and approved, possibly against the verdict.

#### Scheduling

When `## Module smells` lists findings, check asks with `AskUserQuestion` after `/refactor:smells` has returned. It offers smells' four options for the module-smell findings:

1. **Run now with `/refactor:tidy-first`.** Check prints the exact command for each small or medium structural finding and runs none of them.
2. **Add to `tasks.md`.** Offered only when `tasks.md` exists. Check never creates it.
3. **Record only.** The findings stay in `check.md`, and nothing else changes.
4. **Skip** individual findings.

When `.tasks-approved` exists, the question says that an appended phase is not covered by the earlier approval (C-12). A finding whose title already appears in an earlier `Module refactoring` phase is marked `already scheduled in Phase {k}` in the question.

On option 2, check re-reads `tasks.md`, because `/refactor:smells` may have appended a phase. It drafts the new phase, shows the exact text, and appends it with one edit only after the user approves the text. It never commits.

```markdown
## Phase 7: Module refactoring

*Scheduled by `/refactor:modules-check` against the current branch on 2026-12-02.*

- [ ] **42. STRUCTURAL: Remove the ProjectReference from Paramore.Brighter.Outbox.MsSql to Paramore.Brighter.Extensions.DependencyInjection to remove MS-3**
  - Smell: MS-3 Reference outside allowed dependencies — `src/Paramore.Brighter.Outbox.MsSql/Paramore.Brighter.Outbox.MsSql.csproj:16`
  - Refactoring: Remove the ProjectReference
  - Run with: `/refactor:tidy-first remove the ProjectReference from Paramore.Brighter.Outbox.MsSql to Paramore.Brighter.Extensions.DependencyInjection`
- [ ] **43. DOC: Decide the public API change to Acme.IWidget::Spin(int), MS-8**
  - Smell: MS-8 Public API change on an unmarked type — `src/Acme/IWidget.cs:12`
  - Decision: restore the member, or record the break and its version in an ADR with `/adr`
```

| Field | Form | Rule |
| --- | --- | --- |
| heading | `## Phase {N}: Module refactoring` | `N` is one above the last `## Phase` heading in the file, after any phase `/refactor:smells` appended (AC-48) |
| provenance | `*Scheduled by `/refactor:modules-check` against {scope} on {date}.*` | `{scope}` is the argument as given, or `the current branch` when there is none. `{date}` is `date +%Y-%m-%d` |
| task number | one above the last task number in the file | counts any task `/refactor:smells` added |
| tag | `DOC` for a finding of Kind `public API change`, else `STRUCTURAL` | FR-24 |
| `Run with` | a `/refactor:tidy-first` command | `STRUCTURAL` tasks only |

### Where the pieces live

```mermaid
flowchart LR
    subgraph REF[".claude/commands/refactor/"]
        CK["modules-check.md<br/>new, procedure from this ADR"]
        AD["modules_api_diff.cs<br/>new"]
        ADT["modules_api_diff_tests.cs<br/>new"]
        MS["modules_measure.cs<br/>new, ADR 0093, unchanged here"]
        SM["smells.md<br/>unchanged"]
        RD["README.md<br/>flow section, ADR 0094"]
    end
    subgraph FIX[".claude/test-fixtures/modules-api-diff/"]
        FX["base and head trees per case<br/>new"]
    end
    subgraph SCRATCH[".work/tests/, ignored"]
        REPO["scratch git repositories"]
    end
    subgraph SPEC["specs/NNNN-modules-slug/"]
        EV["evaluation.md, ADR 0095"]
        BJ["baseline.json"]
        AJ["after.json"]
        CM["check.md"]
        TK["tasks.md"]
    end
    subgraph WORK[".work/modules/, ignored"]
        AC["api-candidates.json"]
    end
    subgraph CONF[".claude/"]
        SET["settings.json<br/>changed, one entry"]
    end
    CK -->|runs| AD
    CK -->|runs| MS
    CK -->|"Skill, same argument"| SM
    CK -->|reads| EV
    CK -->|"diff and Grep"| BJ
    CK -->|"diff and Grep"| AJ
    CK -->|writes| CM
    CK -->|"appends, on approval"| TK
    CK -->|reads| AC
    AD -->|"reads types"| BJ
    AD -->|writes| AC
    MS -->|writes| AJ
    ADT -->|copies| FX
    ADT -->|builds| REPO
    ADT -->|runs| AD
    SET -->|permits| AD
    RD -->|documents| AD
```

Dependencies point from the command to the scripts and documents it uses. The API diff script reads only `baseline.json`'s `schema`, `schema_version` and `types[]` and the git objects of the scope, or the working tree when there is no `--head`. It knows nothing of `check.md`, the evaluation or the measurement script. `/refactor:smells` knows nothing of check: check passes it the argument it was given, and smells does what it always does.

### Key Components

#### The roles, and what each is responsible for

The roles from *Invocation* to *Candidate writer* are types inside `modules_api_diff.cs`. The last three are inside `modules_api_diff_tests.cs`.

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Runs the check | the main agent of `modules-check.md` | Runs P1 to P13; reads the records by diff and search; drafts `check.md`; asks the scheduling question | doing | both scripts, `/refactor:smells` |
| Judges the targets | the target judgement ladder (`modules-check.md`) | Decides `MET`, `MISSED`, `FAULT` or `INTERIM` for each target | deciding | ADR 0093's metric map |
| Detects module smells | the MS rules (`modules-check.md`) | Decides which records' entries are MS-1 to MS-7 findings | deciding | `evaluation.md`'s cards and moves |
| Classifies API candidates | the main agent, under FR-16 | Decides each candidate's FR-16 class from the declaration it reads, with `file:line` evidence | deciding | the API diff script's output |
| Validates the report | the check checklist, C1 to C12 (`modules-check.md`) | Decides whether a draft may be written | deciding | both records, the candidates |
| Holds the result | `check.md` (spec directory) | Knows the comparison, the outcomes, the smells and the inputs of one check | knowing | — |
| Holds the after numbers | `after.json` (ADR 0093's record) | Knows every measured value of the working tree at check time | knowing | — |
| Reads the command line | `Invocation` | Parses the options; confines the output path; checks the repository root | deciding | — |
| Finds the scope's files | `ScopeFiles` | Lists the changed `src/**/*.cs` files between the scope base and scope head, and reads each side's text | doing | `git` |
| Tokenises C# | `CSharpLexer` | Turns text into code tokens; a copy of ADR 0093's lexer | doing | — |
| Scans surfaces | `SurfaceScanner` | Reads one file's tokens into type surfaces | doing | `CSharpLexer` |
| Holds one type's surface | `TypeSurface` | Knows a type's header, modifiers, base list, attributes, members and nested types on one side | knowing | — |
| Filters by the baseline | `BaselineFilter` | Decides whether a type is public and unmarked in the baseline record | deciding | `baseline.json` |
| Compares surfaces | `SurfaceComparer` | Decides which differences between two surfaces are candidates, and of which kind | deciding | `TypeSurface` |
| Writes the candidates | `CandidateWriter` | Sorts and writes the candidates atomically, one per line | doing | — |
| Builds a scratch repository | `ScratchRepository` | Commits a fixture's base tree, lays its head tree over it, and optionally commits it | doing | `git` |
| Runs the script | `ApiDiffRun` | Runs the API diff script as a child; captures its exit status, standard error and output | doing | — |
| Checks a result | `Check` rows | Decide each assertion and print a `FAIL` line for each failure | deciding | `ApiDiffRun` |

The split that matters most is between the API diff script and the main agent. The script decides only what changed: it has a rule for every kind of candidate and no idea whether a change is allowed. The agent decides only what each change means under FR-16. A missed candidate is a script defect, which a fixture catches. A wrong class is a judgement, which the candidate's evidence lets a reviewer check.

#### The API diff script

```
dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline specs/{dir}/baseline.json --base {sha} [--head {sha}] [--path {path}]...
```

The current directory is the repository root. `--out` comes first so that the allow-list entry can fix its value.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Invocation.Parse(args)` | `--out` once, `--baseline` once, `--base` once, `--head` at most once, `--path` any number of times, in any order | an `Invocation` with paths made absolute | usage error when an option is missing, repeated, unknown or has no value |
| output check | `--out` | — | usage error when the path does not end in `.json`, its parent does not exist, it names a directory, or it is outside `{cwd}/.work/modules/` |
| root check | the current directory | — | usage error when `git rev-parse --show-toplevel` fails or names another directory |
| path check | each `--path` | the pathspecs | usage error when a path, made relative to the repository root with a leading `./` removed, is neither `src/` nor a path inside `src/`, so that it accepts exactly the pathspecs check's `src/` rule produces (*The scope*) |
| baseline check | `--baseline` | the `types[]` entries | usage error when the file is missing, does not parse, or its `schema` is not `refactor-modules-record` or its `schema_version` is not `1` |
| revision check | `--base`, `--head` | commit shas | usage error when `git rev-parse --verify --quiet {rev}^{commit}` fails |
| `ScopeFiles.Changed()` | the shas and paths | each changed `src/**/*.cs` path and its status | internal fault when a `git` command fails |

| Outcome | Exit status | Writes | Standard error |
| --- | --- | --- | --- |
| success | `0`, with or without candidates | the output file, replaced atomically | zero or more `modules-api-diff: warning {path}:{line}: {text}` lines |
| usage error | `2` | nothing | `modules-api-diff: usage: {reason}`, then the usage line |
| internal fault | `70` | nothing; a previous output is unchanged | `modules-api-diff: fault: {exception type}: {message}`, naming the `git` command when one failed |
| any other status | `1` from `dotnet run`, `127` from a missing `dotnet`, or a runtime abort | nothing | whatever the toolchain wrote |

The statuses follow ADR 0093's vocabulary. Status 3 is unused, because the script has no "no modules" outcome: an empty scope is a success with no candidates. The script writes nothing to standard output (ADR 0072).

The script runs `git`, which ADR 0093's measurement script may not. FR-3's ban on `git` binds the measurement script, and a diff between two commits cannot be read any other way. Every `git` command it runs reads only:

- `git rev-parse --show-toplevel`, for the root check
- `git rev-parse --verify --quiet {rev}^{commit}`, for the revision check, once per `--base` and `--head`
- `git diff --name-status -z --no-renames {base} [{head}] -- {pathspecs}`
- when there is no `--head`, `git ls-files --others --exclude-standard -z -- {pathspecs}` for untracked files
- `git show {rev}:{path}` for a file at the scope base, or at the scope head of a range
- the working-tree file, read directly, when there is no `--head`

`{pathspecs}` is the `--path` values, and only those, when at least one `--path` is given, and `src/` when none is. Git treats several pathspecs as a union, so passing `src/` beside the paths would list every change under `src/`. The path check keeps every pathspec inside `src/`, so the paths can only narrow the scope.

#### The candidate file

The output follows ADR 0093's layout: an indented top-level object, one compact entry per line, UTF-8 without a BOM, LF endings and a final LF, sorted ordinally.

```json
{
  "schema": "refactor-modules-api-candidates",
  "schema_version": 1,
  "scope": {"base":"3f2c…","head":null,"paths":[]},
  "files": [
    {"path":"src/Acme/IWidget.cs","status":"modified"}
  ],
  "not_in_baseline": [
    "Acme.Gadget"
  ],
  "candidates": [
    {"kind":"member-removed","type":"Acme.IWidget","member":"method Spin(int)","before":"void Spin(int times);","after":null,"base":{"path":"src/Acme/IWidget.cs","line":12},"head":null}
  ]
}
```

| Field | Holds | Sorted by |
| --- | --- | --- |
| `scope` | `base` sha, `head` sha or `null` for the working tree, `paths` as given | — |
| `files[]` | each changed or untracked `src/**/*.cs` path the script read, and `modified`, `added` or `deleted` | `path` |
| `not_in_baseline[]` | identities of types public at the scope base whose identity the baseline record does not hold | ordinal |
| `candidates[]` | `kind`; `type`, the identity, with `+` before a nested type's name; `member`, the member key or `null`; `before` and `after`, the normalised declaration text for a member kind, the text *The candidate kinds* gives for a type-level kind, or `null`; `base` and `head`, a `{path, line}` or `null` | `type`, then `member`, then `kind` |

A member key is the member's kind, its name with a backtick arity for a generic method, and its parameter types: `method Spin(int)`, `ctor .ctor(string,int)`, `indexer this[int]`, `property Count`, `event Changed`, `field Name`, `operator ==(Foo,Foo)`, `enum-member Red`. A declaration's normalised text is its tokens after its attribute lists, with one space before a word-like token (an identifier, keyword or literal) that follows a word-like token or a `>`, `]` or `?`, one after each comma, and no other spaces, with string and character literals written as `"…"`: `void Spin(int times);`, `public void Turn(int degrees, IDictionary<string, int> labels)`, `string? Find(int[] ids)`, `<T> where T:class, new()`. A type header part and a base-list entry are written the same way. A property's or indexer's text ends with its accessor list, without attributes or bodies, each accessor written as its modifiers and keyword followed by `;`: `int Count { get; private set; }`. An accessor with a body reads the same as one without, and an expression-bodied property or indexer reads as a `get` alone, so `string Label => Name;` and `string Label { get => Name; }` both read `string Label { get; }`. An added or removed accessor, or a changed accessor modifier, therefore changes the text. A member key's parameter types carry no spaces: `method Merge(Dictionary<string,int>)`. A tuple in a parameter type is written as its element types alone, since element names are not part of the type: `(int a, int b) at` gives `(int,int)` and `List<(int x, int y)> points` gives `List<(int,int)>`. A key's kind and name, which pairing compares, is the key up to its last bracketed group, so a conversion's target is part of its name: `operator implicit (int,int)(Money)` names `operator implicit (int,int)`. A location's line is the line of the declaration's first token after its attributes, so a multi-line signature reports its first line.

The file is a transient input, not a record. It lives in the working directory, ADR 0094's self-ignoring `.work/modules/`, and a re-run overwrites it. Suggest's closing question may delete it with the rest of the directory.

#### The candidate kinds

| Kind | Fires when, for a type that passes the baseline filter |
| --- | --- |
| `type-removed` | the identity has declarations at the scope base and none at the scope head |
| `type-module-changed` | the set of `src/{module}/` directories that hold its declarations differs |
| `type-visibility-narrowed` | some declaration says `public` at the scope base and none does at the scope head, or a nested type loses `public` or `protected` |
| `type-modifiers-changed` | `sealed`, `static`, `abstract`, `readonly` or `ref` is added or removed, or the kind changes, for example `class` to `struct` |
| `type-header-changed` | the type-parameter list or its constraints differ, or a delegate's signature differs |
| `type-base-removed` | a base-list entry at the scope base is absent at the scope head, one candidate per entry |
| `interface-base-added` | an interface's base list gains an entry |
| `type-obsolete-error` | an `Obsolete` attribute whose arguments hold the token `true` is on the type at the scope head and not at the scope base |
| `member-removed` | a public-API member key at the scope base has no match at the scope head and is not paired |
| `member-signature-changed` | a key matches but the normalised text differs other than in modifiers; or exactly one base key and one head key of the same kind and name are unmatched, and they are paired |
| `member-modifiers-changed` | a key matches and its modifier set differs, including narrowing to an access that is not public API |
| `member-added-abstract` | a head key absent at the scope base is `abstract`, or is an interface member with no body |
| `member-obsolete-error` | as `type-obsolete-error`, on a public-API member |

Additions of non-abstract members, new public types and `[Obsolete]` without `true` give no candidate, because FR-16 permits them as `addition` and `deprecation`.

A type-level candidate's `member` is `null`. Its `base` and `head` are the type's first declaration on each side, in ordinal path order and then by line, or `null` on a side where it has none. Its `before` and `after` are these texts, each `null` where the table gives none:

| Kind | `before` | `after` |
| --- | --- | --- |
| `type-removed` | `null` | `null` |
| `type-module-changed` | the module directory names at the scope base, sorted ordinally and joined with `,` | the same, at the scope head |
| `type-visibility-narrowed` | the access modifiers the declarations carry, in the order `public`, `protected`, `internal`, `private`, `file`, then the kind and the name, joined with single spaces: `public class Widget` | the same, at the scope head |
| `type-modifiers-changed` | the tracked modifiers the declarations carry, in the order `abstract`, `sealed`, `static`, `readonly`, `ref`, then the kind and the name, joined with single spaces: `sealed class Widget` | the same, at the scope head |
| `type-header-changed` | the header parts, sorted ordinally and joined with single spaces | the same, at the scope head |
| `type-base-removed` | the base-list entry | `null` |
| `interface-base-added` | `null` | the base-list entry |
| `type-obsolete-error` | `null` | the access text, as for `type-visibility-narrowed`, at the scope head |

The modifiers of a partial type are the union over its declarations on that side.

#### The lexical rules

The script lexes each file it reads once, with a copy of ADR 0093's `CSharpLexer`. Comments and the text of string and character literals never reach the token stream, and numeric literals keep their text. The surface scanner then applies these rules:

- **Which files.** The changed and untracked `src/**/*.cs` files of the scope, plus, for each type they touch, every path in that type's baseline `types[].declarations`, read at both the scope base and the scope head. A partial type whose other declarations did not change is therefore read whole on both sides, so a modifier on an unchanged declaration is not reported as added. A file under a `bin` or `obj` segment, a name ending in `.g.cs`, `.g.i.cs`, `.designer.cs` or `.generated.cs`, or a file whose first five lines contain `<auto-generated`, is skipped, as in FR-7.
- **Which types.** Type declarations are found by ADR 0093's declaration-start rule. Identity is ADR 0093's type identity. A nested type's identity is its outer identity, then `+`, then its own name and arity. Declarations merge by identity across every file read on one side, so a type or member that moves between files is not a change.
- **The baseline filter.** A top-level type passes when its identity has a baseline `types[]` entry that is `public` and not `marked`. A nested type passes when its outermost type passes and it says `public` or `protected` at the scope base.
- **Which members.** A member at type scope is public API when its modifiers hold `public` or `protected`, without `private`. An interface member with no access modifier is public. Every enum member is public. A member whose name is qualified, such as `IDisposable.Dispose`, is an explicit interface implementation and is never public API.
- **Member headers.** A member header runs from the declaration start to the first `{`, `=>` or `;`, or the `=` of a field initialiser, at depth 0. Line breaks inside it are whitespace, which is how a multi-line signature becomes one declaration. A parameter's type is its tokens without its attributes, its name and its default value, keeping `ref`, `out`, `in`, `params`, `this` and `scoped`. A `<` or `>` in a default value is an operator, not a generic argument list, so `bool on = 1 < 2, int limit = 0` gives `bool` and `int`.
- **Operators.** An operator's key is `operator`, then `implicit` or `explicit` for a conversion, then `checked` for a checked form, then its symbol or conversion target with no spaces, then its parameter types: `operator --(Money)`, `operator >>>(Money,int)`, `operator checked +(Money,Money)`, `operator +=(Money)`, `operator ++()`, `operator implicit Cents(Money)`, `operator explicit checked string?(Money)`. A `>` before an operator's parameter list is part of its symbol, never the end of a generic argument list. An operator is qualified when `.` comes just before `operator`.
- **Parameter lists.** A method's parameter list is the first `(` at depth 0 that is not the header's first token, where `<` and `>` count toward depth as `(` and `)` do. So a tuple return type such as `(int a, int b) Pair(int x)` keys `method Pair(int)`, `Task<(int a, int b)> Pair(int x)` keys `method Pair(int)`, and `HashSet<(int, int)> Seen` is the field `field Seen`. A delegate's parameter list is found the same way, so `delegate Task<(int, int)> Probe(int x);` and `delegate (int, int) Pairer(int x);` declare `Probe` and `Pairer`.
- **Enum members.** An enum member runs from the first token after its attribute lists to its separating comma or the enum's closing brace, at depth 0. Its key is `enum-member` and its name, and its normalised text includes any `= value`, so `Red = 1` reads `Red=1` and a changed value is a `member-signature-changed`.
- **Primary constructors.** A primary-constructor parameter list is the member `ctor .ctor(…)`. Its text is the parameter list alone, such as `(int id, string owner)`, and its line is the line of its `(`. It is public API whenever its type is, since C# makes it `public`. A change to the type's header stays with `type-header-changed`.
- **`#if` groups.** These follow ADR 0093's rule: every branch is read, and the brace structure after a group is the first branch's.

The README's known-limitations list for the flow gains these items, which NFR-2 makes documentation, not defects:

- A change inside a string or character literal, such as an attribute message or a string constant's value, is not seen.
- Members that a source generator adds are not in any tracked file, so they are not seen.
- A member that differs between `#if` branches is read in both branches, so a change in one branch shows as one key removed and one added.
- Two overloads that change together cannot be paired, so they show as removals.
- Removing or reordering enum members can shift the implicit value of a later member. That shift is not seen: only a removal is reported.
- A type whose declarations the baseline record does not list, and whose unchanged partial declaration holds a modifier, can report that modifier as added.
- Extension members and other syntax newer than ADR 0093's lexer covers produce a warning with path and line and no candidate.

#### `/refactor:modules-check`

Front matter:

```yaml
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*), Bash(dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*), Bash(mkdir -p .work/modules), Bash(git status:*), Bash(git rev-parse:*), Bash(git merge-base:*), Bash(git diff:*), Bash(git log:*), Bash(git show:*), Bash(diff:*), Bash(grep:*), Bash(test:*), Bash(shasum:*), Bash(sha256sum:*), Bash(date:*), Bash(cat:*), Bash(ls:*), Read, Write, Edit, Grep, Glob, AskUserQuestion, Skill
description: Re-measure a modules spec, compare it with its baseline and targets, flag module smells, run /refactor:smells and schedule follow-ups
argument-hint: [base-ref | base..head | path...]
```

The `git` entries are `/refactor:smells`' own. `Write` writes `check.md` and `.work/.gitignore`, and `Edit` makes the one `tasks.md` append. `Skill` runs `/refactor:smells`. There is no `Agent`, because check launches no sub-agent (NFR-5).

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-check [scope]` | the active modules spec; `/refactor:smells`' argument forms | `.work/modules/api-candidates.json`, unless no scope path lies under `src/`; `after.json`; `check.md` when its draft passes C1 to C12; `/refactor:smells`' report; on approval, one appended phase in `tasks.md` | ADR 0094's K1 to K7; the stale-baseline, schema and scope messages; the API diff tooling-fault message; the measurement-run block's messages; the checklist stop. Each stop before P7 writes nothing tracked. A stop at P7 or later keeps the `after.json` that P7 wrote |

The file carries ADR 0094's copies of the flow-check and measurement-run blocks and ADR 0095's three form blocks, and the check-specific texts above. None of those texts is canonical elsewhere, so this ADR adds no registration.

#### The document's forms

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

The example is the requirements' option F, after every task is checked, so the `## Comparison` rows of the other five outbox modules are abridged. A finding in `## Module smells` takes `/refactor:smells`' finding format:

```markdown
### 1. MS-8 Public API change on an unmarked type — `src/Acme/IWidget.cs:12`
**Evidence**: `Acme.IWidget` is public and unmarked (`baseline.json#types[Acme.IWidget].marked`). The member `void Spin(int times);` is removed (API candidate `member-removed`, `method Spin(int)`). FR-16 class: unmarked-break.
**Refactoring**: Restore the member, or decide the break in an ADR before the next release.
**Kind**: public API change
**Size**: small
```

| Section | Field | Form | Read by | Rule |
| --- | --- | --- | --- | --- |
| skeleton | H1, H2s | `# Check`, then the four H2s in this order and no other H2 | C1 | FR-24 |
| `## Comparison` | a row | Subject, Metric, Baseline, After, Delta | C2, C3 | *The comparison*. Names follow ADR 0095's code-span convention, and `total` is bare |
| `## Targets` | the interim line | one of the two lines, alone, before the table | C6 | only when J8 applies |
| `## Targets` | a row | the evaluation row's four cells unchanged, then Baseline, After, Outcome | C4, C5; AC-65 | *The target judgement ladder* |
| `## Targets` | **Fault** lines | `- **Fault**: {metric} {subject}: {reason}` below the table, one per `FAULT` row | C5 | the reason names the rung |
| `## Module smells` | judgement line | the line above, first in the section | C7; AC-64 | NFR-1 |
| `## Module smells` | a finding | `### {n}. {id} {name} — `{path:lines}``, then **Evidence**, **Refactoring**, **Kind**, **Size** | C7, C8, C9; the scheduling question | ordered by smell id, then subject ordinally. Kind is `structural` or `public API change`. Size is `small`, `medium` or `large` |
| `## Module smells` | empty | `No module smells.` | AC-45 | — |
| `## Module smells` | **Worth a look** | `none`, or one list item per entry, each naming the candidate, its FR-16 class, its evidence and the question that would settle it | C9 | — |
| `## Inputs` | **Commit** | 40 hexadecimal digits | C11 | `git rev-parse HEAD` at P5 |
| `## Inputs` | **Working tree** | `clean`, or `dirty — {n} paths under src or tests` | C11 | `git status --porcelain -- src tests` at P5, before the measurement |
| `## Inputs` | **Scope** | the argument, or `none`, then the scope base sha and the scope head | C11 | *The scope* |
| `## Inputs` | **MS-8 caveat** | `No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates.` | C9; C11 | only for a paths scope in which no path lies under `src/` |
| `## Inputs` | **Range caveat** | `The measurement is of the working tree; MS-8 and /refactor:smells review the range.` | C11; AC-54 | only for a range scope |
| `## Inputs` | **Baseline**, **After** | the file name, its SHA-256 digest; for the baseline, the commit on ADR 0095's `**Commit**` line | C11 | the baseline digest is P2's and the after digest is P7's. The digests make a stale pair visible |
| `## Inputs` | **Verdict** | `{verdict}`; `{verdict} — bypassed at the gate on {date}`; `{verdict} — bypassed at the gate`; or `{verdict} — not yet approved at the gate` | C11; AC-37 | the verdict is ADR 0095's `**Verdict**` value. It is bypassed when it is not `GO` and `.evaluation-approved` exists. The date is the one on `requirements.md`'s `**Evaluation verdict**` line. When that file is absent the date is left out, which gives the third form |

#### The check checklist

The main agent runs every check on every draft and collects every failure before it acts.

| # | Check | Fails when |
| --- | --- | --- |
| C1 | Skeleton | the first line is not `# Check`, or the H2 headings are not exactly the four, in order |
| C2 | Comparison rows | a comparable metric and subject that differs in the record diff has no row; a target's metric and subject has no row; a row's values are equal and it is no target's; a row is duplicated; the order breaks *The comparison* |
| C3 | Comparison values | a Baseline or After cell differs from its record field by ADR 0093's map; `absent` is written where an entry exists, or the reverse; a Delta is wrong or in the wrong format |
| C4 | Target rows | the rows are not one per `evaluation.md` target row, in order, with Metric, Subject, Comparator and Value copied exactly |
| C5 | Target outcomes | an Outcome is not exactly one of `MET`, `MISSED`, `FAULT` and `INTERIM`; it disagrees with the ladder; a `FAULT` became `INTERIM`; a `FAULT` row has no **Fault** line |
| C6 | Interim line | the line is present when J8 does not apply, or absent when it does; its text differs from the two forms; `{n}` or `{m}` differs from the two counts |
| C7 | Smell form | the judgement line is missing or not first; a finding breaks smells' format; a Kind or Size is not a fixed value; **Worth a look** is missing |
| C8 | Mechanical smells | a firing of MS-1 to MS-7 that the records and `evaluation.md` support is missing; a finding has no such support; MS-4's pre-existing label or MS-7's namespace-change label or Kind disagrees with its rule |
| C9 | API candidates | when P6 ran, a candidate in the `api-candidates.json` that P6 wrote is not accounted for exactly once; P6 was skipped and the draft accounts for any API candidate, such as one in an `api-candidates.json` left by an earlier run; an MS-8 finding's class is not `unmarked-break`; a **Worth a look** entry for a candidate names no FR-16 class; when P6 ran, the file P6 wrote has a non-empty `not_in_baseline` and **Worth a look** does not list it |
| C10 | Citations and counts | a cited path does not exist or has fewer lines than the cited line; a cited record field does not resolve; a count in the document is not a record field (NFR-10) |
| C11 | Inputs | the commit, the working-tree state, the scope, either digest or the verdict differs from what P1, P2, P3, P5 and P7 read; the bypass text disagrees with what P1 read, including a date given when P1 read none; the range caveat is missing for a range or present otherwise; the MS-8 caveat is missing for a paths scope in which no path lies under `src/`, or present otherwise |
| C12 | Scope of claims | a finding names an id other than MS-1 to MS-8; a finding's title names a smell from `/refactor:smells`' catalogue |

There is one redraft. The main agent drafts `check.md` itself, because NFR-5 keeps MS-8 and the report out of a sub-agent. When a check still fails on the redraft, check prints the checklist stop and writes no `check.md`. It then runs neither `/refactor:smells` nor the scheduling question.

#### The test script and its fixtures

```
dotnet run .claude/commands/refactor/modules_api_diff_tests.cs
```

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| the test script | none; the current directory is the repository root | one `FAIL {row}: {message}` line per failed assertion, then a summary | exits `1` on any failure, on a missing fixture, or when the script does not run at all; otherwise `0` |
| `ScratchRepository` | a fixture case | a git repository in a fresh, uniquely named directory `.work/tests/{random}` under the repository root, which it locates from the script's own location, creating `.work/` and `.work/tests/` as needed and `.work/.gitignore` holding `*` when it is absent, with the case's `base/` tree committed, its `head/` tree laid over it, with files absent from `head/` deleted, and, for a range case, committed | a `git` failure is a `FAIL`. The directory is deleted in a `finally` |
| `ApiDiffRun` | the scratch root and the script's arguments | exit status, standard error, and the output's raw text and `JsonDocument` | output that does not parse is a `FAIL` |

The fixtures live under `.claude/test-fixtures/modules-api-diff/`, one directory per case. Each holds `base/` and `head/` trees under `src/`, a hand-written `baseline.json` holding only `schema`, `schema_version` and the `types[]` entries the case needs, and a `README.md` stating the expected candidates. The trees hold `.cs` files and no project file, so `Brighter.slnx` and CI's solution check cannot reach them.

The test script does not use the operating system's temporary directory, as ADR 0093 decides for the measurement test script. Each scratch repository nests under the main working tree in `.work/tests/`, which `.work/.gitignore` ignores, and never in `.work/modules/`, which suggest's `rm -rf .work/modules` removes. Each row writes its candidates to `{scratch root}/.work/modules/`, creating that directory first. It lies outside `src/`, so it is never in the script's scope.

| Case | Change | Expected candidates |
| --- | --- | --- |
| `interface-member-removed` | `void Spin(int times);`, with no access modifier, removed from an unmarked public interface | one `member-removed` (AC-47) |
| `abstract-member-added` | `public abstract void Reset();` added to an unmarked public class | one `member-added-abstract` (AC-47) |
| `multiline-signature` | the second line of a three-line public method signature changes a parameter type | one `member-signature-changed` at the signature's first line (AC-47) |
| `interface-member-added` | a method and a property with no body, and a method and a property with a default body, added | two `member-added-abstract`, for the bodyless method and property |
| `accessor-list` | an interface property gains `set;`, and an expression-bodied property is rewritten with a `get` accessor body | one `member-signature-changed`, for the setter |
| `return-type` | a public method's return type and a public property's type change, and a third member gains `virtual` | two `member-signature-changed` and one `member-modifiers-changed` |
| `type-modifiers` | `sealed` added to one class, `static` to another, `class` changed to `struct` | three `type-modifiers-changed` |
| `obsolete` | `[Obsolete("x", true)]` added to a public type, `[Obsolete("x", error: true)]` added to a public method of another type, and `[Obsolete("x")]` added to a second public method | one `type-obsolete-error` and one `member-obsolete-error`, none for the third |
| `base-list` | `IDisposable` removed from a class's base list; an entry added to an interface's base list | one `type-base-removed`, one `interface-base-added` |
| `narrowing` | a public method made `internal`; a protected one made `private protected`; a public type made `internal` | two `member-modifiers-changed`, one `type-visibility-narrowed` |
| `moves` | one type moved to another file in its module; one moved to another module's directory; one member moved between partial files | one `type-module-changed`, nothing else |
| `not-api` | changes to a baseline-marked type, an internal type, a private member and an explicit interface implementation | none |
| `noise` | changes to comments, to string literal text and to line breaks only | none |
| `not-in-baseline` | a changed public type that the case's `baseline.json` does not hold | none, and its identity in `not_in_baseline` |
| `nested` | a public nested type loses a public method | one `member-removed` with type `Outer+Inner` |
| `operator-keys` | a public class declares `==` and `!=`, unary `-` and `--`, `+` and `checked +`, `true` and `false`, `+=` and `-=`, and the conversions `implicit operator Cents`, `explicit operator Euros` and `explicit operator checked Euros` beside methods `Cents(Money)` and `Euros(Money)`; the head removes `--` and the method `Cents` | two `member-removed`, for `method Cents(Money)` and `operator --(Money)`, and none for the unchanged operators |
| `operator-greater-than` | a public class declares `<`, `>`, `<<`, `>>` and `>>>`; the head removes `>>>` | one `member-removed` for `operator >>>(Money,int)`, with exit 0 |
| `tuple-return` | a public method whose return type is the tuple `(int a, int b)` is removed | one `member-removed` for `method Pair(int)`, with exit 0 |
| `tuple-in-generic` | a public class loses a method, a property and two fields whose types hold a tuple inside `<…>`, one as a later generic argument; a public interface gains a `{ get; }` property beside one of the same tuple type | one `member-added-abstract` for `property Items`, and `member-removed` for `field Lookup`, `field Seen`, `method Pair(int)` and `property Items` |
| `delegate-tuple-return` | the parameter types of public delegates returning `Task<(int, int)>` and `(int, int)` change | one `type-header-changed` for each of `Acme.Pairer` and `Acme.Probe` |
| `tuple-parameter` | public methods taking `(int a, int b)` and `List<(int x, int y)>` are removed | `member-removed` for `method Place((int,int))` and `method Plot(List<(int,int)>)` |
| `default-value-comparison` | public methods whose first default value is `1 < 2` or `2 > 1`, followed by a second parameter, are removed | `member-removed` for `method Open(bool,int)` and `method Shut(bool,int)` |
| `conversion-target-pairing` | a public class changes the targets of an implicit tuple conversion and an explicit array conversion | two `member-removed`, none paired |
| `primary-constructor` | a public class's primary constructor changes, and a public struct's is removed | one `member-signature-changed` for `ctor .ctor(int,string)` and one `member-removed` for `ctor .ctor(int,int)` |
| `enum-members` | a public enum loses a member, changes a member's value, gains `[Obsolete("x", true)]` on a member and gains a member; a public class after it in the same file loses a property | one `member-removed`, one `member-signature-changed` and one `member-obsolete-error` for the enum, none for the added member, and one `member-removed` for the class |
| `if-directive` | a member declared differently in two `#if` branches, one branch changed | the candidates the README states |
| `untracked` | an untracked new partial file adds an abstract member, with no `--head` | one `member-added-abstract` |
| `range` | the head commit removes a member, and the working tree then restores it | one `member-removed` with `--head`, none without it |
| `paths` | changes in two directories under `src/`, with `--path` naming one | candidates from the named directory only, because only that path is passed as a pathspec. Check's `src/` rule means it never passes any other path; the usage row covers that guard |

The script also runs these rows:

- **Usage.** Each usage error, including a repeated `--out`, an output outside `{cwd}/.work/modules/`, a `--path` that is neither `src/` nor inside it, an unknown revision and a baseline that is not a schema-1 record, gives `2` and writes nothing.
- **Generated files.** Files under `bin/` and `obj/`, a `.g.cs` file and an `<auto-generated` file, generated in the scratch repository, give no candidate.
- **Determinism.** Two scratch repositories built from the same case, the second with its files created in reverse order, give byte-identical output. Both runs start from the scratch root, as the root check requires, and the second sets `LANG` and `LC_ALL` to `tr_TR.UTF-8`.

#### Where each type is touched

| File | Type or section | Change |
| --- | --- | --- |
| `.claude/commands/refactor/modules_api_diff.cs` | every type from *Invocation* to *Candidate writer* | **new**, mode `100644` |
| `.claude/commands/refactor/modules_api_diff_tests.cs` | `ScratchRepository`, `ApiDiffRun`, `Check` rows | **new**, mode `100644` |
| `.claude/test-fixtures/modules-api-diff/` | seventeen cases and their READMEs | **new** |
| `.claude/commands/refactor/modules-check.md` | front matter, and everything after ADR 0094's K8 | **new** file, shared with ADR 0094's route half |
| `.claude/settings.json` | `permissions.allow` | **one entry**: `Bash(dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*)`, after the measurement-script and `rm` entries that ADR 0094 lists |
| `.claude/commands/refactor/README.md` | ADR 0094's flow section | a paragraph on the API diff script (what it emits, how check invokes it, that users do not run it directly) and its known limitations |

These are deliberately unchanged:

- `modules_measure.cs`, its CLI, its record and its allow-list entry (ADR 0093). Check reads the record and adds nothing to it, and FR-3's "nothing else" holds.
- `smells.md` and `tidy-first.md`. Check runs smells through the Skill tool and copies its options and finding format.
- `spec_text_tests.cs`. ADR 0094's registrations already list check's copies, and this ADR adds no canonical block.
- `resolve_route.cs`, the flow definition and ADR 0094's six canonical blocks.
- ADR 0095's forms. Check reads `## Targets`, `## Module cards`, `## Moves`, `**Commit**`, `**Record**` and `**Verdict**` as ADR 0095 writes them.
- every file under `src/` and `tests/`, and `Brighter.slnx` (NFR-11).

### Technology Choices

#### Why a separate API diff script, rather than a mode of the measurement script

FR-3 limits the measurement record to FR-4 to FR-13 and forbids the measurement script to run `git`, and ADR 0093 fixes its CLI and its one allow-list entry. MS-8 needs two trees and member-level declarations, neither of which a measurement holds. A second script keeps the measurement script's contract whole. It also keeps the two scripts' seams simple: the measurement script counts one tree, and the API diff script compares two.

#### Why the script reports candidates and the agent classifies them

FR-25 says that the agent classifies each candidate per FR-16. Several FR-16 distinctions need reading that a lexer cannot do well: whether a moved type is forwarded by `[TypeForwardedTo]` in its origin, whether a modifier change narrows anything a consumer can reach, and whether a parameter rename matters. The script's job is recall: every change to a public, unmarked surface becomes a candidate. The agent's job is precision, with evidence. NFR-1 marks MS-8 as judgement for this reason, and ADR 0073's raise-only rule has the same shape: the mechanical layer cannot be argued away, because every candidate must be accounted for in `check.md` (C9).

#### Why the script compares type surfaces, not diff hunks

A hunk shows lines, so a multi-line signature, a member without an access modifier and a file move all read wrongly. Comparing each type's merged surface on two sides makes a file move no change, joins a signature into one token run, and lets the interface rule make an unmodified member public. Reading every baseline declaration path of a touched type makes the comparison whole for partial types, at the cost of reading a few unchanged files.

#### Why the candidates go to the working directory, not to standard output or the spec directory

ADR 0072 found that a recompile writes compiler warnings to standard output, so a contract there passes warm runs and fails on a fresh clone. A file in the spec directory would be a fourth tracked write, which NFR-3 does not allow, and the candidates describe a scope, not the spec. ADR 0094's `.work/modules/` is ignored, survives the run for a reviewer to read, and needs no edit to the root `.gitignore`.

#### Why the allow-list entry fixes the output path

The entry's fixed part ends after `--out .work/modules/api-candidates.json`, and the script refuses a repeated `--out`. The entry therefore cannot be used to write anywhere else. The script also confines its output to the working directory, `{cwd}/.work/modules/`. The test script runs it from each scratch root, so its outputs fall under that scratch root's own `.work/modules/` and need no other permitted place.

#### Why the records are read by `diff` and search, rather than by a compare script or `jq`

Both records are sorted, deterministic and one entry per line (ADR 0093), so `diff` lists exactly the entries that changed and nothing else. `diff` is already on the repository's allow-list and needs no new tool. `jq` is not a stated prerequisite (C-10 names only the .NET SDK) and has no entry. A compare script would make `## Comparison` deterministic by construction, but it would be a third script with its own tests and entry to do what one `diff` and the map already do. The checklist's C2 and C3 recheck every row against the records.

#### Why check verifies the baseline's digest

An evaluate re-run that stops at ADR 0095's checklist leaves a re-measured `baseline.json` beside the previous `evaluation.md`. The targets then describe a different record from the one check would compare. ADR 0094's row 5b refuses to approve that state, and check refuses to judge it for the same reason (FR-24, AC-80). ADR 0094's EV4 stops evaluate once `after.json` exists, so the state can arise only before check's first successful run, when the stop writes nothing.

#### Why a checklist with one redraft, and why the main agent drafts

ADR 0094 checks `requirements.md` with V1 to V9, and ADR 0095 checks `evaluation.md` with E1 to E13. Check follows the same style, so the flow has one validation form. NFR-5 puts MS-8 and the report in the main agent, so there is no sub-agent to send a draft back to. One redraft bounds the run, as ADR 0095 bounds its revision, and a stop shows the user which checks failed instead of a loop.

#### Why `/refactor:smells` runs through the Skill tool

FR-24 requires smells to run unmodified with the same argument. The Skill tool runs a command under its own name and instructions, so the transcript shows that smells ran, and smells' own allowed tools and scheduling apply. ADR 0090 invokes table-named commands the same way.

### Implementation Approach

Numbered in commit order. Each behavioural step is test-first: the fixture case and its row land first and fail, and then the script or command text makes them pass. Step 4 depends on ADR 0093's step 4, which lands the lexer.

1. **Structural.** Add `.claude/test-fixtures/modules-api-diff/` with the `interface-member-removed`, `abstract-member-added` and `multiline-signature` cases, each with `base/`, `head/`, `baseline.json` and `README.md`. Confirm that `git ls-files -- '*.csproj'` lists no new path.
2. **Behavioural.** Add `modules_api_diff_tests.cs`'s harness. `ScratchRepository` follows `comment_census_tests.cs:149-190`, but builds under `.work/tests/` rather than `Path.GetTempPath()` and stops at the first `git` failure, so no `git` command can run against the enclosing repository, and `ApiDiffRun` runs the script by absolute path from the scratch root with `--`, as `comment_census_tests.cs:133-134` does. Add the usage rows. Then add the script's skeleton: `Invocation`, the constants `0`, `2` and `70`, and `CandidateWriter`'s atomic write after `show_me_facts.cs:356-375`, with `NewLine` set to LF.
3. **Behavioural.** Add `ScopeFiles`, which reads `git` output with `ArgumentList` as `comment_census.cs:189-215` does, and the `range`, `untracked` and `paths` rows.
4. **Behavioural.** Copy `CSharpLexer` from `modules_measure.cs`. Add `SurfaceScanner`, `TypeSurface` and the `noise`, `multiline-signature`, `nested` and `if-directive` cases.
5. **Behavioural.** Add `BaselineFilter`, reading only `schema`, `schema_version` and `types[]`, and the `not-api` and `not-in-baseline` cases.
6. **Behavioural.** Add `SurfaceComparer`'s type-level kinds, with the `type-modifiers`, `base-list`, `obsolete`, `narrowing` and `moves` cases.
7. **Behavioural.** Add the member-level kinds, the pairing rule and the remaining cases, including AC-47's three. Add the generated-files and determinism rows.
8. **Structural.** Add the one entry to `.claude/settings.json` after the measurement-script and `rm` entries that ADR 0094 lists, which follow `:42`.
9. **Behavioural.** Write `modules-check.md`'s front matter and P1 to P13 after ADR 0094's K8 (`0094-refactor-modules-flow-commands-and-gate.md:295-308`). Write the scope table after `smells.md:41-46`, the finding format after `smells.md:133-139`, and the scheduling options and phase form after `smells.md:157-186`. Add the forms, the judgement ladder, the MS rules, C1 to C12 and the stop messages.
10. **Documentation.** Give ADR 0094 the README paragraph on the API diff script and its known limitations, for the flow section.
11. **Verification, by hand.**
    1. Run `modules_api_diff_tests.cs`; it exits `0`. Change one expected candidate; it prints that row's `FAIL` and exits `1`; revert.
    2. On a scratch branch with option F's six references removed and every task checked, run check: AC-45.
    3. Uncheck three of twelve tasks: AC-46. Remove `tasks.md`: the no-`tasks.md` line.
    4. Apply AC-47's ten changes one at a time on a scratch branch, with no card for A in the MS-5 case, and confirm each named finding.
    5. Confirm AC-48's phase and task numbers after `/refactor:smells` appends a phase, AC-54's order and range caveat, AC-54's MS-8 caveat for a paths scope of `tests/` only (smells still reviews `tests/`, and no `api-candidates.json` is written), AC-55's overwrite, AC-64's judgement line, AC-65's target rows, AC-66, AC-69's MS-6 and `FAULT`, AC-79's `absent`, AC-37's bypass text, and AC-80's stale-baseline stop, on a spec whose `baseline.json` was re-measured after its `evaluation.md` was written. For AC-80's baseline schema stop, edit `baseline.json`'s `schema_version`, then set `evaluation.md`'s `**Record**` digest to the edited file's SHA-256, so that the digest comparison passes and the schema check is reached.
    6. For AC-80's after-record case, on a scratch branch, temporarily change the measurement script's schema-version constant, run check, and confirm the after-record schema stop: the new `after.json` is kept and no `check.md` is written. Then discard the branch.
    7. Confirm that no permission prompt appears for either script (AC-59), and that `git diff --stat $(git merge-base HEAD master) -- src tests Brighter.slnx` is empty (AC-63).

## Consequences

### Positive

- AC-47's three MS-8 cases are fixtures of a deterministic script, not instructions to an agent (FR-25).
- Every API change to a public, unmarked type in the scope is listed and accounted for in `check.md`, so a missed break is a script defect that a fixture can catch (FR-25, C9).
- `## Comparison` and `## Targets` follow from the two records and the target rows by stated rules, and the checklist rechecks every value (NFR-1, NFR-10, AC-45).
- An interim check says so on every target, and a `FAULT` is never hidden as interim (FR-24, AC-46, AC-69).
- MS-3 and MS-6 read the evaluation whatever the ADRs say (AC-66), and a bypassed verdict reaches `check.md` (AC-37).
- The measurement script, its record and its entry are unchanged, and `/refactor:smells` runs unmodified (FR-3, NFR-4).
- A stale `check.md` beside a new `after.json` shows as a digest mismatch in `## Inputs`.
- No stop before the measurement writes a tracked file.

### Negative

- The flow gains a second script of perhaps 1,200 lines, with its own test script and seventeen fixtures, and a third allow-list entry.
- The lexer is copied from ADR 0093's script and is not pinned, so the two copies can drift. A fix in one must be made in both.
- The API diff script runs `git`, so it depends on the repository's state, unlike the measurement script.
- The checklist is run by an agent, not by a test. A check that the main agent skips passes silently.
- A stop at P7's schema check or at P10 leaves a new `after.json` beside the previous `check.md` until the next run. The digest shows it, but nothing removes it.
- A large refactoring gives a long record diff, for example a hundred `types[]` lines for a hundred moved types, which costs context.
- Candidates for changes to marked or internal types are not listed, so a reviewer who wants every surface change must read the diff.
- J3 turns an ambiguous `hooks` target into a `FAULT` that only a new evaluation can fix.
- A re-run with unchanged findings asks the scheduling question again. The `already scheduled` mark helps, but the user must still skip.

### Risks and Mitigations

- **Risk: the API diff lexer misreads new C# syntax**, such as extension blocks. Mitigation: an unbalanced brace or an unterminated construct writes a warning with path and line, check lists the warnings under **Worth a look**, and a new form gets a fixture case before the fix.
- **Risk: a candidate is classified wrongly.** Mitigation: every MS-8 finding and every **Worth a look** entry names its FR-16 class and its `file:line`, and a reviewer can read the candidate's before and after text in `check.md`'s Evidence.
- **Risk: the baseline filter hides a break** on a type that was public at the scope base but internal at baseline. Mitigation: such a type is not shipped API under C-3's baseline rule. A type public at the scope base and absent from the baseline is listed in `not_in_baseline` and in **Worth a look**.
- **Risk: the record diff is misread.** Mitigation: C3 rechecks every value by an exact search for one entry and one field, as ADR 0095's E4 does.
- **Risk: `/refactor:smells` stops early**, for example on a half-finished change. Mitigation: `check.md` is already written, and the module-smell question still follows, because smells' result does not gate check's own findings.
- **Risk: `master` is not the default branch in a clone**, so the none and paths scopes resolve no merge-base. Mitigation: the scope stop names git's error and writes nothing, and the user can pass a ref.

## Alternatives Considered

### Alternative 1: An MS-8 mode in ADR 0093's measurement script

`modules_measure.cs --api-diff` would reuse the lexer. It breaks FR-3's "nothing else", needs `git`, which FR-3 forbids that script to run, and widens a CLI and an entry that ADR 0093 fixes.

### Alternative 2: The agent reads the diff hunks, as `/refactor:smells` does

No script would be needed. The problem table shows what the hunks hide: an interface member with no access modifier, a multi-line signature and a file move. These are AC-47's cases, and an instruction to "look carefully" is not a detection rule.

### Alternative 3: `Microsoft.CodeAnalysis.PublicApiAnalyzers` or Roslyn

An analyzer would track the public API exactly. Its adoption is out of scope, and C-8 rules out Roslyn, which also needs a package restore and the network (NFR-8).

### Alternative 4: A line-based diff script

A script could search `git diff` hunks with regular expressions. It inherits every failure of reading hunks, and it cannot tell a comment from a declaration.

### Alternative 5: A compare script for `## Comparison`, the targets and MS-1 to MS-7

The comparison would be deterministic by construction. It is a third script and entry for work that `diff`, one search per entry and the metric map already do, and the checklist rechecks every value.

### Alternative 6: `jq` over the records

`jq` would query fields exactly. It is not a stated prerequisite, it has no allow-list entry, and `diff` with search reaches the same entries.

### Alternative 7: Commit the candidates beside `check.md`

A tracked candidate file would let a reviewer see the script's raw output. It is a fourth tracked write, which NFR-3 forbids. `check.md` already carries every candidate's kind, text and location in its findings and **Worth a look**.

### Alternative 8: Pin the lexer copy with a `spec_text_tests.cs` registration

`spec_text_tests.cs` can compare a marked region in any file, so the lexer in both scripts could be pinned. The canonical text would then live in a `.cs` file rather than in the refactor README's flow section, where NFR-4 keeps the flow's canonical texts, and both scripts would carry marker comments. The fixtures' `noise` and `multiline-signature` cases test the behaviour that matters instead.

### Alternative 9: Run MS-1 to MS-7 against the scope rather than the whole tree

MS-1 to MS-7 would then follow the scope, as MS-8 does. FR-24 measures the working tree for every scope, and the records hold no scope, so a scoped MS-1 to MS-7 would need a measurement of the scope head. That needs a checkout, which FR-24 does not allow.

### Alternative 10: Stop and redraft through a sub-agent, as ADR 0095 does

A planning sub-agent could draft `check.md`. NFR-5 puts MS-8 and the report in the main agent, as `/refactor:smells` keeps them, and the comparison is mechanical, so a sub-agent would add a launch and no judgement.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
- Related ADRs (this ADR supersedes none of them):
  - [0093-modules-measurement-script](0093-modules-measurement-script.md): the record that check compares, its one-entry-per-line layout, the metric map, the lexer that the API diff script copies, and exit statuses 0, 2 and 70
  - [0094-refactor-modules-flow-commands-and-gate](0094-refactor-modules-flow-commands-and-gate.md): check's K1 to K8, the measurement-run block with `{out}` `after.json`, the working directory `.work/modules/`, EV4, which stops evaluate once `after.json` exists, and row 5b, which check's digest stop follows
  - [0095-modules-evaluation-document](0095-modules-evaluation-document.md): the target row, the module card, `## Moves`, and the `**Commit**`, `**Record**` and `**Verdict**` lines; E1 to E13, the checklist style that C1 to C12 follow
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): the seam between a script that counts and a command that judges, and output to a file rather than standard output
  - [0073-show-me-advisory-risk-model](0073-show-me-advisory-risk-model.md): a judgement layered on a mechanical one, which may raise but never clear
  - [0078-spec-family-machine-readable-forms](0078-spec-family-machine-readable-forms.md): forms prescribed by example, never by pattern
  - [0090-approval-sub-flows](0090-approval-sub-flows.md): running a command through the Skill tool under its own name
  - [0092-routing-fixtures-and-test-scripts](0092-routing-fixtures-and-test-scripts.md): framework-free test scripts, tracked fixtures, cases generated where git cannot keep them, and `dotnet run`'s status 1
  - [0071-tdd-review-gear](0071-tdd-review-gear.md): the `tasks.md` and `.tasks-approved` that check appends to
  - [0089-slips-resolver-and-routing](0089-slips-resolver-and-routing.md) and [0091-slip-creation-tamper-detection-and-route-change](0091-slip-creation-tamper-detection-and-route-change.md): the route report and the tamper cases that ADR 0094's check ladder reads
- Code and configuration: `.claude/commands/refactor/smells.md`, `.claude/commands/refactor/comment_census.cs`, `.claude/commands/refactor/comment_census_tests.cs`, `.claude/commands/spec/show_me_facts.cs`, `.claude/commands/spec/show_me_facts_tests.cs`, `.claude/commands/spec/resolve_route.cs`, `.claude/settings.json`
- External references: [C# lexical structure](https://learn.microsoft.com/dotnet/csharp/language-reference/language-specification/lexical-structure); [Interface members, default interface methods](https://learn.microsoft.com/dotnet/csharp/language-reference/keywords/interface); [Breaking change rules for .NET](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules); [file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps); `sysexits.h` (`EX_SOFTWARE`)
