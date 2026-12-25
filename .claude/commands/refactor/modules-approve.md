---
allowed-tools: Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*), Bash(git rev-parse:*), Bash(git status:*), Bash(git add:*), Bash(git commit:*), Bash(test:*), Bash(shasum:*), Bash(sha256sum:*), Bash(tail:*), Bash(echo:*), Bash(date:*), Bash(grep:*), Read, Write, Grep, Glob, Agent, AskUserQuestion, Skill
description: Approve a modules evaluation and write the requirements it gates
---

# Modules Approve

Resolve the route first. `{command}` is `/refactor:modules-approve` and `{approver}` is `/refactor:modules-approve`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The flow check:

<!-- routing-text:modules-flow-check:begin -->
1. Read `flow.name` from the route report. It is `feature` for a legacy spec with no `.flow`.
2. When `flow.name` is `refactor-modules`, continue to the next rung.
3. Otherwise create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec` and `{flow}` the value of `flow.name`:

`Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules spec with /refactor:modules-suggest.`
<!-- routing-text:modules-flow-check:end -->

The resolution ladder. Apply these rungs in order. The first rung that fails prints its message and stops the command, and a stop at L1 to L4 creates or modifies no file.

1. **L1.** Apply the route instructions above. When the resolver does not run, or prints no parseable `route-report:` line, print the resolver tooling-fault sentence they give, and stop.
2. **L2.** The route instructions' last sentence applies: when `stop` is not `null`, print `stop.message` and stop. An invalid or tampered slip is reported here, before its flow name is trusted.
3. **L3.** Apply the flow check above. When `flow.name` is not `refactor-modules`, print the flow-mismatch message and stop. A spec on another flow never reaches L4.
4. **L4.** Find the step as the one whose `gate.command` is `/refactor:modules-approve`. When no step's `gate.command` is that command, the command is not on the slip: print the Not on the route template, with `{command}` as `/refactor:modules-approve` and `{flow}` as `flow.name`, and stop. Then check C10: `steps[N].marker_writer` and `steps[N+1].marker_writer` must both be `/refactor:modules-approve`, with N the step that the gate approves (`gate.approves`, here `evaluation`) and N+1 the gated step itself (here `requirements`), as in L7. When either is not, print the Not on the route template as above and stop.
5. **L5.** The gate's two stop rows, applied before any question and before any write. Row 5a first: apply the leftover-marker block below. Then row 5b, the stale-record row, as *The stale-record row* below states it. A stop at L5 creates or modifies no file and asks no question.
6. **L6.** Read the starting state from the route report and pick the one row of *The gate's rows* below that matches it. These are rows 1 to 5 of the gate ladder, and each maps onto a row of the gate run contract.
7. **L7.** Apply the gate run contract below to that row, in the contract's order, with N the step `evaluation` and N+1 the step `requirements`, then run the closing instructions. *The gate's work* below states what each contract step does here.

A stop at L1 to L4 writes nothing.

The leftover-marker block:

<!-- routing-text:modules-leftover-marker:begin -->
1. Read `steps[requirements].approved` and `steps[requirements].artefacts_present` from the route report. The state of `evaluation` does not matter.
2. When `steps[requirements].approved` is true and `steps[requirements].artefacts_present` is false, create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec`:

`Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`

3. Otherwise continue.
<!-- routing-text:modules-leftover-marker:end -->

The gate run contract:

<!-- routing-text:gate-run-contract:begin -->
| # | Starting state | Interrupted state | What the gate does |
| --- | --- | --- | --- |
| 1 | N unapproved, N+1 absent and unapproved | A, when N's sub-flow failed before | First question, approve N, produce N+1, then second question |
| 2 | N unapproved, N+1 present and unapproved | A, when N's sub-flow failed before | First question, approve N, existing-artefact question |
| 3 | N approved, N+1 absent and unapproved | B: stopped after N's marker | Produce N+1, then second question |
| 4 | N approved, N+1 present and unapproved | C: stopped after N+1's artefact | Existing-artefact question |
| 5 | N+1 approved, its artefacts present or absent | — | First question if N is unapproved. Never touches N+1 |

Rows 1 to 4 need N+1 unapproved and row 5 needs it approved, so exactly one row matches. The gate applies the row in this order:

1. When N is unapproved and `steps[N].artefacts_present` is false, print the artefacts-missing template and stop. Nothing is written.
2. Ask the first question in rows 1, 2 and 5 when N is unapproved. On `Cancel`, print the declined message and stop. Nothing is written.
3. In rows 1 and 2, and in row 5 when N is unapproved, approve N with the sub-flow instructions. A failure stops the gate with no marker for N, and a re-run lands on the same row.
4. In rows 1 to 4, run the resolver again and read `steps[N+1].precondition`. When `holds` is false, print its `message` and go to step 8, leaving N approved.
5. In rows 1 and 3, produce N+1. In rows 2 and 4, ask the existing-artefact question. `Regenerate` produces N+1 again. `Cancel` leaves the state of row 4 and goes to step 8.
6. When `also_approves_produced` is true, ask the second question after a fresh production or `Regenerate`. Choosing `Approve as is` at the existing-artefact question counts as approval.
7. On approval, run the sub-flow instructions for N+1. `Not now` leaves the state of row 4 and goes to step 8.
8. Run the closing instructions.
<!-- routing-text:gate-run-contract:end -->

The sub-flow instructions:

<!-- routing-text:sub-flow-instructions:begin -->
1. Read `steps[{step}].approval_subflow`. If it is `null`, print the no-usable-entry message and stop.
2. If it is empty, go to step 7.
3. Build the common arguments: `"{spec}" {step} {artefacts}`, then `--select {word}` for each of the approver's selector words, in order. `{spec}` is the report's `spec`, and `{artefacts}` is `steps[{step}].artefacts` joined with `,`. `/spec:approve` takes its selector words from the words after the step name. A gate or a flow's own approver passes none, unless its own command defines some.
4. Questions pass. For each command in table order, run it through the Skill tool (its name without the leading `/`), with arguments `questions`, the common arguments, and `--answer {key}={value}` for every answer kept from the commands before it. Keep every `answer:` line it prints, in order.
5. Actions pass. For each command in table order, run it with `actions`, the common arguments, and `--answer {key}={value}` for every kept answer.
6. After each run in steps 4 and 5, the command has completed only when the last protocol line it printed is `sub-flow-done: {command} {pass}`. Otherwise print the sub-flow-failed message for that pass and stop. Write no marker.
7. Commit what is approved, then append the provenance line to `steps[{step}].marker`, and print the step-approved message. The approved files are the paths in `{approved}` (see the provenance line); a name with no `/` is in `{spec}`. Skip the commit when `git rev-parse --verify --quiet HEAD` fails. Otherwise run `git status --porcelain --untracked-files=all -- {approved files}`. When it lists nothing, the files are committed. When it lists any, show `git status --porcelain --untracked-files=all` in full with the approved files marked, and ask the user with `AskUserQuestion`: commit the approved files; commit them and the other changes listed; or cancel. To commit, `git add` each file by name, never a directory, and run `git commit -m "docs: approve {step} of {spec}"`. On cancel, or if the commit fails, print `Not approved: {step}'s files are not committed.` (with the commit's error, if any) and stop. Write no marker. Hand-written files are committed the same way: what matters is that the commit the provenance line names holds them.
<!-- routing-text:sub-flow-instructions:end -->

The provenance commands:

<!-- routing-text:provenance-commands:begin -->
1. `git rev-parse --verify --quiet HEAD`. It prints the full sha. With no commits it exits `1` silently, and outside a git work tree it exits `128`. In both cases the sha is `unavailable`.
2. `test -s {m}`. When it succeeds, `tail -c 1 {m}`. When the byte it prints is not a newline (the output looks empty when the file ends in one), the marker lacks a final newline, so run `echo >> {m}`.
3. `echo "approved: step={step} artefacts={approved} sha={sha}" >> {m}`.

Worked examples, at HEAD `0691e67beb1ce7242c734bcd0a9a5960610d432d`:

```
approved: step=tasks artefacts=tasks.md sha=0691e67beb1ce7242c734bcd0a9a5960610d432d
approved: step=design artefacts=docs/adr/0089-slips-resolver-and-routing.md,docs/adr/0090-approval-sub-flows.md sha=0691e67beb1ce7242c734bcd0a9a5960610d432d
approved: step=requirements artefacts=requirements.md sha=unavailable
```
<!-- routing-text:provenance-commands:end -->

The closing instructions:

<!-- routing-text:closing-instructions:begin -->
After your last write, run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current` again, and apply the same test for a tooling fault as above. If it passes, print the next-step line, built from `next` in this second report. If it fails, print the tooling-fault message in place of the next-step line. Undo no write.
<!-- routing-text:closing-instructions:end -->

## The gate

The stale-record row, the gate's rows and the gate's work follow. The blocks above are registered copies and are never edited here.

### The stale-record row

Row 5b runs after row 5a and before the gate run contract's step 1, so it precedes the first question and every write. It reads two files, which is why it follows row 5a, which reads only the route report.

1. When `specs/{dir}/evaluation.md` or `specs/{dir}/baseline.json` is absent, row 5b passes. The contract's artefacts-missing template reports the absence.
2. Otherwise compute `shasum -a 256 "specs/{dir}/baseline.json"`, or `sha256sum "specs/{dir}/baseline.json"` where `shasum` is absent. `{current}` is the digest it prints.
3. Read the `**Record**` line of `evaluation.md`'s `## Baseline`. `{recorded}` is the SHA-256 digest on it, or `none` when the line is absent.
4. When the line is absent, or `{recorded}` differs from `{current}`, create or modify no file, ask no question, print the following, and stop, with `{dir}` the last path segment of `spec`. This holds whatever the markers' state:

`Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate to evaluate the current record. Nothing was written.`

5. Otherwise continue.

### The gate's rows

Row 5a and row 5b come first. Then exactly one of these matches, read from `steps[evaluation]` and `steps[requirements]` in the route report. Each maps onto the row of the gate run contract with the same number:

| # | Starting state | What the gate does |
| --- | --- | --- |
| 1 | `evaluation` unapproved; `requirements.md` absent; `requirements` unapproved | First question, with the summary and, unless `GO`, the warning. Approves `evaluation`, drafts and writes `requirements.md`, then asks the second question |
| 2 | `evaluation` unapproved; `requirements.md` present; `requirements` unapproved | First question, approves `evaluation`, then the existing-artefact question (`Approve as is`, `Regenerate`, `Cancel`). Regenerates only on `Regenerate` |
| 3 | `evaluation` approved; `requirements.md` absent; `requirements` unapproved | Drafts and writes `requirements.md`, then the second question. No first question and no second `evaluation` provenance line |
| 4 | `evaluation` approved; `requirements.md` present; `requirements` unapproved | Existing-artefact question only |
| 5 | `requirements` approved, `requirements.md` present | First question if `evaluation` is unapproved, then approves it. Never touches `requirements.md`. With both approved, runs the closing instructions only |

Row 5a has already stopped the state in which `requirements` is approved and `requirements.md` is absent, so contract row 5 only meets the "present" half of its starting state. The gate produces `requirements.md` only in rows 1 and 3, or after `Regenerate`, so it never overwrites the file without asking. No path writes `requirements.md` or `.requirements-approved` unless `.evaluation-approved` exists first.

### The gate's work

The gate run contract's steps apply here as follows:

1. **Artefacts missing.** When `evaluation` is unapproved and `steps[evaluation].artefacts_present` is false, print the artefacts-missing template and stop. Nothing is written.
2. **First question.** In rows 1, 2 and 5 with `evaluation` unapproved, ask it as *The first question* states. On `Cancel`, print the Gate, declined template and stop. Nothing is written.
3. **Approve `evaluation`.** `steps[evaluation].approval_subflow` is empty, so the sub-flow instructions go straight to their step 7. The provenance line has `{step}` as `evaluation`, `{approved}` as `evaluation.md,baseline.json,suggestion.md` and `{m}` as `steps[evaluation].marker`, so it reads `approved: step=evaluation artefacts=evaluation.md,baseline.json,suggestion.md sha={sha}`, with `sha=unavailable` when there is no commit. A failure stops the gate with no marker for `evaluation`, and a re-run lands on the same row.
4. **Precondition.** In rows 1 to 4, run the resolver again and read `steps[requirements].precondition`. When `holds` is false, print its `message`, leave `evaluation` approved and go to step 8.
5. **Produce or ask.** In rows 1 and 3, draft and write `requirements.md` as *Producing requirements.md* states. In rows 2 and 4, ask the existing-artefact question. `Regenerate` drafts again. `Cancel` leaves the state of row 4 and goes to step 8.
6. **Second question.** `steps[requirements].also_approves_produced` is true, so ask the second question after a fresh drafting or `Regenerate`. Choosing `Approve as is` at the existing-artefact question counts as approval.
7. **Approve `requirements`.** The provenance line has `{step}` as `requirements`, `{approved}` as `requirements.md` and `{m}` as `steps[requirements].marker`. `Not now` leaves the state of row 4 and goes to step 8.
8. **Close.** Run the closing instructions, which print the next-step line.

The gate writes `requirements.md` before `.requirements-approved`, so an interruption re-runs on row 3 or 4, never on row 5a.

#### The first question

The gate prints a summary immediately before it calls `AskUserQuestion`. Every part is read from `evaluation.md`. Nothing is drafted:

1. The verdict, read from `## Verdict`.
2. The `## Moves` table.
3. The non-`none` rows of `## Public API impact`.
4. The `## Targets` rows.
5. The titles of the FRs and NFRs that `requirements.md` would declare. They are derived without drafting:
   - one FR per row of `## Moves`
   - one FR per retargeting group in `## Tests that pin implementation`
   - FR-21's fixed NFRs
   - the release-note NFR, when `## Package dependency impact` is non-empty

The question text is the canonical "Gate, first question" template, with `{N}` as `evaluation` and `{N+1}` as `requirements`. Its options are `Approve` and `Cancel`.

When the verdict is `NO-GO` or `RESHAPE`, the question text opens with this line and then asks the same question. The verdict is advisory, so the line warns and blocks nothing:

```
Warning: the evaluation's verdict is {verdict}, not GO. Findings that ruled out GO: {findings joined with "; "}. Choosing Approve proceeds against this verdict.
```

The findings are the rows of `## Verdict`'s `**Findings that rule out GO**` table. Each is rendered `{Finding}: {Subject} ({Section})`, with Section as the table gives it, the heading text without `## `. When the verdict is `GO`, there is no warning line.

For the `NO-GO` and `RESHAPE` verdicts only, the first option's label and description say what it does. The label is `Approve (proceed against {verdict})` and the description is "Does not agree with the findings. Records them as bypassed in requirements.md". The second option stays `Cancel`. On a `GO` verdict the options stay `Approve` and `Cancel`, and the registered "Gate, first question" template text does not change.

The gate offers no option other than the approve option and `Cancel`, and accepts no `--force`. On `Cancel`, it prints the Gate, declined template with `{approver}` as `/refactor:modules-approve`, and stops. Nothing is written.

#### Producing requirements.md

The gate drafts `requirements.md` in a planning sub-agent and validates the draft in the main agent. It runs `date +%Y-%m-%d` once for today's date.

Launch an `Agent` with `subagent_type: "Plan"` and `model: "opus"`. The prompt holds:

- `evaluation.md` and `suggestion.md`, as text
- the path of `specs/{dir}/baseline.json`, which is too large to inline
- `.issue-number`'s value when it exists, or the candidate id from `suggestion.md`'s Source
- the verdict, its findings, and today's date
- the *Requirements Template* and *Declaration form* sections of `.claude/commands/spec/requirements.md`, read at run time and passed as text
- these rules, which are the whole of FR-21:
  - use the template's headings exactly: `# Requirements`, the Note, `**Linked Issue**`, `## Problem Statement`, `## Proposed Solution`, `## Requirements` with `### Functional Requirements`, `### Non-functional Requirements`, `### Constraints and Assumptions` and `### Out of Scope`, then `## Acceptance Criteria` and `## Additional Context`
  - `**Linked Issue**` is `#{n}` from `.issue-number`, or `N/A — survey candidate {id}`, or `N/A — free-text suggestion`, according to `suggestion.md`'s Source
  - the line after `**Linked Issue**` is `**Evaluation verdict**: {verdict}`. When the verdict is not `GO`, it continues ` — approved against this verdict on {YYYY-MM-DD}`
  - declare one FR per row of `## Moves`, stated as an observable end state of the move, plus one FR per retargeting group. *Example*: `**FR-1 — Acme.Shop.Outbox.MsSql has no ProjectReference to Acme.Shop.Extensions.DependencyInjection.**`
  - declare these five NFRs: namespaces unchanged; public API unchanged except as FR-16 permits, listing every non-`none` impact; every test project that references a touched module builds and passes; every target from `## Targets` is met; no `InternalsVisibleTo`, and references only within each card's Allowed dependencies
  - when `## Package dependency impact` is non-empty, declare a sixth NFR, a release note for each change, ending with a recommendation to run `/spec:write_release_notes`
  - write every FR and NFR in the bold lead-in form, never as a heading or a numbered-list item, and every AC as `**AC-n** *(ids)* **Given** … **when** … **then** …`. Every FR and NFR is cited by at least one AC
  - under `## Additional Context`, link `evaluation.md` and `baseline.json`, and incorporate the module cards by reference
  - when the verdict is not `GO`, add a `Bypassed findings` list under `## Additional Context`, naming each finding that ruled out `GO` as `{Finding}: {Subject} ({Section})`, with Section the `evaluation.md` heading text without `## `
- an explicit instruction: **return the complete `requirements.md` body as markdown text. Write no file. Ask the user nothing; draft from the inputs provided.**

The main agent then checks the returned text against V1 to V9:

| # | Check | Fails when |
| --- | --- | --- |
| V1 | Headings | the H1, H2 and H3 headings differ in wording or order from the template's |
| V2 | Linked issue | `**Linked Issue**` is not `#{n}`, `N/A — survey candidate {id}` or `N/A — free-text suggestion`, according to `suggestion.md`'s Source |
| V3 | Verdict line | the line after `**Linked Issue**` is not `**Evaluation verdict**: {verdict}`, or it lacks ` — approved against this verdict on {YYYY-MM-DD}` when the verdict is not `GO` |
| V4 | FR count | the number of FR declarations differs from the number of `## Moves` rows plus retargeting groups |
| V5 | NFR set | any of the five fixed NFRs is missing, or the release-note NFR is missing when `## Package dependency impact` is non-empty |
| V6 | Declaration form | any FR or NFR is declared by a heading or a numbered-list item rather than the bold lead-in |
| V7 | ACs | any AC is not in the form `**AC-n** *(ids)* **Given** … **when** … **then** …`, or any FR or NFR is cited by no AC |
| V8 | Additional context | `## Additional Context` does not link `evaluation.md` and `baseline.json`, or does not incorporate the module cards by reference |
| V9 | Bypass record | the verdict is not `GO` and there is no `Bypassed findings` list naming each finding with its `evaluation.md` section, in the `{Finding}: {Subject} ({Section})` form |

On any failure, send the draft back to the sub-agent once, with the failing checks named, and check the reply again. If a check still fails, the main agent fixes the text itself and checks it a last time. It never writes a file that fails a check. When a check still fails after the main agent's fix, it prints the failing checks and stops without writing `requirements.md`. `evaluation` stays approved and `.requirements-approved` is not written, so the gate's state is row 3: say so, and say that running `/refactor:modules-approve` again drafts `requirements.md` afresh.

The bypass record is the `**Evaluation verdict**: {verdict} — approved against this verdict on {YYYY-MM-DD}` line and the `Bypassed findings` list. A `GO` verdict has neither the suffix nor the list.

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

- **Names.** Every module name and type identity is a code span that holds the name exactly as the record spells it. An identity with a backtick uses a double-backtick span with one padding space, for example ``` `` Acme.Shop.OutboxProducerMediator`2 `` ```. A reader takes the span's content without the padding. A name is never abbreviated, so `Acme.Shop.Extensions.DependencyInjection` is always written in full. Card headings are the one exception: they hold the bare module name.
- **Three empty words.** `none` means the field, list or table has no entries, and replaces the whole table on its own line. `—` in a table cell means that the column does not apply to that row's kind. `absent` means the record holds no entry for the subject.
- **Citations.** A source citation is a code span of a repository-relative path with a line or range, for example `` `src/Acme.Shop/CommandProcessorBuilder.cs:82` ``. A record citation is a code span of `baseline.json#` followed by the record array, the subject in brackets and the field, for example `` `baseline.json#modules[Acme.Shop.Extensions.DependencyInjection].ca` ``.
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
- **Statement**: Remove the ProjectReference to Acme.Shop.Extensions.DependencyInjection from the six outbox modules that do not use it.
- **Kind**: spurious-reference
- **Source**: free text
- **Modules**: `Acme.Shop.Outbox.MsSql` (origin, existing); `Acme.Shop.Outbox.MySql` (origin, existing); `Acme.Shop.Outbox.PostgreSql` (origin, existing); `Acme.Shop.Outbox.Sqlite` (origin, existing); `Acme.Shop.Outbox.DynamoDB` (origin, existing); `Acme.Shop.Outbox.DynamoDB.V4` (origin, existing); `Acme.Shop.Extensions.DependencyInjection` (affected, existing)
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
| `Acme.Shop.Extensions.DependencyInjection` | {ce} | 16 | {ca_tests} | {i} | {public} | {internal} | {percent_public} |
| `Acme.Shop.Outbox.MsSql` | 3 | {ca} | {ca_tests} | {i} | {public} | {internal} | {percent_public} |

| Type | Module | hooks | test-constructions |
| --- | --- | --- | --- |
| `Acme.Shop.RelationDatabaseOutbox` | `Acme.Shop` | 73 | {count} |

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
| reference change | — | `Acme.Shop.Outbox.MsSql` | `Acme.Shop.Extensions.DependencyInjection` | removed | — | — | — |
| type move | `Acme.Shop.FeatureSwitch.Providers.FluentConfigRegistry` | `Acme.Shop` | `Acme.Shop.FeatureSwitch` | moved | yes | public -> public | unmarked -> unmarked |
| create | `Acme.Shop.FeatureSwitch` | — | — | created | — | — | — |
| visibility/marker change | `Acme.Shop.AmbientScopeSuppression` | `Acme.Shop` | — | changed | — | public -> internal | unmarked -> marked |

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

### `Acme.Shop.FeatureSwitch.Providers.FluentConfigRegistry`

| Direction | Type | Module after | Evidence |
| --- | --- | --- | --- |
| uses | `Acme.Shop.FeatureSwitch.IAmAFeatureSwitchRegistry` | `Acme.Shop` | `src/Acme.Shop/FeatureSwitch/Providers/FluentConfigRegistry.cs:30` |

**Reference removals**: none

**Cycle findings**: none

**InternalsVisibleTo findings**: none

**Frameworks and signing**:

| Destination | Kind | Origin frameworks | Destination frameworks | Signing | Evidence | Finding |
| --- | --- | --- | --- | --- | --- | --- |
| `Acme.Shop.FeatureSwitch` | new | `$(ShopTargetFrameworks)` | requirement: at least the origin's | requirement: `Shop.snk`, as the origin | `src/Acme.Shop/Acme.Shop.csproj:5`, `src/Directory.Build.props:42`, `src/Directory.Build.props:16-18` | none |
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
| `Acme.Shop.AmbientScopeSuppression` | `[EditorBrowsable(EditorBrowsableState.Never)]` added | marking | no | `src/Acme.Shop/AmbientScopeSuppression.cs:55`, `baseline.json#types[Acme.Shop.AmbientScopeSuppression].marked` |
| `Acme.Shop.AmbientScopeSuppression` | public -> internal | unmarked-break | no | `src/Acme.Shop/AmbientScopeSuppression.cs:55`, `baseline.json#types[Acme.Shop.AmbientScopeSuppression].visibility` |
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
| `Acme.Shop.Outbox.MsSql` | `Acme.Shop.Extensions.DependencyInjection`, `src/Acme.Shop.Outbox.MsSql/Acme.Shop.Outbox.MsSql.csproj:16` | removed | yes — no file sets IsPackable | release note required |
```

| Field | Form | Read by | Rule |
| --- | --- | --- | --- |
| a row | one reference added or removed in a packable module | the gate's release-note NFR (V5); FR-21 | rows come from `reference change` rows, from the forwarding reference of a forwarded move when the edge is new, and from a new module's own references |
| Package | the module name | — | the package id is the module name. A project that sets `PackageId` is cited with that id |
| Packable | `yes — {file:line}` or `yes — no file sets IsPackable` | E8; E12 | the setting that decides it, from the project file or the nearest `Directory.Build.props`. A module whose effective value is `false` has no row (AC-71), for example `src/Acme.Shop.Analyzer/Acme.Shop.Analyzer.csproj:8` |
| Note | `release note required` | E8 | fixed |
| empty section | `none` | the gate | the gate adds the release-note NFR only when the section is not `none` |

#### `## Tests that pin implementation`

```markdown
*Judgement: …*

### `` Acme.Shop.OutboxProducerMediator`2 ``

- **Change**: made internal
- **Constructing files**: {count} (`` baseline.json#test_constructions[Acme.Shop.OutboxProducerMediator`2].count ``)
- **Retargeting group**: yes
- **Facade path**: `Acme.Shop.CommandProcessorBuilder` (`src/Acme.Shop/CommandProcessorBuilder.cs:82`)
- **Test doubles**: none
- **Files**:
  - `Acme.Shop.Core.Tests` ({n}):
    - `tests/Acme.Shop.Core.Tests/{path}.cs`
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
| unmarked-break | `Acme.Shop.RelationDatabaseOutbox`: public -> internal | Public API impact |

**Rationale**: The class is public, abstract and unmarked, and four or more outbox modules derive from it (`## Baseline`, `## Dependencies`). Making it internal is an unmarked-break (`## Public API impact`). Moving it with a forward keeps its identity and its public API.

**Reshaped suggestion**:

- **Statement**: Move Acme.Shop.RelationDatabaseOutbox to a new Acme.Shop.Outbox.Relational with a forward, introduce a narrow dialect port, and keep the abstract base as an [Obsolete] shim.
- **Kind**: other
- **Source**: free text
- **Modules**: `Acme.Shop` (origin, existing); `Acme.Shop.Outbox.Relational` (destination, new)
- **Decision hidden**: How a relational outbox maps outbox operations onto one SQL dialect.
- **Evidence**: `src/Acme.Shop/RelationDatabaseOutbox.cs:17`

**Reshape clears**:

- unmarked-break, `Acme.Shop.RelationDatabaseOutbox`: the class stays public and keeps its identity through `[TypeForwardedTo]`, so no visibility narrows.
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

The target form:

<!-- routing-text:modules-target-form:begin -->
#### The target row

```markdown
| Metric | Subject | Comparator | Value | Rationale |
| --- | --- | --- | --- | --- |
| Ca | `Acme.Shop.Extensions.DependencyInjection` | = | 10 | 16 at baseline minus six spurious edges |
| edges | total | = | 143 | 149 at baseline minus six removed references |
| InternalsVisibleTo | total | = | 0 | invariant: InternalsVisibleTo is never acceptable (C-2) |
| cycles | total | = | 0 | invariant: MSBuild refuses ProjectReference cycles (C-5) |
```

The one-line rendering of a row joins Metric, Subject without its code span, Comparator and Value with single spaces: `Ca Acme.Shop.Extensions.DependencyInjection = 10`. Prose, the gate's summary and `requirements.md` use the rendering. ADRs restate the rows (FR-22, AC-65).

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
- A module subject is a module in `modules[]` or the Subject of a `create` row, whose baseline values are `absent`. A target on a new module is allowed (FR-19, FR-24), as in the requirements' option C example, `Ca Acme.Shop.Outbox.Relational >= 1`. Its rationale says the module is absent at baseline, and check reports its baseline value as `absent`. A module that a `merge` row merges away is never a subject, because the after record cannot hold it.
- A type subject has a value for that metric in the record: an entry in `seams[]` for `hooks`, an entry in `test_constructions[]` for `test-constructions`. A target on a type that the refactoring creates is never written (FR-19).
- Targets anticipate the forwarding reference. A forwarded move adds an origin-to-destination edge when none exists, which raises the origin's Ce and the destination's Ca (C-4).
- No two rows share metric, subject and comparator (FR-19).
<!-- routing-text:modules-target-form:end -->

The templates this command prints:

<!-- routing-text:templates:begin -->
| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Not on the route | the producing commands | ``{command} is not on flow `{flow}`'s route.`` followed by the next-step line |
| Artefacts missing | `/spec:approve` | ``Step `{step}` cannot be approved: its artefacts ({steps[step].artefacts joined with ", "}) are not all present. Run `{producer}` first.`` |
| No usable entry | every approver | ``Step `{step}` cannot be approved: kind `{steps[step].kind}` has no usable entry in the approval table. Nothing was written.`` |
| Sub-flow failed, questions | every approver | ``{approver} stopped: `{command}` failed in its questions pass: {reason}. {steps[step].marker} was not written, and this sub-flow wrote nothing.`` |
| Sub-flow failed, actions | every approver | ``{approver} stopped: `{command}` failed in its actions pass: {reason}. {steps[step].marker} was not written. Writes made by earlier sub-flow commands stay. Re-run {approver} to run the sub-flow again from `{approval_subflow[0]}`.`` |
| Step approved | every approver | ``Approved step `{step}` on flow `{flow}`: {steps[step].marker} gained a provenance line.`` |
| Gate, first question | a gate | ``Approve step `{N}` ({steps[N].artefacts joined with ", "}) and go on to produce step `{N+1}`?`` Options `Approve`, `Cancel` |
| Gate, declined | a gate | ``{approver} stopped: step `{N}` was not approved. Nothing was written.`` |
| Gate, existing artefact | a gate | ``Step `{N+1}`'s artefacts ({steps[N+1].artefacts joined with ", "}) already exist. What should {approver} do?`` Options `Approve as is` (or `Keep as is`), `Regenerate`, `Cancel` |
| Gate, second question | a gate | ``Approve step `{N+1}` ({steps[N+1].artefacts joined with ", "})?`` Options `Approve`, `Not now` |

<!-- routing-text:templates:end -->
