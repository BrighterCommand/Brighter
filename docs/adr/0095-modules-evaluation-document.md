---
id: 0095-modules-evaluation-document
title: "The Modules Evaluation Document, Its Targets and the Verdict Rules"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-11-25
summary: "evaluation.md is a fixed ten-section markdown document whose machine-read parts (Moves table, impact classes, retargeting groups, package rows, module card, target row, verdict block and a Record digest of baseline.json) are given by example in three canonical README blocks that each reader copies, and whose verdict follows a ladder from mechanically detected findings plus cited, raise-only judged findings. The main agent writes the planning sub-agent's draft only after it passes agent checklist E1 to E13; a failed draft goes back once, and otherwise evaluate stops without writing."
tags:
  - "meta"
  - "workflow"
  - "testing"
---

# 0095. The Modules Evaluation Document, Its Targets and the Verdict Rules

Date: 2026-11-25

## Status

Accepted

## Context

A maintainer who suggests moving a module boundary needs one document that says whether the move is safe, what it will change and how its success will be measured. `/refactor:modules-evaluate` writes that document, `evaluation.md`. Four later commands read it without a person in between: the gate, the design producer, the tasks producer and the check. If the evaluation is free prose, each reader has to guess where the moves, the findings and the targets are. A wrong guess is quiet: an FR goes missing, a target is never judged, or a move that breaks public API reaches the gate marked `GO`.

**Parent Requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**Scope**: This ADR decides one thing — **the content and machine-readable form of `evaluation.md`, the rules that decide its verdict, and the checklist the main agent applies before it writes the document**. It discharges these requirements:

- FR-15, content half: the ten H2 sections in order, and the form of each. The forms that other commands read are tables and bold-labelled fields with fixed values: the verdict and its findings, the `## Moves` rows, the retargeting groups, the package dependency changes and the targets.
- FR-16: the seven impact classes, the evidence each row carries, the table form, and the record pass and source pass that find impacts.
- FR-17: the module card's form, defined once here. ADR 0094's design mechanics and FR-22's ADRs cite this form.
- FR-18: the form of `## Tests that pin implementation`, with one entry per moved, hidden or marked type, and its retargeting-group line.
- FR-19, grammar half: the target row (metric, subject, comparator, value, rationale), absolute values for relative targets, the subject rules, the two invariant targets, and the rules for what evaluate may write. ADR 0093 owns the map from metric names to record fields.
- FR-20, rules half: the seven findings that rule out `GO`, how each is detected from the sections, the choice between `RESHAPE` and `NO-GO`, and the form of a reshaped suggestion.
- NFR-1, contributing: the judgement line and the sections it marks.
- NFR-5, contributing: what evaluate's planning sub-agent receives and returns, and how the main agent validates the draft. ADR 0094 owns the launch and the model-policy table.
- NFR-10: the two citation forms, and checks E4 and E12, which compare citations and counts with the record.
- Acceptance criteria AC-30 (the document's content), AC-31, AC-32, AC-33 (the verdict), AC-41, AC-64 (the evaluation half), AC-65 (the target row form), AC-67 (the `## Moves` half), AC-71's first six items, AC-76 (the `**Record**` line), AC-78 (judged findings) and AC-79 (the subject and duplicate rules).

This ADR deliberately does not decide these things:

- The measurement script, the record schema and the map from metric names to record fields. ADR 0093 decides them.
- Evaluate's stop checks and clean-tree check (ADR 0094's EV1 to EV5), single measurement and write order (EV6 and EV7); the end-of-evaluate question and the Accept-reshape writes; the gate's summary, warning, stale-record stop (row 5b) and run contract; the drafting of `requirements.md`; and the mechanics of design and tasks. ADR 0094 decides them. This ADR gives the forms those steps read.
- Check's comparison of the after record with the baseline, its judgement of targets, module smells MS-1 to MS-8 and follow-up scheduling. ADR 0096 decides them.

### Terms

These words have the meanings that [requirements § Definitions](../../specs/0039-refactor-modules/requirements.md#definitions) gives them: **suggestion**, **move**, **evaluation**, **verdict**, **gate**, **baseline record**, **target**, **touched module**, **module card**, **marked type**, **unmarked type**, **public API**, **port**, **export**, **facade**, **test pinning**, **packable module** and **modules spec**. FR-18 defines **retargeting group**. [0094 § Terms](0094-refactor-modules-flow-commands-and-gate.md#terms) defines **flow check** and **working record**. This ADR adds these words:

- **Draft**: the text of `evaluation.md` that the planning sub-agent returns. The main agent writes a draft only after it passes the agent checklist.
- **Finding**: a row or value in sections 3 to 7 that rules out `GO`. *The verdict ladder* lists the seven kinds and the row that makes each one.
- **Judged finding**: a finding that the sub-agent adds from cited evidence that none of the seven kinds covers. *The verdict ladder* states when one is allowed.
- **Record pass** and **source pass**: the two ways the sub-agent finds a public API impact. *`## Public API impact`* states both.
- **Agent checklist**: checks E1 to E13, which the main agent runs on a draft. *The agent checklist* states them.
- **Citation**: a `file:line` or a baseline-record field, written in one of the two forms that *The document's skeleton* gives.
- **Judgement line**: the single fixed line that marks a section as judgement (NFR-1).

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0093 | the measurement script and the record it emits: CLI, outcomes and exit statuses, the lexical rules for every measured quantity and candidate, the JSON record schema, its test script and fixtures |
| 0094 | the `refactor-modules` flow, its seven command files and the gate: the slip, how each command resolves the route, `/refactor:modules-approve`'s run contract, re-run effects, and the generation of `requirements.md` |
| **0095** *(this one)* | the evaluation document: `evaluation.md`'s section set, module cards, the target grammar and the verdict rules |
| 0096 | `/refactor:modules-check`: comparing the after record with the baseline and targets, module smells MS-1…MS-8 (including MS-8's public-API change detection) and follow-up scheduling |
| 0097 | how the API diff script reads source and compares it per `#if` symbol set: Roslyn syntax trees, symbol sets, member keys, normalised text and the candidates' `conditions` |

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### Four readers depend on one document that nothing checks

| Reader | What it takes from `evaluation.md` | What goes wrong when the form is not fixed |
| --- | --- | --- |
| The gate, `/refactor:modules-approve` (ADR 0094) | the verdict and the findings that ruled out `GO`; the `## Moves` rows; the retargeting groups; whether `## Package dependency impact` is empty; the `## Targets` rows | the FR count (V4) and the NFR set (V5) are derived from a guess; the warning lists no findings; the `Bypassed findings` list (V9) has nothing to copy |
| `/refactor:modules-design` (ADR 0094, FR-22) | the forwarded set in `## Moves`; the module cards; `## Targets` restated unchanged | `#### Type forwards` and `#### Measurement targets` cannot be compared with their source |
| `/refactor:modules-tasks` (ADR 0094, FR-23) | every file path in `## Tests that pin implementation`; each card's Ports | a pinned file is scheduled twice or not at all; a test double is allowed for a type that is not a port |
| `/refactor:modules-check` (ADR 0094 K7, ADR 0096) | the `## Targets` rows; each card's Allowed dependencies (MS-3); the moved, hidden and marked types in `## Moves` (MS-6) | a target cannot be judged mechanically; MS-3 and MS-6 read the wrong rows |

Three consequences follow from the table:

- Every part that a command reads must have one form, given by example, with fixed values where a reader branches.
- The verdict must follow from rows that a reader can find. A `GO` beside an `unmarked-break` row is a contradiction, and the document must not be able to hold one.
- The document must be checked before it is written. After the gate, `evaluation.md` is the only authority for targets, cards and moves (FR-19, FR-22), so a defect written at evaluate reaches every later step.

The mechanism behind these failures is delegation. NFR-5 has a planning sub-agent do the analysis. The sub-agent returns text in one pass, and nothing between the sub-agent and the file compares that text with the record or with the forms the readers expect.

### The forces

- **The analysis is judgement, the numbers are not.** NFR-1 marks the prose, the Decision hidden fields and the FR-16 classes as judgement. Every count must be a field of the record (NFR-10).
- **Forms are given by example, never by pattern.** ADR 0078 established this for the `/spec` family, because a pattern written into a command file changes its meaning when prose escapes it.
- **The sub-agent is one-shot and never prompts** (NFR-5). Questions and writes stay in the main agent.
- **The record is large.** ADR 0093 writes one entry per line so that an agent reads it by search, never whole. The sub-agent receives the record's path, not its text.
- **The script counts and never judges.** ADR 0093's seam keeps every rule that needs judgement out of the measurement script, and its CLI is fixed.
- **The existing files that this flow edits are fixed.** NFR-4 allows registrations in `spec_text_tests.cs` and the refactor README's flow section, and no new allow-list entry beyond the flow's three (ADR 0094 and ADR 0096).
- **Cards appear in two kinds of document.** FR-17 sets a card's heading level by its container: H3 in `evaluation.md`, H5 under an ADR's `#### Module cards` (FR-22), where an H3 heading would end `### Key Components`.
- **The rules that rule out `GO` are a floor** (FR-20). The verdict may not be `GO` when any of them holds. FR-20 also lets the sub-agent add a cited judged finding that rules out `GO`, and never lets judgement clear a mechanical one.

## Decision

**`evaluation.md` is a fixed ten-section document whose machine-read parts are tables and bold-labelled fields given by example with fixed values; its verdict follows a ladder from findings that are rows in those sections; and the main agent writes it only after the planning sub-agent's draft passes a numbered agent checklist, E1 to E13.**

The sub-agent does the analysis. It reads the suggestion, the baseline record by search, and the source. It classifies, cards, sets targets and proposes a verdict. The main agent judges nothing that the sub-agent judged. It checks the draft against the forms and against the record, returns failures to the sub-agent once, repairs only failures whose fix needs no judgement, and otherwise stops without writing. The forms live once, as three canonical blocks in the refactor README beside ADR 0094's three, and each command that writes or reads them carries a marked copy that `spec_text_tests.cs` pins.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant EV as modules-evaluate, main agent
    participant SA as Plan sub-agent
    participant BJ as baseline.json
    participant SRC as src and tests
    participant SD as spec directory
    Note over EV: ADR 0094's EV1 to EV5 passed, baseline measured once
    EV->>SA: suggestion.md's fields, or on Accept reshape the reshaped fields, record path, commit sha, record hash, the three forms, the rules, E1 to E13
    SA->>BJ: Grep one entry per module, type, seam or edge
    SA->>SRC: Read declarations, Grep uses
    SA-->>EV: draft evaluation.md as text
    EV->>BJ: Grep each cited field and each stated value
    EV->>EV: run E1 to E13
    alt any check fails on the first draft
        EV->>SA: the draft, the failing check ids and each failure's detail
        SA-->>EV: revised draft
        EV->>EV: run E1 to E13 again, repair the repairable checks
    end
    alt every check passes
        EV->>SD: on Accept reshape, write suggestion.md first
        EV->>SD: write evaluation.md
    else a check that needs judgement still fails
        EV->>EV: print the checklist stop, write no evaluation.md
    end
```

Four invariants read off the diagram:

- No `evaluation.md` is written that fails a check. A failure that needs judgement goes back to the sub-agent, never to the main agent's own analysis.
- On Accept reshape, `suggestion.md` is written only together with an `evaluation.md` that passed, and immediately before it (ADR 0094). A checklist stop writes neither.
- The sub-agent gets exactly one revision per analysis. An analysis is evaluate's first draft, or the draft of one Accept reshape (ADR 0094), so each analysis launches at most two sub-agents, and the user sees a stop, not a revision loop.
- Every value that the main agent compares, it compares with the record by an exact search. The main agent never recounts anything.

#### The verdict ladder

The sub-agent applies these steps in order, and E13 repeats them on the draft.

| # | Step | Result |
| --- | --- | --- |
| 1 | Collect every finding the detection table derives from sections 3 to 7 | the mechanical findings |
| 2 | Add a judged finding where cited evidence shows that the move cannot succeed and no mechanical finding covers it. Never remove or reword a mechanical finding | the full findings table |
| 3 | No findings | `GO` |
| 4 | Findings, and a reshaped suggestion in the field form, with a line for each finding saying how the reshape clears it | `RESHAPE` |
| 5 | Otherwise | `NO-GO` |

The detection table states which row or value is each finding:

| Finding | Section | The row or value that is the finding |
| --- | --- | --- |
| `unmarked-break` | `## Public API impact` | each row whose Class is `unmarked-break` |
| `needs InternalsVisibleTo` | `## Dependencies` | each entry under **InternalsVisibleTo findings** |
| `cycle finding` | `## Dependencies` | each entry under **Cycle findings** |
| `narrower frameworks` | `## Dependencies` | each **Frameworks and signing** row whose Finding is `narrower frameworks` |
| `new destination requirement unmet` | `## Dependencies` | each **Frameworks and signing** row whose Finding is `requirement unmet` |
| `no facade path` | `## Tests that pin implementation` | each entry whose Change includes `made internal` and whose Facade path is `No facade path — design gap` |
| `listed type not in baseline` | `## Moves` | each **Fault** line below the table |
| `judged` | the section its evidence is in | a row the sub-agent adds at step 2, with a citation in its Subject cell |

These invariants read off the ladder:

- `GO` is possible only with an empty findings table (FR-20, AC-32).
- The verdict may be stricter than the mechanical findings, never more lenient. A judged finding can only rule out `GO`, and it must name its evidence. ADR 0073 takes the same position on risk levels: a level may be raised with a stated reason, never lowered.
- `RESHAPE` and `NO-GO` differ only in whether a reshaped suggestion exists that answers every finding. The ladder does not judge whether the reshape is good. The gate shows the reshape, and the user decides.

#### The agent checklist

The main agent runs every check on every draft and collects every failure before it acts. The last column states what happens when a check still fails on the revised draft.

| # | Check | Fails when | On the revised draft |
| --- | --- | --- | --- |
| E1 | Skeleton | the first line is not `# Evaluation`, or the H2 headings are not exactly FR-15's ten, in order, with no other H2 | repaired when all ten sections are present and only their order or heading wording is wrong |
| E2 | Judgement lines | any of the five judged sections does not open with the judgement line, or any other section carries it | repaired |
| E3 | Suggestion | `## Suggestion` differs from the six field lines of `suggestion.md`, or, on Accept reshape, from the reshaped fields the sub-agent was given | repaired by copying the six lines |
| E4 | Baseline | `**Commit**` differs from the `git rev-parse HEAD` taken with the measurement; `**Record**`'s hash differs from the SHA-256 of `baseline.json`; the module rows are not exactly the touched modules that the cards name; a value differs from its record field; a new module's values are not all `absent`; the totals or the graph faults differ from the record | values and hash repaired from the record; commit repaired from the `git rev-parse HEAD` taken with the measurement; a wrong module set is not repaired |
| E5 | Moves | a Kind cell is not one of the six values; a cell breaks its kind's form; a `type move` or `visibility/marker change` identity is not in the record's `types[]` and no **Fault** line names it; a "before" visibility or marked state differs from the record; a new destination has no `create` row, or more than one; a forwarded move has a separate `reference change` row for its forwarding reference; the sub-agent expanded a group and wrote no **Group expansion** line | not repaired |
| E6 | Dependencies | a `type move` row has no block; a use row has no citation; the **Reference removals**, **Cycle findings**, **InternalsVisibleTo findings** or **Frameworks and signing** block is missing; a destination of a type move has no frameworks row; a Finding cell is not a fixed value | not repaired |
| E7 | Public API impact | a Class is not one of FR-16's seven; a Baseline-marked cell differs from the record's `marked`; a row that the record pass implies is missing or has a different class; `marked-change` on a type that is not baseline-marked, or `unmarked-break` on one that is; a row has no citation | not repaired |
| E8 | Package dependency impact | a reference that a `## Moves` row adds or removes in a packable module has no row; a module that is not packable has a row; a Note is not `release note required`; a Packable cell neither cites a `file:line` nor says `no file sets IsPackable`; the section is `none` while it has rows to hold, or the reverse | not repaired |
| E9 | Tests that pin implementation | a moved, hidden or marked type has no entry; a count or a file list differs from `test_constructions[identity]`; the files are not grouped by test project; **Retargeting group** is not `yes` exactly when the count is above 0; a Facade path is neither a type with a citation nor `No facade path — design gap` | not repaired |
| E10 | Module cards | the card set is not exactly the touched modules; a field is missing, out of order or blank instead of `none`; either fixed rule is missing; an Allowed dependencies entry is neither a module in `modules[]` nor the Subject of a `create` row | not repaired |
| E11 | Targets | a row breaks the target grammar; a metric is not one of FR-19's thirteen; a subject is the wrong kind for its metric under ADR 0093's map; a module subject is in neither `modules[]` nor a `create` row, or a `merge` row merges it away; a type subject has no value for the metric in the record; a value has the wrong format; a rationale's stated baseline value differs from the record; two rows share metric, subject and comparator; either invariant row is missing; there is no other row | the two invariant rows are added; nothing else is repaired |
| E12 | Citations | a claim in sections 4 to 8 has no citation; a cited path does not exist or has fewer lines than the cited line; a cited record field does not resolve to an entry in `baseline.json` | not repaired |
| E13 | Verdict | the block breaks its form; the findings table lacks a finding that the detection table derives, or lists a finding of a mechanical kind that no row holds; `GO` with findings; `RESHAPE` with no reshaped suggestion, with a Source different from `suggestion.md`'s, or with no clearing line for a finding; `NO-GO` with a reshaped suggestion | not repaired |

When a check that is not repaired still fails, evaluate prints this message and writes no `evaluation.md`:

```
Evaluate stopped: the drafted evaluation still fails checks {ids} after one revision, so evaluation.md was not written. Re-run /refactor:modules-evaluate.
```

### Where the pieces live

```mermaid
flowchart LR
    subgraph RD[".claude/commands/refactor/README.md, flow section"]
        FORMS["modules-evaluation-forms<br/>new canonical block"]
        CARD["modules-card-form<br/>new canonical block"]
        TGT["modules-target-form<br/>new canonical block"]
    end
    subgraph CMD[".claude/commands/refactor/"]
        EV["modules-evaluate.md<br/>drafting rules, verdict ladder, E1 to E13"]
        AP["modules-approve.md"]
        DS["modules-design.md"]
        TK["modules-tasks.md"]
        CK["modules-check.md"]
    end
    subgraph SPEC["specs/NNNN-modules-slug/"]
        SG["suggestion.md"]
        BJ["baseline.json<br/>ADR 0093"]
        EVD["evaluation.md"]
    end
    subgraph SPECCMD[".claude/commands/spec/"]
        STT["spec_text_tests.cs<br/>changed, three registrations"]
    end
    subgraph ADR["docs/adr/"]
        MADR["a modules ADR<br/>cards in the card form"]
    end
    EV -->|copies| FORMS
    EV -->|copies| CARD
    EV -->|copies| TGT
    EV -->|reads| SG
    EV -->|reads| BJ
    EV -->|writes| EVD
    AP -->|"reads verdict, moves, groups, packages, targets"| EVD
    DS -->|"reads moves, cards, targets"| EVD
    TK -->|"reads pinned files, cards"| EVD
    CK -->|"reads targets, cards, moves"| EVD
    DS -->|writes| MADR
    STT -->|compares copies with| RD
```

Dependencies point from each command to the forms it copies and to the document it reads. `evaluation.md` depends on nothing but the record and the source it cites. The record does not know that the evaluation exists. The readers carry marked copies of only the blocks they read, so a change to a form fails `spec_text_tests.cs` until every copy agrees.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Drafts the evaluation | the planning sub-agent (`Plan`, launched by `modules-evaluate.md`) | Finds the moves, dependencies, impacts, pinning tests and cards; sets targets; derives the findings; proposes the verdict and any reshape; returns text | doing, deciding | `baseline.json`, the source, the three forms |
| Validates and writes | the main agent of `modules-evaluate.md` | Runs E1 to E13; returns failures once; repairs the repairable checks; writes the document or stops | deciding, doing | the sub-agent, `baseline.json`, `git` |
| Decides the verdict | the verdict ladder (`modules-evaluate.md`) | States which findings rule out `GO`, and how `RESHAPE` and `NO-GO` differ | deciding | the detection table |
| Holds the section forms | `modules-evaluation-forms` (refactor README) | Holds the skeleton, the conventions and the forms of every section except the cards and the targets | knowing | `spec_text_tests.cs` |
| Holds the card form | `modules-card-form` (refactor README) | Holds FR-17's six fields and their entry forms, for `evaluation.md` and for ADRs | knowing | `spec_text_tests.cs` |
| Holds the target form | `modules-target-form` (refactor README) | Holds the target row, its one-line rendering and the subject rules | knowing | ADR 0093's metric map |
| Holds one suggestion's assessment | `evaluation.md` (spec directory) | Knows the moves, findings, cards, targets and verdict for one suggestion; the only authority for targets and cards after the gate | knowing | approve, design, tasks, check |
| Holds the numbers | `baseline.json` (ADR 0093) | Knows every measured value at the baseline commit | knowing | — |
| Pins the copies | three registrations (`spec_text_tests.cs`) | Fails a copy that is missing or differs from its canonical block | deciding | every command that carries a copy |

The split that matters most is between the sub-agent and the main agent. The sub-agent owns every judgement. The main agent owns every comparison with the record and the forms. The main agent may repair a value it can copy from the record or `suggestion.md`, and nothing else, so validation can never turn into a second analysis.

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

#### Where each type is touched

| File | Section | Change |
| --- | --- | --- |
| `.claude/commands/refactor/README.md` | the flow section that ADR 0094 adds | three new canonical blocks: `modules-evaluation-forms`, `modules-card-form` and `modules-target-form`, each with the examples above |
| `.claude/commands/refactor/modules-evaluate.md` | the analysis step that ADR 0094's write order calls | the sub-agent prompt, FR-16's classes and the two passes, the touched-module rule, the detection table, the verdict ladder, E1 to E13 and the checklist stop; copies of all three blocks |
| `.claude/commands/refactor/modules-approve.md` | the summary and drafting inputs | copies of `modules-evaluation-forms` and `modules-target-form` |
| `.claude/commands/refactor/modules-design.md` | the drafting inputs | copies of all three blocks |
| `.claude/commands/refactor/modules-tasks.md` | the drafting inputs | copies of `modules-evaluation-forms` and `modules-card-form` |
| `.claude/commands/refactor/modules-check.md` | the procedure inputs | copies of all three blocks |
| `.agents/crave/scripts/spec/spec_text_tests.cs` | `registry` | three entries, canonical in the refactor README, listing the copies above |

These are deliberately unchanged:

- `modules_measure.cs`, its CLI and its record (ADR 0093). The evaluation reads the record and adds nothing to it.
- `.claude/settings.json`. The checklist needs no new allow-list entry.
- `resolve_route.cs`, the flow definition and `approvals.md`'s `evaluation` row. The forms do not affect routing.
- every `/spec:*` command file, `smells.md` and `tidy-first.md`.
- every file under `src/` and `tests/`, and `Brighter.slnx` (NFR-11).

### Technology Choices

#### Why an agent checklist, rather than a validate mode in the measurement script

A validate mode would parse markdown, compare it with the record and decide whether a verdict agrees with its findings. Those are judgements about a document, and ADR 0093's script only counts. A validate mode would break that seam and widen a CLI that ADR 0093 fixes, along with its allow-list entry and its output-path refusals. A markdown parser in C# with no packages would also have to read code spans, nested lists and tables, all of which the main agent already reads. ADR 0094 checks the drafted `requirements.md` with V1 to V9 in the same way, so the flow has one validation style.

#### Why not a separate validator script

A second file-based app would give the checks a deterministic implementation. It would need its own test script and fixtures, a further allow-list entry of its own beyond the flow's three (NFR-6 and AC-59 allow exactly three), and a markdown reader that agrees with how agents write these forms. The forms are prescribed by example (ADR 0078), so a strict parser would reject drafts that every reader accepts. Most of the checks that matter compare a draft with record entries, and the main agent performs those comparisons by exact search.

#### Why tables and bold-labelled fields given by example

ADR 0078 found that a pattern written into a command file drifts from its reader, and that an example a producer can copy does not. Tables suit row-per-item data: moves, impacts, packages and targets. Bold-labelled fields suit the record-like card and verdict, and they match FR-21's bold lead-in form. Fixed values sit where a reader branches: Kind, Class, Finding, `yes` and `no`, `none`, `absent`, and `—`.

#### Why the verdict may be stricter than its findings but never more lenient

FR-20's list is the floor: any of those findings rules out `GO`, and FR-20 forbids judgement to clear one. A judged finding lets the sub-agent rule out `GO` for a reason that list does not name, such as a removed reference whose use the source shows. The sub-agent must cite evidence for it, and the gate's warning lists it beside the mechanical findings. A rule that let judgement clear a mechanical finding would make AC-32 depend on the sub-agent. ADR 0073 makes the same choice for its risk level.

#### Why one revision, and why the main agent repairs so little

One revision bounds each analysis at two sub-agent launches, as ADR 0094 bounds the `requirements.md` draft at one return. After that return, ADR 0094's main agent fixes the draft itself, because `requirements.md` is derived from `evaluation.md` mechanically. An evaluation is analysis. A missing citation, a wrong class or an unsupported verdict can only be fixed by doing the analysis that NFR-5 delegates. The main agent therefore repairs only what it can copy from the record or `suggestion.md`, and adds the two fixed invariant rows. For anything else it stops.

#### Why a card's heading level follows its container

FR-22 puts cards inside an ADR's `#### Module cards`, and the ADR template's H2 and H3 headings must stay unchanged. An H3 card there would end `### Key Components` early. Readers find a card by its module-name heading under its container and by its six fields, so the level carries no meaning. FR-17 states both levels: H3 in `evaluation.md`, and H5 in an ADR, which keeps the template intact.

#### Why the evaluation records the record's digest

ADR 0094's write order measures `baseline.json` before the analysis runs. A run that stops at the checklist after a re-measurement leaves the previous `evaluation.md` beside a new record. NFR-1 keeps the sha and any digest out of the record itself. A digest written into `## Baseline` lets E4, and any later reader, detect that mismatch with one hash, and lets ADR 0094's row 5b refuse to put a stale evaluation before the user.

### Implementation Approach

Numbered in commit order. The steps slot into ADR 0094's: steps 1 to 3 here are the half of ADR 0094's steps 3 and 4 that concern this ADR's three blocks, and steps 4 to 6 are the analysis content and its verification, which ADR 0094's step 7 defers to this ADR. Each behavioural step is test-first where a test exists: the registration lands first and fails, and then the README or command text makes it pass. The analysis itself has no test, so its ACs are verified by hand in step 6.

1. **Test.** Add three entries to `spec_text_tests.cs`'s `registry` (`spec_text_tests.cs:14-31`), each with `.claude/commands/refactor/README.md` as its canonical file and the required copies that *Where each type is touched* lists: `modules-evaluation-forms` for evaluate, approve, design, tasks and check; `modules-card-form` for evaluate, design, tasks and check; `modules-target-form` for evaluate, approve, design and check. The script now fails with `canonical block missing` for each (`spec_text_tests.cs:110`).
2. **Behavioural.** Add the three canonical blocks to the flow section that ADR 0094's step 3 adds to the refactor README, each between `<!-- routing-text:{id}:begin -->` and `<!-- routing-text:{id}:end -->` (`spec_text_tests.cs:154-155`), after the precedent of `adr-selection-rule` (`.claude/commands/adr/README.md:209-213`). `modules-evaluation-forms` holds the skeleton, the four conventions, the judgement line and the forms of every section except the cards and the targets. `modules-card-form` holds the module card and its field table. `modules-target-form` holds the target row, its one-line rendering and the rules for what evaluate may write. The canonical checks now pass, and the script fails with `copy missing from` for each command file (`spec_text_tests.cs:124`).
3. **Structural.** With ADR 0094's step 4, paste a marked copy of each block into each command file that its registration lists. `spec_text_tests.cs` exits `0`.
4. **Behavioural.** Write the analysis step of `modules-evaluate.md`, which ADR 0094's EV7 and Accept reshape call. It launches the `Plan` sub-agent with the inputs the mechanism diagram names: `suggestion.md`'s fields, or the reshaped fields on Accept reshape; the record's path; the commit sha; the record's digest; the three blocks; FR-16's classes with the record pass and the source pass; the touched-module rule; the detection table and the verdict ladder; and E1 to E13. The prompt ends with the instruction to return the draft as text, write no file and ask no question, as `/spec:requirements`' Step 3 does (`.claude/commands/spec/requirements.md:70-84`).
5. **Behavioural.** Write the main agent's validation in the same step: run E1 to E13 on every draft and collect every failure, send the draft back once with the failing ids and details, apply the repairs that the last column of *The agent checklist* allows, and otherwise print the checklist stop. This replaces `/spec:requirements`' looser rule, "ask the sub-agent to revise (or fix it yourself)" (`.claude/commands/spec/requirements.md:186-188`), with the one-revision rule. The write order after a pass is ADR 0094's.
6. **Verification, by hand.** On a scratch branch, with each suggestion created by `/refactor:modules-suggest`:
    1. AC-30 and AC-76: evaluate the free-text suggestion "remove the six spurious outbox → DependencyInjection references" on a clean tree. Check each AC-30 item. Confirm that the first line is `# Evaluation`, that `shasum -a 256 specs/{dir}/baseline.json` prints the `**Record**` line's digest, and that `grep -c` finds neither the `**Commit**` sha nor that digest in `baseline.json`.
    2. AC-64's evaluation half: in the same `evaluation.md`, confirm that exactly the five judged sections open with the judgement line, and Grep each count in `## Baseline` and `## Tests that pin implementation` against its record field.
    3. AC-65's row form and AC-67's `## Moves` half: confirm that the same document's `## Targets` rows follow *The target row*, ending in the two invariant rows, and that `## Moves` has six `reference change` rows. Evaluate a move of one type to a new module and confirm a `type move` row and one `create` row.
    4. AC-31: evaluate a suggestion for each of FR-16's five examples and confirm the classes in AC-31's order.
    5. AC-32 and AC-33: evaluate the AC-33 suggestion, a suggestion that makes `Paramore.Brighter.RelationDatabaseOutbox` internal, one whose Statement lists a type the record does not hold, one that moves a type to a destination with narrower frameworks, and one whose required reference closes a cycle with the forwarding reference. Each verdict is `RESHAPE` or `NO-GO`, and its findings table lists the finding. AC-33's `RESHAPE`, if given, needs no `InternalsVisibleTo`.
    6. AC-41: evaluate "hide `` OutboxProducerMediator`2 `` behind the command processor facade". The entry lists AC-41's 131 files, in one retargeting group, grouped by test project, with `CommandProcessorBuilder` or the design-gap line, and with the gap the verdict is not `GO`. If the record's count is not 131, the step fails and AC-41 is amended at acceptance to the measured figure, as ADR 0093's drift risk states for AC-17.
    7. AC-71's first six items: one suggestion per item, each checked against its section.
    8. AC-78: evaluate a reference removal whose use the source shows, and confirm a judged finding citing the `file:line`; confirm that an evaluation with a listed finding keeps it; and evaluate a move to a differently signed destination and confirm a Signing fact with no finding.
    9. AC-79: evaluate a merge of `M` into `N` and confirm that no target has `M` as subject, and that no two rows of any evaluation's `## Targets` share metric, subject and comparator. Accept the option C reshape and confirm that `Ca Paramore.Brighter.Outbox.Relational >= 1` is written with an `absent` baseline value.

## Consequences

### Positive

- Every part that the gate, design, tasks and check read has one form, so each reader finds its rows without judgement (FR-15, FR-19, FR-21, FR-22, FR-23).
- A `GO` beside a finding cannot be written. E13 recomputes the findings from the sections (FR-20, AC-32).
- Every count in the document is checked against the record before the write (NFR-10, AC-64).
- The card form is defined once and shared by `evaluation.md` and ADRs (FR-17, FR-22).
- A form that changes fails `spec_text_tests.cs` until every reader's copy agrees.
- ADR 0093's script and CLI stay as they are, and no allow-list entry is added.
- A reshaped suggestion is already in the field form that Accept reshape writes (FR-20, AC-36).

### Negative

- The checklist is run by an agent, not by a test. A check that the main agent skips or misreads passes silently.
- Each analysis can launch two sub-agents, and each Accept reshape starts another analysis. Any of them may need to read many record entries, which costs time and tokens.
- `evaluation.md` is long for a hiding move. ``Paramore.Brighter.OutboxProducerMediator`2`` alone lists every constructing file, more than a hundred paths.
- Each reader carries copies of up to three blocks, which adds length to five command files. The refactor README carries six canonical blocks in all.
- A run that stops at the checklist leaves `baseline.json` written and `evaluation.md` absent, or stale on a re-run. The digest shows the stale case, the gate stops on it (ADR 0094's row 5b), and the user must re-run evaluate.
- Double-backtick code spans for generic identities are awkward to write by hand.
- The FR-16 classes from the source pass are judgement. A misread member change goes into the impact table, and E7 catches only the record pass.

### Risks and Mitigations

- **Risk: the sub-agent misses a member-level impact.** Mitigation: the record pass is recomputed by E7, so every type-level impact is mechanical. The gate shows the impact table, and MS-8 (ADR 0096) re-detects public API changes in the diff after implementation.
- **Risk: the main agent mis-runs a check that compares with the record.** Mitigation: each such check is an exact search for one entry (`"identity":"{id}"` or `"name":"{module}"`) and one field. ADR 0093 writes one entry per line for this purpose.
- **Risk: the requirements' current-tree figures differ from the record**, for example the 131 constructing files for ``Paramore.Brighter.OutboxProducerMediator`2``. Mitigation: the evaluation states the record's figure and cites it. ADR 0093 records that a line regex finds more.
- **Risk: the baseline already holds a cycle**, so `cycles total = 0` is a target the move must also meet. Mitigation: `## Baseline` lists the graph faults, and the sub-agent states the cycle's removal as a move or reports the refactoring's scope in the verdict. FR-19 makes the invariant targets unconditional.
- **Risk: a form changes in one copy only.** Mitigation: the three registrations fail any copy that differs from its canonical block.
- **Risk: Accept reshape rewrites `suggestion.md` and then the checklist stops**, which would leave the new suggestion beside the old evaluation. Mitigation: ADR 0094's Accept reshape passes the reshaped fields to the sub-agent as text, and writes `suggestion.md` and then `evaluation.md` only after the draft passes E1 to E13. A checklist stop writes neither.

## Alternatives Considered

### Alternative 1: A validate mode in ADR 0093's measurement script

`modules_measure.cs --validate evaluation.md` would check the document deterministically. It breaks the script's rule that it counts and never judges, widens a fixed CLI and its allow-list entry, and needs a markdown parser written without packages. See *Technology Choices*.

### Alternative 2: A separate validator script

A new file-based app would run E1 to E13 in code. It needs its own tests and fixtures and a further allow-list entry of its own beyond the flow's three, which NFR-6 and AC-59 do not allow. Its strict parser would also fight forms that are prescribed by example.

### Alternative 3: The main agent repairs every failure after the revision, as ADR 0094 does for `requirements.md`

The run would always end with a written document. The main agent would then do analysis that NFR-5 delegates, and a repaired verdict or classification would carry no sub-agent reasoning. `requirements.md` can be repaired because it is derived. The evaluation cannot.

### Alternative 4: Unbounded or multiple revisions

More revisions would rescue more drafts. A sub-agent that fails the same check twice usually lacks the evidence rather than the form, and a loop hides that from the user. One revision matches ADR 0094's bound.

### Alternative 5: A free-form evaluation with a verdict judged freely

The sub-agent would write prose and choose a verdict. That is the state the problem table describes: every reader guesses, and nothing stops a `GO` beside an `unmarked-break`.

### Alternative 6: A JSON evaluation file beside the record

A JSON file would parse exactly. FR-15 names `evaluation.md`, the gate presents it to a person, and FR-21 links it from `requirements.md` for reviewers. A JSON twin would be a second authority that could disagree with the markdown.

### Alternative 7: One canonical block for every form

One block is simpler to register. Every reader would then carry every form, including the ones it never reads. Three blocks let each command carry what it reads, and a change to the card form touches only the card form's copies.

### Alternative 8: H3 card headings everywhere

One heading level would serve both containers. In an ADR it would break the template's heading structure, which FR-22 and `/spec:design` require unchanged.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
- Related ADRs (this ADR supersedes none of them):
  - [0093-modules-measurement-script](0093-modules-measurement-script.md): the record that every count and citation names, the one-entry-per-line layout that the checks search, and the metric map that the target row cites
  - [0094-refactor-modules-flow-commands-and-gate](0094-refactor-modules-flow-commands-and-gate.md): evaluate's run, write order and Accept-reshape writes; the gate's row 5b, which compares the `**Record**` line with `baseline.json`; the gate that reads `## Verdict`, `## Moves`, the retargeting groups, `## Package dependency impact` and `## Targets`; V1 to V9, the validation style the agent checklist follows; K7, which reads `## Targets`
  - [0096-modules-check](0096-modules-check.md): the check that judges the targets and reads the cards and moves
  - [0078-spec-family-machine-readable-forms](0078-spec-family-machine-readable-forms.md): forms prescribed by example, never by pattern
  - [0073-show-me-advisory-risk-model](0073-show-me-advisory-risk-model.md): an advisory judgement computed from stated factors, which may be raised with a reason and never lowered
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): the seam between counting and judging
  - [0090-approval-sub-flows](0090-approval-sub-flows.md): the gate run contract that the verdict feeds
- Code and configuration: `.claude/commands/spec/requirements.md` and `.claude/commands/spec/design.md` (sub-agent drafting with main-agent validation), `.claude/commands/bugfix/confirm.md` (the model gate), `.claude/commands/refactor/smells.md`, `.agents/crave/scripts/spec/spec_text_tests.cs`, `src/Directory.Build.props`
- External references: D. L. Parnas, "On the Criteria To Be Used in Decomposing Systems into Modules", *Communications of the ACM* 15(12), 1972 (the "decision hidden" field); R. Wirfs-Brock and A. McKean, *Object Design: Roles, Responsibilities, and Collaborations*, 2003; [CommonMark code spans](https://spec.commonmark.org/0.31.2/#code-spans) (double-backtick spans and padding)
