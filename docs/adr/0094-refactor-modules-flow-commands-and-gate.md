---
id: 0094-refactor-modules-flow-commands-and-gate
title: "The Refactor-Modules Flow, Its Commands and the Approval Gate"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-11-24
summary: "The refactor-modules flow is one definition file whose slip names five of its seven new /refactor:modules-* command files, as producers, gate and detour; each route-following command applies the resolver's stop, then a flow check, then its own step ladder, carrying identical copies of canonical texts that spec_text_tests.cs pins. /refactor:modules-approve runs the unmodified gate run contract behind two extra stops (row 5a, .requirements-approved without requirements.md, which design also applies; row 5b, an evaluation.md whose Record digest differs from the SHA-256 of baseline.json), design asks before replacing a re-opened spec's ADRs, and survey and suggest keep their records, and check its API candidates, in a self-ignoring .work/modules/ that suggest offers to delete through one exact rm allow-list entry."
tags:
  - "meta"
  - "workflow"
  - "testing"
---

# 0094. The Refactor-Modules Flow, Its Commands and the Approval Gate

Date: 2026-11-24

## Status

Accepted

## Context

A Brighter maintainer who wants to move a module boundary today has no route to follow. The `/spec:*` commands know one route, `feature`. On that route, requirements are drafted from an issue, so nothing checks a move against the codebase before an ADR is written, and nothing stops a wrong move. The routing-slip machinery (ADRs 0089 to 0092) lets a spec carry a different route. However, no flow exists yet that starts from an evaluated suggestion, gates the suggestion, and then rejoins the existing `design`, `tasks` and implementation commands unchanged.

**Parent Requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**Scope**: This ADR decides one thing — **the `refactor-modules` flow definition, the seven `/refactor:modules-*` command files that run it, and the gate that turns an approved evaluation into approved requirements**. It discharges these requirements:

- FR-1 — each command's precondition, the order it is checked in, and its message (*The resolution ladder*, and each command's ladder).
- FR-2 — the flow check, its message, and its place after the resolver's stop, violations and tamper cases.
- FR-3, command half — each command's invocation of the measurement script, the working records' paths, the working directory's self-ignoring `.gitignore`, and the mapping of outcomes to the no-modules and tooling-fault messages. The script's CLI and exit statuses are ADR 0093's.
- FR-13, presentation half — the survey's report: sort order, totals, faults, candidate order, printing the rules the record carries, and its copy in `.work/modules/survey.md`.
- FR-14 — `/refactor:modules-suggest` as the flow's starter: argument forms, validation before creation, numbering, write order, slip installation, `.current-spec` last, post-check, branch offer, and the closing question that keeps or deletes `.work/modules/`.
- FR-15, run half — evaluate's stop checks, clean-tree check, single measurement and write order. The content of `evaluation.md` is ADR 0095's.
- FR-20, gate half — the end-of-evaluate question and the Accept-reshape writes, and `/refactor:modules-approve`'s run of the gate run contract: the summary, the advisory warning, Cancel, the bypass record, and the stale-record stop. The verdict rules are ADR 0095's.
- FR-21 — drafting, validating and writing the refactoring-shaped `requirements.md`.
- FR-22 and FR-23, mechanics — how design and tasks reuse `/spec:design`'s and `/spec:tasks`' procedures, and the re-open "replace all" supersession found by the `Parent Requirement` link, with its confirmation and its `Supersedes` line.
- FR-24, route half — check's resolver handling and preconditions only. Everything else in check is ADR 0096's.
- FR-26 — every re-run row except check's, including the leftover-marker rows for approve and design, and approve's stale-record row.
- FR-27 — checks C1 to C10 of the starter contract, the copies of the routing texts and their registrations, and the resolver fixtures.
- NFR-3, contributing — the writes of survey, suggest, evaluate, approve, design and tasks.
- NFR-4 — the five edited files and nothing else.
- NFR-5 — the sub-agent each command launches, and the README's model-policy table.
- NFR-6 — front matter, the README section, the catalogue entry and the exact `rm` allow-list entry for `.work/modules`. ADR 0093 supplies the measurement-script entry, and ADR 0096 the API diff script entry.
- Acceptance criteria AC-1 to AC-6, AC-7 (survey message), AC-20 (presentation), AC-22 to AC-29, AC-34 to AC-36, AC-37 (gate part), AC-38 to AC-40, AC-42 to AC-44 (mechanics), AC-49 to AC-53, AC-55 (design and tasks parts), AC-56 to AC-59, AC-61 (survey), AC-67 (FR derivation), AC-70, AC-71's last item, AC-72 to AC-75, AC-77 and AC-81.

This ADR deliberately does not decide these things:

- The measurement record, the script's CLI, its exit statuses, its lexical rules and the metric-to-field map. ADR 0093 decides them.
- `evaluation.md`'s sections, the module card form, the target grammar and the verdict rules. ADR 0095 decides them. This ADR says only how the gate reacts to a verdict, and which of 0095's sections the gate and the producers read.
- Check's comparison, target judgement, module smells MS-1 to MS-8 and follow-up scheduling. ADR 0096 decides them. This ADR covers only check's route and precondition handling as a detour command.

### Terms

These words have the meanings that [requirements § Definitions](../../specs/0039-refactor-modules/requirements.md#definitions) gives them: **modules spec**, **active spec**, **suggestion**, **move**, **evaluation**, **verdict**, **gate**, **baseline record**, **after record**, **measurement record**, **target**, **working directory**, **module card** and **retargeting group** (FR-18). These words are defined in [spec 0040's definitions](../../specs/0040-routing-slips/requirements.md#definitions) and the spec README's route model: **slip**, **flow**, **step**, **kind**, **detour** and **route report**. [0089 § Terms](0089-slips-resolver-and-routing.md#terms) defines **route instructions** and **closing instructions**. [0090](0090-approval-sub-flows.md) defines **sub-flow instructions**, **provenance commands** and the **gate run contract**. [0091](0091-slip-creation-tamper-detection-and-route-change.md) defines **installation steps** and **creation record**. [0092](0092-routing-fixtures-and-test-scripts.md) defines **case**, **expectation** and **text block**. This ADR adds these words:

- **Flow check**: the test that the route report's flow is `refactor-modules`. *The resolution ladder* states it.
- **Leftover-marker row**: the gate row, numbered 5a, that stops when `requirements` is approved but `requirements.md` is absent. *The gate ladder* states it.
- **Stale-record row**: the gate row, numbered 5b, that stops when the digest on `evaluation.md`'s `**Record**` line differs from the SHA-256 of `baseline.json`. *The gate ladder* states it.
- **Working record**: the measurement record that survey or suggest writes into the working directory, `.work/modules/`, under a file name of its own. *The measurement run* states the paths.
- **Predecessor ADR**: an ADR that a re-opened design replaces. **Replacement**: the ADR written in a predecessor's place, once its frontmatter is stamped; before that it is a **draft**. The requirements' *replacement* covers both. **Finish**: the idempotent procedure that completes a re-open. *Re-open: replace all* states the rules that find each, and the procedure.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0093 | the measurement script and the record it emits: CLI, outcomes and exit statuses, the lexical rules for every measured quantity and candidate, the JSON record schema, its test script and fixtures |
| **0094** *(this one)* | the `refactor-modules` flow, its seven command files and the gate: the slip, how each command resolves the route, `/refactor:modules-approve`'s run contract, re-run effects, and the generation of `requirements.md` |
| 0095 | the evaluation document: `evaluation.md`'s section set, module cards, the target grammar and the verdict rules |
| 0096 | `/refactor:modules-check`: comparing the after record with the baseline and targets, module smells MS-1…MS-8 (including MS-8's public-API change detection) and follow-up scheduling |
| 0097 | how the API diff script reads source and compares it per `#if` symbol set: Roslyn syntax trees, symbol sets, member keys, normalised text and the candidates' `conditions` |

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### A refactoring has no route, so the spec commands would treat it as a feature

| Question | On the `feature` route today | On the `refactor-modules` slip |
| --- | --- | --- |
| Where does a run's state live? | a spec created by `/spec:new`, with no suggestion or baseline | `specs/NNNN-modules-{slug}/`, holding `suggestion.md`, `baseline.json` and a `.flow` slip |
| Who writes `requirements.md`? | `/spec:requirements`, from an issue | `/refactor:modules-approve`, from the approved evaluation |
| Where is a wrong move caught? | nowhere before the ADR | at the ✋ gate, which shows the verdict and warns on `NO-GO` or `RESHAPE` |
| What does `/spec:status` name after requirements? | `/spec:design` | `/refactor:modules-design` |
| What does `/spec:design` do on the spec? | writes an ADR | stops with "Another producer", naming `/refactor:modules-design` |
| What happens after `tasks.md`? | `/spec:implement` | `/spec:implement`, unchanged, with `/refactor:modules-check` offered as a detour |
| What happens if a re-open leaves `.requirements-approved` behind? | not applicable | the gate stops and names the marker to remove |

Three consequences follow from the table:

- A new flow needs a starter. Nothing else can create a spec on a route other than `feature`.
- Every command of the flow must refuse a spec on another route, before the route report's step templates can mislead it.
- The gate is the only place where a move becomes requirements. Everything the gate writes must therefore be derivable from `evaluation.md` alone.

The mechanism behind all three is the slip: each command asks the resolver where the spec is, and the slip names this flow's commands as producers. No `/spec:*` command needs to know the flow exists.

### The forces

- **No existing command changes.** NFR-4 allows five edited files, and none is a `/spec:*` command file.
- **Routing comes from the resolver.** Commands never read markers themselves (0089). Every state test uses `steps[].approved` and `steps[].artefacts_present`, except that design's D3 and D6 and its Finish procedure also test `.adr-list` and the ADR files directly.
- **The canonical texts are pinned.** `spec_text_tests.cs` compares each marked copy with the README block, pins the five gate-ladder rows, and fails a copied templates block that holds an unexpected template.
- **R4 and R15 read the real command directory.** `CommandCatalogue.Resolves` checks `.claude/commands/{family}/{name}.md` from the working directory (`resolve_route.cs:359-368`), for the step commands (R4) and the detour command (R15, `resolve_route.cs:495-518`), so fixtures naming the flow's commands fail until the files exist.
- **The gate contract's row 5 accepts `requirements` approved with `requirements.md` absent.** A partial re-open reaches that state, and design would then have nothing to link to.
- **A record that is deleted cannot be read.** Survey's report and record are what the user chooses a candidate from, and suggest's record is the evidence for its candidate check. A record removed when its command ends cannot be inspected during a run, and survey's is gone before suggest starts.
- **The root `.gitignore` is not an allowed edit.** NFR-4 names the five existing files the flow edits, and `.gitignore` is not one of them. Anything the commands keep in the work tree must therefore ignore itself.
- **An `rm` rule ending in `:*` permits extra operands.** A prefix rule on `rm` would allow any further path on the same command line.
- **Sub-agents never prompt.** Every question, including the gate's, runs in the main agent (NFR-5).
- **The resolver's summary lines are bounded.** `resolve_route_tests.cs` fails any `--all` summary line over 650 characters, and the shared-violations check over the fixture specs must stay exactly as it is.

## Decision

**The flow is one definition file whose slip names five of the seven new command files, as its producers, its gate and its detour; each command resolves the route, applies a flow check, then a step-specific ladder, carrying identical copies of the canonical texts, and `/refactor:modules-approve` runs the unmodified gate run contract behind two extra stop rows.**

The slip carries the route, so the flow adds files and edits only the five files NFR-4 allows. The four route-following commands share one resolution ladder and differ only in their last rungs. The gate is the copied contract plus four things: a summary in its first question, an advisory warning when the verdict is not `GO`, and two stop rows that run before the contract, the leftover-marker row and the stale-record row. Design and tasks reuse `/spec:design`'s and `/spec:tasks`' procedures by reading those files at run time, because they cannot edit them and must not fork them. The texts this flow adds are canonical in the refactor README's new section and are pinned by the same text-comparison script as the spec texts.

### The mechanism, end to end

#### The resolution ladder

Every route-following command (evaluate, approve, design and tasks) applies these rungs in order. The first rung that fails prints its message and stops the command. A stop at L1 to L4 creates or modifies no file, and so does a stop on a command's own ladder unless that ladder states a write before it.

| # | Rung | Read from | On failure |
| --- | --- | --- | --- |
| L1 | The resolver runs and prints a parseable `route-report:` line | route instructions (marked copy) | the resolver tooling-fault sentence |
| L2 | `stop` is `null`: `.current-spec` is usable, and the slip is valid and not tampered | route instructions | `stop.message` |
| L3 | `flow.name` is `refactor-modules` | the flow-check block (marked copy) | the flow-mismatch message |
| L4 | The command's step is on the slip, and the command is its producer (for the gate: `gate.command`, and `marker_writer` per C10) | the step's report fields | Not on the route, or Another producer |
| L5 | The step's precondition | the command's own ladder below | that ladder's message |
| L6 | The re-run rows of FR-26 | the command's own ladder below | that row's message |
| L7 | The work, then the closing instructions (marked copy) | — | — |

The flow-mismatch message is FR-2's text, with `{dir}` as the last path segment of the report's `spec` and `{flow}` as `flow.name` (`feature` for a legacy spec):

```
Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules spec with /refactor:modules-suggest.
```

Two invariants read off the ladder:

- L3 comes after L2 and before L4. A spec on another flow therefore never reaches the "Not on the route" or "Another producer" template (AC-3). An invalid or tampered slip is reported before its flow name is trusted (FR-2).
- No rung from L1 to L4 writes, so a stop at L1 to L4 leaves `git status --porcelain` unchanged (AC-2, AC-3). A command ladder's stop, such as a failed precondition (AC-4), writes nothing unless that ladder states a write before it: EV7's checklist stop follows the `baseline.json` measurement, and design's D4 stop can follow the silent regeneration of `docs/adr/index.md` that D3's row describes (FR-22, AC-71).

`/refactor:modules-check` is a detour and does not follow the route, so it applies its own ladder, *The check ladder*. `/refactor:modules-survey` is not on the route and runs no resolver.

#### The gate ladder

`/refactor:modules-approve` finds its step as the one whose `gate.command` is `/refactor:modules-approve`. On this slip, N is `evaluation` and N+1 is `requirements`. After L1 to L4 it checks C10: `steps[N].marker_writer` and `steps[N+1].marker_writer` are both itself. Then it applies row 5a, then row 5b, and then the copied gate run contract.

| # | Starting state, from the route report | What the gate does | FR-26 row, AC |
| --- | --- | --- | --- |
| 5a | `steps[requirements].approved` true and `steps[requirements].artefacts_present` false, whatever `evaluation`'s state | Stops with the leftover-marker message. Writes nothing | FR-26's leftover-marker row, AC-72 |
| 5b | `evaluation.md` and `baseline.json` both present, and the SHA-256 of `baseline.json` differs from the digest on `evaluation.md`'s `**Record**` line, or that line is absent; whatever the markers' state | Stops with the stale-record message. Asks no question and writes nothing | FR-26's stale-record row, AC-77 |
| 1 | `evaluation` unapproved; `requirements.md` absent; `requirements` unapproved | First question, with the summary and, unless `GO`, the warning. Approves `evaluation`, drafts and writes `requirements.md`, then asks the second question | AC-34, AC-37 |
| 2 | `evaluation` unapproved; `requirements.md` present; `requirements` unapproved | First question, approves `evaluation`, then the existing-artefact question (`Approve as is`, `Regenerate`, `Cancel`). Regenerates only on `Regenerate` | AC-38 |
| 3 | `evaluation` approved; `requirements.md` absent; `requirements` unapproved | Drafts and writes `requirements.md`, then the second question. No first question and no second `evaluation` provenance line | AC-38 |
| 4 | `evaluation` approved; `requirements.md` present; `requirements` unapproved | Existing-artefact question only | AC-38 |
| 5 | `requirements` approved, `requirements.md` present | First question if `evaluation` is unapproved, then approves it. Never touches `requirements.md`. With both approved, runs the closing instructions only | AC-38 |

Row 5a is evaluated before the contract's step 1, so the contract's row 5 only ever meets the "present" half of its starting state. The canonical contract text is unchanged and still reads "its artefacts present or absent". Row 5a lives only in the approve and design command files, as a copy of a block that is canonical in the refactor README. The leftover-marker message is:

```
Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.
```

Removing the marker lands the next run on row 3 when `evaluation` is approved, and on row 1 when it is not. Both rows produce `requirements.md`. `/refactor:modules-design` applies the same block after its precondition, because in the row-5a state the route names design as the next step.

Row 5b runs after row 5a and before the contract's step 1, so it precedes the first question and every write. It computes the digest with `shasum -a 256 "specs/{dir}/baseline.json"`, or with `sha256sum` where `shasum` is absent, and compares it with the `**Record**` line of ADR 0095's `## Baseline`. When `evaluation.md` or `baseline.json` is absent, row 5b passes, and the contract's artefacts-missing template reports the absence. The stale-record message is:

```
Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate to evaluate the current record. Nothing was written.
```

`{recorded}` is the digest on the `**Record**` line, or `none` when the line is absent, and `{current}` is the digest just computed. The state arises when an evaluate re-run re-measures `baseline.json` and then stops at ADR 0095's agent checklist, which leaves the previous `evaluation.md` in place. Row 5b follows row 5a because row 5a reads only the route report, while row 5b reads two files, and when both hold the user clears the leftover marker first. Row 5b lives only in the approve command file, so it is not a canonical block.

These invariants read off the gate ladder:

- No path writes `requirements.md` or `.requirements-approved` unless `.evaluation-approved` exists first (FR-20, last paragraph).
- No question is asked about an evaluation that does not describe the current `baseline.json` (row 5b, AC-77).
- `Cancel` at the first question prints the contract's declined message and writes nothing (AC-35).
- The gate produces `requirements.md` only in rows 1 and 3, or after `Regenerate`, so it never overwrites the file without asking.
- An interruption leaves one of the contract's interrupted states. A re-run lands on row 3 or 4, never on 5a, because the gate writes `requirements.md` before `.requirements-approved`.

The gate run, in row 1:

```mermaid
sequenceDiagram
    participant U as User
    participant AP as modules-approve
    participant RR as resolve_route.cs
    participant SA as Plan sub-agent
    participant SD as spec directory
    AP->>RR: --current
    RR-->>AP: route report
    AP->>AP: stop, flow check, gate step, C10, row 5a
    AP->>SD: SHA-256 of baseline.json against the Record line, row 5b
    AP->>SD: read verdict, moves, impacts, targets from evaluation.md
    AP->>U: first question with summary, and the warning unless GO
    U-->>AP: Approve
    AP->>SD: provenance line to .evaluation-approved
    AP->>RR: --current, read the requirements precondition
    AP->>SA: draft requirements.md from evaluation.md
    SA-->>AP: requirements.md as text
    AP->>AP: validate V1 to V9
    AP->>SD: write requirements.md
    AP->>U: second question
    U-->>AP: Approve
    AP->>SD: provenance line to .requirements-approved
    AP->>RR: --current
    AP->>U: next-step line naming /refactor:modules-design
```

#### The first question

The gate prints a summary immediately before it calls `AskUserQuestion`:

- the verdict, read from `evaluation.md`'s `## Verdict`
- the `## Moves` table
- the non-`none` rows of `## Public API impact`
- the `## Targets` rows
- the titles of the FRs and NFRs that `requirements.md` would declare

The titles are derived without drafting: one FR per row of `## Moves`, one FR per retargeting group in `## Tests that pin implementation`, then FR-21's fixed NFRs, and the release-note NFR when `## Package dependency impact` is non-empty (AC-67).

The question text is the canonical "Gate, first question" template, with options `Approve` and `Cancel`. When the verdict is `NO-GO` or `RESHAPE`, the question text opens with this line, and then asks the same question:

```
Warning: the evaluation's verdict is {verdict}, not GO. Findings that ruled out GO: {findings joined with "; "}. Choosing Approve proceeds against this verdict.
```

The findings are the ones ADR 0095's `## Verdict` lists as ruling out `GO`, each rendered as `{Finding}: {Subject} ({Section})`, with Section the heading text without `## `, as ADR 0095's verdict form gives it. The gate offers no other option and accepts no `--force` (FR-20).

#### Producing `requirements.md`

The gate launches a `Plan` sub-agent on the model that the README's policy table names (**opus**, *The model-policy table*). Its prompt holds:

- `evaluation.md` and `suggestion.md`, as text
- the path of `baseline.json`, which is too large to inline
- `.issue-number`'s value when it exists, or the candidate id from `suggestion.md`'s Source
- the verdict, its findings, and today's date from `date +%Y-%m-%d`
- the *Requirements Template* and *Declaration form* sections of `.claude/commands/spec/requirements.md`, read at run time
- FR-21's rules, stated in the command file

The sub-agent returns text. The main agent then checks it, sends it back once on any failure, and otherwise fixes it before writing. It never writes a file that fails a check. When a check still fails after the main agent's fix, the gate prints the failing checks and stops without writing `requirements.md`. `evaluation` stays approved and `.requirements-approved` is not written, so a re-run lands on row 3 and drafts again.

| # | Check | Fails when |
| --- | --- | --- |
| V1 | Headings | the H1, H2 and H3 headings differ in wording or order from the template's |
| V2 | Linked issue | `**Linked Issue**` is not `#{n}`, `N/A — survey candidate {id}` or `N/A — free-text suggestion`, according to `suggestion.md`'s Source |
| V3 | Verdict line | the line after `**Linked Issue**` is not `**Evaluation verdict**: {verdict}`, or it lacks ` — approved against this verdict on {YYYY-MM-DD}` when the verdict is not `GO` |
| V4 | FR count | the number of FR declarations differs from the number of `## Moves` rows plus retargeting groups |
| V5 | NFR set | any of FR-21's five fixed NFRs is missing, or the release-note NFR is missing when `## Package dependency impact` is non-empty |
| V6 | Declaration form | any FR or NFR is declared by a heading or a numbered-list item rather than the bold lead-in |
| V7 | ACs | any AC is not in the form `**AC-n** *(ids)* **Given** … **when** … **then** …`, or any FR or NFR is cited by no AC |
| V8 | Additional context | `## Additional Context` does not link `evaluation.md` and `baseline.json`, or does not incorporate the module cards by reference |
| V9 | Bypass record | the verdict is not `GO` and there is no `Bypassed findings` list naming each finding with its `evaluation.md` section, in the gate warning's `{Finding}: {Subject} ({Section})` form |

#### The other commands' ladders

`/refactor:modules-evaluate`, after L1 to L4. The flow-specific step is found by kind `evaluation`.

| # | Condition | Effect |
| --- | --- | --- |
| EV1 | `steps[tasks].artefacts_present` and `grep -E '^- \[[xX]\]'` matches a line of `tasks.md` | FR-26's implemented-tasks stop |
| EV2 | `steps[evaluation].approved` | FR-26's re-open message |
| EV3 | `steps[requirements].artefacts_present` | FR-26's drafted-requirements stop |
| EV4 | any of `steps[requirements].approved`, `steps[design].approved`, `steps[design].artefacts_present`, `steps[tasks].artefacts_present`, `steps[tasks].approved`, or `test -f` of `after.json` or `check.md` | FR-26's dependent-files stop, listing the files present |
| EV5 | `git status --porcelain -- src tests` is non-empty | FR-15's clean-tree stop (AC-29) |
| EV6 | `steps[evaluation]`'s `evaluation.md` exists | Read the previous verdict, then run EV7, then, when EV7 wrote `evaluation.md`, print `Replaced the previous evaluation (verdict {previous verdict}).` |
| EV7 | otherwise | Take `git rev-parse HEAD` with the measurement, and measure once into `baseline.json`; run the analysis sub-agent (content: ADR 0095), write `evaluation.md` only when the draft passes ADR 0095's agent checklist, E1 to E13, and otherwise print that ADR's checklist stop; present, then the closing instructions |

On `RESHAPE`, evaluate asks `Accept reshape` or `Keep as is` after presenting. Accept reshape first applies suggest's module checks to the reshaped Modules field: S5 to each existing module and S6 to each new module. An S5 failure stops with the not-a-src-module message. A cancelled S6 question stops with `Reshape stopped: '{name}' already exists and no choice was made. suggestion.md and evaluation.md are unchanged.` Either stop leaves `suggestion.md` and `evaluation.md` unchanged. An S6 answer amends the reshaped Modules field, and the amended fields are the ones passed and written. Otherwise evaluate passes the reshaped fields to the planning sub-agent as text, in place of `suggestion.md`'s, and re-runs the analysis against the existing `baseline.json`. Only when that draft passes ADR 0095's agent checklist, E1 to E13, does evaluate write, in this order: `suggestion.md`, holding the reshaped fields and then the previous fields under `## History`; then `evaluation.md` (AC-36). On a later reshape, the previous fields go first under the single `## History`, followed by its existing entries unchanged. On the checklist stop it writes neither file. `baseline.json` is neither re-measured nor rewritten on any Accept-reshape path, and EV5, the clean-tree check, is not run again (FR-20). Keep as is prints FR-20's message and writes nothing.

When an Accept reshape writes `evaluation.md` and its verdict is again `RESHAPE`, evaluate presents it and asks `Accept reshape` or `Keep as is` again, and the next Accept reshape runs the paragraph above from the module checks, against the same `baseline.json` and still without EV5. Each reshape analysis is a new analysis with its own one-revision budget (ADR 0095), so each launches at most two sub-agents. The loop ends at `Keep as is`, at a verdict that is not `RESHAPE`, or at a stop.

`/refactor:modules-design`, after L1 to L4:

| # | Condition | Effect |
| --- | --- | --- |
| D1 | `steps[design].precondition.holds` is false | print `precondition.message` (AC-4) |
| D2 | the leftover-marker block's condition holds | the leftover-marker message (AC-73) |
| D3 | a draft or replacement exists, every predecessor is the `{p}` of one, and a Finish item other than the index is pending (*Re-open: replace all*) | run Finish, which ends with the closing instructions and stops. D4's message is not printed, and the argument is not used. When a draft or replacement exists and the index is the only pending item, D3 does not fire: design regenerates the index by Step 7 item 5's command, prints nothing for it and gives no release-notes advice, and goes on to D4 |
| D4 | `steps[design].artefacts_present`, and the argument is empty or its slug is the focus of an ADR in `.adr-list` | FR-22's already-has-ADRs stop |
| D5 | `steps[design].artefacts_present` and the focus is distinct | add one ADR by `/spec:design`'s procedure (AC-55, AC-71) |
| D6 | `.adr-list` absent and a predecessor is the `{p}` of no draft or replacement | ask `Replace all` or `Cancel`, then replace each such predecessor and run Finish (*Re-open: replace all*, AC-74) |
| D7 | otherwise | the first ADR, with the focus from the argument, or asked as `/spec:design` asks |

`/refactor:modules-tasks`, after L1 to L4:

| # | Condition | Effect |
| --- | --- | --- |
| T1 | `steps[tasks].precondition.holds` is false | print `precondition.message` (AC-4) |
| T2 | `steps[tasks].artefacts_present` and `steps[tasks].approved` | `Spec {dir}'s tasks.md is approved; it will not be regenerated.` (AC-50) |
| T3 | `steps[tasks].artefacts_present` | ask `Replace` or `Cancel`. Cancel writes nothing (AC-55) |
| T4 | otherwise, or after Replace | draft by `/spec:tasks`' procedure, validate, write, then the closing instructions only (AC-53) |

#### The check ladder

`/refactor:modules-check` is a detour, so it carries its own resolver step rather than the route instructions. FR-2 orders an invalid slip before a tampered one, which is the reverse of the precedence the resolver gives `stop`.

| # | Condition | Effect |
| --- | --- | --- |
| K1 | the resolver cannot run, or prints no parseable line | the resolver tooling-fault sentence |
| K2 | `stop` is not `null` and `stop.reason` begins `current-spec-` | `stop.message`, which recommends `/spec:switch` (AC-2) |
| K3 | `valid` is false | each `violations[].message`, in order |
| K4 | `tampered.value` is true | `stop.message`, the tamper case |
| K5 | the flow check fails | the flow-mismatch message (AC-3) |
| K6 | `test -f "{spec}/baseline.json"` fails | `Spec {dir} has no baseline record. Run /refactor:modules-evaluate first.` |
| K7 | `evaluation.md`'s `## Targets` has no target row, in ADR 0095's grammar | `Spec {dir}'s evaluation lists no targets. Run /refactor:modules-evaluate first.` |
| K8 | otherwise | ADR 0096's procedure |

#### The starter

`/refactor:modules-suggest` follows `/spec:new`'s shape (C1 to C3, C7), with FR-14's validation inserted before any creation.

| # | Step | Stops with |
| --- | --- | --- |
| S1 | `resolve_route.cs -- specs/ --definition refactor-modules`, before anything else | the tooling-fault sentence, or `stop.message` when `valid` is false (C1a, AC-51) |
| S2 | The argument, trimmed, is not empty | FR-14's usage line (AC-28) |
| S3 | Classify the argument as (a), (b) or (c) | — |
| S4a | (a) Measure by the measurement-run block, with `{out}` as `.work/modules/suggest-record.json`, and search its `candidates[]` with `grep -F` for the line holding `"id":"{argument}"`, the argument exactly as typed, so that no character of the id is read as a pattern. An id is `{kind}:{subject}` in the subject form that ADR 0093's candidate table gives for its kind, for example `spurious-reference:{A}->{B}` or `duplicated-module:{N}+{N}.V{digits}`. The record is kept | the not-in-survey message (AC-24) |
| S4b | (b) `gh issue view {n} --json number,title,body,comments`. Ask the user to choose one move when there are several | `Could not read issue #{n}: {reason}.` (AC-27) |
| S4c | (c) Restate as a structured suggestion and ask the user to confirm or correct it | — |
| S5 | Each **existing** module: `test -f "src/{name}/{name}.csproj"` | the not-a-src-module message (AC-25) |
| S6 | Each **new** module: the same test must fail. Otherwise ask, as FR-14 does, whether the user meant "the existing module or a different new name". **The existing module** re-marks that Modules entry as existing, which S5's test already accepts. **A different new name** takes the name the user gives in place of the entry's, and S6 runs again on it. The question is **cancelled** when the user dismisses it or gives no choice, which is FR-20's "cancelling" | a cancelled S6 question prints `No spec created: '{name}' already exists and no choice was made.` and stops, creating no spec (AC-26) |
| S7 | Derive `{slug}`, at most 50 characters of `[a-z0-9-]`. Number `{NNNN}` by `/spec:new`'s rule. `{dir}` is `{NNNN}-modules-{slug}` | Spec name, when the slug is empty |
| S8 | `git check-ignore -q --no-index "specs/{dir}/.flow"`, then `mkdir "specs/{dir}"` with no `-p` | Spec ignored, Spec exists, Start failed |
| S9 | Write `README.md`. Run the installation steps with `{S}` as `.agents/crave/flows/refactor-modules.flow`. Write `.issue-number` for form (b), then `suggestion.md` in ADR 0095's field form (FR-14's six bold-labelled fields, each Modules entry written `` `{name}` ({role}, {existing or new}) `` and the entries joined by `; `), then `specs/.current-spec`, last | New spec failed |
| S10 | Post-check: `--spec "{dir}"`. Flow `refactor-modules` from `slip`, valid and not tampered gives the next-step line, which names `/refactor:modules-evaluate`. Anything else gives the Post-check template with `{target}` as `refactor-modules`. No write is undone | — (AC-51) |
| S11 | Only after a successful S10: offer `git switch -c "spec/modules-{slug}"`, and run it only on acceptance | — (AC-23) |
| S12 | When S9 completed and `test -d .work/modules` succeeds: ask `Keep` or `Delete` for `.work/modules/`, listing its files. `Delete` runs `rm -rf .work/modules`. `Keep`, or a dismissed question, leaves it. `.work/.gitignore` is never removed | `Could not remove .work/modules: {reason}. The spec is created; remove the directory by hand.` No write is undone (AC-75) |

S1 to S6 run before the spec directory exists, so every validation stop creates no spec. Form (a) leaves only its working record, which is ignored. The definition check comes before the usage check, so that a broken definition is reported whatever the argument (C1a). S12 is the only step in the flow that removes the working directory. Survey never removes it, so its report and record stay for the user to read while choosing a candidate.

#### The measurement run

Survey, suggest, evaluate and check carry one marked copy of the measurement-run block. It holds the working-directory preparation, the invocation, the outcome mapping and the tooling-fault message. ADR 0093 fixes the exit statuses that the block maps. Each command states its own `{out}`:

| Command | `{out}`, written exactly so | Afterwards |
| --- | --- | --- |
| survey | `.work/modules/survey-record.json` | kept, ignored. Survey also writes the report it prints to `.work/modules/survey.md`. A re-run overwrites both |
| suggest, form (a) | `.work/modules/suggest-record.json` | kept, ignored, until S12's question. A re-run overwrites it |
| evaluate | `"specs/{dir}/baseline.json"` | kept, tracked |
| check | `"specs/{dir}/after.json"` | kept, tracked (ADR 0096) |

When `{out}` lies under `.work/modules/`, the block prepares the working directory before the script runs:

1. `mkdir -p .work/modules`
2. If `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.

The pattern `*` matches every path under `.work/`, including `.work/.gitignore` itself, so the working directory is ignored with no edit to the root `.gitignore`, and `git status --porcelain` never shows it. `.work/` is a repository-level scratch area that other flows may share later. This flow owns `.work/modules/`, where its commands write, and `.work/tests/`, where its two test scripts build their fixture copies and scratch repositories (ADR 0093, ADR 0096). The test scripts create `.work/.gitignore` by the same rule. S12's removal names `.work/modules` only, so it never touches a test run, and the flow never removes `.work/.gitignore`.

The invocation is `dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out {out}`, from the repository root. Its outcomes map as follows:

- Exit `0`: read the record with Grep, one entry per line.
- Exit `3`: print `No src modules found: ./src/*/*.csproj matched nothing.` and stop (AC-7).
- Any other exit, or a record that does not parse, prints the measurement tooling-fault message and stops (AC-52):

```
{command} could not run the measurement script (.agents/crave/scripts/refactor/modules_measure.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script or the .NET SDK.
```

`{outcome}` is `usage error` for `2`, `internal fault` for `70`, `record does not parse` for an unreadable record, and `exited {n}` otherwise, including `127` for a missing `dotnet`. Every `{out}` is a literal relative path, so the command text matches ADR 0093's allow-list entry with no variable to expand, and lies where ADR 0093's output check accepts it.

The survey presents the record without a sub-agent:

- the shape table from `modules[]`, sorted by `ca` descending, then `name` ordinally
- the totals
- each graph fault, or `No graph faults.`
- the candidates in the record's order, which is FR-13's kind order
- the thresholds and phrase list from `candidate_rules`
- the U1 to U4 use rules, quoted from the README

The survey writes the same text to `.work/modules/survey.md`. It makes no other write, and both its files are ignored, so `git status --porcelain` does not change (AC-22).

#### Re-open: replace all

D3 and D6 find the spec's ADRs by the `Parent Requirement` link. **Linked ADRs** are the files under `docs/adr/` whose `**Parent Requirement**` line contains `specs/{dir}/requirements.md`. A linked ADR is **live** when its frontmatter `status` is not `Superseded`. A linked ADR whose `## Status` carries the line `Supersedes [{p}]({p}.md).`, where `{p}` is a linked ADR, **belongs to the re-open** when `{p}` is live or `.adr-list` names the ADR itself, and `{p}` is then the `{p}` of that ADR. Such an ADR is a **draft** while it has no frontmatter, that is while its first non-empty line, `awk 'NF{print; exit}'`, is not `---`, and a **replacement** once `write_adr_metadata … init` has stamped it. A draft is not yet a replacement. The **predecessor set** is every live linked ADR that neither belongs to the re-open nor is named in `.adr-list`, and "predecessor" means a member of that set. An ADR that D5 adds after a re-open is named in `.adr-list`, so it is not a predecessor. A later re-open replaces an earlier one's replacements and D5 additions alike: with `.adr-list` removed and their own `{p}` `Superseded`, they neither belong to a re-open nor are listed, so they are predecessors.

D6 runs three steps:

1. Ask `Replace all` or `Cancel`, listing every predecessor, which, with `.adr-list` absent, is every linked ADR not already `Superseded` outside the re-open, as FR-22 requires. A predecessor that is already the `{p}` of a draft or replacement is marked `already drafted, will be superseded`. `Cancel` writes nothing.
2. For each predecessor `{p}` that is the `{p}` of no draft or replacement, in id order, write one draft, which becomes its replacement when Step 7 item 4 stamps it. Only these parts of `/spec:design` apply while drafting it:
   - Step 3, items 1, 2 and 4: the number is the next free number under `docs/adr/`, and the file name is `{NNNN}-{focus}.md` with the focus fixed to `{p}`'s (its file name without the number). Item 3 does not apply, so no focus is asked.
   - Steps 4 to 6: prior art, inputs and the `Plan` sub-agent's draft, with `{p}`'s text as an extra input. In Steps 5 and 6, the siblings are the replacements and drafts already written in this run or an earlier interrupted run, passed as text, and, for each predecessor still without either, its one-line decision. The draft's `### Where this ADR sits` map has a row for each replacement or draft already written and none for one not yet written, and has no row for any predecessor. Finish adds the missing rows.
   - Step 7, item 1 (validate, including its re-check of the number against `docs/adr/` just before writing), item 2 (write) and item 3 (the mechanical checks), and item 4 only as `write_adr_metadata … init`.

   The draft's `## Status` holds `Proposed`, then the line `Supersedes [{p}]({p}.md).` Its `## References` names no other ADR after "Supersedes". Step 7 item 4's `supersede`, item 5 (the index), item 6 (the `.adr-list` append), item 7 (the sibling back-fill) and item 8 (the release-notes recommendation) do not run here. Finish runs each of them once, after every draft is written, so no `.adr-list` exists until then.
3. Run Finish.

**Finish** completes a re-open. Each of its steps is safe to repeat, so D6 runs it at the end of every run, and D3 runs it on a later run that finds one of its items pending:

1. For each draft, run Step 7 item 3's mechanical checks. When they pass, run `write_adr_metadata … init` with a summary and one to four tags that the main agent takes from the draft's text, under Step 7 item 1's summary-and-tags check. When they fail, redraft it for its `{p}` by step 2's parts other than Step 3 and other than Step 7 item 1's number re-check. The redraft overwrites its own file, so it keeps its number, and is then stamped there.
2. Write `.adr-list` in a single Write. When it is absent, the file names exactly the replacements, in id order. When it is present, the file holds its existing lines unchanged, then each replacement they do not name, so that an ADR that D5 added since stays listed. A partly written list therefore cannot occur.
3. For each replacement whose `{p}` is not yet `Superseded`, run `write_adr_metadata docs/adr/{p}.md supersede --by {replacement}`.
4. Regenerate `docs/adr/index.md` by Step 7 item 5's command.
5. Back-fill every replacement's `### Where this ADR sits` map so that it has a row for every other replacement and none for the `{p}` of any replacement: add each missing row, and remove each row for such a `{p}`. A row is found by the map-row test below, which also decides what is missing. No other row is removed, so a D5 ADR's row stays. Each file's own row stays bolded and marked *(this one)*.
6. Give Step 7 item 8's release-notes recommendation when any replacement records a break. The recommendation is advisory, and a run interrupted after step 5 does not repeat it, because nothing is then pending.
7. Run the closing instructions, which print the next-step line, then stop.

D3 fires only when Finish would change a file other than the index, so that a re-open that finished normally leaves a later run with no argument to D4's already-has-ADRs stop, as FR-22 says. Each item is tested mechanically:

| Finish item | Pending when |
| --- | --- |
| a draft | the first non-empty line of an ADR that belongs to the re-open is not `---` |
| `.adr-list` | `test -f "specs/{dir}/.adr-list"` fails, or no line of it names some replacement by the ADR selection rule's step 1 (trimmed, a leading `docs/adr/` removed), tested by the list test below |
| a supersession | `grep -q '^status: Superseded$'` fails on the `{p}` of some replacement |
| a sibling map | by the map-row test below, a replacement's map has no row for some other replacement, or has a row for the `{p}` of some replacement |
| the index | the regenerated index differs from `docs/adr/index.md`, by the index test below. This item alone never makes D3 fire |

The tests, with `{NNNN}` an ADR's four-digit number, `{file}` the replacement's path and `{name}` a replacement's file name:

```bash
# map-row test: the map of {file} has a row for the ADR numbered {NNNN}; the row's first cell holds the number, bolded or not
awk '/^### Where this ADR sits/{f=1;next} /^#/{f=0} f' {file} | grep -Eq '^\| (\*\*)?{NNNN}(\*\*)? '
# list test: .adr-list names {name}
grep -Eqx '[[:space:]]*(docs/adr/)?{name}[[:space:]]*' "specs/{dir}/.adr-list"
# index test: exits non-zero when the index is stale
awk -f .claude/commands/adr/generate_adr_index.awk docs/adr/[0-9]*.md | git diff --no-index --quiet -- docs/adr/index.md -
```

Map rows hold the number, not the id. A replacement or D5 ADR takes the next free number, so no other ADR in the map shares its number. A spec with no ADR that belongs to a re-open never reaches the items.

An interrupted run leaves either a predecessor that is the `{p}` of no draft or replacement, so that D6 asks again and drafts only those (AC-74), or every predecessor covered, so that D3 completes the rest without asking again (AC-81). A replacement or draft already written keeps its number, and only a missing one takes a new number. The number is an ordering hint, not an identity, so a gap left by an interrupted run is acceptable. Step 2's id order keeps the replacements in their predecessors' order, so FR-23's highest-numbered-card rule is unaffected. Every ADR in the final `.adr-list` is `Proposed` or `Accepted`, as `/spec:implement` requires (AC-70).

### Where the pieces live

```mermaid
flowchart LR
    subgraph FLOWS[".agents/crave/flows/"]
        DEF["refactor-modules.flow<br/>new"]
        APR["approvals.md<br/>changed, evaluation row"]
    end
    subgraph REF[".claude/commands/refactor/"]
        CMDS["seven modules-*.md commands<br/>new"]
        RRD["README.md<br/>changed, flow section and six canonical blocks"]
        MS["modules_measure.cs<br/>new, ADR 0093"]
        AD["modules_api_diff.cs<br/>new, ADR 0096"]
    end
    subgraph SPECCMD[".claude/commands/spec/"]
        RES["resolve_route.cs<br/>unchanged"]
        SRD["README.md<br/>unchanged, canonical routing texts"]
        PROC["design.md, tasks.md, requirements.md<br/>unchanged, procedures reused"]
        STT["spec_text_tests.cs<br/>changed, registrations"]
        RRT["resolve_route_tests.cs<br/>unchanged"]
    end
    subgraph FIX[".agents/crave/test-fixtures/routing/"]
        FX["mod-* cases and expectations<br/>new"]
    end
    subgraph RUN["specs/NNNN-modules-slug/"]
        SL["slip, record, suggestion, evaluation,<br/>baseline, requirements, tasks"]
    end
    subgraph WORK[".work/, ignored, created at run time"]
        WGI[".gitignore, holding *"]
        WM["modules/<br/>working records, survey report,<br/>API candidates"]
    end
    subgraph CONF[".claude/"]
        SET["settings.json<br/>changed, three entries"]
        CAT["commands/README.md<br/>changed, catalogue entry"]
    end
    CMDS -->|runs| RES
    CMDS -->|runs| MS
    CMDS -->|runs| AD
    CMDS -->|copies texts of| SRD
    CMDS -->|copies texts of| RRD
    CMDS -->|reads at run time| PROC
    CMDS -->|writes| SL
    RES -->|reads| DEF
    RES -->|reads| APR
    RES -->|reads| SL
    STT -->|compares| CMDS
    RRT -->|runs| RES
    RRT -->|reads| FX
    SET -->|permits| MS
    SET -->|permits| AD
    CMDS -->|creates| WGI
    CMDS -->|writes| WM
    AD -->|writes| WM
    SET -->|permits removal of| WM
```

Dependencies point from the commands to the resolver, the script and the texts they copy. Nothing in `.claude/commands/spec/` refers to this flow, except the registrations in `spec_text_tests.cs`. The resolver learns of the flow only by reading its definition, which is how the route model adds a flow. `.work/` is not a delivered file: survey, suggest and check create it at run time, and it ignores itself. Survey and suggest write their working records there, and check (ADR 0096's P6) writes the API diff script's `api-candidates.json` there.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Holds the route | `refactor-modules.flow` (`.agents/crave/flows/`) | Names the four steps, their producers, artefacts, markers and marker-writers, the hand-off and the detour | knowing | `approvals.md` |
| Holds the evaluation's approval work | the `evaluation` row (`.agents/crave/flows/approvals.md`) | Declares that approving an evaluation runs no sub-flow | knowing | the resolver |
| Judges the route | `resolve_route.cs` (`.claude/commands/spec/`, unchanged) | Validates the slip and reports each step's state, precondition and the next step | deciding | the definition, the spec directory |
| Lists candidates | `/refactor:modules-survey` (`modules-survey.md`) | Presents the record's shape, faults and candidates, keeps its record and report in the working directory, and leaves the tracked tree unchanged | doing | the measurement script |
| Starts a spec | `/refactor:modules-suggest` (`modules-suggest.md`) | Validates one suggestion, creates the spec, installs the slip, post-checks, and offers to delete the working directory | doing, deciding | the resolver, the script, `gh` |
| Produces the evaluation | `/refactor:modules-evaluate` (`modules-evaluate.md`) | Guards re-runs, measures the baseline once, writes `evaluation.md` through a sub-agent | doing, deciding | the script, a `Plan` sub-agent |
| Gates the move | `/refactor:modules-approve` (`modules-approve.md`) | Applies rows 5a and 5b and the gate run contract, warns on a verdict that is not `GO`, writes and approves `requirements.md` | deciding, doing | the resolver, a `Plan` sub-agent |
| Produces the design | `/refactor:modules-design` (`modules-design.md`) | Writes ADRs by `/spec:design`'s procedure, and replaces them on a re-open, finishing an interrupted one | doing | `design.md`, `write_adr_metadata`, a `Plan` sub-agent |
| Produces the tasks | `/refactor:modules-tasks` (`modules-tasks.md`) | Writes `tasks.md` by `/spec:tasks`' procedure, with FR-23's coverage and ordering | doing | `tasks.md`, a `Plan` sub-agent |
| Re-measures | `/refactor:modules-check` (`modules-check.md`) | Here: resolves the route and checks its preconditions. Otherwise ADR 0096's | deciding | the resolver |
| Holds the flow's texts | six canonical blocks (`.claude/commands/refactor/README.md`) | Holds the flow check, the leftover-marker row and the measurement run with its working-directory preparation, and ADR 0095's evaluation forms, card form and target form, once | knowing | `spec_text_tests.cs` |
| Keeps the working files | `.work/modules/` (created at run time, ignored by `.work/.gitignore`) | Keeps survey's record and report, suggest's record and check's API candidates for the user to inspect, until suggest's S12 deletes them | knowing | survey, suggest, check |
| Pins the copies | `spec_text_tests.cs` registrations | Fails a missing or differing copy, and an unexpected template | deciding | every command file |
| Proves the route | resolver fixtures (`.agents/crave/test-fixtures/routing/`) | Show the slip valid and untampered at every step, approved and unapproved | knowing | `resolve_route_tests.cs` |

The split that matters most is between the resolver and the commands. The resolver alone decides where a spec is. Each command decides only what its own rungs test, and every rung reads a report field, so no command keeps a second opinion about approval state.

#### The flow definition and the approval row

```
# flow: refactor-modules

| Step | Kind | Producer | Artefacts | Marker | Marker-writer |
| --- | --- | --- | --- | --- | --- |
| evaluation | evaluation | /refactor:modules-evaluate | evaluation.md, baseline.json, suggestion.md | .evaluation-approved | /refactor:modules-approve |
| requirements | requirements | /refactor:modules-approve | requirements.md | .requirements-approved | /refactor:modules-approve |
| design | design | /refactor:modules-design | .adr-list | .design-approved | /spec:approve design |
| tasks | tasks | /refactor:modules-tasks | tasks.md | .tasks-approved | /spec:approve tasks |

hand-off: /spec:implement

detour: /refactor:modules-check @ hand-off -> hand-off
```

`approvals.md` gains `| evaluation | (empty) |` as its last row.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `--definition refactor-modules` | the definition and `approvals.md` | `valid` true, no violations, `stop` `null` | until the five command files the definition names exist: R4 once for each step cell naming a missing command (six, as `/refactor:modules-approve` fills three cells), and R15 for the missing detour command; R12 (a) without the `evaluation` row |
| R9, R10 | the gate pair | valid: `/refactor:modules-approve` approves `evaluation` and produces the adjacent `requirements`, and approves what it produces | — |
| `next`, unapproved `evaluation` | `suggestion.md` only | `/refactor:modules-evaluate` | — |
| `next`, evaluation artefacts present | — | `/refactor:modules-approve` (flow-specific kind, so no review) | — |
| `next`, `requirements` approved | — | `/refactor:modules-design` (AC-5) | — |
| `next`, all approved | — | `/spec:implement`, `Unattended: /spec:ralph-implement`, `Optional: /refactor:modules-check, then return to hand-off` | — |

#### `/refactor:modules-survey`

Front matter: `allowed-tools: Bash(dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out :*), Bash(mkdir -p .work/modules), Bash(test:*), Read, Write, Grep, Glob`. It has a `description` and no `argument-hint`.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-survey` | none | FR-13's four sections, the printed rules, and the U1 to U4 statement; `.work/modules/survey-record.json` and `.work/modules/survey.md`, and `.work/.gitignore` when absent | no-modules message; measurement tooling-fault message. Survey removes nothing on any path |

#### `/refactor:modules-suggest`

Front matter: `allowed-tools` holds the resolver entry, the script entry, the `rm` entry `Bash(rm -rf .work/modules)`, `Bash(gh issue view:*)`, `Bash(test:*)`, `Bash(ls:*)`, `Bash(mkdir:*)`, `Bash(tr:*)`, `Bash(shasum:*)`, `Bash(sha256sum:*)`, `Bash(date:*)`, `Bash(cat:*)`, `Bash(grep:*)`, `Bash(git check-ignore:*)`, `Bash(git switch -c:*)`, `Read`, `Write`, `Grep`, `Glob` and `AskUserQuestion`. `argument-hint: <candidate-id | issue-number | description>`.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-suggest {arg}` | one of FR-14's three forms | a new `specs/{NNNN}-modules-{slug}/` with `README.md`, `.flow`, `.flow.record`, optional `.issue-number`, `suggestion.md`; `specs/.current-spec`; the next-step line; in form (a), `.work/modules/suggest-record.json`; then S12's question | S1 to S8 stop and create no spec, including S6's cancelled-question message. S9 failures print New spec failed, naming the files written. A failed S12 removal undoes nothing |

#### `/refactor:modules-evaluate`

Front matter: `allowed-tools` holds the resolver entry, the script entry, `Bash(git status:*)`, `Bash(git rev-parse:*)`, `Bash(grep:*)`, `Bash(test:*)`, `Bash(shasum:*)`, `Bash(sha256sum:*)`, `Read`, `Write`, `Grep`, `Glob`, `Agent` and `AskUserQuestion`. No `argument-hint`.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-evaluate` | the active modules spec | `baseline.json`, and `evaluation.md` when the draft passes ADR 0095's agent checklist; on Accept reshape, `suggestion.md` and then `evaluation.md`, both only after the checklist passes | L1 to L4; EV1 to EV5; the measurement messages; S5's message and S6's cancelled-question message on Accept reshape. Each of these stops writes nothing. ADR 0095's checklist stop writes no `evaluation.md` and keeps the `baseline.json` that the run measured |

It carries marked copies of the route instructions, the flow check, the measurement-run block, the closing instructions, and ADR 0095's `modules-evaluation-forms`, `modules-card-form` and `modules-target-form`, and a templates block of exactly: Next-step line, Not on the route and Another producer. These are the templates its route and closing instructions print, at L4 and after the work, the same three that `/spec:requirements` carries (`spec_text_tests.cs:54`). Evaluate's other messages are its own text, not spec README templates, so the block holds none of them: the flow-mismatch message, FR-26's stops at EV1 to EV4, FR-15's clean-tree stop at EV5, the `Replaced the previous evaluation` line, the measurement messages, ADR 0095's checklist stop, S5's not-a-src-module message and S6's `Reshape stopped` message on Accept reshape, and FR-20's Keep-as-is message.

#### `/refactor:modules-approve`

Front matter: `allowed-tools` holds the resolver entry, `Bash(git rev-parse:*)`, `Bash(test:*)`, `Bash(shasum:*)`, `Bash(sha256sum:*)`, `Bash(tail:*)`, `Bash(echo:*)`, `Bash(date:*)`, `Bash(grep:*)`, `Read`, `Write`, `Grep`, `Glob`, `Agent`, `AskUserQuestion` and `Skill`. No `argument-hint`.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-approve` | the active modules spec | the gate ladder's writes: `.evaluation-approved`, `requirements.md`, `.requirements-approved`, each marker with one provenance line | L1 to L4, C10 (Not on the route), row 5a, row 5b, the contract's artefacts-missing, declined, no-usable-entry and sub-flow-failed templates |
| the `evaluation` provenance line | the empty sub-flow | `approved: step=evaluation artefacts=evaluation.md,baseline.json,suggestion.md sha={sha}` (AC-34) | `sha=unavailable` with no commit |

It carries marked copies of the route instructions, the flow check, the leftover-marker block, the gate run contract, the sub-flow instructions, the provenance commands, the closing instructions, ADR 0095's `modules-evaluation-forms` and `modules-target-form`, and a templates block of exactly: Next-step line, Not on the route, Artefacts missing, No usable entry, Sub-flow failed (questions), Sub-flow failed (actions), Step approved, and the four Gate templates.

#### `/refactor:modules-design` and `/refactor:modules-tasks`

Design's front matter copies `/spec:design`'s `allowed-tools`, with `argument-hint: [focus-area]`. Tasks copies `/spec:tasks`', with no `argument-hint`.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `/refactor:modules-design [focus]` | `requirements.md`, `evaluation.md`, `.adr-list` | one ADR by `/spec:design`'s Steps 3 to 7 read from `design.md` at run time, or the replacements and Finish's writes by the parts of them that *Re-open: replace all* names, with FR-22's five H4 subsections added to the template, and each card under `#### Module cards` in ADR 0095's card form under an H5 heading | L1 to L4, D1, D2, D4. The validation finds each card by its module-name heading text under `#### Module cards`, never by heading level. It also fails when `#### Type forwards` differs from `## Moves`' forwarded set, `#### Measurement targets` differs from `## Targets`, or a card's Allowed dependencies differ from those of the evaluation's card for the same module |
| `/refactor:modules-tasks` | `requirements.md`, the ADRs, `evaluation.md` | `tasks.md` by `/spec:tasks`' Steps 2 and 3 read from `tasks.md` at run time, plus FR-23's rules | L1 to L4, T1, T2. The validation also fails when a pinned path appears in zero tasks or in more than one, a retargeting task follows the task that narrows visibility, a task introduces a double of a type that no card lists as a port, or a task's tag is not the kind its move type requires (FR-23). A module's card is FR-23's: the one under `#### Module cards` in the highest-numbered ADR in `.adr-list` that carries a card for the module, otherwise the one under `evaluation.md`'s `## Module cards`. Either is found by its module-name heading text, whatever its heading level |

Both carry the route instructions, the flow check, the closing instructions, and a templates block of Next-step line, Not on the route and Another producer. Design also carries the leftover-marker block and ADR 0095's three blocks. Tasks also carries ADR 0095's `modules-evaluation-forms` and `modules-card-form`.

#### `/refactor:modules-check`, route half

Front matter is ADR 0096's. For the route, it needs the resolver entry and the script entry. ADR 0096's procedure also needs the API diff script entry.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| K1 to K7 | the active spec | hand-over to ADR 0096's procedure | the messages of the check ladder. Each writes nothing |

It carries the flow-check and measurement-run blocks and ADR 0095's three blocks, quotes the resolver tooling-fault sentence, and carries no route instructions.

#### The model-policy table

The refactor README's `## The modules flow` section carries this table, in the form of `.claude/commands/spec/README.md`'s *Model policy* table (NFR-5). The four commands that launch a sub-agent are the four that list `Agent` in their `allowed-tools`, or copy a `/spec:*` command's that does, and AC-58 reads their command files against this table.

| Command | Sub-agent (type) | Model | Rationale |
| --- | --- | --- | --- |
| `/refactor:modules-survey` | No | — | Counting is the measurement script's; the main agent presents the record |
| `/refactor:modules-suggest` | No | — | Counting is the measurement script's; the rest is mechanical bookkeeping |
| `/refactor:modules-evaluate` | Yes — `Plan` (read-only) | **opus** | Analysis of the move and its verdict (ADR 0095) |
| `/refactor:modules-approve` | Yes — `Plan` (read-only drafting) | **opus** | Drafting `requirements.md` at the gate |
| `/refactor:modules-design` | Yes — `Plan` (read-only) | **opus** | Architecture / design, as `/spec:design` |
| `/refactor:modules-tasks` | Yes — `Plan` (read-only) | **opus** | Planning / coverage mapping, as `/spec:tasks` |
| `/refactor:modules-check` | No | — | MS-8's classification and the report run in the main agent, as `/refactor:smells` runs (ADR 0096) |

Every `AskUserQuestion`, and the gate's question, is in the main agent, and no sub-agent prompts.

#### The registrations

`spec_text_tests.cs` gains these registrations:

| Registry | Entry |
| --- | --- |
| `registry`, `route-instructions` | + `modules-evaluate.md`, `modules-approve.md`, `modules-design.md`, `modules-tasks.md` |
| `registry`, `closing-instructions` | + the same four |
| `registry`, `gate-run-contract` | `[]` becomes `[modules-approve.md]` |
| `registry`, `sub-flow-instructions`, `provenance-commands` | + `modules-approve.md` |
| `registry`, `installation-steps` | + `modules-suggest.md` |
| `registry`, new | `modules-flow-check` (canonical `.claude/commands/refactor/README.md`): evaluate, approve, design, tasks, check |
| `registry`, new | `modules-leftover-marker` (canonical the same): approve, design |
| `registry`, new | `modules-measure-run` (canonical the same): survey, suggest, evaluate, check |
| `registry`, new | `modules-evaluation-forms` (canonical the same, ADR 0095): evaluate, approve, design, tasks, check |
| `registry`, new | `modules-card-form` (canonical the same, ADR 0095): evaluate, design, tasks, check |
| `registry`, new | `modules-target-form` (canonical the same, ADR 0095): evaluate, approve, design, check |
| `templateRegistry` | one entry each for suggest (Next-step line, Post-check, New spec failed, Start failed, Spec name, Spec exists, Spec ignored); evaluate, design and tasks (Next-step line, Not on the route, Another producer, each); and approve (the eleven templates listed above) |
| `toolingFaultFiles` | + suggest, evaluate, approve, design, tasks, check |

Each path is under `.claude/commands/refactor/`. The gate ladder check and the provenance pattern check need no change: they read only the spec README.

#### The resolver fixtures

The cases live under `.agents/crave/test-fixtures/routing/specs/`. Each `.flow` is produced from the shipped definition by the installation steps. Each expectation omits `"flows"`, so it runs against the shipped `.agents/crave/flows`, including the real `evaluation` row.

| Case or expectation | Holds | Asserts |
| --- | --- | --- |
| `definition-refactor-modules.json` | — | `valid` true, no violations, `stop` `null` (C1b) |
| `mod-new` | `README.md`, `suggestion.md` | flow `refactor-modules` from `slip`, valid, not tampered; next `/refactor:modules-evaluate` (C3b) |
| `mod-evaluated` | + `evaluation.md`, `baseline.json` | `steps[0].artefacts_present` true; next `/refactor:modules-approve` |
| `mod-evaluation-approved` | + `.evaluation-approved` | next `/refactor:modules-approve`; gate `previous_approved` true; the design precondition message names `/refactor:modules-approve` |
| `mod-requirements-written` | + `requirements.md` | next `/spec:review requirements` then `/refactor:modules-approve` |
| `mod-requirements-approved` | + `.requirements-approved` | next `/refactor:modules-design`; the tasks precondition is false (AC-5) |
| `mod-design-written` | + `.adr-list` | next `/spec:review design` then `/spec:approve design` |
| `mod-design-approved` | + `.design-approved` | next `/refactor:modules-tasks` |
| `mod-tasks-written` | + `tasks.md` | next `/spec:review tasks` then `/spec:approve tasks` |
| `mod-done` | + `.tasks-approved` | next `/spec:implement`; the detour `/refactor:modules-check` returning to `hand-off`; hand-off precondition holds |
| `mod-leftover-marker` | `.evaluation-approved`, `.requirements-approved`, no `requirements.md` | `steps[1].approved` true, `steps[1].artefacts_present` false: row 5a's state |

Together the cases cover every step approved and unapproved (C5b, C9, AC-6). Short `mod-` names keep each `--all` summary line under the 650-character limit.

#### The allow-list entries

`.claude/settings.json` gains three entries after the `show_me_facts.cs` entry, as JSON strings:

```json
"Bash(dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out :*)",
"Bash(rm -rf .work/modules)",
"Bash(dotnet run .agents/crave/scripts/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*)"
```

The first is ADR 0093's entry, unchanged. It covers every command's output path, because each `{out}` is a literal path after `--out`. The second is an exact rule with no `:*`, so it permits that one command and no further operand. It names a literal path inside the repository, so no variable needs expanding, and it removes only `.work/modules`, never `.work/.gitignore` or anything outside `.work/`. The third is ADR 0096's entry for its API diff script, which that ADR decides and adds after these two. These three are the flow's only entries.

#### Where each type is touched

| File | Section | Change |
| --- | --- | --- |
| `.agents/crave/flows/refactor-modules.flow` | whole file | **new** |
| `.agents/crave/flows/approvals.md` | last row | `\| evaluation \| (empty) \|` added |
| `.claude/commands/refactor/modules-{survey,suggest,evaluate,approve,design,tasks,check}.md` | whole files | **new**, front matter per NFR-6 |
| `.claude/commands/refactor/README.md` | new section `## The modules flow` | the flow diagram, the command table, the slip, the model-policy table (NFR-5), the six canonical blocks (three from this ADR, three from ADR 0095), the U1 to U4 statement, ADR 0093's measurement-script and known-limitations text, ADR 0096's paragraph on the API diff script and its known limitations, and, in the flow description, the sentences `After an interrupted re-open of the design, run /refactor:modules-design again before following the route: it finishes the re-open.` and `After an interrupted first run of /refactor:modules-design, which leaves one ADR with no Supersedes line naming a linked ADR, and no .adr-list, add the ADR's file name to the spec's .adr-list, running /adr:write_adr_metadata {path} init first if the ADR has no frontmatter, then follow the route. Or, if the ADR has no frontmatter, delete the ADR file and run /refactor:modules-design again.` |
| `.claude/commands/README.md` | `## Available Skills` | a catalogue entry, `### 5. Modules refactoring`, plus a line under *Development Workflow Skills* |
| `.agents/crave/scripts/spec/spec_text_tests.cs` | `registry`, `templateRegistry`, `toolingFaultFiles` | the registrations above, six of them for the canonical blocks; no entry removed |
| `.claude/settings.json` | `permissions.allow` | the three entries above: the first two from this ADR, the third from ADR 0096 |
| `.agents/crave/test-fixtures/routing/specs/mod-*`, `expect/` | — | **new** cases and expectations |

These are deliberately unchanged:

- every `/spec:*`, `/adr:*`, `/bugfix:*` and `/tdd:*` command file, `/spec:new`, `smells.md`, `tidy-first.md` and `tidy-comments.md`
- `.claude/commands/spec/README.md`, including the canonical gate run contract, whose row 5 still reads "present or absent"
- `resolve_route.cs` and `resolve_route_tests.cs`, which discover the new cases without an edit
- the review gear (ADR 0071): the hand-off is `/spec:implement`, which honours the gear as it does on `feature`
- every file under `src/` and `tests/`, and `Brighter.slnx`
- the root `.gitignore`: `.work/.gitignore`, created at run time, ignores the working directory

### Technology Choices

#### Why row 5a lives in the command, not in the canonical contract

The canonical contract binds every gate, and `spec_text_tests.cs` pins its five starting states. Editing it needs an edit to `.claude/commands/spec/README.md`, which NFR-4 does not allow. It would also change the contract for flows that have no `requirements` step. A stop placed before the copied contract narrows row 5 for this gate alone. The copy still compares equal to the canonical text.

#### Why the flow's own texts are canonical in the refactor README

The flow check, row 5a, the measurement run and ADR 0095's three forms each appear in two to five command files. ADR 0092's text-block mechanism already compares any marked copy with a canonical block in any README, as the `adr-selection-rule` block in `.claude/commands/adr/README.md` shows. The refactor README's flow section is an allowed edit. Registering all six blocks there makes drift between the copies a test failure rather than a review finding.

#### Why design and tasks read `/spec:design` and `/spec:tasks` at run time, rather than copying them or invoking them

Invoking them fails by design: on a modules spec they stop with "Another producer". Copying them forks a long procedure, and no marked block can pin the copy, because `design.md` and `tasks.md` cannot gain markers. Reading the named steps at run time keeps one procedure. A template change in `/spec:design` reaches modules ADRs with no edit. The cost is a reference by step heading that a renumbering can break, and *Risks* covers it.

#### Why the gate validates the drafted `requirements.md` against checks, rather than a pattern

ADR 0078 prescribes the forms by example and never by pattern. `show_me_facts.cs` cannot run at the gate, because its completeness gate needs a finished `tasks.md`. The gate therefore gives the sub-agent the template and the declaration-form examples, and checks the returned text against V1 to V9. V4 and V5 are counts that the evaluation fixes, so a requirements set that drifts from the moves cannot be written.

#### Why a self-ignoring working directory in the repository, and an exact `rm` rule

Survey's report and record are what the user picks a candidate from, and suggest's record is the evidence for its check, so each must outlive its command and be readable during a run. A directory in the repository is per checkout, has the same literal path on every machine and in every sandbox, and is where a user already looks. A `.gitignore` inside it holding `*` makes it ignore itself, so the root `.gitignore` needs no edit and NFR-4's five files stay five. Per-command file names let a re-run of one command replace only its own file. Suggest ends the run that the survey started, so it is the one place that offers to clean up. Because the path is literal and relative, one exact rule, `Bash(rm -rf .work/modules)`, matches the command as written everywhere, and a rule with no `:*` admits no further operand.

#### Why fixtures run against the shipped definition

A copy of the definition in a fixture `flows/` directory would test the copy. The shipped directory carries the real definition and the real `evaluation` row, so C1b and C8a test what users run. The existing fixture `flows/approvals.md` already has an `evaluation` row, so `--all` over the fixture specs stays valid too.

### Implementation Approach

Numbered in commit order. Each behavioural step is test-first: the fixture, expectation or registration lands first and fails, and then the command text makes it pass.

1. **Structural.** Add `.agents/crave/flows/refactor-modules.flow` as shown, LF only and with no CR. Append `| evaluation | (empty) |` after `approvals.md:7`. `--definition refactor-modules` now reports R4 for each step cell naming a missing command (`resolve_route.cs:359-368`) and R15 for the missing detour command (`resolve_route.cs:495-518`). That is the red state the next steps turn green.
2. **Test.** Add the definition expectation, `expect/definition-refactor-modules.json`, and the ten `mod-*` cases, with no `"flows"` key. Produce each `.flow` and `.flow.record` by running the installation steps from the README (`README.md:956-964`) against the shipped definition. `CheckCreationRecords` (`resolve_route_tests.cs:636-672`) then verifies each record. The cases fail on R4 and R15.
3. **Test, then Behavioural, in two commits.**
    1. **Test.** Add the registrations to `spec_text_tests.cs:14-31`, `:47-61` and `:63-77`. The script now fails for each missing canonical block (ADR 0095's step 1 for its three).
    2. **Behavioural.** Add the six canonical blocks to the refactor README's new section, with ADR 0095 giving the content of its three (its step 2). The script now fails for each missing copy.
4. **Structural.** Add the seven command files with front matter and every marked copy, and no procedure yet. `spec_text_tests.cs` and `resolve_route_tests.cs` both exit `0`. Confirm the shared-violations check over the fixture specs (`resolve_route_tests.cs:282-314`) and the size checks (`:352-372`) still pass.
5. **Behavioural.** Write the resolution ladder into evaluate, approve, design and tasks, and the check ladder into check. Verify AC-2, AC-3 and AC-4 by hand on a feature spec and on `mod-*` copies placed under `specs/`.
6. **Behavioural.** Write the measurement-run block with its working-directory preparation, and survey with it. From a checkout with no `.work/`, verify AC-7, AC-20, AC-22, AC-52 and AC-75's survey part. Write suggest's S1 to S12, and verify AC-23 to AC-28, AC-51 and AC-75's suggest part.
7. **Behavioural.** Write evaluate's EV1 to EV7 and the reshape writes, in the order *The other commands' ladders* gives. Verify AC-29, AC-36 and AC-49. The analysis content follows ADR 0095's Implementation Approach, steps 4 to 6.
8. **Behavioural.** Write approve: C10, rows 5a and 5b, the contract copy as it applies here (`README.md:1083-1102`), the summary and warning, the drafting prompt and V1 to V9. Verify AC-34, AC-35, AC-37's gate part, AC-38, AC-39, AC-56, AC-72 on a spec in the `mod-leftover-marker` state, and AC-77 on a spec whose `baseline.json` was re-measured after its `evaluation.md` was written.
9. **Behavioural.** Write design's D1 to D7 against `design.md:56-422`, and tasks' T1 to T4 against `tasks.md:44-211`. Verify AC-42, AC-43, AC-44, AC-50, AC-53, AC-55, AC-70, AC-71's last item, AC-73 on a spec in the `mod-leftover-marker` state, AC-74 and AC-81. The resolver fixtures hold no re-open state, so build AC-74's and AC-81's states by hand on a re-opened copy with two predecessors, and verify Finish on that copy interrupted at each of these points and then run again with no argument: after one replacement and before `.adr-list` (D6 asks and drafts only the missing one, AC-74); after a draft is written and before its `init` (D3 stamps it); after `.adr-list` and before the supersessions (AC-81, which also runs it with an unused focus); after the supersessions and before the back-fill. Each run ends with both original ADRs `Superseded`, `.adr-list` naming the two replacements, an unchanged regenerated index, and each map with a row for the other replacement and none for either original ADR. A further run with no argument then prints FR-22's already-has-ADRs stop. Then add an ADR for a new focus (D5): a run with no argument still prints the stop, and the replacements' maps keep the new ADR's row. Last, make only the index stale: a run with no argument regenerates it and prints the stop.
10. **Structural.** Add the first two entries above to `.claude/settings.json` after `:42`; ADR 0096 adds the third. Run each command once and confirm that no permission prompt appears for the script or the `rm` (AC-59).
11. **Documentation.** Complete the README section with the model-policy table (*The model-policy table*), and add the catalogue entry. Verify AC-58 by reading evaluate, approve, design and tasks against the table's rows.
12. **Verification, by hand.** Run `resolve_route_tests.cs`, `spec_text_tests.cs` and `modules_measure_tests.cs`. Confirm `git diff --name-status $(git merge-base HEAD master) -- .claude` against AC-57, and confirm that `-- src tests Brighter.slnx` is empty (AC-63).

## Consequences

### Positive

- A modules spec reaches `design`, `tasks` and implementation with every existing `/spec:*` command unchanged (NFR-4, AC-40).
- A spec on another flow gets one clear message naming the way in, never a misleading producer template (FR-2, AC-3).
- A move becomes requirements only at the gate, and a verdict that is not `GO` is visible in the question, in `requirements.md` and later in `check.md` (FR-20, FR-21).
- A partial re-open cannot leave design with nothing to link to (row 5a).
- Every copy of a routing text, including the flow's own six, fails a test when it drifts (FR-27, AC-6).
- An evaluation that no longer describes `baseline.json` cannot be approved, because row 5b stops before any question (FR-20, AC-77).
- A re-open's ADR replacement is resumable after an interruption at any point, because one idempotent Finish procedure completes it, and every ADR in the final `.adr-list` is live (FR-22, AC-70).
- Survey's and suggest's records, survey's report and check's API candidates can be read during and after a run, never appear in `git status`, and need no edit to the root `.gitignore`. One exact rule removes them without a prompt when the user chooses to (FR-3, NFR-6).

### Negative

- Row 5a narrows FR-26's two "Contract row 5" rows, and AC-38's "both markers" case, to the state where `requirements.md` is present. The requirements carry the matching rows and AC-72.
- Design applies row 5a too, which adds a second condition to FR-1's design precondition (AC-73).
- `/spec:status` still names `/refactor:modules-design` in the row-5a state. Design then stops with the leftover-marker message, so the user sees the fix one command later.
- The approve command file is long. It carries nine marked blocks and a templates block of eleven templates.
- Design and tasks depend on step headings in two files that this flow may not edit.
- After a re-open interrupted once `.adr-list` exists, the route names `/spec:review design` and `/spec:approve design`, not `/refactor:modules-design`, so Finish runs only if the user re-runs design. *Risks* states what the approval catches and what it does not.
- D6 cannot tell an interrupted first run's ADR from one that a re-open must replace, so the user recovers that state by hand, as *Risks* states.
- D3 tests five items on every run of design for a spec that has had a re-open, including one regeneration of the index to compare. When only the index is stale, design regenerates it silently, so a run that ends in D4's stop can still have rewritten that derived cache.
- The `rm` rule is not a script entry. AC-59 admits it as one exact rule scoped to `.work/modules`.
- Within one checkout, two concurrent runs of the same command write the same file, so one may read the other's record. The script's atomic replace means each read sees a complete record. A `Delete` at the end of suggest also removes the files of a survey or a check running at that moment. Another checkout has its own `.work/`.
- Working files stay until the user chooses `Delete` at the end of a suggest run, or removes `.work/modules` by hand. A user who always keeps them keeps the last record of each command.
- The flow deviates from the starter rule's literal check: `spec_text_tests.cs` is edited, as FR-27 accepts.

### Risks and Mitigations

- **Risk: an existing `.work/.gitignore` does not ignore `.work/modules/`**, because another flow or a person wrote different patterns. Mitigation: the block never rewrites an existing file, so it cannot break another flow's rules, and unignored working files show in `git status`, where the user sees them before any commit. The fix belongs in `.work/.gitignore`, not in the root `.gitignore`.
- **Risk: `/spec:design` or `/spec:tasks` renumbers or renames the steps that design and tasks follow.** Mitigation: the commands name each step by its heading text and number together, and the README section lists the dependency. `spec_text_tests.cs` cannot pin unmarked text, so a review of any change to those two files must check this flow.
- **Risk: the fixture slips go stale when the definition changes.** `CheckCreationRecords` checks only that each case agrees with its own record. Mitigation: the definition expectation runs against the live file, and the README tells a maintainer to re-run the installation steps for every `mod-*` case after editing the definition.
- **Risk: a definition edited with a lone CR crashes the resolver** in `SlipSyntax.StepMarkers` (`resolve_route.cs:230`). Mitigation: suggest treats a crash as a tooling fault and creates nothing, so C1 still holds. Installed slips are CR-free by the installation steps.
- **Risk: a summary line over 650 characters, or `--all` output over 24,000 characters, as modules specs accumulate under `specs/`.** Mitigation: the `mod-` names keep the fixtures short, and step 4 runs the size checks. The repository total is a shared limit that 0089 already names as a later decision.
- **Risk: ADR 0095's sections do not give the gate a findable list of the findings that ruled out `GO`, the `## Moves` rows, or the retargeting groups.** Mitigation: this ADR names exactly what the gate and the producers read, and ADR 0095 gives each one a form the main agent can locate without judgement.
- **Risk: a re-open supersedes ADRs that the user wanted to keep.** Mitigation: D6 lists every predecessor not already `Superseded`, marking those already drafted, and asks before any write, and `Cancel` writes nothing.
- **Risk: a re-open is interrupted after Finish writes `.adr-list`, and the user follows the route, which then names `/spec:review design`, not `/refactor:modules-design`.** Until `.adr-list` exists, the route still names design, so D6 or D3 runs. After that, `/spec:approve design`'s sub-flow catches two of Finish's items: `/adr:retire-superseded` supersedes the live `{p}` of each replacement without a question, because each replacement names exactly one ADR after "Supersedes", and `/adr:regenerate-index` regenerates the index. No draft can be in `.adr-list`, because Finish stamps every draft first. That sub-flow reads `## References` as well as `## Status`, so a drafted `## References` that named a further ADR after "Supersedes" would become an extra target or a question; D6's step 2 rules this out, because a replacement's `## References` names no other ADR after "Supersedes". Nothing on the route back-fills the sibling maps or gives the release-notes recommendation. Mitigation: the README's flow section tells the user to re-run `/refactor:modules-design` after an interrupted re-open, and any later run of design still finds the pending map items and completes them.
- **Risk: a first run of `/refactor:modules-design` (D7) is interrupted after `/spec:design`'s Step 7 item 2 writes the ADR and before item 6 appends it to `.adr-list`.** That leaves a linked ADR, no `.adr-list` and no `Supersedes` line naming a linked ADR, and the ADR may have no frontmatter. The ADR is live, belongs to no re-open and is not listed, so it is a predecessor, and the next run reaches D6 and asks `Replace all` or `Cancel` about an ADR that no re-open produced. `Cancel` writes nothing, so every later run stops at D6 again. `Replace all` supersedes an ADR that was never approved. Mitigation: the README's flow section gives the user two branches after an interrupted first run of `/refactor:modules-design`. First, add the ADR's file name to the spec's `.adr-list`, running `/adr:write_adr_metadata {path} init` first if it has no frontmatter, then follow the route: once listed, the ADR is not a predecessor, the route names `/spec:review design`, and `/spec:approve design`'s sub-flow regenerates the index. Second, if the ADR has no frontmatter, delete the ADR file and run `/refactor:modules-design` again, which reaches D7. Only an ADR with no frontmatter may be deleted, because `/spec:design`'s Step 7 item 4 runs its prior-art supersede after `init`, so an ADR without frontmatter has superseded nothing. An ADR with frontmatter takes the first branch only. D6's condition is unchanged.

## Alternatives Considered

### Alternative 1: A `--flow` switch on `/spec:new` and flow-aware `/spec:*` producers

`/spec:new` would create the spec, and `/spec:requirements` would learn to draft from an evaluation. This edits `/spec:*` command files, which NFR-4 and the Out of Scope list forbid. It would also put one flow's rules into commands that every flow shares.

### Alternative 2: No gate — `/spec:approve evaluation`, then a separate requirements producer

The slip could give `evaluation` the marker-writer `/spec:approve evaluation`, and a seventh command could produce `requirements`. `/spec:approve` cannot warn on a verdict or show the derived FR titles, because it holds no kind-specific action (0090). FR-20 models the gate on `/bugfix:confirm`, where approval and the next artefact are one gesture.

### Alternative 3: Add row 5a to the canonical gate run contract

Every gate would gain the stop. That needs an edit to `.claude/commands/spec/README.md` and to `spec_text_tests.cs`'s pinned ladder, and NFR-4 allows neither. It would also bind future flows whose N+1 has no link from a later step.

### Alternative 4: Copy `/spec:design`'s and `/spec:tasks`' procedures into the modules commands

The modules commands would be self-contained. The copies would drift, nothing could test them, and a template change would reach one family and not the other.

### Alternative 5: A `--transient` option that makes the script delete its own record

No `rm` entry would be needed. It changes ADR 0093's CLI, and a record that its writer deletes cannot be inspected after the run, which is why the working directory exists. Writing the record to standard output was rejected by ADR 0093, because a recompile writes warnings there.

### Alternative 6: A prefix `rm` rule, `rm -f .work/modules/:*`

Each command could remove its own working file by name. A `:*` rule permits any further operand on the same command line, so it would let `rm` remove any file without a prompt. One exact rule on the directory removes every working file at once and admits no operand.

### Alternative 7: The OS temporary directory, deleted after each run

Survey and suggest would each write one fixed file in the OS temporary directory and remove it as their last command, so nothing would enter the work tree. The user could not inspect a record during a run, and survey's record would be gone before suggest ran. The directory also differs by machine and sandbox, so the `rm` rule would have to carry a shell variable unexpanded, and one fixed name would be shared by every checkout on the machine.

### Alternative 8: A `.work/` line in the root `.gitignore`

It is the usual way to ignore a directory. It edits a sixth existing file, which NFR-4 forbids, and it ties a scratch area that other flows may share to this flow's change. A `.gitignore` inside `.work/` has the same effect, and a command creates it only when it first needs the directory.

### Alternative 9: A copy of the definition under the fixture `flows/` directory

This matches how `light` and `bugfix` are tested. Those flows are fixture-only, and `resolve_route_tests.cs` forbids them in the shipped directory. This flow is shipped, so its fixtures should test the shipped file and the shipped approval row, not a copy that can differ from both.

### Alternative 10: Check carries the route instructions like the producers

One more marked copy would be pinned. The route instructions print `stop.message`, which gives a tampered slip precedence over an invalid one, while FR-2 asks check to print the violations first. Check therefore carries its own resolver step and is registered for the tooling-fault sentence instead.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
- Related ADRs (this ADR supersedes none of them; it adds a flow on their machinery):
  - [0089-slips-resolver-and-routing](0089-slips-resolver-and-routing.md): the flow-definition and approval-table formats, R0 to R16, the route report, the route and closing instructions
  - [0090-approval-sub-flows](0090-approval-sub-flows.md): the sub-flow instructions, the provenance line and the gate run contract that `/refactor:modules-approve` copies
  - [0091-slip-creation-tamper-detection-and-route-change](0091-slip-creation-tamper-detection-and-route-change.md): the installation steps, the creation record, tamper cases and the starter contract
  - [0092-routing-fixtures-and-test-scripts](0092-routing-fixtures-and-test-scripts.md): the fixture layout, expectations, text blocks and `spec_text_tests.cs`
  - [0071-tdd-review-gear](0071-tdd-review-gear.md): the review gear the hand-off honours, unchanged
  - [0078-spec-family-machine-readable-forms](0078-spec-family-machine-readable-forms.md): the declaration and task forms that the generated `requirements.md` and `tasks.md` use
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): the tooling-fault message precedent, and the single path-scoped allow-list entry
  - [0093-modules-measurement-script](0093-modules-measurement-script.md), [0095-modules-evaluation-document](0095-modules-evaluation-document.md), [0096-modules-check](0096-modules-check.md) and [0097-modules-api-diff-roslyn-syntax](0097-modules-api-diff-roslyn-syntax.md): the sibling ADRs in *Where this ADR sits*
- Code and configuration: `.agents/crave/flows/feature.flow`, `.agents/crave/flows/approvals.md`, `.claude/commands/spec/README.md`, `.agents/crave/scripts/spec/resolve_route.cs`, `.agents/crave/scripts/spec/resolve_route_tests.cs`, `.agents/crave/scripts/spec/spec_text_tests.cs`, `.claude/commands/spec/new.md`, `.claude/commands/spec/approve.md`, `.claude/commands/spec/design.md`, `.claude/commands/spec/tasks.md`, `.claude/commands/spec/requirements.md`, `.claude/commands/bugfix/confirm.md`, `.claude/commands/refactor/smells.md`, `.claude/commands/README.md`, `.claude/settings.json`, `.agents/crave/test-fixtures/routing/`
- External references: [Claude Code permission rules](https://docs.claude.com/en/docs/claude-code/iam); [gitignore pattern format](https://git-scm.com/docs/gitignore)
