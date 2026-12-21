---
id: 0089-slips-resolver-and-routing
title: "Routing Slips, the Route Resolver and the Approval Table"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-10-28
summary: "Flow definitions (.agents/crave/flows/{name}.flow), a spec's .flow copy and the approval table (.agents/crave/flows/approvals.md) are strictly parsed Markdown tables; a read-only C# file-based app, resolve_route.cs, validates them (rules R0–R17) and prints one deterministic JSON route report that every route-following command, /spec:status, /spec:switch, /spec:new and show_me_facts.cs (as a child process) act on instead of deciding the route themselves."
tags:
  - "meta"
  - "workflow"
  - "configuration"
---

# 89. Routing Slips, the Route Resolver and the Approval Table

Date: 2026-10-28

## Status

Accepted

Implements part of [issue #4661](https://github.com/BrighterCommand/Brighter/issues/4661). Supersedes no prior ADR. This is a decision about the project's own agent tooling, not its runtime. [ADR 0065](0065-add-frontmatter-to-adrs.md) and [ADR 0071](0071-tdd-review-gear.md) set the precedent.

## Context

Every `/spec:*` command carries the `requirements → design → tasks` route in its own prose: which marker it checks, which file it needs, and which command to suggest next. A spec directory does not record which route it is on, so a spec that follows a different route is sent through the wrong steps. Spec 0039's `/modules:*` flow shows the problem: once its gate writes `.requirements-approved`, `/spec:status` tells the user to run `/spec:design`. Adding a lookup table keyed on flow name to every command would mean editing every command again for each new flow, and none of that prose can be tested.

### Terms

The requirements document defines the route vocabulary. This ADR uses those definitions and does not restate them: **flow**, **flow definition**, **slip**, **spec slip**, **step**, **artefact**, **artefact kind** (and **known kinds**), **gate**, **approval table**, **approval sub-flow**, **approval marker**, **hand-off**, **detour**, **intent marker**, **stray marker**, **ignored marker**, **out-of-order approval**, **legacy spec** and **route-following command**. They are stated once in [requirements § Definitions](../../specs/0040-routing-slips/requirements.md#definitions).

The Decision also depends on these words, which this ADR introduces:

- **Route resolver** — the script `.agents/crave/scripts/spec/resolve_route.cs`. *Key Components* gives its contract.
- **Route report** — the one JSON object the resolver prints for a spec, or for a flow name. *The route report* below defines its fields.
- **Record line** — one line of the resolver's standard output that begins with a fixed prefix (`route-report: ` or `route-current: `) and is followed by one JSON object. Only record lines are the resolver's output. Any other line is toolchain noise.
- **Violation** — one broken validity rule, identified by a rule id from *The validity rules* table.
- **Stop** — the report field that tells a route-following command to halt before it does any work, and gives the message to print.
- **Route instructions** — the identical paragraph of eight commands that runs the resolver. It halts on a tooling fault or a `stop`, and otherwise holds the route report. Its canonical text lives in `.claude/commands/spec/README.md`. FR-7 requires every command to take its routing decisions from the resolver, and the route instructions are how a command does so.
- **Closing instructions** — a second paragraph, carried by exactly five commands: `/spec:requirements`, `/spec:design`, `/spec:tasks`, `/spec:approve` and `/adr:adr`. These are the commands that write one step's state and then report the next step. `/spec:route` and `/spec:new` print the next step from their own post-check (0091) and do not carry the paragraph. The paragraph is the command's last step: after the last write, it runs the resolver again and prints the next step from that second report.

### Scope

**Parent requirement**: [specs/0040-routing-slips/requirements.md](../../specs/0040-routing-slips/requirements.md)

0090, 0091 and 0092 are this ADR's three sibling ADRs, which the spec's requirements are split across. *Where this ADR sits*, below, says what each decides.

**In scope**:

- FR-1 — every flow definition is `.agents/crave/flows/{name}.flow`. Only `feature.flow` ships. Rule R16 rejects a definition whose name differs from its filename stem.
- FR-2 — the slip grammar: a heading, one step table, one `hand-off:` line and any `detour:` lines (*The slip format*).
- FR-3 — rules R0–R17, reported as violations with a rule id, the offending step and a message (*The validity rules*). This includes FR-27's structural rules, R9 and R10, and the report's `gates` list.
- FR-4 — the content of `.agents/crave/flows/feature.flow`.
- FR-5 — a spec with no `.flow` resolves to `feature`, from the definition current at resolution time, with `flow.source` set to `default`. A marker counts as approved when it exists, whatever it contains.
- FR-6 — the report schema, the four modes (`--spec`, `--current`, `--all`, `--definition`) and the `--flows-dir` option.
- FR-7 — the route instructions each command runs, the `stop` field, and the grep check over the command files.
- FR-8 — each step's `precondition` and its fixed message, and the `known_kinds` lookup that a producing command uses to find its step.
- FR-9 — `hand_off.precondition`. `known_kinds.design` decides whether `/spec:implement` runs its ADR-status check.
- FR-10 — each command checks `known_kinds` before it reads, requires or grades another step's artefact (*How each command consults the resolver*).
- FR-11 — the `next` field, computed by the next-step ladder, and the closing instructions that print it after a write.
- FR-12, routing side — step lookup, the `approve_steps` list, and each step's `approval_subflow`. How a sub-flow runs is 0090's.
- FR-14 — `/spec:review` takes its phase from `next.kind`, and accepts an explicit phase only when `known_kinds` has a step of that kind.
- FR-15 — `--all` mode: one summary record per spec directory, plus the `.current-spec` state.
- FR-18, check side — `/spec:new` runs `--definition feature` and stops before creating anything when the definition is missing or invalid. `/spec:requirements` no longer creates a spec directory. The rest of FR-18 is 0091's.
- FR-20 — the resolver classifies `.current-spec` as missing, empty or stale, and sets `stop`.
- FR-21 — `stray_markers` and `out_of_order`. Ignored markers are never read into the report.
- FR-22 — a spec's own `.flow` is authoritative. `flow.definition_present` is reported for information.
- FR-23, production side — `show_me_facts.cs` runs the route resolver (`resolve_route.cs`) as a child process, passes `--flows-dir` through to it, and records `route.has_requirements_step` in its ledger. The output strings belong to `show-me.md`. The fixture tests are 0092's.
- FR-26, route-model part — the README describes flows, flow definitions and `.flow`, the `feature` default, the legacy rule, intent, stray and ignored markers, known and flow-specific kinds, gates, and the approval table, including how a flow adds an entry. It also updates the File Structure block, the Workflow diagram label and the slip-based preconditions (Implementation Approach step 11). 0090, 0091 and 0092 each document their own parts.
- FR-29, table side — `.agents/crave/flows/approvals.md`: its format and location, at most one entry per kind, rule R12, and each step's reported sub-flow. How a sub-flow runs is 0090's.
- FR-30 — `detour:` lines, `next.detours`, and rule R15.
- NFR-1 — the deterministic serialisation rules (*The report is deterministic*).
- NFR-2 — Markdown text files, read by a .NET file-based app that uses only the base class library.
- NFR-3 — the resolver opens files for reading only.
- NFR-4 — `--all` resolves every spec in one process.
- NFR-6 — legacy specs follow `feature`, and `show_me_facts_tests.cs` passes with its assertions unedited.
- Scope no tagged requirement carries: the `allowed-tools` entry each consuming command gains, and the report fields for tampering and route changes (FR-16, FR-17). This ADR fixes those fields' names and types. 0091 supplies the values.

**Out of scope**:

- How a command runs a sub-flow: questions before writes, idempotence, the marker written only after completion, and failure handling. Approval is the first trigger of a sub-flow, and the only one these requirements define (FR-29). All are decided by 0090.
- The `/adr:*` commands extracted from `approve.md`, with their names and arguments. Also the provenance line (FR-13) and the gate run contract (FR-27). All are decided by 0090.
- The creation record, the tamper cases (a), (b) and (c), CRLF-tolerant comparison, the route-change command with its name, arguments and record, `/spec:new` copying `feature`, the spec numbering rule, and the starter contract (FR-16, FR-17, FR-19, NFR-5, and FR-18 apart from its check side). All are decided by 0091.
- The resolver's test script, the fixture directory layout, the primary and extra fixture flow-definition directories, the `light` and `bugfix` fixture definitions, and the `show_me_facts.cs` fixture tests (FR-24, FR-25, FR-28, and the test side of FR-23). All are decided by 0092.
- The risk model and F5's forced level, which [ADR 0073](0073-show-me-advisory-risk-model.md) decides. This ADR changes neither.
- The parts of FR-26's README content that the sibling ADRs own:
  - how an approval sub-flow runs, and the provenance line, owned by 0090;
  - the route-change command and the starter-command checklist, owned by 0091;
  - how to run the resolver tests, and FR-28's record of what a `/bugfix:*` migration would have to decide (AC-64), owned by 0092.

  This ADR documents the rest of FR-26, including the approval table and how a flow adds an entry to it.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| **0089** *(this one)* | The slip and approval-table formats, the route resolver and its report, and how commands consult it |
| 0090 | How a command runs a sub-flow (approval is the first trigger), the provenance line, the gate run contract, the `/adr:*` commands that carry the `design` sub-flow, and the README's notes on running a sub-flow and on the provenance line |
| 0091 | How a slip is installed and frozen at creation (`/spec:new`'s copy and record, numbering, the starter contract), how tampering is detected, how a route is changed, and the README's notes on the route-change command and the starter checklist |
| 0092 | The resolver's and show-me's fixture tests, the text-comparison script, the fixture flow-definition directories, and the README's notes on running the tests and on a `/bugfix:*` migration |

*"A spec's route is data it carries; commands ask the resolver, not themselves, where it is going."*

### Every command decides the route for itself

| Routing question | Answered today by | After this ADR |
| --- | --- | --- |
| Which route is this spec on? | Nobody. Every command assumes `feature` | `flow` in the route report |
| May `/spec:tasks` run? | `tasks.md` checks for `.design-approved` | `steps[tasks].precondition` |
| What runs next? | Fixed text in each command's closing guidance | `next` |
| Is `requirements.md` part of this route? | Every command assumes it is | `known_kinds.requirements` |
| May implementation start? | `implement.md` lists the three markers | `hand_off.precondition` |
| Which phase does `/spec:review` review? | Fixed marker order | `next.kind` |
| What does approving a `design` step do? | Steps written into `approve.md` | `steps[{step}].approval_subflow`, from the approval table |
| Is `.current-spec` usable? | Each command checks in its own way, if it checks at all | `current_spec.state` and `stop` |

The table has the same shape in every row: a routing decision lives in prose that an agent interprets, separately in each command. That arrangement has three consequences:

- The commands drift apart. `README.md` says `/spec:ralph-implement` checks ADR status, but the command does not check it.
- A new flow would need an edit to every command that holds one of these answers. That is ten command files.
- No test reaches any of these answers, because a slash command is an instruction for an agent, not code.

The mechanism behind all three is the same. The route exists only as text that each command repeats, and nothing makes the repetitions agree.

### The forces

- **Only executable logic can be tested.** A command's routing can be tested only through a program that it consults (Constraints, first bullet).
- **The same inputs must give byte-identical output.** NFR-1 names those inputs, and they exclude the clock, the network and `gh`.
- **Resolution must never write.** Only starters, the route-change command and marker-writing commands write routing state (NFR-3).
- **No new runtime, package or parser.** The commands' shell tools, or a .NET file-based app, must be able to read every routing file (NFR-2).
- **The toolchain owns standard output.** On a recompile, `dotnet run` writes compiler warnings to standard output ahead of the program's own output, as ADR 0072 measured.
- **No interpreter grant, and no `settings.json` change.** `Bash(dotnet run:*)` would let a command run any C# file. The requirements also rule out new allow-list entries in `.claude/settings.json` (Out of Scope).
- **Existing specs must not change.** Forty-odd legacy specs hold empty, free-text or multi-paragraph markers, and one holds `.code-approved` (FR-5, FR-21).
- **Spec directory names are awkward.** Spec numbers are not unique, and `specs/0021-Expose Unacceptable Message Window/` contains spaces.
- **`/spec:status` covers every spec within 10 seconds.** The first `dotnet run` after an edit costs seconds (NFR-4).
- **`show_me_facts.cs` has a frozen contract.** Its test script must pass with no assertion edited (FR-23, NFR-6).
- **A new flow must add files only.** No file under `.claude/commands/` may change to add `light` or `bugfix` (FR-25, FR-28).

## Decision

**A spec's route is a strictly parsed Markdown slip, and one read-only C# script answers every routing question about it in one JSON report.**

Each flow is defined once, as a Markdown file that holds its step table, and one shared approval table sits beside the definitions. A spec started under this design carries an exact copy of its flow's slip. The route resolver is a small .NET script, a sibling of the show-me measurement script. It reads the slip, the approval table, the list of commands and the spec directory, and prints one record line holding the route report, or one line per spec in `--all` mode. Every route-following command, `/spec:status`, `/spec:switch` and `/spec:new` runs the resolver first and acts on the report's fields. The show-me measurement script is one more caller of the resolver. It is a program and not a command, so it starts the resolver itself, as a child process, and asks whether the slip has a `requirements`-kind step. The report holds every answer FR-6 lists, so a "query" is a field lookup and not a separate invocation. *Where the pieces live* names the files.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant U as User
    participant C as Route-following command
    participant R as resolve_route.cs
    participant F as .agents/crave/flows
    participant T as .claude/commands tree
    participant S as specs directory
    U->>C: e.g. /spec:tasks
    C->>R: dotnet run resolve_route.cs -- specs/ --current
    R->>S: read .current-spec and list spec directories
    alt current spec missing, empty or stale
        R-->>C: report with current_spec.state and stop
    else current spec usable
        R->>S: read .flow if present, list markers and artefacts
        R->>F: read the definition and approvals.md
        R->>T: check each named command resolves to a file
        R-->>C: one route-report record line, exit 0
    end
    alt exit not 0, no record line, or the record does not parse
        C-->>U: tooling-fault message, nothing written
    else stop is not null
        C-->>U: stop.message, nothing written
    else the step is not on the route or has another producer
        C-->>U: not-on-route or other-producer message
    else precondition.holds is false
        C-->>U: precondition.message
    else
        C->>C: do the work, reading other artefacts only by known_kinds
        opt one of the five writing commands
            C->>R: dotnet run resolve_route.cs -- specs/ --current, a second time
            R-->>C: second route report
        end
        C-->>U: closing guidance printed from next in the latest report
    end
```

These invariants follow from the diagram:

- **The resolver decides and the command acts.** A command makes no route decision of its own. It reads one field and branches on it.
- **The protocol is small.** In the single-report modes, the exit status, the last record line and a small, named set of report fields decide every routing branch. `/spec:status` reads many lines and has its own rule (*How each command consults the resolver*). Most commands need only `stop`, `known_kinds`, a precondition and `next`. *How each command consults the resolver* lists the fields each command reads.
- **A report describes the state when it was taken.** A command that writes asks for a second report before it says what comes next. Otherwise it would print the step it has just finished.
- **A stop writes nothing.** Every stop comes before the command's first write, and the resolver never writes.
- **Exit 0 means the report is trustworthy, whatever it says.** An invalid slip, a tampered slip and a stale `.current-spec` are all data in a report that exits 0. A non-zero exit means no report could be produced, because of a usage error, an unknown spec name or an I/O fault.

#### The next-step ladder

The resolver works out the next step in this order and stops at the first row that matches. Rows 3–5 look at the **first unapproved step**: the earliest step on the slip whose marker does not exist. The commands they name come from that step's row in the slip: its Producer, which creates the artefact, and its Marker-writer, which approves it.

| # | Situation | What the user is told to do next | Example |
| --- | --- | --- | --- |
| 1 | The slip is invalid | Nothing. A route-following command stops and shows the violation, or the tampered stop when the slip is also tampered. `/spec:status` reports it | A `feature` copy that names `/spec:designx` |
| 2 | Every step is approved, so the route is complete | Run the hand-off, `/spec:implement`. `/spec:ralph-implement` is offered as the unattended driver of the same `tasks.md`. Any detours attached to the hand-off are listed as optional | `feature`, all three markers: `/spec:implement`, or `/spec:ralph-implement` |
| 3 | The first unapproved step's artefacts do not all exist yet | Run that step's producer, which creates them | `feature`, requirements approved, no `.adr-list`: `/spec:design` |
| 4 | The artefacts exist, and the step is a known kind (`requirements`, `design` or `tasks`) | Review the artefacts, then run that step's marker-writer to approve them | `feature`, `.adr-list` present, not approved: `/spec:review design`, then `/spec:approve design` |
| 5 | The artefacts exist, and the step is a flow-specific kind, which `/spec:review` has no criteria for | Run that step's marker-writer to approve them | `bugfix` fixture, `bugfix.md` present: `/bugfix:confirm` |

Rows 3–5 also list any detours attached to the first unapproved step, as optional. A gate needs no row of its own. A gate is the producer or marker-writer of the steps it serves, so rows 3–5 already name it.

In the route report, each row sets the `next` fields as follows:

- Row 1 applies whenever `violations` is non-empty, including on a tampered slip. `step` is `null`, and both `commands` and `detours` are empty. The stop ladder sets `stop`, which is the violation unless the slip is also tampered.
- Row 2: `step` is `null`, because no slip step remains. `commands` is `["/spec:implement"]`, `unattended_driver` is `"/spec:ralph-implement"`, and `detours` holds the hand-off's detours.
- Row 3: `step` is the first unapproved step, and `commands` is `[producer]`.
- Row 4: `step` is the first unapproved step, and `commands` is `["/spec:review {kind}", marker-writer]`.
- Row 5: `step` is the first unapproved step, and `commands` is `[marker-writer]`.
- In rows 1 and 3–5, `unattended_driver` is `null`.
- `kind` is `null` in rows 1 and 2. In rows 3–5 it is the first unapproved step's kind.

Stray markers and ignored markers never count as approval. With an out-of-order approval, row 3, 4 or 5 still uses the first unapproved step in slip order (FR-21). A tampered slip still gets a `next`, so that `/spec:status` can show it. Route-following commands never reach `next` on a tampered slip, because `stop` halts them first.

#### The stop ladder

The resolver sets `stop` from the first row that matches. Otherwise `stop` is `null`.

| # | Situation | `stop.reason` | Recoveries named in `stop.message` |
| --- | --- | --- | --- |
| 1 | `--current`, and `.current-spec` does not exist | `current-spec-missing` | `/spec:switch {spec-id}`, or `/spec:new {name}` |
| 2 | `--current`, and `.current-spec` holds only whitespace | `current-spec-empty` | the same |
| 3 | `--current`, and the trimmed value is not, by ordinal comparison, the name of a directory listed directly under the specs root | `current-spec-stale` | the same, plus the value |
| 4 | The slip is tampered (0091 decides when) | `tampered` | restore `.flow` from version control (cases a and b), or the route-change command with a reason |
| 5 | The slip has at least one violation | `invalid` | For a spec with its own `.flow`: the route-change command's re-copy, with a reason, after fixing `.agents/crave/flows/{flow}.flow` if the fault is there. When `flow.name` is `null`, the message names no flow and gives only the re-copy. For a fault in `approvals.md`, or in `feature.flow` for a legacy spec: fix or add that file, and no re-copy is needed. In flow form no spec exists, so the only recovery is to fix or add the definition or `approvals.md` |

The three state names in rows 1–3 are fixed by FR-20. Tampered comes before invalid because restoring `.flow` from version control can also clear the violations of a hand-edited copy. In a report that carries a slip (the `--spec` report, and the `--current` report when `current_spec.state` is `ok`), `tampered` and `violations` are always reported in full, whichever row sets `stop`. Until 0091 names the route-change command, `stop.message` uses the placeholder `{route-change command}`.

#### The states a route passes through

The ladders above give the order of the checks. This diagram shows the same resolution as states, to make the stopped outcomes and the single way out of each visible. Every path that does not stop ends at a producer, a review, an approver or the hand-off, and an invalid slip, including one rejected by R17, has no next step. The tamper check runs whatever the rules give, so a slip can be both invalid and tampered; the report carries both, and the diagram draws each stop on its own. `/adr:adr` does not stop on a missing, empty or stale `specs/.current-spec` (FR-10, FR-20), and the route-change command is not stopped by a tampered or invalid slip, because it is the recovery for both.

```mermaid
stateDiagram-v2
    [*] --> CurrentSpec
    CurrentSpec --> Stopped_NoSpec : current-spec missing, empty or stale
    CurrentSpec --> SlipSource : names a spec directory
    SlipSource --> DefaultFeature : no .flow, legacy spec
    SlipSource --> SpecCopy : .flow present
    DefaultFeature --> Validate
    SpecCopy --> Validate
    Validate --> Invalid : a rule R0 to R17 fails
    Validate --> Tampered : creation record check fails, case a, b or c
    Validate --> Valid : all rules pass
    Invalid --> Stopped_Report : route commands stop, status still lists it
    Tampered --> Stopped_Report
    Valid --> Walk
    Walk --> NextIsProducer : first unapproved step, artefacts absent
    Walk --> NextIsReview : artefacts present, known kind
    Walk --> NextIsApprover : artefacts present, flow specific kind
    Walk --> HandOff : every step approved
    NextIsProducer --> [*]
    NextIsReview --> [*]
    NextIsApprover --> [*]
    HandOff --> [*]
    Stopped_NoSpec --> [*]
    Stopped_Report --> [*]
```

A step is in one of the four states that `state` reports (*The route report*). Only the approver writes the marker, but the resolver reads approval from the marker alone, so a step can be `approved-no-artefacts`, as in `specs/0036-universal-transport-conformance-tests/` (`.tasks-approved`, no `tasks.md`) and `specs/0031-test_naming_conventions/` (no `.adr-list`). A later step approved while an earlier one is not is an out-of-order approval, reported as it is and not repaired.

```mermaid
stateDiagram-v2
    state "approved-no-artefacts" as NoArtefacts
    [*] --> pending
    pending --> ready : producer writes the artefacts
    ready --> pending : artefacts removed
    ready --> approved : approver runs the sub-flow, then writes the marker
    approved --> ready : marker removed
    approved --> NoArtefacts : artefacts removed
    pending --> NoArtefacts : marker present with no artefact
    NoArtefacts --> approved : artefacts restored
    NoArtefacts --> pending : marker removed
    approved --> [*]
```

Nothing in the resolver detects an artefact edited after its step was approved. The freeze on an approved `tasks.md` is a rule the commands that read it follow.

### Where the pieces live

```mermaid
flowchart LR
    subgraph COMMANDS[".claude/commands/ - every command a slip or table names must exist here"]
        direction TB
        subgraph ADRCMD["adr/"]
            ADR["adr.md<br/>changed - route instructions"]
            SUB["sub-flow commands<br/>prerequisite - 0090"]
        end
        subgraph SPECCMD["spec/"]
            CMDS["requirements, design, tasks, approve,<br/>review, implement, ralph-implement<br/>changed - route instructions"]
            REP["status, switch<br/>changed - report the route"]
            NEW["new<br/>changed - checks feature first"]
            SMF["show_me_facts.cs<br/>changed - runs the resolver"]
            DOCS["show-me.md, README.md<br/>changed - wording and docs"]
            RR["resolve_route.cs<br/>new - the route resolver"]
        end
        OTH["bugfix/, refactor/ and others<br/>unchanged"]
    end
    subgraph FLOWS[".agents/crave/flows/ - new"]
        FD["feature.flow<br/>the one shipped definition"]
        AT["approvals.md<br/>the approval table"]
    end
    subgraph SPECS["specs/"]
        CUR[".current-spec"]
        DIR["NNNN-name/<br/>.flow, markers, artefacts"]
    end
    CMDS --> RR
    REP --> RR
    NEW --> RR
    SMF --> RR
    ADR --> RR
    RR -->|reads| FLOWS
    RR -->|reads| SPECS
    RR -.->|checks names in| COMMANDS
```

Every arrow out of `resolve_route.cs` is a read. Each arrow into `resolve_route.cs` is a call: the commands run the resolver, and `show_me_facts.cs` starts it as a child process. The resolver reads the contents of `.agents/crave/flows/` and `specs/`. In `.claude/commands/` it only checks, from a directory listing, that each named command file exists, in any command family. Dependencies point one way: commands depend on the resolver, and the resolver depends on data files and the command tree's file names. The resolver never reads a command file's contents. Nothing is added under `src/` or `tests/`, and none of these files is part of the product build.

### Key Components

#### The roles, and what each is responsible for

The resolver is one file, so its roles are file-local classes and records, not public interfaces. Each role is cohesive enough to test through the report alone.

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Reads the command line | `Invocation` | Parses the argument grammar and rejects anything else as a usage error | doing | — |
| Knows the slip format | `SlipReader` | Turns slip text into a `Slip`, or reports the first malformed line | knowing, doing | `Slip`, `Step`, `Detour` |
| Knows the table format | `ApprovalTableReader` | Turns `approvals.md` into an `ApprovalTable`, or reports why it cannot | knowing, doing | `ApprovalTable` |
| Knows which commands exist | `CommandCatalogue` | Answers, from a directory listing compared by ordinal, whether `/{family}:{name}` resolves to `{commands}/{family}/{name}.md` | knowing | — |
| Decides whether a slip is valid | `SlipValidator` | Applies R1–R17 and returns every violation in rule order | deciding | `Slip`, `ApprovalTable`, `CommandCatalogue` |
| Decides which spec is current | `CurrentSpecLocator` | Classifies `.current-spec` as ok, missing, empty or stale | deciding | — |
| Knows a spec's state | `SpecStateReader` | Lists the markers and artefacts present, and the stray markers, using the intent-marker set | knowing | `Slip` |
| Decides the route record | `RouteRecordInspector` (contract here, logic in 0091) | Reports tampered or not, the tamper case, and the most recent route change | deciding | `Slip` |
| Decides the route | `RouteResolver` | Computes preconditions, `known_kinds`, gates, out-of-order approvals, `next`, `approve_steps` and `stop` | deciding | `Slip`, `SpecStateReader`, `ApprovalTable`, `RouteRecordInspector` |
| Writes the report | `ReportWriter` | Serialises one `JsonObject` as one record line on standard output | doing | — |
| Asks for the route on show-me's behalf | `RouteProbe` in `show_me_facts.cs` | Runs the resolver, derives `has_requirements_step` from the report, and fails as a tooling fault when the resolver fails | doing | resolver process |

```mermaid
classDiagram
    class Slip {
        name
        steps
        handOff
        detours
    }
    class Step {
        name
        kind
        producer
        artefacts
        marker
        markerWriter
    }
    class Detour {
        command
        attachedTo
        returnTo
    }
    class ApprovalTable {
        entries by kind
    }
    class SlipValidator
    class RouteResolver
    class SpecStateReader
    Slip "1" *-- "*" Step : holds
    Slip "1" *-- "*" Detour : holds
    SlipValidator ..> Slip : checks
    SlipValidator ..> ApprovalTable : checks entries
    SpecStateReader ..> Slip : reads markers named by
    RouteResolver ..> Slip : walks
    RouteResolver ..> SpecStateReader : uses state from
```

The diagram shows the slip's data types and the roles that work on them. It shows only the core types. It leaves out `Invocation`, `SlipReader`, `ApprovalTableReader`, `CommandCatalogue`, `CurrentSpecLocator`, `RouteRecordInspector`, `ReportWriter` and `RouteProbe`, and some collaborations among the drawn types. The roles table gives every collaborator.

#### The slip format

A flow definition, and a spec's `.flow`, is a Markdown file of this shape. This is the shipped `feature.flow`, FR-4's table as data:

```
# flow: feature

| Step | Kind | Producer | Artefacts | Marker | Marker-writer |
| --- | --- | --- | --- | --- | --- |
| requirements | requirements | /spec:requirements | requirements.md | .requirements-approved | /spec:approve requirements |
| design | design | /spec:design | .adr-list | .design-approved | /spec:approve design |
| tasks | tasks | /spec:tasks | tasks.md | .tasks-approved | /spec:approve tasks |

hand-off: /spec:implement
```

A slip with a detour adds lines after the hand-off. The `light` fixture (0092) will carry this line:

```
detour: /refactor:smells @ hand-off -> hand-off
```

The parser accepts exactly the following. Anything else makes the file malformed, which is violation R0 and names the line number.

1. **Line endings.** The parser converts CRLF to LF before it parses, in line with `* text=auto`. It ignores trailing spaces and tabs on every line. No other normalisation happens. In particular, a leading byte-order mark makes line 1 malformed. The resolver reads each file as bytes and decodes them with a decoder that keeps the mark, because `File.ReadAllText` strips it silently.
2. **Line 1** is exactly `# flow: {name}`, where `{name}` matches `[a-z][a-z0-9-]*`.
3. **Blank lines** may appear between blocks. A blank line ends the step table. A table row after that blank line and before the hand-off is R0.
4. **The step table.**
   - The header row is exactly `| Step | Kind | Producer | Artefacts | Marker | Marker-writer |`. Spacing inside cells is free, but the cell text and its case are fixed.
   - The delimiter row has six cells, and each cell matches `:?-{3,}:?`.
   - The table then has zero or more data rows. Every row starts and ends with `|` and has exactly six cells, each trimmed. A `|` inside a cell is not supported.
   - A table with no data rows is R1, not R0.
5. **Cell syntax.**
   - Step: `[a-z][a-z0-9-]*`. The name `hand-off` is reserved.
   - Kind: the same pattern, or empty. An empty kind is R6, not R0.
   - Producer and Marker-writer: a command, `/[a-z][a-z0-9-]*:[a-z][a-z0-9_-]*`, optionally followed by space-separated argument tokens, as in `/spec:approve design`.
   - Artefacts: one or more file names relative to the spec directory, separated by `, `. Each name matches `[A-Za-z0-9._-]+`, with no `/`.
   - Marker: `\.[a-z0-9-]+-approved`. The `-approved` suffix keeps every marker inside the ignored-marker definition.
   - Cell text is taken literally. Backticks are not stripped, so a backticked command is malformed.
6. **The hand-off.** Exactly one line `hand-off: {command}` follows the table. A table row after it is R11, not R0. Such a row is reported only by R11. It is not added to `steps`, so it never feeds R2, R5 or R13.
7. **Detours.** Zero or more lines `detour: {command} @ {attached-to} -> {return-point}` follow the hand-off. `{attached-to}` and `{return-point}` are each a step name or the literal `hand-off`. A detour line before the hand-off is R0. Detours are reported in file order.
8. **Nothing else.** Any other non-blank line, including prose, is R0.

Commands are compared as their full text after runs of spaces are collapsed to one. A command resolves when its first token names a directory under `{commands}` and a file `{name}.md` in it, each found by ordinal comparison against a directory listing. No file-system lookup is used, so `/spec:readme` does not resolve to `README.md` on a case-insensitive file system. So `/spec:approve design` resolves to `.claude/commands/spec/approve.md`, and `/spec:ralph-implement` resolves to `ralph-implement.md`.

#### The approval table

`.agents/crave/flows/approvals.md`, one per flow-definition directory:

```
# approvals

| Kind | Approval sub-flow |
| --- | --- |
| requirements | (empty) |
| design | {the design sub-flow commands, in order, named by ADR 0090} |
| tasks | (empty) |
```

- The table follows the slip format's line-ending rule (rule 1). Blank lines may come before the table. A blank line ends the table, and a data row after it makes the table malformed (R12 (c)).
- Line 1 is exactly `# approvals`. The header row is exactly `| Kind | Approval sub-flow |`, followed by a delimiter row and then the data rows. Any other non-blank line makes the table malformed.
- A Kind cell matches `[a-z][a-z0-9-]*`, the same pattern as a slip's Kind cell.
- A sub-flow cell is either the literal `(empty)`, or bare command names (`/{family}:{name}`, with no arguments) separated by `, `, in the order they run. The arguments each command receives are 0090's to decide.
- The `design` row names whatever commands 0090 extracts from `approve.md:34-58` and `:60-61`, with the index regeneration section from `:102`. This ADR does not name them.
- The file is not a `*.flow`, so it is never taken for a flow definition, and its contents never count toward the intent-marker set.

#### The validity rules

The resolver reports every violation, not only the first. When R0 fires, the slip has no usable steps, so the resolver evaluates only R0 and R12 (b) and (c), which check the table. It skips R1–R11 and R13–R17. Violations are ordered by rule id, then by slip order. `stop.message` quotes the first violation. Each violation is reported as `{rule, code, step, detail, message}`.

| Rule | Code | Rule (FR-3 clause) | Message template |
| --- | --- | --- | --- |
| R0 | `malformed` | The file follows *The slip format* | `{file} line {n} is not valid slip syntax: {what}.` |
| R1 | `no-steps` | At least one step | `Flow {flow} has no steps.` |
| R2 | `duplicate-step` | Step names are unique | `Step {step} appears more than once.` |
| R3 | `duplicate-marker` | Markers are unique | `Marker {marker} is named by more than one step ({steps}).` |
| R4 | `unknown-command` | Every producer and marker-writer resolves | `Step {step} names a command that does not exist, {command}.` |
| R5 | `shared-producer` | No producer is named by two steps | `{command} is the producer of more than one step ({steps}).` |
| R6 | `missing-kind` | Every step declares a kind | `Step {step} declares no artefact kind.` |
| R7 | `known-kind-artefact` | A known-kind step names its kind's artefact | `Step {step} is of kind {kind} but does not name {artefact}.` |
| R8 | `duplicate-known-kind` | At most one step per known kind | `More than one step is of kind {kind} ({steps}).` |
| R9 | `gate-not-adjacent` | A command that is the marker-writer of step N and the producer of a different step M is valid only when M is N+1 | `{command} approves step {n} but produces step {m}, which does not immediately follow it.` |
| R10 | `self-approval` | Producer equals marker-writer only for a gate approving the step before | `Step {step} is produced and approved by {command} with no gate before it.` |
| R11 | `step-after-hand-off` | No step follows the hand-off | `A step follows the hand-off at line {n}.` |
| R12 | `approval-entry` | (a) every kind has an entry, (b) the table has no duplicate kind, (c) the table parses and every sub-flow command resolves | (a) `Step {step} is of kind {kind}, which has no entry in {table}.` (b) `{table} has more than one entry for kind {kind}.` (c) `{table} is unreadable or names a command that does not exist: {what}.` |
| R13 | `last-step-not-tasks` | The last step is kind `tasks`, its artefact list is exactly `tasks.md`, and its marker is `.tasks-approved` | `The last step, {step}, is not the tasks step (kind tasks, tasks.md, .tasks-approved).` |
| R14 | `hand-off-not-implement` | The hand-off is `/spec:implement` | `The hand-off is {command}, not /spec:implement.` |
| R15 | `bad-detour` | A detour's command resolves, and its attach point and return point are steps or `hand-off` | `Detour {command} at line {n}: {which part} is unknown.` |
| R16 | `name-mismatch` | A definition's name equals its filename stem. Applies to definitions, and to `feature.flow` when a legacy spec resolves against it | `{file} declares flow {name}, which differs from its filename.` |
| R17 | `tasks-without-inputs` | A slip with neither a `requirements`-kind nor a `design`-kind step does not name `/spec:tasks` as the producer of its `tasks` step | `{command} produces the tasks step, {step}, but the slip has no requirements or design step for it to break down.` |

A violation's `step` holds the offending step when the rule names exactly one. When a rule names several steps (R3, R5, R8, R9), `step` is `null` and the message lists them.

R9 and R10 divide the gate rules between them. R9 judges a command that serves two different steps. R10 alone judges a step whose producer is also its own marker-writer. The `bugfix` slip (FR-28) passes both rules:

- `/bugfix:confirm` is the marker-writer of `diagnosis` (step 1) and the producer of `tasks` (step 2). Step 2 immediately follows step 1, so R9 holds.
- `/bugfix:confirm` is both the producer and the marker-writer of `tasks`. It is also the marker-writer of the step before, `diagnosis`, so it is a gate approving the step before, and R10 holds.

R12 (b) and (c) make every slip resolved against that table invalid, as FR-3 and FR-29 require for a duplicate entry. R12 (c) goes beyond FR-3's list: an approval table that names a missing command would fail at approval time, so the resolver reports it before then. A missing definition is violation R0 in two cases only: a legacy spec when `feature.flow` is missing, and flow form when `{name}.flow` is missing.

- The violation's `step` is `null` and its detail is `definition missing`.
- `flow.definition_present` is `false`.
- Its message is `Flow {name} has no definition at {flows-dir}/{name}.flow.`
- For a spec with its own `.flow`, a missing definition sets only `definition_present` to `false`. The spec stays valid (FR-22).
- In flow form, a name that does not match `[a-z][a-z0-9-]*` is also R0. The detail is `bad name` and the message is `{name} is not a valid flow name.`

`/spec:new` then stops before creating anything and names that fault (FR-18).

#### The resolver's command line

```
dotnet run .agents/crave/scripts/spec/resolve_route.cs -- {specs-root} {mode} [--flows-dir {dir}]
```

| Mode | Arguments | Record lines on standard output | Exit status |
| --- | --- | --- | --- |
| One spec | `--spec {dir-name}` | one `route-report:` line | `0`, or `1` if `{dir-name}` is not, by ordinal comparison, one of the spec directories |
| Current spec | `--current` | one `route-report:` line, which includes `current_spec` | `0` |
| Every spec | `--all` | one `route-current:` line, then one `route-report:` summary line per spec directory | `0` |
| One definition, no spec | `--definition {name}` | one `route-report:` line in flow form | `0`. A `{name}` that does not match `[a-z][a-z0-9-]*` is reported in the flow form, not as an exit status |
| Anything else | — | none | `1` (usage error) |

- The mode is `--definition`, not `--flow`, because AC-40 forbids any command to accept `--flow` and checks by searching the command files for that text.
- `{specs-root}` always comes first, and every command passes `specs/`. Fixture tests pass their own root. Because the first argument after the separator is always `specs/` in a command, one `allowed-tools` entry covers every mode: `Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*)`.
- The `--` is required, for the reason ADR 0072 records: without it, `dotnet run` reads later options as its own.
- `--flows-dir` replaces the default `.agents/crave/flows`, together with that directory's `approvals.md` and its intent-marker set. The command tree is always `.claude/commands`, resolved from the working directory, which must be the repository root. If `.claude/commands` does not exist, the run is a tooling fault and exits `1`.
- A directory name with spaces is passed as one quoted argument: `--spec "0021-Expose Unacceptable Message Window"`.
- The resolver removes any trailing `/` from `{specs-root}` before it joins a directory name to it, so `specs/` and `specs` give the same paths.
- A `{specs-root}` that does not exist is an empty list of spec directories. `--current` reports `current-spec-missing`, `--all` reports `specs: 0`, and `--spec` exits `1` as for any unknown name.
- Spec directories are the immediate subdirectories of `{specs-root}` whose names do not start with `.`, sorted by ordinal string order. A spec name is matched against that list by ordinal comparison, never by a file-system lookup, so the answer is the same on case-insensitive and case-sensitive file systems.
- Exit `1` covers a usage error, an unknown spec name (`--spec`) and an I/O fault, as `show_me_facts.cs` uses exit `1` for faults. No record line is written on `1`. There is no exit `2`: every outcome that is not a fault travels in the report.

#### The route report

Each field below is written in the order given, so that key order is fixed. Fields that 0091 fills are marked.

| Field | Type | Meaning |
| --- | --- | --- |
| `schema_version` | number | `1` |
| `mode` | string | `spec`, `current` or `definition` on a route report. `all` appears only on the `route-current:` line. A summary line carries no `mode` |
| `current_spec` | object | present in `current` mode and on the `route-current:` line, and absent in the other modes: `{state: "ok"\|"missing"\|"empty"\|"stale", value: string or null}`, where `value` is the trimmed content |
| `spec` | string or null | `{specs-root}/{dir-name}`, with forward slashes and no trailing slash. `null` in the no-spec form. The flow form has no `spec` key |
| `flow` | object | `{name, source: "slip"\|"default"\|"definition", definition_present: bool}`. `name` is `"feature"` for a legacy spec, the argument as given in flow form (even when it is invalid, or its definition is missing), and otherwise the name on line 1 of the spec's `.flow`, or `null` when that line is malformed (R0). `definition` is used in flow form only |
| `valid` | bool | `true` when `violations` is empty. A summary line leaves shared violations out of `violations`, so there `valid: false` can come with an empty list |
| `violations` | array | `{rule, code, step: string or null, detail, message}`, ordered as above |
| `tampered` | object | `{value: bool, case: "a"\|"b"\|"c" or null, recorded_flow: string or null}`. 0091 fills it; `recorded_flow` is the flow name in `.flow.record`. Always `{false, null, null}` for a legacy spec |
| `route_change` | object or null | The most recent change: `{date, from, to, reason}`. 0091 fills it |
| `steps` | array, in slip order | One object per step. Empty when the slip is malformed |
| `known_kinds` | object | Keys `requirements`, `design`, `tasks`, in that order. Each is `null`, or `{step, producer, marker_writer}` |
| `gates` | array | `{command, approves, produces, also_approves_produced: bool}`, where `also_approves_produced` is true when `command` is also the marker-writer of the step it produces |
| `stray_markers` | array of strings | In ordinal order |
| `out_of_order` | array | `{approved, earlier_unapproved: [step names]}`, in slip order |
| `next` | object | `{step: string or null, kind: string or null, commands: [..], unattended_driver: string or null, detours: [{command, return_to}]}` |
| `hand_off` | object | `{command: string or null, precondition}` |
| `approve_steps` | array of strings | Steps whose marker-writer is exactly `/spec:approve {step}`, in slip order |
| `stop` | object or null | `{reason, message}` |

Each `steps` entry is `{name, kind, known_kind: bool, producer, artefacts: [..], artefacts_present: bool, marker, marker_writer, approved: bool, approval_subflow: [..] or null, gate, precondition}`.

- `gate` is `null`, or `{command, approves, previous_approved: bool, also_approves_produced: bool}`, where `approves` is the name of the previous step, which `command` approves, and `also_approves_produced` has the meaning it has in `gates`.
- `precondition` is `{holds: bool, unapproved: [{step, marker_writer}], message: string or null}`.
- A step's precondition holds when the step is first, or when the previous step is approved. Its message is ``{producer} needs step {previous} approved — run {previous marker_writer}.``, with each name in backticks.
- On a slip with R0 or R1, `hand_off.command` is `null` and `hand_off.precondition` is `{holds: false, unapproved: [], message: null}`.
- Otherwise `hand_off.precondition` holds when every step is approved. Its `unapproved` list names every unapproved step in slip order. Its message is ``Implementation needs every step approved — unapproved: {step} (run {marker_writer}), ….``, listing every unapproved step in slip order, with each name in backticks. The message names no command, so `/spec:implement` and `/spec:ralph-implement` both print it unchanged.
- `approval_subflow` is `[]` when the table entry is `(empty)`, the command names in order for any other entry, and `null` when the step has no usable entry. That is the case for a kind with no entry (R12 (a)), a duplicate entry (R12 (b)), or an entry that names a missing command (R12 (c)): only steps of that kind get `null`. When `approvals.md` is missing or malformed (R12 (c)), every step gets `null`.
- An artefact is present when the file exists. `.adr-list` must also hold at least one non-blank line, matching today's "at least one ADR" check in `approve.md`.
- A step is approved when its marker file exists, whatever it contains.

The flow form, from `--definition`, carries only `schema_version`, `mode`, `flow`, `valid`, `violations` and `stop`.

The no-spec form is the report from `--current` when `current_spec.state` is `missing`, `empty` or `stale`. There is no slip to resolve, so it carries only `schema_version`, `mode`, `current_spec`, `spec` (always `null`) and `stop`. `/adr:adr` reads `current_spec.state` from this form and proceeds with no linked spec.

An `--all` summary line is kept small, because `/spec:status` reads every spec's line in one shell result.

- It always carries `spec`, `flow`, `valid`, `steps` and `next`.
- Each step is `{name, kind, state}`, so status can find the `design` step. `state` is `pending` (marker absent, artefacts not all present), `ready` (artefacts present, marker absent), `approved`, or `approved-no-artefacts` (marker present, artefacts not all present).
- Eight more fields appear only when they differ from their default, and are absent otherwise: `violations` (non-empty), `tampered` (`value` true), `route_change` (non-null), `stray_markers` (non-empty), `out_of_order` (non-empty), `stop` (non-null), and inside `next`, `unattended_driver` (non-null) and `detours` (non-empty).
- A line carries `violations` as `{rule, code, step}` entries, `stop` as `{reason}`, `tampered` as `{value, case}` without `recorded_flow`, and `route_change` as `{date, from, to, reason}` with `reason` cut to its first 60 characters and followed by `…` when longer, and with no other message text. `/spec:status` names each violation by rule, code and step, and shows a cut reason with its `…`. The full message or reason is one `/spec:switch` away. A shared violation is left out of every line and reported once, in full, in `shared_violations` on the `route-current:` line. A violation is shared when its rule is R12, or when it is raised against `feature.flow` for a legacy spec, because the recovery for each is a fix to a shared file (stop-ladder row 5). `shared_violations` lists each distinct shared violation of any spec once. Every other violation stays on its spec's line, including a fault copied into a spec's own `.flow`, whose recovery is a re-copy. A line with `valid: false` and no listed violation therefore has only shared ones.
- A summary line carries neither `schema_version` nor `mode`. The `route-current:` line carries both, and its `schema_version` applies to every line after it.
- 0092's all-specs check asserts that no summary line exceeds 650 characters (a three-step line is about 480, and a route change adds about 140), and asserts that the whole `--all` output for this repository's own `specs/` is under 24,000 characters, which is 80% of the roughly 30,000 characters the shell tool shows. It runs both assertions again over the repository's own `specs/` with `--flows-dir` pointing at a fixture directory whose `feature.flow` and `approvals.md` are invalid, because that is when every line would otherwise grow.
- Headroom is thin: an estimate for the 47 specs today is about 21,000 characters. When the budget test fails, the remedy is a later decision, such as paging or retiring finished specs. Until then `route unavailable` keeps `/spec:status` usable.
- `/spec:status` matches lines to spec directories by `spec`, and applies the `--all` rule in *How each command consults the resolver*.

The `route-current:` line carries `{schema_version, mode: "all", current_spec, specs: count, shared_violations: [..]}`, where each shared violation is a full `violations` record, listed once whatever number of specs it affects.

The intent-marker set is the union of the markers named by every `*.flow` in the flow-definition directory that passes R0, whatever its other violations. A definition that fails R0 adds nothing to the set. Any `.*-approved` file that is neither on the spec's slip nor in that set is ignored, and the resolver never reports it.

#### The report is deterministic

- The resolver builds the report as a `JsonObject` with keys inserted in the order of the table above, and writes it with `ToJsonString`. Indentation is off and the encoder is `JavaScriptEncoder.UnsafeRelaxedJsonEscaping`, as for `show_me_facts.cs`'s stderr records. ADR 0072 records why reflection-based serialisation is not used.
- Every list has a defined order: slip order, file order, or ordinal string order.
- The report holds no clock reading, absolute path, environment value or machine name. Paths are built from the arguments given, with `/`.
- Each record line ends in `\n`, never `Environment.NewLine`.
- The resolver compiles with no warnings, so the whole of its standard output is byte-identical on unchanged inputs, as NFR-1 requires. 0092's resolver pre-check, the first run of its script, requires standard output to hold only record lines. A warning appears only on a recompile, so the pre-check catches one only when that run compiles the script. Consumers still read only the record lines, so a warning from a future SDK does not break a command.

#### `show_me_facts.cs` and the route probe

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| Argument grammar | Today's grammar, plus an optional `--flows-dir {path}` in any position after the target. It is a test-only input, like `--pinned` | — | A missing path after the flag is a usage error, exit `1` |
| `RouteProbe` | The target directory, with any trailing `/` removed, split into parent (specs root) and leaf (directory name), and the optional flows directory. A leaf whose case differs from the directory's name makes the resolver exit `1`, which is a tooling fault | `has_requirements_step` (bool or null) and the flow name | Exit status not `0`, no `route-report:` line, or a line that does not parse: the script exits `ToolingFaultExitCode` and writes no ledger |
| Ledger field `route` | — | `{flow: string or null, has_requirements_step: bool or null}`. `flow` is always the report's `flow.name` | `has_requirements_step` is `null`, with a `null_reasons.route` entry, when the slip fails R0. `flow` is not affected |

- `RouteProbe` derives `has_requirements_step` from the report. It is `null` when any violation has rule R0, because the slip could not be read. Otherwise it is `true` when `known_kinds.requirements` is not `null`, and `false` when it is `null`. Violations other than R0 do not change the value, because show-me reports on a spec and does not stop on its route.
- `RouteProbe` runs after the completeness gate and before any ref resolution. The gate's exit-`2` path is therefore unchanged, and a resolver fault happens before any `git` or `gh` call.
- When `has_requirements_step` is `false`, the script does not read `requirements.md`, as FR-10 requires.
  - It keeps today's shape for an absent file, `requirements: {present: false, bytes: null, windows: null}` (`show_me_facts.cs:290-295`). The conditions in `show-me.md` that test `requirements.present` still hold, and F5 stays `Medium`.
  - It writes `declared_ids`, `declared_total` and `declarations` as `null`, so `declared_total` is never `0` for such a spec.
  - The null reasons for `requirements`, `declared_ids`, `declared_total` and `declarations` become `not on this spec's route`, in place of today's `not present` (`show_me_facts.cs:296-302`).
  - Row 8 and Inputs-used row 1 choose FR-23's route wording when `route.has_requirements_step` is `false`, and today's missing-file wording otherwise.
- When `has_requirements_step` is `true`, `null`, or a legacy spec's `true`, the ledger is exactly as today, apart from the additive `route` field.
- `schema_version` stays `1`, because the field is additive and the existing test asserts `1`.
- `/spec:show-me` already maps any status other than `0` or `2` to its tooling-fault message (`show-me.md:96`), so a failed resolver needs no new branch in the command.

#### How each command consults the resolver

The route instructions are carried by the seven route-following `/spec:*` commands (`requirements`, `design`, `tasks`, `approve`, `review`, `implement` and `ralph-implement`) and `/adr:adr`. They are identical in all eight. A test in 0092 (the fixtures and test-scripts ADR) compares each command's route instructions, the closing instructions of the five commands that carry them, and every message template copy, with the canonical texts in `README.md`. It checks nothing else in a command.

`/adr:adr` has one sentence of its own, placed before the route instructions. It overrides their last sentence: when `stop.reason` is `current-spec-missing`, `current-spec-empty` or `current-spec-stale`, the command proceeds with no linked spec instead of stopping, and with no linked spec it skips the closing instructions.

`/spec:status`, `/spec:switch` and `/spec:new` run their own modes (`--all`, `--spec` and `--definition`, and for `/spec:new` also `--spec` after its writes) and do not carry the route instructions. Each has a failure branch of its own, and creates or modifies no file on a fault. None falls back to reading markers.

- `/spec:switch` and `/spec:new` use the route instructions' tooling-fault test and message.
- `/spec:status` reads many record lines, so it applies the `--all` rule below.

The canonical text of the route instructions lives in `.claude/commands/spec/README.md`:

> Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.

`{state}` is one of `exited {code}`, `no route-report line` or `route-report line does not parse`.

The `--all` rule, which only `/spec:status` applies:

- It is a tooling fault when the exit status is not `0`, or no line beginning `route-current: ` parses. `/spec:status` prints the route instructions' message, with `{state}` as `exited {code}`, `no route-current line` or `route-current line does not parse`.
- Otherwise it parses each `route-report:` line on its own. `specs: 0` with no `route-report:` line is a valid run.
- A spec directory with no parsed line is listed as `route unavailable`. When fewer lines parsed than `specs` says, status adds that the output may have been cut short.

The closing instructions are the last step of the four writing `/spec:*` commands (`requirements`, `design`, `tasks` and `approve`) and of `/adr:adr`. No other command carries them: `/spec:implement`, `/spec:ralph-implement`, `/spec:review` write, but what they print next does not depend on that write. The route-change command and `/spec:new` change the route or add a spec, so each runs its own post-check report and prints the next-step line from it (0091). Their canonical text also lives in `README.md`:

> After your last write, run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current` again, and apply the same test for a tooling fault as above. If it passes, print the next-step line, built from `next` in this second report. If it fails, print the tooling-fault message in place of the next-step line. Undo no write.

The work is already done by then, so a fault on the second run cannot stop it. `/adr:adr` with no linked spec writes nothing to a spec, so its own sentence skips them. The `stop` field is not read again, because the command has just written. 0092 compares both texts.

Message templates serve the commands that carry the route instructions, and `/spec:new`, `/spec:status` and `/spec:switch`. Each is filled from report fields. The canonical text of every template lives in `README.md`, a command that prints one carries an identical copy, and 0092 compares each copy. `{command}` is the command printing it.

| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Not on the route | the producing commands | ``{command} is not on flow `{flow}`'s route.`` followed by the next-step line |
| Another producer | the producing commands | ``Step `{step}` on flow `{flow}` is produced by `{producer}`, not {command}. Run `{producer}`.`` |
| Step not on the slip | `/spec:approve` | ``Step `{arg}` is not on flow `{flow}`'s route. Approvable steps: {approve_steps joined with ", ", or "none"}.`` For a missing argument the text is ``/spec:approve needs a step. Approvable steps on flow `{flow}`: {approve_steps joined with ", ", or "none"}.`` |
| Another marker-writer | `/spec:approve` | ``Step `{step}` on flow `{flow}` is approved by `{marker_writer}`, not /spec:approve. Run `{marker_writer}`.`` |
| Phase not on the route | `/spec:review` | ``Phase `{phase}` has no step on flow `{flow}`'s route.`` followed by the next-step line |
| Step with no review criteria | `/spec:review`, with no phase | ``Next step `{next.step}` on flow `{flow}` has no review criteria. Run its marker-writer, `{marker_writer}`.`` |
| No requirements step | `/spec:review`, as a note before the review | ``Flow `{flow}` has no requirements step, so no FR criteria apply.`` |
| No design step | `/adr:adr`, with a linked spec | ``Flow `{flow}` has no design step, so `/adr:adr` has no `.adr-list` to update for this spec.`` followed by the next-step line. The command writes nothing |
| Ambiguous spec id | `/spec:switch` | ``Ambiguous spec id '{arg}' — matches: {list of matching directory names}. Re-run with the full directory name.`` Identical to `show-me.md:45-46` |
| No spec matches | `/spec:switch` | ``No spec matches '{arg}'. Run /spec:status to list specs.`` Identical to `show-me.md:48` |
| Artefacts missing | `/spec:approve` | ``Step `{step}` cannot be approved: its artefacts ({steps[step].artefacts joined with ", "}) are not all present. Run `{producer}` first.`` |
| Flow not usable | `/spec:new` | ``Cannot start a spec: flow `feature` is not usable. {violations[0].message} Fix `.agents/crave/flows/feature.flow` or `.agents/crave/flows/approvals.md` first.`` |

`show-me.md` is the source of the two spec-matching messages and keeps its own copy, which this ADR does not change. 0092 compares the `switch.md` copy with the canonical text and does not compare `show-me.md`. The precondition, hand-off and stop messages are defined with their fields, in *The route report* and *The stop ladder*. The wording of `/spec:show-me`'s row-8 line and measured-value cell belongs to `show-me.md`, within FR-23's constraints. Only its Inputs-used row 1 string is fixed here.

| Command | Mode | Fields it uses | What it does with them |
| --- | --- | --- | --- |
| `/spec:requirements` | `--current` | `stop`; `known_kinds.requirements`; that step's `precondition`; `next` | Stops on `stop`. Not on route if the kind is null. Another-producer message if the producer differs. Prints `next` from the second report (closing instructions). It no longer creates a spec directory |
| `/spec:design` | `--current` | as above, with `design`; `known_kinds.requirements` | Reads `requirements.md` and claims FR ids only if a `requirements` step exists. Otherwise the parent is `.issue-number`, else `README.md` (FR-10) |
| `/spec:tasks` | `--current` | as above, with `tasks`; `known_kinds.requirements`, `known_kinds.design` | Checks FR coverage only with a `requirements` step. Reads ADRs only with a `design` step. A slip with neither has a `tasks` producer other than `/spec:tasks` (R17), so it never reaches this command |
| `/spec:approve {step}` | `--current` | `steps[name]`, `approve_steps`, `artefacts_present`, `approval_subflow`, `next` | Prints the step-not-on-the-slip template when the argument is missing or unknown. Prints the another-marker-writer template when `marker_writer` is not `/spec:approve {step}`. Prints the artefacts-missing template when `artefacts_present` is false. Otherwise runs the sub-flow and writes the marker as 0090 decides. Prints `next` from the second report |
| `/spec:review [phase]` | `--current` | `next.step`, `next.kind`, `known_kinds`, `steps` | With no phase: reviews `next.kind` if it is known, `code` if `next.step` is null, otherwise names the step and its marker-writer. An explicit phase needs a `known_kinds` entry, and `code` is always accepted. Prints the no-requirements-step note and leaves out FR criteria with no `requirements` step. Prints the phase-not-on-the-route or no-review-criteria template where they apply. The closing Spec Status block lists `steps` |
| `/spec:implement` | `--current` | `hand_off.precondition`, `known_kinds.design` | Stops with the precondition message. Runs the ADR-`Accepted` check and the ADR reads only with a `design` step |
| `/spec:ralph-implement` | `--current` | `hand_off.precondition`, `known_kinds.requirements`, `known_kinds.design` | Stops with the precondition message. Passes `requirements.md` and the ADR paths to sub-agents only for kinds on the slip |
| `/adr:adr` | `--current` | `current_spec.state`, `stop`, `known_kinds.design`, `known_kinds.requirements`, `next` | A missing, empty or stale state means no linked spec, and it proceeds. Otherwise it stops on `stop`, and stops with the no-design-step template when there is no design step, leaving `.adr-list` untouched. With a linked spec, prints `next` from the second report |
| `/spec:status` | `--all` | every summary field, and `current_spec` | Applies the `--all` rule and reports each spec from its summary line, as set out under the table. Never stops on `stop`. It still reads ADR statuses from `docs/adr/` itself for a `design` step |
| `/spec:switch {id}` | `--spec {dir}`, run before `.current-spec` is written | as status, for one spec | Chooses `{dir}`, runs `--spec`, then writes `.current-spec` only after a successful run, as set out under the table. Then shows the same per-spec report and next step |
| `/spec:new {name}` | `--definition feature`, and `--spec {dir}` after its writes | `valid`, `violations`, `flow.definition_present`, then `flow`, `tampered` and `next` | Prints the flow-not-usable template and creates nothing when `valid` is false or the definition is missing. On a resolver fault it prints the tooling-fault message and creates nothing. What it then copies and records is 0091's |
| Route-change command (0091) | `--current`, `--definition {target}`, and `--current` again after its writes | `current_spec`, `spec`, `stop`, `valid`, `violations`, `tampered`, `flow`, `route_change`, `stray_markers`, `next` | Its checks and writes are 0091's. It passes `--flows-dir` through for tests |
| `/spec:show-me` | through `show_me_facts.cs` | `route.has_requirements_step` in the ledger | Row 8 checks the route first and writes a route line within FR-23's constraints. Inputs-used row 1 reads `not available: not on this spec's route` |

**`/spec:status`**, per spec:

- Reports flow and source, steps, stray and out-of-order markers, and invalid or tampered state. It names each violation by rule, code and step.
- Reports missing definitions, the route change with its reason, and `next` as the next-step line.
- Lists any spec with no parsed line as `route unavailable`. Prints each shared violation once, from the `route-current:` line.
- On a tooling fault it prints the message and nothing else.

**`/spec:switch`**, in order:

1. Choose `{dir}` from the listing it already shows, with the ordered match of `show-me.md:36-48`: exact directory name, then exact four-digit id, then case-insensitive substring. The first rule that yields exactly one directory wins.
2. If a rule yields more than one, print the ambiguous-spec-id template and write nothing. If no rule yields any, print the no-spec-matches template and write nothing.
3. Run `--spec` on the exact name. Write `.current-spec` only when the resolver exits `0` and its report parses, whatever the report says about validity. A fault leaves `.current-spec` as it was.
4. Show the same per-spec report and next step.

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `.agents/crave/flows/` | `feature.flow` | **new** — FR-4's slip as data |
| `.agents/crave/flows/` | `approvals.md` | **new** — three entries. The `design` row names 0090's commands |
| `.claude/commands/spec/` | `resolve_route.cs` | **new** — the resolver, committed at mode `100644` with no shebang, as `show_me_facts.cs` is |
| `.claude/commands/spec/` | `show_me_facts.cs` | `--flows-dir`, `RouteProbe`, and the ledger's `route` field |
| `.claude/commands/spec/` | `show-me.md` | Row 8's route branch, and Inputs-used row 1, within FR-23's constraints |
| `.claude/commands/spec/` | `requirements.md`, `design.md`, `tasks.md`, `approve.md`, `review.md`, `implement.md`, `ralph-implement.md` | The route instructions, the closing instructions on `requirements`, `design`, `tasks` and `approve`, the field-driven branches, and the `allowed-tools` entry where needed. The literal markers are removed |
| `.claude/commands/spec/` | `status.md`, `switch.md` | `--all` and `--spec` reporting, each with a resolver-failure branch. `switch.md` runs `--spec` before it writes `.current-spec` |
| `.claude/commands/spec/` | `new.md` | The `--definition feature` check and its flow-not-usable template copy. 0091 makes its other changes |
| `.claude/commands/spec/` | `README.md` | The resolver's invocation and the canonical route instructions, closing instructions and message templates, in *Supporting scripts*. The route-model section, the Workflow label, the slip-based preconditions and `.flow` in the File Structure block (FR-26) |
| `.claude/commands/adr/` | `adr.md` | The route instructions and the closing instructions, with its `.current-spec` exemption |

These are deliberately **unchanged**:

- `.claude/settings.json`. The resolver gets no allow-list entry there.
- `show_me_facts_tests.cs` assertions, and the existing show-me fixtures.
- `gear.md`, `write_release_notes.md`, every `/bugfix:*` command, and `generate_adr_index.awk`.
- Every file in an existing spec directory.

`implement.md` and `ralph-implement.md` already allow `Bash(dotnet:*)`, and `adr.md` allows `Bash`, so those three files need no new `allowed-tools` entry.

### Technology Choices

#### Why Markdown tables, strictly parsed

- **A reviewer already reads this form.** FR-4's own table is the step table. A diff of a slip shows which cell of which step changed.
- **The parse is short and needs no library.** A line-oriented grammar with fixed headers is a few dozen lines of C# over `string.Split` and `Regex`, all in the base class library (NFR-2).
- **The parse is strict because a slip is a contract.** A lenient parser has to guess what a near-miss line meant. A strict one names the line, and route-following commands stop with that message (FR-7). Prose belongs in the README, not in a definition.
- **Definitions keep the `.flow` suffix.** A spec's slip must be `.flow` (requirements § Definitions), and a byte copy is easiest to see when the suffixes match. On GitHub a `.flow` file shows as plain text. A pipe table is still legible as plain text.

#### Why the approval table is its own file

FR-29 requires one table per flow-definition directory, keyed by kind and shared by every flow in that directory. An entry inside each `.flow` would repeat the `design` entry in every flow that has a design step, and the "at most one entry per kind" rule would then span files. A separate `approvals.md` holds each entry once. It renders on GitHub, and its suffix keeps it out of flow enumeration and the intent-marker set.

#### Why the resolver is a C# file-based app

ADR 0072 made this choice for `show_me_facts.cs`, and its reasons carry over. Every contributor has the .NET 10 SDK, and this checkout reports `dotnet --version` 10.0.401 with no `global.json`. `System.Text.Json` escapes correctly without help, and `dotnet run {file}.cs` needs no project or build step. The resolver also inherits the cost ADR 0072 measured on this repository: about 7.8 s on a first run, 1.3 s after an edit, and 0.2 s warm. A sibling of `show_me_facts.cs` also lets 0092's test script follow `show_me_facts_tests.cs` exactly.

#### Why the report travels on standard output behind a prefix

ADR 0072 put its payload in a file because the toolchain writes compiler warnings to standard output on a recompile. The resolver cannot write a file, because NFR-3 forbids it. The record-line prefix solves the same problem: a single-report consumer takes the last line that begins `route-report: `, `/spec:status` parses every such line, and no compiler warning begins that way. Standard output, and not standard error, carries the record because the report is the program's result, and standard error stays free for unhandled exceptions. The record is one line, so the agent's shell tool and `RouteProbe` both read it whole.

#### Why one complete report, not query arguments

FR-6's questions are cheap to answer together. Each one is a walk over at most a handful of steps and a few `File.Exists` calls. One report per spec means one grammar, one schema and one set of tests, and every command sees the same answers. With query arguments, the grammar would grow with each question, and two commands could ask overlapping questions and get answers computed by different code paths. FR-6's "queries are by step, not by command" becomes a lookup into `steps[name]`.

#### Why an all-specs mode

`/spec:status` reports every spec. One process per spec would pay the warm start of about 0.2 s for each of nearly 50 directories, and a cold or post-edit start much more. That would put NFR-4's 10 seconds at risk. `--all` pays one start and then reads directories. Its summary lines leave out each spec's preconditions, sub-flows and gates, which status does not print, and omit fields that hold their defaults, so the output stays within a stated budget (*The route report*).

#### Why `show_me_facts.cs` runs `resolve_route.cs` rather than sharing its code

Copying the parser and resolver into `show_me_facts.cs` would create two implementations of FR-3 and FR-11, which would drift apart. A file-based app is a single file run by path. Sharing source between two of them would need a project file or a build step, and ADR 0072's convention is to have neither. A child process keeps one implementation. `show_me_facts_tests.cs` already starts `dotnet run` from inside a file-based app, so the nesting is proven on this repository.

#### Why the permission lives in each command's `allowed-tools`

The requirements exclude `.claude/settings.json` entries and accept a permission prompt on first use. A command file's `allowed-tools` grants a tool only while that command runs, so the entry `Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*)` lets the consuming commands run the resolver without a prompt. That changes no project-wide setting. The entry names the script and the `specs/` prefix for the same reasons ADR 0072's entry does, so it grants no general `dotnet run`. `show_me_facts.cs`'s child process needs no entry.

### Implementation Approach

Numbered in commit order. Structural steps add files that nothing yet reads. Each behavioural step on the resolver is test-first, with 0092's test row before the code that satisfies it.

1. **Prerequisite, 0090.** 0090's `design` sub-flow commands exist under `.claude/commands/adr/`, so that `approvals.md` can name them without violating R12 (c).
2. **Structural.** Add `.agents/crave/flows/feature.flow` and `.agents/crave/flows/approvals.md`. No command reads them yet.
3. **Structural.** Add `resolve_route.cs` with the argument grammar, usage errors (exit `1`), `ReportWriter`, and an empty `--definition` report. Model the exit constants on `show_me_facts.cs:10-12`.
4. **Behavioural.** Add `SlipReader`, `ApprovalTableReader`, `CommandCatalogue` and `SlipValidator`, giving `--definition` mode its R0–R17 output. Each rule gets a 0092 fixture first.
5. **Behavioural.** Add `--spec` mode: `SpecStateReader` and `RouteResolver`, covering steps, `known_kinds`, gates, preconditions and their messages, the stray and out-of-order lists, `next` from the ladder, detours, sub-flows and `approve_steps`. Run it against every legacy spec under `specs/`. `0036-universal-transport-conformance-tests`, `0031-test_naming_conventions` and `0028-box-provisioning-rdd-role-interfaces` (with its `.code-approved`) must each give the hand-off.
6. **Behavioural.** Add `--current` and `--all` modes, `CurrentSpecLocator`, and the stop ladder. Use the missing/empty/stale wording that `show-me.md:51-56` already uses.
7. **Behavioural, 0091.** `RouteRecordInspector` fills `tampered` and `route_change`. Until 0091 lands, they report `{false, null, null}` and `null`. No starter writes `.flow` before then.
8. **Behavioural.** In `show_me_facts.cs`, add `--flows-dir` to the option loop (`show_me_facts.cs:45-70`), call `RouteProbe` after the gate (after `:72-100`), and branch the `requirements.md` block (`show_me_facts.cs:272-304`) on `has_requirements_step`. In `show-me.md`, add the route branch to row 8 at `:447` and `:559-560`, and the Inputs-used row at `:689-691`. Then run `dotnet run .agents/crave/scripts/spec/show_me_facts_tests.cs` and confirm it passes with no assertion edited.
9. **Behavioural, one commit per command, after one documentation commit.** That first commit writes the canonical route instructions, closing instructions and message templates in `.claude/commands/spec/README.md` (0092 step 9), so that no copy lands before its canonical block. Do the reporters first, because they write the least. Each commit adds the command's resolver call (the route instructions, plus the closing instructions on a writing command, or its own mode) and the `allowed-tools` entry where needed, and replaces the cited text. Cited ranges name only lines that depend on the route, and advice that does not depend on it stays (FR-11 lists it):
   1. `status.md:16-21`, `:45`, `:47-51`, `:53-54`, `:60` and `:71`, with `--all`. The gear block at `:56-58` stays (FR-15). Then `switch.md:15-18`, with `--spec` run before the `.current-spec` write. The match rule replaces the existence check at `:15` and the `[ID]-$ARGUMENTS` construction at `:16`. `show-me.md` and `switch.md` each carry the rule as prose, because it is not route data.
   2. `review.md:30` (auto-detect), `:57`, `:68`, `:78`, `:182-185`, `:294` and `:316` (FR criteria by kind), `:462` (the `/spec:approve {phase}` reminder, not the advice to work the findings) and `:469-471` (the Spec Status lines for requirements, design and tasks).
   3. `requirements.md:29-33` and the `Bash(mkdir:*)` grant at `:2` (no longer creates a directory) and `:207-208`.
   4. `design.md:31-37`, `:97`, `:108`, `:164-166` and `:424`.
   5. `tasks.md:24-31`, `:46-47` (the sub-agent's inputs, chosen by kind: `requirements.md` only with a `requirements` step, ADR paths only with a `design` step), `:172-173` and `:205-206`.
   6. `approve.md:15-28`, `:64`, `:81-87` and `:95-100`. The kind-specific `design` text at `:34-58` and the report at `:60-61` move out in 0090's extraction. The "Regenerate the ADR index" section from `:102` moves with them.
      - Three lines stay in `approve.md` and become generic steps: the presence check at `:32`, the artefact read at `:33` (today it reads `.adr-list`), and the marker write at `:59`.
      - The route-independent advice at `:62-63` (naming the `design`-kind step's producer, not `/spec:design` by name), `:66-78` and `:88-93` stays. The first-ADR reminder at `:28` and the report and commit reminder at `:60-61` do not.
   7. `implement.md:65-70` and `:113-118`, then `ralph-implement.md:152-155` and `:222`.
   8. `adr.md:40-50` and `:345`.
   9. `new.md`: add the `--definition feature` check before step 1 (`new.md:15`) with its flow-not-usable template copy, and the resolver's `allowed-tools` entry at `new.md:2`. This commit lands before 0091's changes to the same file, which add the copy, the creation record and the numbering rule.
10. **Verification.** `grep -l -e '.requirements-approved' -e '.design-approved' .claude/commands/spec/*.md .claude/commands/adr/adr.md` matches only `README.md` (AC-9). 0092's test script compares the route instructions in each of the seven route-following `/spec:*` commands (`requirements`, `design`, `tasks`, `approve`, `review`, `implement` and `ralph-implement`) and `/adr:adr`, the closing instructions in the five writing commands, and every message template copy in each command that prints one (including `/spec:status`, `/spec:switch` and `/spec:new`), with the README's canonical text.
11. **Documentation.** In `.claude/commands/spec/README.md`, one commit:
    1. Extend *Supporting scripts* with the resolver's invocation and its modes, next to `show_me_facts.cs` (`README.md:704-747`).
    2. Add a section on the route model: flows, flow definitions and `.flow`, `feature` as the default, the legacy rule, intent, stray and ignored markers, known and flow-specific kinds, gates, and the approval table, including how a flow adds an entry.
    3. Label the Workflow diagram (`README.md:15`) as the `feature` flow.
    4. Restate the marker lists at `README.md:403-405` and `:609-612` as slip-based preconditions. Drop the ADR-status line at `:612`, because `/spec:ralph-implement` does not check ADR status.
    5. Add `.flow` to the File Structure block (`README.md:809`). 0091 adds the creation record beside it.

## Consequences

### Positive

- A new flow takes one `.flow` file and, for a new kind, one row in `approvals.md`. No command file changes (FR-25, FR-28).
- Every routing answer is computed once, by code that 0092 tests, and every command prints the same next step for the same spec (FR-7, FR-11).
- Legacy specs need nothing. They resolve to `feature` and behave as today (FR-5, NFR-6).
- `/spec:status` and `/spec:switch` show route faults, stray markers and out-of-order approvals that today go unseen (FR-15, FR-21).
- A stale `.current-spec` is now named, and no longer causes `/spec:requirements` to create a stray spec (FR-20).
- `show_me_facts.cs` gains the route without a second implementation of it (FR-23).

### Negative

- Every route-following command now starts a .NET process. That costs about 0.2 s warm, and seconds on the first run after a fresh clone or an edit to the script. The five commands that write start a second one, after the write, and `/spec:route` and `/spec:new` also run a post-check (0091).
- The resolver becomes a single point of failure. If it is broken, every route-following command halts before its work with a tooling-fault message until the script is fixed. A writing command that fails on its second run has already done its work, and prints the message in place of its closing guidance.
- `/spec:status`, `/spec:switch` and `/spec:new` also stop on a resolver fault, and none falls back to reading markers. `/spec:switch` writes `.current-spec` only after the resolver succeeds, so a fault leaves the current spec as it was.
- `/spec:show-me` gains a new way to fail. A broken resolver now stops it as a tooling fault, where today it would have run.
- Message wording for preconditions, violations and stops lives in C#. Changing a sentence needs a code change and a test update.
- The route instructions are repeated in eight command files, the closing instructions in five, and each message template wherever it is printed. Only 0092's comparison test keeps the copies identical.
- The grammar is strict. A helpful comment line in a definition makes it malformed, and every spec on that flow stops until it is removed.
- `.flow` files show as plain text, not as rendered tables, on GitHub.
- Legacy specs follow whatever `feature.flow` says now. An edit to `feature.flow` changes the route of every legacy spec at once, guarded only by 0092's all-specs check.

### Risks and Mitigations

- **Risk: a compiler warning, or another line, is taken for the report.** Mitigation: the script compiles with no warnings, and 0092's pre-check, the first run of its script, fails if that run compiles the script and shows one. Consumers read only lines with the `route-report: ` or `route-current: ` prefix, as ADR 0072's stderr records do.
- **Risk: `--all` output grows past what the agent's shell tool shows in one result as `specs/` grows.** Mitigation: summary lines omit default-valued fields, abbreviate steps and report shared violations once, which keeps 47 specs under 24,000 characters, with no line over 650. 0092 asserts a per-line limit and the total, for healthy and all-invalid inputs, so growth fails a test before output is cut. A spec whose line is missing or does not parse is listed by `/spec:status` as `route unavailable`.
- **Risk: an agent ignores the report and decides from its own reading of the files.** Mitigation: the FR-7 grep check removes the marker names that such reasoning would start from (`AC-9`). Each command branches on named fields.
- **Risk: CRLF checkouts on Windows make slips malformed.** Mitigation: the parser converts CRLF to LF before parsing, and `.gitattributes:2` already normalises text.
- **Risk: a nested `dotnet run` from `show_me_facts.cs` inherits an environment that breaks it.** Mitigation: `show_me_facts_tests.cs` already starts `dotnet run` from a file-based app. `RouteProbe` builds its arguments with `ArgumentList`, so spaces in names are safe.
- **Risk: R12 (c) makes every slip invalid if 0090's commands are renamed without updating `approvals.md`.** Mitigation: the stop message names the table and the missing command, so the fix is obvious. 0092's tests run against the shipped table.

## Alternatives Considered

### Alternative 1: YAML or JSON slips

YAML needs a parser, and the base class library has none, so it would mean a package or a hand-written parser for an indentation-sensitive grammar (NFR-2). JSON can be parsed with `System.Text.Json`. However, a JSON slip is harder to review than FR-4's table, gives a noisier diff, and cannot hold the explanatory heading a person sees first. It would also be the only JSON file a person edits by hand in the spec family. Markdown tables keep the format the requirements already use.

### Alternative 2: A shell-script resolver

Shell would need a PowerShell twin for Windows contributors, as ADR 0072 found. It would build JSON by hand-escaping strings, which is the defect class ADR 0072 removed. It would also have to be tested through text comparison. `awk` runs `generate_adr_index.awk`, but it has no JSON writer and no simple way to model a slip.

### Alternative 3: A lookup table per command, keyed on flow name

This extends today's arrangement, which the Problem Statement rejects. Every new flow edits every command, the tables drift, and no test reaches them. It also cannot express a gate or a flow-specific kind without a further special case in each command.

### Alternative 4: `show_me_facts.cs` duplicates or shares the resolver's logic

Duplication creates two implementations of FR-3 and FR-11 that drift apart without warning. Sharing source needs a project or a build step, which ADR 0072's single-file, no-build convention rejects. A child process costs one warm start, and that cost is small beside the `git` and `gh` calls the script already makes.

### Alternative 5: Plain-text resolver output

`key: value` lines cannot represent nested lists, such as steps with their unapproved predecessors or detours with return points, without an ad hoc grammar and its own escaping rules. Agents read JSON fields reliably. `System.Text.Json` writes JSON correctly, and `JsonDocument` lets 0092's tests assert on decoded values.

### Alternative 6: One invocation per question

A grammar such as `--precondition design` or `--next` multiplies modes and tests, and lets two commands ask overlapping questions answered by different code paths. One complete report answers every question at once, with the same cost and one schema.

### Alternative 7: The resolver writes its report to a file

This is ADR 0072's ledger pattern. NFR-3 forbids the resolver to create a file. A report file would also have to be gitignored, cleaned up, and protected against concurrent commands.

### Alternative 8: Commands read `.flow` themselves

Each command would parse the slip in prose, which brings back the defect class that this ADR and ADR 0072 remove, now multiplied by ten commands. No test could reach the parse.

## References

- Parent requirement: [specs/0040-routing-slips/requirements.md](../../specs/0040-routing-slips/requirements.md)
- Issue: [#4661](https://github.com/BrighterCommand/Brighter/issues/4661)
- Siblings, as the *Where this ADR sits* table words them:
  - 0090: how a command runs a sub-flow (approval is the first trigger), the provenance line, the gate run contract, the `/adr:*` commands that carry the `design` sub-flow, and the README's notes on running a sub-flow and on the provenance line.
  - 0091: how a slip is installed and frozen at creation (`/spec:new`'s copy and record, numbering, the starter contract), how tampering is detected, how a route is changed, and the README's notes on the route-change command and the starter checklist.
  - 0092: the resolver's and show-me's fixture tests, the text-comparison script, the fixture flow-definition directories, and the README's notes on running the tests and on a `/bugfix:*` migration.
- [ADR 0072 — The Measurement Seam and Output of `/spec:show-me`](0072-show-me-command-resolution-and-output.md): file-based app, exit codes, the `--` separator, standard output pollution, the allow-list entry form, and the test-script pattern this ADR follows
- [ADR 0073 — The Advisory Risk Model for /spec:show-me](0073-show-me-advisory-risk-model.md): F5 and show-me's risk-table row 8, which FR-23's route branch sits beside and does not change
- [ADR 0071 — Shiftable Review Gear for the TDD Approval Gate](0071-tdd-review-gear.md): per-spec state with a reason. It is the analogue of the route-change command, but its state is untracked, while routing state is tracked (NFR-5)
- [ADR 0078 — Machine-Readable Forms in the `/spec` Family](0078-spec-family-machine-readable-forms.md): precedent for spec-family files written in forms a tool reads
- [ADR 0065 — Add frontmatter to ADRs](0065-add-frontmatter-to-adrs.md): `write_adr_metadata` and index regeneration, which the `design` sub-flow (0090) carries
- `.agent_instructions/documentation.md`, `.agent_instructions/design_principles.md`
