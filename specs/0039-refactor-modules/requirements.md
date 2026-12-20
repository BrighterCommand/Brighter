# Requirements

> **Note**: This document captures user requirements and needs. Technical design decisions and implementation details should be documented in an Architecture Decision Record (ADR) in `docs/adr/`.

**Linked Issue**: #4659

## Problem Statement

As a Brighter maintainer, and as an agent working in the Brighter repository, I want a repeatable,
gated workflow that improves Brighter's modularity **one refactoring at a time**. I want to find
candidate refactorings from evidence, check each one against the codebase before committing to it,
approve or reject it at an explicit gate, and measure its effect before and after. I want this so
that we can move module boundaries without breaking existing consumers, and without each
refactoring being a one-off exercise argued from memory.

Issue #4659 measured the current shape. Its numbers come from `ProjectReference` elements and a
regex over type declarations:

- `Paramore.Brighter` is a hub: Ce 0, Ca 76, 93% of top-level types public (450 public / 33
  internal), 47.8k LOC.
- Types are public by necessity. `src/Paramore.Brighter/AmbientScopeSuppression.cs` says it is
  *"not intended for direct application use"*. It is public only because ServiceActivator and the
  tests live in other assemblies, and `InternalsVisibleTo` is not used.
- Inheritance across assemblies makes the SQL outboxes shallow. `RelationDatabaseOutbox` declares
  73 `protected virtual`/`protected abstract` members, and the SQL outboxes in other assemblies
  derive from it.
- Tests are tied to implementation classes. 136 test files construct `OutboxProducerMediator`
  directly and 228 construct `CommandProcessor`.
- Some references are spurious. `Paramore.Brighter.Outbox.MsSql` (and five other outbox projects)
  references `Paramore.Brighter.Extensions.DependencyInjection` without using it, which raises the DependencyInjection
  package's Ca to 16.
- Modules are duplicated. Seven V3/V4 AWS module pairs exist.

The issue lists refactorings A–F that would improve this shape. The owner's decisions in the issue
comments fix the rules any such refactoring must obey:

- module = assembly
- namespaces never change
- `InternalsVisibleTo` is never acceptable
- public API is fixed between versions, except for types marked
  `[EditorBrowsable(EditorBrowsableState.Never)]`

The owner also fixed the shape of the planning flow: `suggestion → evaluate → ✋ approve → ADR →
tasks → /spec:implement → smells`.

Today nothing supports this flow:

- The numbers in #4659 were produced once, by hand-run `grep` and `diff`. They cannot be reproduced
  exactly and cannot be compared before and after a change.
- `/spec:requirements` drafts feature requirements, not the outcomes and invariants of a move.
- `/spec:*` has no gate where a suggested move can be found to be the wrong move before an ADR is
  written. `/bugfix:confirm` is the repository's model for such a gate.
- `/refactor:smells` finds Fowler's smells in changed code. It knows nothing about module boundaries,
  the dependency graph, or the public-API rule.
- Agents get no structural guidance. Nothing tells an agent, for a module it is about to change, what
  the module hides, what it exports, which ports it has, what it may depend on, or where its tests
  are.

## Proposed Solution

A new family of seven slash commands, `/refactor:modules-*`, one file each in
`.claude/commands/refactor/`, and a **routing slip** that makes the existing `/spec:*` commands follow
this flow instead of the `feature` flow ([ADR 0089](../../docs/adr/0089-slips-resolver-and-routing.md),
[0090](../../docs/adr/0090-approval-sub-flows.md), [0091](../../docs/adr/0091-slip-creation-tamper-detection-and-route-change.md)).
The family runs this flow:

```
/refactor:modules-survey (optional)
      │  lists evidence-backed candidate suggestions
      ▼
/refactor:modules-suggest <candidate-id | #issue | free text>        the flow's starter command
      │  creates specs/NNNN-modules-{slug}/, suggestion.md and the .flow slip
      ▼
/refactor:modules-evaluate
      │  measures the baseline, assesses the move, sets targets, gives a GO / NO-GO / RESHAPE verdict
      │  step: evaluation   (evaluation.md, baseline.json, suggestion.md)
      ▼
/refactor:modules-approve                                              ✋ the gate
      │  approves the evaluation (the verdict is advisory: a warning on NO-GO/RESHAPE), then writes requirements.md
      │  and approves it                                               (kind: requirements)
      ▼
/refactor:modules-design [focus-area]
      │  ADR(s) in docs/adr/, recorded in .adr-list   (→ /spec:review design, /spec:approve design)
      ▼
/refactor:modules-tasks
      │  tasks.md                                       (→ /spec:review tasks, /spec:approve tasks)
      ▼
/spec:implement  or  /spec:ralph-implement   (the hand-off, unchanged, honouring the gear)
      ▼
/refactor:modules-check [scope]                                        an optional detour from the hand-off
         re-measures and compares with the baseline and targets, flags module smells,
         runs /refactor:smells as-is, and schedules follow-ups
```

**The routing slip.** Each run keeps its state in an ordinary spec directory,
`specs/NNNN-modules-{slug}/`, which carries a `.flow` slip for the flow `refactor-modules`. The flow is
defined once, in `.claude/flows/refactor-modules.flow`:

| Step | Kind | Producer | Artefacts | Marker | Marker-writer |
| --- | --- | --- | --- | --- | --- |
| evaluation | evaluation | /refactor:modules-evaluate | evaluation.md, baseline.json, suggestion.md | .evaluation-approved | /refactor:modules-approve |
| requirements | requirements | /refactor:modules-approve | requirements.md | .requirements-approved | /refactor:modules-approve |
| design | design | /refactor:modules-design | .adr-list | .design-approved | /spec:approve design |
| tasks | tasks | /refactor:modules-tasks | tasks.md | .tasks-approved | /spec:approve tasks |

followed by the lines

```
hand-off: /spec:implement
detour: /refactor:modules-check @ hand-off -> hand-off
```

`evaluation` is a flow-specific artefact kind, so `.claude/flows/approvals.md` gains the row
`| evaluation | (empty) |`: approving an evaluation runs no sub-flow. The evaluation step's artefacts are
the evaluation, the baseline record it measured (`baseline.json`) and the suggestion it assessed, so the
provenance line of its approval covers all three. The detour is offered once every step is approved;
`/refactor:modules-check` may also be run earlier, as FR-24's `INTERIM` outcome allows. `/refactor:modules-approve` is a gate (R9, R10): it approves step 1 and produces step 2.

Because the slip names the producers, the route resolver tells every route-following command where a
modules spec is. `/spec:status` names `/refactor:modules-design` after the gate, and `/spec:design`
and `/spec:tasks` refuse to run on a modules spec, naming the producer instead. The flow differs from
`feature` only in its producers and its first two steps. Past `tasks.md` the existing commands work
unchanged: `/spec:approve`, `/spec:review`, `/spec:implement`, `/spec:ralph-implement`, `/spec:gear`,
`/spec:status` and `/spec:show-me`. This works because the flow writes the same artefacts in the same
forms:

- a refactoring-shaped `requirements.md`, whose FRs are the outcomes of the moves and whose NFRs are
  the invariants
- ADRs with frontmatter, listed in `.adr-list`
- a `tasks.md` in `/spec:tasks` form

The flow adds files (the seven commands, one flow definition and its fixtures) and modifies no
existing command file. The only existing files it edits are the allow-list in NFR-4. The slip model is
what makes that possible.

Every number comes from one **measurement script** shipped beside the commands. It is a
dependency-free C# file-based app, following the `show_me_facts.cs` precedent. It has a sibling test
script and fixtures under `.claude/test-fixtures/modules/`. It is deterministic: the same tree gives
byte-identical output. It measures, for each `src` assembly:

- coupling: Ce, Ca, Ca from test projects, I, and the totals
- the dependency graph's faults: cycles and unresolved references
- visibility: public vs internal top-level types and % public
- the `[EditorBrowsable(Never)]` marker on each type
- inheritance seams: protected virtual/abstract members
- how many test files directly construct a named type
- `InternalsVisibleTo` occurrences

The same script computes the survey's candidates. Evaluate stores its output as the **baseline
record**. Check stores its output as the **after record** and compares the two.

**What this spec delivers**:

- seven command files in `.claude/commands/refactor/`
- the flow definition `.claude/flows/refactor-modules.flow`, and its resolver fixtures under
  `.claude/test-fixtures/routing/`, which `resolve_route_tests.cs` discovers without an edit
- five edits to existing files, and no others (NFR-4): the `evaluation` row in
  `.claude/flows/approvals.md`, the flow's registrations in `spec_text_tests.cs` (its copies of the
  `/spec` texts, and its own canonical texts, kept in the refactor README's flow section), the flow's
  section in `.claude/commands/refactor/README.md`, the catalogue entry in `.claude/commands/README.md`,
  and the three allow-list entries in `.claude/settings.json`, for the measurement script, for the API
  diff script and for removing the working directory, so that none runs with a permission prompt
- the measurement script and its test script, beside the commands
- the API diff script and its test script, beside the commands, with fixtures under
  `.claude/test-fixtures/modules-api-diff/`
- fixtures under `.claude/test-fixtures/modules/`

Nothing is added or changed under `src/` or `tests/`. No refactoring A–F is performed.

## Requirements

### Definitions

These terms are used with exactly these meanings throughout this document.

| Term | Definition |
|------|------------|
| **Module** (or **src module**) | One `.csproj` file matched by the glob `src/*/*.csproj`, one directory level below `src/`. Its **name** is the project file name without `.csproj` (for example `Paramore.Brighter.Outbox.MsSql`), and its **directory** is the directory containing that file. A module is an assembly. Namespaces and folders are not modules. On the tree at the time of writing the glob matches 95 files. #4659 reported 96; the measured figure is authoritative. |
| **Test project** | One `.csproj` file matched by `tests/*/*.csproj`, for example `tests/Paramore.Brighter.Core.Tests/Paramore.Brighter.Core.Tests.csproj`. Projects under `samples/`, `tools/` or anywhere else are neither modules nor test projects, and the measurement ignores them. |
| **Edge** | An ordered pair (A, B) of distinct src modules such that A's project file contains at least one `ProjectReference` that resolves to B's project file (FR-5). Edges are distinct pairs: two references from A to B make one edge. |
| **Ce(m)** | Efferent coupling: the number of edges (m, x). |
| **Ca(m)** | Afferent coupling from src: the number of edges (x, m). |
| **Ca_tests(m)** | Afferent coupling from tests: the number of distinct test projects with at least one `ProjectReference` resolving to m. |
| **I(m)** | Instability, Ce/(Ca+Ce), using Ca and not Ca_tests. It is undefined (reported as null) when Ca+Ce = 0. |
| **CT** | Total coupling: the sum over all src modules of Ca(m)+Ce(m), which equals 2 × the number of edges. This is the definition under which #4659's "CT = 298" holds; the tree at the time of writing has 149 edges. |
| **Counted source file** | A `.cs` file that belongs to a module or test project under FR-7. |
| **Top-level type** | A declaration of a `class`, `interface`, `struct`, `enum`, `delegate` or `record` (including `record class` and `record struct`) in a counted source file that is not lexically nested inside another type declaration. Nested types are never counted, whatever their modifier. |
| **Type identity** | `{namespace}.{name}`, followed by a backtick and the generic arity when the arity is above zero: `Paramore.Brighter.OutboxProducerMediator`2`. A type in the global namespace has identity `{name}`. Partial declarations with the same identity in the same module are one type. |
| **Public type** / **internal type** | A top-level type is **public** when any of its partial declarations carries the `public` modifier. Otherwise it is **internal**. This covers `internal`, `file` and no access modifier at all. |
| **Marked type** | A top-level type at least one of whose declarations carries the attribute `EditorBrowsable` (or `EditorBrowsableAttribute`, optionally namespace-qualified) with the argument `EditorBrowsableState.Never` (optionally qualified). The marker declares that Brighter is the type's only implementer, so its public API may change between versions. It covers the type's members and its nested types. **Baseline-marked** means the type is marked in the baseline record. |
| **Unmarked type** | A public top-level type that is not baseline-marked. It is treated as externally implemented, and its public API is frozen. `IAmACommandProcessor` is the reference example. |
| **Public API** | For a public top-level type: the type itself (identity, kind, sealed/abstract/static state, base list), together with every `public` or `protected` member declared on it or on its public nested types. For module purposes `protected` is public. |
| **Inheritance seam** | A public, non-sealed top-level class in module m that declares at least one member whose modifiers include `protected` (but not `private protected`) together with `virtual` or `abstract`, in any order. Its **hook count** is the number of such members. A **cross-assembly seam** is a seam that a top-level class in another src module names first in its base list. |
| **Port** | A public interface or abstract type through which a module requires a capability that another module provides, for example core's `IAmAnOutbox`, which the outbox adapters implement. A port belongs to the module that declares it. |
| **Export** | A public top-level type of a module. |
| **Facade** | The export or exports through which a module's behaviour is reached by its consumers, and therefore by its tests, for example `CommandProcessorBuilder` and `IAmACommandProcessor` for the command processor. A facade is a subset of the exports. |
| **Hub module** | A module with Ca ≥ 10 and % public ≥ 80 (FR-13). On the current tree `Paramore.Brighter` qualifies (Ca 76). `Paramore.Brighter.Extensions.DependencyInjection` does not (Ca 16, 60% public). |
| **Public-by-necessity type** | A public type that is public only so that another Brighter assembly, or Brighter's own tests, can reach it. FR-13 gives the evidence rule. |
| **Test pinning** | A test file that directly constructs (FR-11) a concrete type that is not its module's facade, which ties the test to the module's implementation. |
| **Spurious reference** | An edge (A, B) where nothing in A uses anything from B (FR-13 gives the evidence rule), for example `Paramore.Brighter.Outbox.MsSql` → `Paramore.Brighter.Extensions.DependencyInjection`. |
| **Duplicated modules** | A pair of src modules named `N` and `N.V{digits}`, for example `Paramore.Brighter.MessagingGateway.AWSSQS` and `Paramore.Brighter.MessagingGateway.AWSSQS.V4`. |
| **Graph fault** | A cycle among edges, a `ProjectReference` that does not resolve to an existing project file, a project file that cannot be parsed as XML, or a `ProjectReference` whose `Include` contains an MSBuild property (`$(`). |
| **Measurement record** | The output of one run of the measurement script over one tree (FR-3). |
| **Baseline record** | The measurement record that `/refactor:modules-evaluate` writes into the spec directory as `baseline.json` (FR-15). |
| **After record** | The measurement record that `/refactor:modules-check` writes into the spec directory as `after.json` (FR-24). |
| **Working directory** | `.work/modules/` at the repository root, where survey and suggest's candidate check write their measurement records (FR-3), and where `/refactor:modules-check` writes the API diff script's candidates, `api-candidates.json` (FR-25). `.work/` ignores itself through `.work/.gitignore`. |
| **Target** | A stated expected value for one measured quantity after the refactoring, in the form of FR-19. |
| **Survey** | A run of `/refactor:modules-survey`: the #4659-style analysis of the current tree, plus the list of candidate suggestions (FR-13). |
| **Candidate suggestion** | One survey finding, identified by a **candidate id** of the form `{kind}:{subject}` (FR-13). |
| **Suggestion** | One proposed move, recorded in a modules spec's `suggestion.md` (FR-14). A spec holds exactly one suggestion. |
| **Move** | One change to a module boundary: a type moving between modules, a type's visibility or marker changing, a `ProjectReference` being added or removed, a module being created or merged, or a seam being replaced by delegation. |
| **Evaluation** | The analysis that `/refactor:modules-evaluate` writes into `evaluation.md` (FR-15), ending in a **verdict**: `GO`, `NO-GO` or `RESHAPE` (FR-20). |
| **Gate** | The ✋ approval step, `/refactor:modules-approve` (FR-20). Its verdict check is advisory. |
| **Touched module** | A module that is the origin or destination of a move, whose project file's references change, that is the referenced module of a `reference change` move, that is the module subject of a target, or declares a type that is a target's subject (FR-19), or that has at least one public API impact other than `none` (FR-16). A referenced module needs a baseline entry because a reference change alters its Ca although its own project file is unchanged. |
| **Packable module** | A src module whose effective `IsPackable` is not `false`: the project file's setting if it has one, otherwise that of the nearest `Directory.Build.props` that applies to it. Evaluate cites the `file:line` of the setting that decides it, or states that no file sets it. The measurement record does not hold it. |
| **Module card** | The fixed-form description of a touched module given by FR-17. |
| **Module smell** | One of the findings MS-1…MS-8 defined in FR-25. |
| **Modules spec** | A spec directory under `specs/` whose `.flow` names the flow `refactor-modules`. |
| **Active spec** | The spec directory named by `specs/.current-spec`, as used by every `/spec:*` command. |
| **Slip**, **flow**, **step**, **kind**, **detour**, **route report** | As defined in [spec 0040's requirements](../0040-routing-slips/requirements.md#definitions) and the spec README's route model. |

### Functional Requirements

#### The command family and its state

**FR-1 — The flow is seven commands on the `refactor-modules` slip, and each checks its precondition before it does anything else.**
The family is `/refactor:modules-survey`, `/refactor:modules-suggest`, `/refactor:modules-evaluate`,
`/refactor:modules-approve`, `/refactor:modules-design`, `/refactor:modules-tasks` and
`/refactor:modules-check`, one command file each in `.claude/commands/refactor/`. The flow's slip is
the one in *Proposed Solution*, defined in `.claude/flows/refactor-modules.flow`. If a command's
precondition fails, it prints the stated message, stops, and creates or modifies no file.

| Command | Role on the route | Precondition | Message when the precondition fails |
|---|---|---|---|
| `/refactor:modules-survey` | not on the route | none | — |
| `/refactor:modules-suggest` | the flow's starter | the flow definition is valid, checked before any other step (FR-14) | the stop message the starter contract (C1) prescribes |
| `/refactor:modules-evaluate` | producer of `evaluation` | the active spec is a modules spec (FR-2) | FR-2 |
| `/refactor:modules-approve` | the gate: approves `evaluation`, produces and approves `requirements` | the active spec is a modules spec, and the evaluation step's artefacts are present | FR-2; the artefacts-missing template |
| `/refactor:modules-design` | producer of `design` | the active spec is a modules spec (FR-2), then step `design`'s precondition in the route report holds (`requirements` approved), then `requirements.md` is present | FR-2; then the route report's own message; then FR-26's leftover-marker message |
| `/refactor:modules-tasks` | producer of `tasks` | the active spec is a modules spec (FR-2), then step `tasks`'s precondition in the route report holds (`design` approved) | FR-2; then the route report's own message |
| `/refactor:modules-check` | a detour from the hand-off | the active spec is a modules spec; the spec directory holds a baseline record; `evaluation.md`'s `## Targets` lists at least one target | FR-2; then `Spec {dir} has no baseline record. Run /refactor:modules-evaluate first.` or `Spec {dir}'s evaluation lists no targets. Run /refactor:modules-evaluate first.` |

*Example*: when the active spec is `0041-modules-outbox-di-references` and `requirements` is not approved,
`/refactor:modules-design` prints the route report's precondition message for step `design` and `git
status --porcelain` is unchanged.

**FR-2 — Commands that act on a spec resolve the active spec, and stop clearly when it is missing or is not a modules spec.**
The route-following commands take the active spec from the route report, as `/spec:*` does. When
`specs/.current-spec` is missing, empty or names a directory that does not exist, they print the
resolver's stop message, which recommends `/spec:switch`. `/refactor:modules-check` does the same.
When the active spec exists but the route report's flow (`flow.name`; `feature` for a legacy spec with no `.flow`) is not `refactor-modules`, the command stops,
creating or modifying no file, and prints the following. The flow check comes before the route report's
step preconditions, so every route-following command (evaluate, approve, design and tasks) prints it, and so does
`/refactor:modules-check`,
whatever template the route report would give for that command's step ("Not on the route" for evaluate and
approve, "Another producer" for design and tasks). It replaces both templates, because it names this
flow's way in:

`Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules
spec with /refactor:modules-suggest.`

*Example*: when `specs/.current-spec` holds `0037-show-me` (a `feature` spec),
`/refactor:modules-evaluate` prints this message with `{dir}` = `0037-show-me` and `{flow}` = `feature`,
and so does `/refactor:modules-design`, though the route report would call it "Another producer".

A route report with violations, or a tampered slip, is handled before the flow-name check: route-following
commands print the report's stop, or its violations or tamper case, and stop. The flow-name check applies only to a
valid, untampered slip.

`/refactor:modules-check` does not follow the route. When the route report says the slip is invalid or
tampered, it prints the report's violations, or the tamper case when there are none, and stops.

#### Measurement

**FR-3 — Every measured value comes from one shipped measurement script, run over a stated root, with defined outcomes.**
The measurement script is a single file beside the commands. It runs as a .NET file-based app
(`dotnet run <path> -- <args>`) with no project file, no package reference and no explicit build or
restore step. It takes a **root** directory: the repository root, or a copy of a fixture tree that
the test script materialises from `.claude/test-fixtures/modules/` under `.work/tests/` (NFR-7), and an
output path. The output path must lie under `{root}/specs/` or under `{root}/.work/modules/`. It emits
exactly one measurement record. A command that only reads the
record (survey, suggest's candidate check) writes it into the **working directory**, `.work/modules/` at
the repository root, under a file name of its own, `survey-record.json` or `suggest-record.json`, which a
re-run of that command overwrites, so that the user can inspect it during and after a run. When a command
first needs `.work/`, it creates `.work/.gitignore` holding `*` if that file is absent, so that everything
under `.work/`, that file included, is ignored with no edit to the root `.gitignore`. `.work/` is a
repository-level scratch area. This flow owns `.work/modules/`, where its commands write, and
`.work/tests/`, where its test scripts build their copies (NFR-7). Survey never removes its files.
`/refactor:modules-suggest` asks at its end whether to keep or delete `.work/modules/` (FR-14). The
record is JSON, written by the commands as `baseline.json` and `after.json`. Its field names and structure
are fixed by the ADR. It contains everything FR-4
through FR-12 and FR-13's candidates define, the record's schema name and version, and the candidate
rules (thresholds and phrase list) it applied, and nothing else.

The script ends in exactly one of three outcomes, each distinguishable by its exit status, which
the ADR sets:

- **success**: a record is emitted, including when graph faults exist
- **usage error**: missing, unrecognised or repeated arguments, a root that does not exist, or an
  output path outside both `{root}/specs/` and `{root}/.work/modules/`
- **no modules**: `{root}/src/*/*.csproj` matches nothing

On usage error and no modules it writes no record and no file. Commands that invoke it map the
no-modules outcome to the message `No src modules found: {root}/src/*/*.csproj matched nothing.` and
stop. They map a usage error, a crash or a missing `dotnet` to a tooling-fault message that names the
script and the outcome (as `/spec:show-me` does), and stop.

The script never invokes `dotnet build`, MSBuild evaluation, NuGet restore, `git` or the network. It
reads files only.

**FR-4 — The record lists every module and test project, with name, path, line count and the references it declares.**
For each module and each test project, the record holds:

- its name
- its repository-relative project path, using `/` separators
- its number of counted source files
- its **lines**: the total count of newline-terminated lines, plus one for a final unterminated
  line, across its counted source files

For each test project it also holds the number of distinct src modules it references. *Example*:
`Paramore.Brighter.Core.Tests` references 8 src modules (core, ServiceActivator,
Extensions.DependencyInjection, Extensions.OpenTelemetry, Mediator, Outbox.Hosting, BoxProvisioning,
Testing).

**FR-5 — `ProjectReference` elements are resolved by a stated rule, and faults are reported rather than fatal.**
A reference is any `ProjectReference` element with an `Include` attribute in the project file itself.
Files imported through `Directory.Build.props`/`.targets` or `<Import>` are not followed. Elements
under an `ItemGroup` or element with a `Condition` attribute are counted, so the result is the union
across conditions.

`Include` is resolved relative to the project file's directory. Both `\` and `/` are treated as
separators, and `.` and `..` segments are normalised.

- A reference that resolves to a module's project file contributes an edge.
- A reference that resolves to a test project, or to an existing project file outside `src/*/` and
  `tests/*/`, is recorded as **external** and contributes no edge.
- A reference to a path that does not exist is a graph fault of kind **unresolved**, recorded with
  the referencing project path, the 1-based line number and the `Include` text. It contributes no
  edge.
- An `Include` containing `$(` is a graph fault of kind **unevaluated property**.
- A project file that cannot be parsed as XML is a graph fault of kind **unparseable**. It
  contributes no references, but it is still listed as a module or test project.

**Cycles** are reported as graph faults: every strongly connected component of the edge graph with
more than one module, listed as the ordinally sorted module names. Faults never change the outcome:
a tree with faults still produces success (FR-3).

*Example*: in a fixture where `src/A/A.csproj` references `..\B\B.csproj` and `../B/B.csproj`, and
`src/B/B.csproj` references `..\A\A.csproj` and `..\Gone\Gone.csproj`, the record holds:

- edges (A, B) and (B, A), each counted once
- one cycle `[A, B]`
- one unresolved fault naming `src/B/B.csproj`, its line number and `..\Gone\Gone.csproj`
- Ce(A) = Ca(A) = 1

**FR-6 — Coupling is computed per module, with totals.**
For each module the record holds Ce, Ca, Ca_tests and I (Definitions). I is rounded to two decimal
places, half away from zero, and is null when Ca+Ce = 0. It also holds the edge list. The totals are
the module count, the test project count, the edge count and CT.

*Example (fixture)*: with edges (A, B), (B, C) and (A, C), plus an isolated module D:

- edge count 3, CT 6
- I(A) = 1.00, I(B) = 0.50, I(C) = 0.00, I(D) = null

*Example (current tree)*: `Paramore.Brighter` has Ce 0, Ca 76 and I 0.00.
`Paramore.Brighter.Extensions.DependencyInjection` has Ca 16.

**FR-7 — Counted source files are defined precisely.**
A `.cs` file is a counted source file of the module or test project whose directory is its nearest
ancestor directory containing a matched project file. It is excluded if any of these holds:

- a path segment equals `bin` or `obj`
- its name ends in `.g.cs`, `.g.i.cs`, `.designer.cs` or `.generated.cs`, compared case-insensitively
- its first 5 lines contain `<auto-generated` (case-insensitive)

Files outside every module and test project directory are not counted. Files brought in through
`<Compile Include>` links are not attributed to the linking project (C-9).

*Example*: `src/A/obj/Debug/A.AssemblyInfo.cs`, `src/A/Foo.g.cs` and `src/A/Bar.Designer.cs` are not
counted. `src/A/Sub/Baz.cs` is counted for A.

**FR-8 — Top-level types are recognised, identified and classified by stated rules.**
For each module the record holds every top-level type: identity, kind, public/internal, marked or
unmarked, sealed/abstract/static state, the file and 1-based line of each declaration, and the names
in its base list. It also holds per module the public count, the internal count and **% public**,
which is 100 × public/(public+internal), rounded to one decimal place half away from zero, or null
when the module has no top-level types.

Recognition is lexical and must meet NFR-2's precision. In particular:

- comments and string or character literals never yield a declaration
- partial declarations of one identity in one module count once
- `Foo` and `Foo<T>` are distinct identities
- a declaration without an access modifier, and a `file` type, are internal
- a type nested inside another type is never counted
- both block-scoped (`namespace X { }`) and file-scoped (`namespace X;`) namespaces assign the
  namespace, including nested namespace blocks

*Example*: `public class CommandProcessor` in `src/Paramore.Brighter/CommandProcessor.cs:53` and any
other `partial class CommandProcessor` in that module count as one public type,
`Paramore.Brighter.CommandProcessor`. `public partial class OutboxProducerMediator<TMessage,
TTransaction>` has identity `Paramore.Brighter.OutboxProducerMediator`2`.

**FR-9 — The `[EditorBrowsable(EditorBrowsableState.Never)]` marker is detected per type.**
A type is marked when any of its declarations is preceded, in its attribute lists, by an attribute
matching the Definitions rule. Accepted forms:

- `[EditorBrowsable(EditorBrowsableState.Never)]`
- `[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]`
- `[EditorBrowsableAttribute(EditorBrowsableState.Never)]`
- the attribute inside a combined list such as `[Serializable, EditorBrowsable(EditorBrowsableState.Never)]`
- the attribute on any one partial declaration

These are not markers: `EditorBrowsableState.Advanced` or `.Always`, the text inside a comment, and
a marker on a member rather than a type (C-7).

**FR-10 — Inheritance seams and their cross-assembly derivations are counted.**
For each inheritance seam the record holds its identity, its hook count and the sorted names of the
other src modules that contain a top-level class naming it, by simple name and generic arity, as the
first entry of its base list. *Example (current tree)*: `Paramore.Brighter.RelationDatabaseOutbox`
has hook count 73, and its deriving modules include at least `Paramore.Brighter.Outbox.MsSql`,
`Paramore.Brighter.Outbox.MySql`, `Paramore.Brighter.Outbox.PostgreSql` and
`Paramore.Brighter.Outbox.Sqlite`.

**FR-11 — Direct construction of concrete classes in test files is counted, keyed by type identity.**
For every concrete top-level class in every module, public or internal, the record holds, keyed by its type identity, the
sorted list of test-project counted source files that contain, outside comments and string literals,
`new` followed by optional whitespace, the class's simple name, optional whitespace, and then `(` or
`<`, and the length of that list. A construction is attributed to the identities whose simple name and
generic arity match it, so classes that share a simple name and arity in different namespaces or
modules each receive the same count (C-9). Target-typed `new(` is not counted (C-9). There is no type
list: every run counts every concrete class, so a class that is public in the baseline record and internal in
the after record has a count in both, any two records are comparable on any type, and `test-pinning`
candidates (FR-13), which are public classes only, appear in every record. How check judges a target
on a type that is absent from the after record is stated in FR-24.

*Example (current tree)*:

- `Paramore.Brighter.OutboxProducerMediator`2` → 136 files
- `Paramore.Brighter.CommandProcessor` → 228 files
- `new CommandProcessorBuilder(` does not count toward `CommandProcessor`
- `// new CommandProcessor(` in a comment does not count

**FR-12 — `InternalsVisibleTo` occurrences are detected as attributes and MSBuild items, not as words.**
The record lists every occurrence, with path and line, of either:

- an `InternalsVisibleTo` attribute (any qualification, with or without the `Attribute` suffix,
  usually `[assembly: InternalsVisibleTo("…")]`) in a counted source file of a module or test project
- an `<InternalsVisibleTo …>` element in a module or test project file, or in `src/Directory.Build.props`,
  `tests/Directory.Build.props` or the root `Directory.Build.props`

The word inside a comment or XML documentation is not an occurrence. *Example (current tree)*: 0
occurrences, even though `src/Paramore.Brighter/AmbientScopeSuppression.cs:41` and
`src/Paramore.Brighter.Extensions.DependencyInjection/ScopeConfigurationValidator.cs:47` mention
`InternalsVisibleTo` in doc comments.

#### Survey

**FR-13 — `/refactor:modules-survey` reproduces the #4659 analysis over the current tree and lists evidence-backed candidate suggestions.**
The command runs the measurement script over the repository root and presents:

1. **Shape**: a table with one row per module. The columns are name, Ce, Ca, Ca_tests, I, public,
   internal, % public and lines. Rows are sorted by Ca descending, then name ordinally.
2. **Totals**: module count, test project count, edge count and CT.
3. **Graph faults**: every fault, or the line `No graph faults.`
4. **Candidate suggestions**: computed by the measurement script, not by the agent's judgement. The
   six kinds, in the order the report presents them, are:

| Kind | Rule | Subject (candidate id = `{kind}:{subject}`) | Evidence shown |
|---|---|---|---|
| `hub-module` | Ca ≥ 10 and % public ≥ 80 | module name | Ca, Ce, % public, lines |
| `public-by-necessity` | a public type with an XML doc comment, on the type or any of its members, that contains one of the documented phrases. The comparison is case-insensitive, with XML tags removed and whitespace collapsed. The phrase list must include `internal use only` and `not intended for direct application use`, and the report prints the list it used. | type identity | path:line of each matching comment |
| `inheritance-seam` | a cross-assembly seam with hook count ≥ 10 | type identity | hook count, deriving modules |
| `test-pinning` | a public concrete class constructed (FR-11) in ≥ 20 test files whose base list names an interface whose name begins `IAmA` or `IAmAn` | type identity | file count, test projects involved |
| `spurious-reference` | an edge (A, B) where the evidence rule finds no use of B in A: no `using` of a namespace declared in B, no qualified use of one, and no use of the simple name of a public top-level type of B, in any counted source file of A, outside comments and literals. A declaring a namespace that B also declares is a use. The ADR fixes the lexical rule, and the report states it. | `A->B` | path:line of the `ProjectReference` |
| `duplicated-module` | the module names `N` and `N.V{digits}` both exist | `N+N.V{digits}` | lines of each, and the differing-line count defined below |

Every threshold and comparison in this section, and MS-5's I comparison, uses the value as recorded
(after FR-6's and FR-8's rounding), never an unrounded value.

The **differing-line count** of a `duplicated-module` pair pairs the counted source files of the two modules by
path relative to each module's directory. For a path in both, it counts the lines of the two files, with
trailing whitespace trimmed and blank lines ignored, that have no equal line in the other file, equal lines
matching one for one and order ignored. For a path in only one module it counts every non-blank line of
that file. The `candidates` fixture asserts the value.

Within a kind, candidates are sorted ordinally by subject. The thresholds are stated in the command
file and printed in the report. The command creates or modifies no tracked file, and `git status
--porcelain` is identical before and after. It writes its record to `.work/modules/survey-record.json`
and the report it presents to `.work/modules/survey.md` (FR-3), and never removes them.

*Example (current tree)*: the report lists, among others:

- `hub-module:Paramore.Brighter`
- `public-by-necessity:Paramore.Brighter.AmbientScopeSuppression`
- `inheritance-seam:Paramore.Brighter.RelationDatabaseOutbox`
- `test-pinning:Paramore.Brighter.OutboxProducerMediator`2`
- `spurious-reference:Paramore.Brighter.Outbox.MsSql->Paramore.Brighter.Extensions.DependencyInjection`
- seven `duplicated-module` candidates, including
  `duplicated-module:Paramore.Brighter.MessagingGateway.AWSSQS+Paramore.Brighter.MessagingGateway.AWSSQS.V4`

It does not list `hub-module:Paramore.Brighter.Extensions.DependencyInjection`, which is 60% public.

#### Suggest

**FR-14 — `/refactor:modules-suggest` turns one suggestion into a new modules spec.**
The argument is taken whole, trimmed, and is exactly one of:

- **(a)** a candidate id (it matches `^[a-z-]+:`, and the part before the colon is one of FR-13's
  kinds)
- **(b)** a GitHub issue number (`#4659` or `4659`)
- **(c)** free text

An empty argument stops with `Usage: /refactor:modules-suggest <candidate-id | issue-number | description>.`

Before any measurement, `gh` call or question, the command runs the route resolver in definition mode on
`refactor-modules` and stops, creating nothing, when the definition is missing or invalid (starter
contract C1). That is its precondition (FR-1).

**Each input form is validated before the spec is created.** Form (a)'s working record (FR-3) is the only
file written before validation ends.

- **(a)** The command re-runs the measurement script, writing `.work/modules/suggest-record.json`
  (FR-3). If the id is not among the current candidates,
  it stops with `Candidate '{id}' is not in the current survey. Run /refactor:modules-survey to list
  candidates.`
- **(b)** The command reads the issue's number, title, body and comments with `gh`.
  If `gh` is unavailable, unauthenticated, or the issue does not exist, it stops with `Could not read
  issue #{n}: {reason}.` When the issue proposes more than one move (as #4659 does, with options
  A–F), the main agent asks the user, via `AskUserQuestion`, to choose exactly one.
- **(c)** The main agent restates the text as a structured suggestion (FR-14) and asks the user to
  confirm it, or to correct it.

For every form, every module the suggestion names as an **existing** module must be a src module.
Otherwise the command stops with `'{name}' is not a src module (no src/{name}/{name}.csproj). Run
/refactor:modules-survey to list modules.` Every module it names as **new** must not already exist. Otherwise
the main agent asks whether the user meant the existing module or a different new name.

*Example*: `move FeatureSwitch from Paramore.Brigher to a new Paramore.Brighter.FeatureSwitch` stops,
naming `Paramore.Brigher`.

**Only after validation, the command creates and fills the spec.**

- It creates `specs/{NNNN}-modules-{slug}/` by `/spec:new`'s numbering rule: one more than the highest
  four-digit-prefixed directory under `specs/`, zero-padded. On the current tree that is `0041`.
  `slug` is kebab-case, derived from the suggestion and at most 50 characters.
- It writes these in this order, and `specs/.current-spec` is last (C2): a `README.md` naming the
  `/refactor:modules-*` next steps; the slip as `.flow`, with its creation record as the starter contract
  (C2, C3) requires; for form (b), `.issue-number`; `suggestion.md` (fields below); then
  `specs/.current-spec`.
- It then runs the resolver again, as `/spec:new`'s post-check does (C7). When the spec is on flow
  `refactor-modules`, valid and not tampered, it prints the next-step line, which names
  `/refactor:modules-evaluate`. Otherwise it prints the route README's Post-check template and undoes no
  write.
- `suggestion.md` holds these fields:
  - **Statement**: one sentence
  - **Kind**: one of FR-13's kinds, or `other`
  - **Source**: the candidate id, `#{n}`, or `free text`
  - **Modules**: each with its role (`origin`, `destination` or `affected`) and whether it is
    `existing` or `new`
  - **Decision hidden**: one sentence, or `Unstated — evaluate must propose one`
  - **Evidence**: copied from the candidate or the issue, or `none`
- After a successful post-check only, it offers, and does not force, the branch `spec/{directory name without NNNN-}`. This is the name
  `/spec:show-me` resolves.
- Last, when the spec was created and `.work/modules/` exists, it asks whether to keep or delete
  `.work/modules/` (`Keep` or `Delete`). `Delete` removes that directory and leaves `.work/.gitignore`.
  `Keep`, or a dismissed question, leaves it. A failed removal prints `Could not remove .work/modules:
  {reason}. The spec is created; remove the directory by hand.` and undoes nothing.

The command never modifies an existing spec directory: each invocation that passes validation
creates a new one.

#### Evaluate and the gate

**FR-15 — `/refactor:modules-evaluate` records a baseline and writes an evaluation with a fixed section set.**

**The baseline is measured once per run, on a clean tree, and recorded.**
If `git status --porcelain -- src tests` is non-empty, the command stops with `Evaluate measures the
baseline on a clean tree; src/ or tests/ has uncommitted changes.` and changes nothing.

Otherwise it runs the measurement script over the repository root exactly once, before the analysis.
That record is the baseline record, and it is authoritative: the analysis reads from it, including
FR-11's counts for every concrete class, so the analysis never needs a second measurement to
learn about a type it identifies as pinned. The command writes the record into the spec directory
(tracked) as `baseline.json`. It records the `HEAD` commit sha and the record's SHA-256 digest **in `evaluation.md`**,
not in the record (NFR-1).

**The analysis is delegated, and `evaluation.md` has fixed sections.**
The analysis runs in a planning sub-agent (NFR-5). The main agent writes `evaluation.md` under the fixed H1 `# Evaluation`, with these H2
sections, in this order:

1. `## Suggestion`: copied from `suggestion.md`.
2. `## Baseline`: the commit sha, then the line `` **Record**: `baseline.json`, SHA-256 `{64-hex digest}` ``, which names the `baseline.json`
   that this evaluation read. Then, for each touched module (a new module, absent from the record, is listed with every value `absent`): Ce, Ca, Ca_tests, I, public,
   internal, % public, hook counts, and FR-11 counts for the named types. Then totals and graph
   faults.
3. `## Moves`: a single table, one row per move, and one row is one **move outcome**. The first column is
   `Kind`, with the fixed values `type move`, `reference change`, `visibility/marker change`, `create`,
   `merge` and `seam replacement`; the other columns depend on the kind:
   - type move: identity, origin, destination, whether it is forwarded with `[TypeForwardedTo]`,
     visibility before and after, and marked before and after
   - reference change: the referencing module, the referenced module, and `added` or `removed`; each
     reference is its own row
   - visibility or marker change without a move: identity, visibility before and after, marked before
     and after
   - create or merge: the module or modules
   - seam replacement: the seam type and what it is replaced by
   The origin → destination `ProjectReference` that a forwarded type move needs (C-4) belongs to that
   type move's row and is not a separate reference-change row. Each new module that a type move names as
   destination has exactly one `create` row, however many types move to it, in addition to the type-move rows.
   A group named in the suggestion (for example "the JSON converter stacks") is expanded into the individual
   types the suggestion's Statement lists for it. A group with no listed types is expanded by the planning
   sub-agent from the baseline record, and a line immediately below the `## Moves` table states the rule it used.
   Any type the Statement lists, alone or in a group, that the baseline record does not hold is stated below the table as a
   fault, and rules out `GO`.
4. `## Dependencies`: for each type move, the types it uses that would stay behind, and the types
   staying behind that use it, each with `file:line` evidence.
   - Any reference the move requires that would create a cycle with the forwarding reference
     (origin → destination) is stated as a **cycle finding**.
   - For a destination that exists, the section states the destination's target frameworks and whether
     it is signed, against the origin's, with `file:line` evidence (C-4). A destination that is a **new**
     module has no project file to inspect, so the section instead states the requirement on the
     design (frameworks at least the origin's; the repository key) and names where the framework value
     comes from, which may be an MSBuild property such as `$(BrighterTargetFrameworks)`.
5. `## Public API impact`: one row per affected public type or member, classified per FR-16, with
   evidence. When no public type or member is affected, the section is the single word `none`.
6. `## Package dependency impact`: for each package whose dependency graph changes (a
   `ProjectReference` added or removed in a packable module), the change. Each change is marked
   `release note required`.
7. `## Tests that pin implementation`: per FR-18.
8. `## Module cards`: one card per touched module, per FR-17.
9. `## Targets`: per FR-19.
10. `## Verdict`: `GO`, `NO-GO` or `RESHAPE`, with a rationale that cites the sections above. For
    `RESHAPE`, the reshaped suggestion in `suggestion.md`'s field form.
Approval state is not written into `evaluation.md`: it is the `.evaluation-approved` marker and its
provenance line.

Every claim in sections 4–8 cites a `file:line` or a field of the baseline record (NFR-10).

**FR-16 — Every public API impact is classified against the marker rule.**
Each impact is one of these classes:

| Class | Applies to | Permitted? |
|---|---|---|
| `none` | no change | yes |
| `forwarded-move` | the type moves assembly, its identity is unchanged, and the origin carries `[TypeForwardedTo]` for it | yes |
| `addition` | a new public type; or a new non-abstract member on a class; or any new member on a sealed class or struct | yes, and recorded |
| `marking` | `[EditorBrowsable(EditorBrowsableState.Never)]` is added to a public type | yes, but it does not release the type in this refactoring (see below) |
| `deprecation` | `[Obsolete]` is added without `error: true` | yes |
| `marked-change` | any removal, rename, signature change or visibility narrowing on a baseline-marked type | yes |
| `unmarked-break` | on an unmarked type: removal; a rename or namespace change of the type or a member; a signature change; narrowing visibility (`public`→anything, `protected`→`private`/`private protected`); adding an abstract member, or an interface member without a default body; sealing; making it static; adding `[Obsolete(…, true)]`; or removing a type from a base list | **no** |

A type marked in this refactoring stays unmarked for classification purposes until a later version,
because the release rule is judged against the baseline. *Examples*:

- removing a method from `IAmACommandProcessor` → `unmarked-break`
- adding a method to `IAmACommandProcessor` → `unmarked-break`
- adding a public method to a sealed class → `addition`
- moving `Paramore.Brighter.FeatureSwitch.Providers.FluentConfigRegistry` to a new assembly with a forward →
  `forwarded-move`
- marking `AmbientScopeSuppression` and making it `internal` in the same refactoring →
  `marking` + `unmarked-break`

**FR-17 — Each touched module gets a module card in a fixed, agent-followable form.**
A card is a heading with the module name, whose level follows its container: H3 in `evaluation.md`'s
`## Module cards`, and H5 under an ADR's `#### Module cards` (FR-22). The heading is followed by these
bold-labelled fields in this order, the same in both containers. Readers find a card by its heading
text under its container, never by its level.
A field with no entries says `none`; no field is omitted.

1. **Decision hidden**: one sentence naming the design decision likely to change that the module
   hides.
2. **Exports**: the facade types, by identity. Then either the other public types, by identity, or
   a count of them with a pointer to the baseline record.
3. **Ports**: each interface or abstract type the module declares for another module to implement,
   or that it consumes from another module, with the providing or consuming modules named.
4. **Allowed dependencies**: the exhaustive list of src modules the module may reference after the
   refactoring. Each entry is an existing module or a new module named in `## Moves`.
5. **Test project**: the one test project that tests this module through its facade, and, where
   cross-module tests exist, the one integration test project.
6. **Rules**: always includes `No InternalsVisibleTo.` and `Public API of unmarked types is frozen.`,
   plus any module-specific rule.

*Example*: `### Paramore.Brighter.Outbox.MsSql` in `evaluation.md`, `##### Paramore.Brighter.Outbox.MsSql` in an
ADR — Allowed dependencies:
`Paramore.Brighter`, `Paramore.Brighter.MsSql`. It does not list
`Paramore.Brighter.Extensions.DependencyInjection`.

**FR-18 — The evaluation identifies the tests that pin types the refactoring moves, hides or marks.**
For each type that moves, becomes internal or becomes marked, `## Tests that pin implementation`
lists:

- the FR-11 file count and every file path, grouped by test project
- the facade path through which the same behaviour can be reached, naming the facade type, for
  example `CommandProcessorBuilder` for `OutboxProducerMediator`2`; or the statement `No facade path
  — design gap`, which FR-20 treats as grounds for `RESHAPE`
- any test double in those files that replaces a type that is not a port of another module, with
  `file:line`

A **retargeting group** is one such type that has a non-zero FR-11 count: one group per type, however
many test projects its files span. FR-20's gate titles and FR-21's FRs are counted per group.

*Example*: for a suggestion that hides `OutboxProducerMediator`2`, the section lists 136 files in one
retargeting group.

**FR-19 — Targets are stated so that `/refactor:modules-check` can judge them mechanically.**
A target is one row: metric, subject, comparator (`=`, `<=` or `>=`), value, and a one-line
rationale. `evaluation.md`'s `## Targets` is the single authority for targets: the requirements, the
ADRs and `/refactor:modules-check` all read them from there.

- The metric is one of the user-facing names `Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`,
  `% public`, `hooks`, `test-constructions`, `edges`, `CT`, `cycles` or `InternalsVisibleTo`. The ADR
  maps each name onto a field of the measurement record (FR-3). A relative target is written as the
  absolute value it implies: "edges reduced by 6" is `edges total = {baseline - 6}`.
- The subject is a full module name, a type identity (for `hooks` and `test-constructions`), or
  `total`. A type identity names a type that has a value for that metric in the baseline record: a target on
  a type the refactoring creates is not allowed, and evaluate does not write one. A target never abbreviates a module name.
- A module subject is a module in the baseline record, or a new module that a `create` row of `## Moves`
  names. A target on a new module is allowed, and its baseline value is `absent` (FR-24), as in the
  option C example's `Ca Paramore.Brighter.Outbox.Relational >= 1`. A module that a `merge` row merges
  away is never a subject, because the after record cannot hold it.
- No two targets share metric, subject and comparator.
- Every evaluation includes at least one suggestion-specific target, plus the two invariant targets
  `InternalsVisibleTo total = 0` and `cycles total = 0`.

*Example*: for removing the six spurious outbox → DependencyInjection references, the target is
`Ca Paramore.Brighter.Extensions.DependencyInjection = 10`, with rationale "16 at baseline minus six
spurious edges".

**FR-20 — The verdict follows stated rules and is advisory, and the ✋ gate, `/refactor:modules-approve`, decides what happens next.**

**Some findings rule out `GO`.**
The verdict must not be `GO` when any of these holds:

- there is an `unmarked-break`
- the move needs `InternalsVisibleTo`
- the move would leave a cycle finding
- a destination's target frameworks are narrower than the origin's, or a new destination's design
  does not meet the frameworks requirement FR-15 states for it
- a type is to be hidden but has `No facade path — design gap`
- a type the suggestion's Statement lists, alone or in a group, is not in the baseline record

The planning sub-agent may also add a **judged** finding that rules out `GO` for a reason this list does
not name, citing its `file:line` or record-field evidence. A judged finding can only rule out `GO`: no
judgement clears, lowers or rewords a finding the list derives. A difference in signing is recorded
under `## Dependencies` as a fact, and is never a finding.

In each case the verdict is `RESHAPE` when the sub-agent can state a reshaped move that clears every
such finding. Otherwise it is `NO-GO`.

*Example*: "make `AmbientScopeSuppression` internal and give `Paramore.Brighter.ServiceActivator`
`InternalsVisibleTo`" is `NO-GO` or `RESHAPE`, and the reshape names the move that brings ambient
scope handling inside one boundary.

**The gate is modelled on `/bugfix:confirm` and meets the gate run contract.**
`/refactor:modules-evaluate` ends by presenting the verdict, the moves, the public API impact and the
targets, and the next step. On `RESHAPE` it also asks, with `AskUserQuestion`, whether to **Accept reshape** or **Keep as is**. **Accept reshape** is: apply FR-14's module checks to the reshaped Modules field (an existing module that is not a src
module stops, leaving `suggestion.md` and the evaluation as they were; a new module that already exists gets FR-14's question, and cancelling
also leaves them as they were); re-run FR-15's analysis on the reshaped suggestion against the existing `baseline.json`; and only
when the new draft passes the main agent's checks, write `suggestion.md` (the reshaped fields, then the previous fields under a
`## History` section; on a later reshape, the previous fields go first under that single `## History`, followed by its existing entries unchanged) and then the new `evaluation.md`. A draft that fails those checks leaves both files as they were. The baseline is not re-measured and not
rewritten, and the clean-tree check is not repeated. If the new verdict is again `RESHAPE`, the option is
offered again. **Keep as is** leaves `suggestion.md`, `evaluation.md` and `baseline.json` as written, prints
`Reshape not applied; the RESHAPE evaluation stands and is unapproved.`, and leaves the gate available. On `NO-GO` it offers no option: the spec stays at
step `evaluation`, unapproved, until the user re-runs evaluate or approves against the verdict at the
gate.

`/refactor:modules-approve` is the ✋ gate on the slip: it approves step `evaluation` and produces step
`requirements`. It follows the gate run contract in the spec README, and its question options are the
contract's (`Approve`, `Cancel`, and the existing-artefact and second questions). It adds these specifics:

- before any question, it compares the SHA-256 of `baseline.json` with the `**Record**` digest in
  `evaluation.md`'s `## Baseline`. When they differ, or the line is absent, the evaluation does not
  describe the current record, and the gate stops with `Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate to evaluate the current record. Nothing was written.`, asks no question and changes
  nothing (FR-26)
- the first question shows the verdict, the moves, the public API impact, the targets and the titles of
  the FRs and NFRs `requirements.md` would declare. The titles are derived without drafting: one per
  row of `## Moves`, one per FR-18 retargeting group, and FR-21's fixed NFRs
- **the verdict is advisory.** When the verdict is `NO-GO` or `RESHAPE`, the first question opens with a
  warning that names the verdict and lists the findings that ruled out `GO`, and then asks the same
  question. Choosing **Approve** is the user's decision to proceed against that verdict. The gate has no
  other option and no `--force`
- on `Cancel` it prints the contract's declined message and writes nothing
- on **Approve** it approves `evaluation` (marker with provenance line), drafts and writes
  `requirements.md` (FR-21), and asks the gate's second question, whose approval writes
  `.requirements-approved`
- **a bypassed verdict is recorded.** When the approved evaluation's verdict is not `GO`, the written
  `requirements.md` carries it in the places a reviewer will see it (FR-21), and `check.md` repeats it
  under `## Inputs` (FR-24)

No ADR, `requirements.md` or approval marker is written on any path except an approved evaluation.

**FR-21 — An approved evaluation produces a refactoring-shaped `requirements.md` that the `/spec:*` tooling accepts.**
The `requirements.md` is drafted by a planning sub-agent from `evaluation.md` and validated by the main
agent before it is written. It:

- uses the repository's requirements template headings exactly: `# Requirements`, the
  Note, `**Linked Issue**`, `## Problem Statement`, `## Proposed Solution`, `## Requirements` with
  `### Functional Requirements`, `### Non-functional Requirements`, `### Constraints and
  Assumptions` and `### Out of Scope`, then `## Acceptance Criteria` and `## Additional Context`.
  `**Linked Issue**` is `#{n}` from `.issue-number`, or `N/A — survey candidate {id}`, or
  `N/A — free-text suggestion`.
- declares one FR per row of `## Moves` (the **move outcome**), stated as an observable end state, plus one FR per
  retargeting group (FR-18). *Example*: `**FR-1 — Paramore.Brighter.Outbox.MsSql has no
  ProjectReference to Paramore.Brighter.Extensions.DependencyInjection.**`.
- declares these NFRs:
  - namespaces unchanged
  - public API unchanged except as FR-16 permits, listing every non-`none` impact
  - every test project that references a touched module builds and passes
  - every target from `## Targets` is met
  - no `InternalsVisibleTo`, and references only within each card's Allowed dependencies
  - when `## Package dependency impact` is non-empty, a release note for each change, ending with a
    recommendation to run `/spec:write_release_notes`
- writes every FR and NFR declaration in the bold lead-in form, never as a heading or a
  numbered-list item, and writes every AC as `**AC-n** *(ids)* **Given** … **when** … **then** …`.
  Every FR and NFR is cited by at least one AC.
- under `## Additional Context`, links `evaluation.md` and the baseline record, and incorporates the
  module cards by reference
- states the evaluation's verdict. Immediately after `**Linked Issue**` it carries the line
  `**Evaluation verdict**: {GO | NO-GO | RESHAPE}`, and when the verdict is not `GO` the line continues
  `— approved against this verdict on {YYYY-MM-DD}`. When the verdict is not `GO`, a `Bypassed
  findings` list under `## Additional Context` repeats each finding that ruled out `GO`, with its `evaluation.md` section

#### Design and tasks

**FR-22 — `/refactor:modules-design` produces ADR(s) that follow the repository's ADR conventions and carry the module-specific decisions.**
Each ADR is written to `docs/adr/{NNNN}-{focus}.md` under every convention of `/spec:design`:

- next-number calculation
- the template's H2/H3 headings, unchanged
- a `Parent Requirement` link to the spec's `requirements.md`
- frontmatter stamped with `write_adr_metadata … init` and passing its checks
- `docs/adr/index.md` regenerated with `generate_adr_index.awk`
- `.adr-list` appended
- the sibling map back-filled

Under `### Key Components` the ADR contains these H4 subsections:

- `#### Module cards`: FR-17 cards, each under an H5 heading, for every touched module, carried over from the evaluation or
  revised with a stated reason, except that Allowed dependencies are restated unchanged: the evaluation's
  cards are the only authority for them, as `## Targets` is for targets.
- `#### Type forwards`: one row per `forwarded-move` type: identity, origin, destination. This set
  must equal the forwarded set in `## Moves`.
- `#### Compatibility shims`: each shim, its `[Obsolete]` message, and the version in which it may
  be removed; or `none`.
- `#### Test project changes`: new, split or retargeted test projects, and which tests move; or
  `none`.
- `#### Measurement targets`: the evaluation's `## Targets`, restated unchanged. The ADR never revises a
  target: `evaluation.md`'s `## Targets` is the only authority for `/refactor:modules-check` and for
  FR-21's targets NFR. A target that the design shows to be wrong is changed only by re-opening the
  evaluation as FR-26 describes. That replaces every ADR (below), and `/refactor:modules-tasks` later regenerates the `tasks.md`.

A second invocation, with `.adr-list` present, adds a further ADR for a distinct focus. The focus is the
command's argument. It is distinct when its slug is not the `{focus}` part of any ADR file name in
`.adr-list`. With no argument, or a duplicate focus, the command stops with `Spec {dir} already has ADRs.
Give /refactor:modules-design a focus that none of them uses.` and changes nothing apart from regenerating a
stale index after a re-open (below). It never overwrites an ADR named in `.adr-list`.

After a re-open (FR-26) the user re-runs evaluate and approves again. `.adr-list` is absent, so once
`requirements` is approved the route's next command is `/refactor:modules-design`. The command then finds
this spec's ADRs by the `Parent Requirement` link to its `requirements.md`. Before it writes anything, it
lists every one that is not already `Superseded` and asks `Replace all` or `Cancel`. `Cancel` writes
nothing. On `Replace all` it writes exactly one replacement per such ADR, with the same focus, whose
`## Status` holds `Proposed` and then the line `Supersedes [{id}]({id}.md).` naming the ADR it replaces.
It writes a new `.adr-list` naming only the replacements, and supersedes each replaced ADR through
`/spec:design`'s supersede step. The `Supersedes` line makes an interrupted replacement resumable: a
re-run treats an ADR that carries it as a replacement, not as an ADR to replace, writes replacements only
for the ADRs that have none, and completes whatever the interrupted run left pending: frontmatter, the
`.adr-list` entries, the supersessions, the index and the sibling maps. When a re-run finds every replaced ADR
already replaced and an item other than the index pending, it asks no question, completes what is pending,
prints the next-step line and stops, whatever its argument; the second-invocation rule above applies only once nothing but a stale index is
pending, and the command regenerates that index first. Every ADR in the list is therefore `Proposed` or
`Accepted`.
`/spec:approve design` flips each to `Accepted` unchanged, and `/spec:implement` accepts only `Accepted`.

**FR-23 — `/refactor:modules-tasks` produces a `tasks.md` in `/spec:tasks` form that schedules test retargeting before or with the moves.**
`tasks.md` follows every `/spec:tasks` rule:

- the four task-type tags, first in the bold lead-in
- the `TEST + IMPLEMENT` template with `/tdd:test-first` and the `⛔ APPROVAL GATE` line
- meaningful, stable section headings that `/spec:gear` can scope to
- the coverage cross-reference

In addition:

- Every file listed in `## Tests that pin implementation` appears in exactly one task,
  by path. For a type that becomes internal, those tasks are ordered before the task that narrows its
  visibility. For a type that moves or becomes marked, they are in the same section as the move or
  an earlier one.
- These are the task kinds:
  - moving a test onto the facade while asserting the same property: `STRUCTURAL`
  - a test for new behaviour, such as a new test builder in `Paramore.Brighter.Testing` or a new
    facade member: `TEST + IMPLEMENT`
  - a type move, forwarded or not, including the origin → destination `ProjectReference` it needs: `STRUCTURAL`
  - creating a project, merging modules or any other `ProjectReference` change: `PROJECT`
  - narrowing visibility or adding or removing a marker, without a move: `STRUCTURAL`
  - replacing a seam by delegation, which introduces a port: `TEST + IMPLEMENT`
  - release notes and ADR follow-ups: `DOC`
- No task introduces a test double for a type that no module card lists as a port of
  another module. A module's card is the one under `#### Module cards` in the highest-numbered ADR in
  `.adr-list` that carries a card for it, or the one under `evaluation.md`'s `## Module cards` when no ADR
  does. A card is found by the heading text that names its module, whatever the heading's level (FR-17).
- The command ends with the next-step line from the closing instructions (the route report's `next`)
  and nothing hand-written, so it names the route's next step (`/spec:review tasks` then `/spec:approve tasks`).

#### Check

**FR-24 — `/refactor:modules-check` re-measures, compares with the baseline and targets, flags module smells, runs `/refactor:smells` as-is, and schedules follow-ups.**
The argument grammar and its scope resolution are exactly `/refactor:smells`' (none, a ref, a range,
or paths). The scope decides which changes MS-8 and `/refactor:smells` review. For a paths scope, a path **lies under `src/`** when, made relative to the repository root with a leading `./` removed, it is `src` or `src/` (the pathspec `src/`), a path inside `src/` (passed as given, normalised the same way), or an ancestor of `src/` such as `.` (mapped to the pathspec `src/`); MS-8 reviews only those pathspecs, any other path is dropped from MS-8's review while `/refactor:smells` receives every path unchanged, and when no path lies under `src/` MS-8 has no candidates and `## Inputs` carries the line `` - **MS-8 caveat**: No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates. `` The scope never decides what is
measured: the measurement is always of the working tree. A range scope can therefore give an after
record for a different tree than the one MS-8 and `/refactor:smells` examine, and `## Inputs` says so
when the scope is a range.

**The command stops when its records cannot be compared.**

- First, before it resolves the scope or measures, it compares the SHA-256 of `baseline.json` with the
  `**Record**` digest in `evaluation.md`'s `## Baseline`. When they differ, or the line is absent, it
  stops with `Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate before checking. Nothing was written.`,
  where `{recorded}` is the digest on the `**Record**` line, or `none` when the line is absent, and
  `{current}` is the computed digest. It writes nothing.
- Then, only when the digests match, when `baseline.json`'s `schema_version` is not 1, the version this command reads,
  it stops with `Spec {dir}'s {file} is a measurement record of schema version {version}, and /refactor:modules-check reads version 1. Nothing was written to check.md.`,
  with `{file}` as `baseline.json`. It writes nothing.
- After it measures, when `after.json`'s `schema_version` is not 1, it stops with the same message, with
  `{file}` as `after.json`. The `after.json` it has just written stays, and it writes no `check.md`.

**The command measures and compares.**

- It runs the measurement script over the working tree, with no type list (FR-11).
- It writes the after record into the spec directory as `after.json`, overwriting any previous one.
- It writes `check.md` with these sections:
  - **`## Comparison`**: the **comparable metrics** are FR-19's metrics: per module (`Ce`, `Ca`,
    `Ca_tests`, `I`, `public`, `internal`, `% public`), per type (`hooks`, `test-constructions`) and in
    total (`edges`, `CT`, `cycles`, `InternalsVisibleTo`). The section has one row per metric and
    subject whose value differs between the two records, plus every target's metric and subject:
    subject, metric, baseline, after, delta. A declaration that only moved to another file or line is
    not a metric and gives no row.
  - **`## Targets`**: one row per target of `evaluation.md`'s `## Targets`, with outcome `MET`, `MISSED` or `FAULT`. A target on a module that is absent from the baseline record (a new
    module) is allowed, and its baseline value in `## Comparison` is `absent`; one on a module absent from the
    after record is `MISSED`. A target on a type (`hooks`, `test-constructions`) is judged on that
    metric's value for the type in each record. A record has no value when the type is absent from it or,
    for `hooks`, when the type is not a public, non-sealed seam (FR-10). No value in the after record, with a
    value in the baseline record, is judged as 0 (the type was removed, hidden or sealed), and its after
    value in `## Comparison` is `absent`. No value in the baseline record is a `FAULT`, because FR-19
    allows targets only on baseline types. If `tasks.md` has any
    unchecked or `[!]` task, every `MET` and `MISSED` outcome is `INTERIM` and the section heading line says
    `Interim check: {n} of {m} tasks not complete`. If there is no `tasks.md`, every `MET` and `MISSED` outcome is `INTERIM`
    and the line says `Interim check: no tasks.md`.
  - **`## Module smells`**: FR-25 findings in `/refactor:smells`' finding format (title, location,
    Evidence, Refactoring, Kind, Size), then a **Worth a look** list.
  - **`## Inputs`**: the commit sha, whether the working tree was dirty, the scope, and the
    evaluation's verdict, saying so when it was bypassed at the gate (FR-20).

**The command then runs `/refactor:smells` unmodified.**
It invokes `/refactor:smells` with the same argument, after `check.md` is written and before the module
smells are scheduled (FR-24). That command's own report and scheduling run unmodified, and its edit of
`tasks.md`, when the user approves one, is outside this command's writes (NFR-3).

**Module smells are scheduled the way smells schedules its findings.**
The command offers, with `AskUserQuestion`, `/refactor:smells`' four options for its module-smell
findings: run now with `/refactor:tidy-first`, add to `tasks.md`, record only, or skip. The add option is
offered only when the spec's `tasks.md` exists; check never creates it. When it adds
to `tasks.md`:

- it appends a new phase `## Phase N: Module refactoring`, after whatever phase `/refactor:smells`
  appended, so that `N` and the task numbers continue from the last of them, with the line `*Scheduled by
  `/refactor:modules-check` against {scope} on {date}.*`
- it numbers tasks on from the last task in the file, including any `/refactor:smells` added
- a finding whose Kind is `public API change` becomes a `DOC` task to decide the change; every other
  finding becomes a `STRUCTURAL` task
- it shows the exact text before editing, and does not commit

The command never edits production or test code. Its only writes are the after record, `check.md`
and the approved `tasks.md` append; files in the working directory aside (FR-3).

**FR-25 — Module smells are defined mechanically wherever the measurement allows, and are judged with evidence where it does not.**

| Id | Smell | Detected when | Kind |
|---|---|---|---|
| MS-1 | `InternalsVisibleTo` introduced | the after record has any FR-12 occurrence | structural |
| MS-2 | Type widened to public | a type identity that is internal in the baseline record is public in the after record | structural |
| MS-3 | Reference outside allowed dependencies | an edge (A, B) in the after record where A has a card in `evaluation.md`'s `## Module cards` and B is not in that card's Allowed dependencies | structural |
| MS-4 | Cycle | the after record has a cycle. A cycle also present in the baseline record is reported as pre-existing. | structural |
| MS-5 | Dependency towards instability (approaching a cycle) | an edge (A, B) that is absent from the baseline record and present in the after record, with I(B) > I(A) in the after record | structural |
| MS-6 | Tests still pin a moved or hidden type | for a type that a `type move` or `visibility/marker change` row of `evaluation.md`'s `## Moves` moves, makes internal or marks, the after record's FR-11 count is greater than 0 | structural |
| MS-7 | Namespace changed or public type lost | a type identity in the baseline record is absent from the after record. It is reported as a **namespace change** when a type with the same simple name and arity exists in a different namespace in the after record and not in the baseline record. It is a finding for any type, but it is Kind `public API change` only when the type is unmarked public. | public API change for an unmarked public type, otherwise structural |
| MS-8 | Public API change on an unmarked type | every FR-16 `unmarked-break` in the scope's diff is detected: removals, signature or modifier changes, additions of abstract or interface members, sealing, making a type static, `[Obsolete(…, true)]` and base-list removals, including members of interfaces (which carry no access modifier) and changes whose signature spans several lines. The ADR fixes the detection. The agent classifies each candidate per FR-16, with `file:line` evidence, and candidates classified otherwise go to Worth a look. | public API change |

*Example*: after removing the six spurious references, `check.md` shows `Ca
Paramore.Brighter.Extensions.DependencyInjection` 16 → 10, and every target is `MET`. If `tasks.md` is
complete, no MS-1…MS-8 finding fires.

#### Re-running a step

**FR-26 — Re-running any command whose artefact already exists has a stated effect.**

| Command | State | Effect |
|---|---|---|
| `/refactor:modules-survey` | any | Runs again, overwrites `.work/modules/survey-record.json` and `.work/modules/survey.md`, and writes nothing tracked. |
| `/refactor:modules-suggest` | any | Creates a new spec directory. It never touches an existing one. In form (a) it overwrites `.work/modules/suggest-record.json`. |
| `/refactor:modules-evaluate` | `tasks.md` present with a top-level task checkbox line (the form `/spec:tasks` writes) in state `[x]`, in any state | Stops with `Spec {dir} has implemented tasks, so its baseline cannot be re-measured. Start a new modules spec with /refactor:modules-suggest.` and changes nothing. This check runs before the rows below, because a re-open is for work not yet implemented. It guards against forgetting, not against deliberate removal: a user who removes `tasks.md` has chosen to re-measure. A `tasks.md` whose tasks are all `[ ]`, including the Phase N tasks that FR-24 appends, does not trigger it. These stops run before FR-15's clean-tree check. The rows below are checked on every evaluate run, whether or not `evaluation.md` exists; with `evaluation.md` absent and no row matching, the run is FR-15's first run. |
| `/refactor:modules-evaluate` | `.evaluation-approved` present | Stops with `Spec {dir}'s evaluation is approved and requirements.md was written from it. Remove .evaluation-approved, .requirements-approved and requirements.md, and .design-approved, .adr-list, tasks.md, .tasks-approved, after.json, check.md and .current-gear if present, to re-open it. Then run /refactor:modules-evaluate again; once requirements are approved, /refactor:modules-design replaces the ADRs built on it.`, and changes nothing. |
| `/refactor:modules-evaluate` | `requirements.md` present, no `.evaluation-approved` | Stops with `Spec {dir} has a requirements.md drafted from the previous evaluation. Remove it to re-run evaluate.`, and changes nothing. |
| `/refactor:modules-evaluate` | no `.evaluation-approved`, no `requirements.md`, and any of `.requirements-approved`, `.design-approved`, `.adr-list`, `tasks.md`, `.tasks-approved`, `after.json` or `check.md` present | Stops with `Spec {dir} still has files that depend on the evaluation: {the files present}. Remove them to re-run evaluate.`, and changes nothing. |
| `/refactor:modules-evaluate` | `evaluation.md` present, and none of the files named in the rows above | Re-measures and replaces `baseline.json` and `evaluation.md`, and prints `Replaced the previous evaluation (verdict {previous verdict}).` |
| `/refactor:modules-approve` | `.requirements-approved` present, `requirements.md` absent, whether or not `.evaluation-approved` is present | Stops with `Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`, asks no question, and changes nothing. This check runs before the approve rows below. |
| `/refactor:modules-approve` | `evaluation.md` and `baseline.json` present, and the SHA-256 of `baseline.json` differs from the digest on `evaluation.md`'s `**Record**` line, or that line is absent, whatever the markers' state | Stops with `Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate to evaluate the current record. Nothing was written.`, where `{recorded}` is the digest on the `**Record**` line, or `none` when the line is absent, and `{current}` is the computed digest. It asks no question and changes nothing. This check runs after the leftover-marker row and before the approve rows below. |
| `/refactor:modules-approve` | `.evaluation-approved` present, `.requirements-approved` absent, `requirements.md` absent | Contract row 3: produces `requirements.md` and asks the second question. It does not ask the first question or write a second provenance line for `evaluation`. |
| `/refactor:modules-approve` | `requirements.md` present, `.evaluation-approved` absent, `.requirements-approved` absent | Contract row 2: asks the first question (with the advisory warning when the verdict is not `GO`), approves `evaluation`, then asks the existing-artefact question (`Approve as is`, `Regenerate` or `Cancel`). It regenerates only on `Regenerate`. |
| `/refactor:modules-approve` | `requirements.md` present, `.evaluation-approved` present, `.requirements-approved` absent | Contract row 4: asks the existing-artefact question only. |
| `/refactor:modules-approve` | `.requirements-approved` present, `requirements.md` present, `.evaluation-approved` absent | Contract row 5: asks the first question and approves `evaluation`. It never touches `requirements.md`. |
| `/refactor:modules-approve` | both markers present, `requirements.md` present | Contract row 5: runs the closing instructions (the next-step line) and writes nothing. |
| `/refactor:modules-design` | `.requirements-approved` present, `requirements.md` absent | After FR-1's route-report precondition, stops with the same message as approve's leftover-marker row, `Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`, and changes nothing. This check runs before the design rows below. |
| `/refactor:modules-design` | an interrupted re-open: every ADR it replaces has a replacement, and a frontmatter, `.adr-list` entry, supersession or sibling-map row is still pending | Asks no question, completes what is pending, including the index, prints the next-step line and stops (FR-22). A stale index alone does not count: the command regenerates it and goes on to the rows below. This check runs before the two design rows below. |
| `/refactor:modules-design` | ADRs in `.adr-list` | Adds an ADR for the given distinct focus (FR-22). It never overwrites an ADR named in `.adr-list`. |
| `/refactor:modules-design` | `.adr-list` absent, ADRs link to this spec's `requirements.md` | Asks `Replace all` or `Cancel`, and writes nothing on `Cancel`. On `Replace all`, writes one replacement per ADR that is not already `Superseded` and has no replacement yet, each with the line `Supersedes [{id}]({id}.md).` in its `## Status`, writes a new `.adr-list` naming only the replacements, and supersedes each replaced ADR (FR-22). |
| `/refactor:modules-tasks` | `tasks.md` present, `.tasks-approved` present | Stops with `Spec {dir}'s tasks.md is approved; it will not be regenerated.` |
| `/refactor:modules-tasks` | `tasks.md` present, not approved | Asks whether to replace it or cancel. It replaces only on confirmation. |
| `/refactor:modules-check` | `check.md` and `after.json` present | Overwrites both in place. It appends to `tasks.md` only on approval (FR-24). |

**FR-27 — The flow meets the starter contract.**
The flow satisfies checks C1 to C10 of the spec
README's *Starter commands* section. In particular: the route-following commands (`evaluate`,
`approve`, `design`, `tasks`) carry the route instructions, and the closing instructions when their
write changes `next`; `/refactor:modules-approve` carries the gate run contract, the sub-flow
instructions and the provenance commands; `design` has its sub-flow in the approval table; the new
kind `evaluation` has a row in `.claude/flows/approvals.md`; and the flow ships resolver fixtures that
cover every step approved and unapproved (NFR-7). For check C5a, `/refactor:modules-evaluate` writes
`baseline.json` on every run that passes its stop checks, `evaluation.md` on each such run whose draft passes the main agent's
checks, and `suggestion.md` only on Accept reshape; the starter
writes the first `suggestion.md`; and no producer writes a file outside its step's Artefacts cell. The flow edits no `/spec:*` command file. It deviates from the literal check in that README's starter
rule: `git diff --stat $(git merge-base HEAD master) -- .claude/commands/spec/` shows exactly one file,
`spec_text_tests.cs`, whose registrations (NFR-4) the statement checks C6 and C7 require, and that is the
only accepted exception. The README's rule is written for uncommitted work. Against the merge-base it
applies to a committed branch.

### Non-functional Requirements

**NFR-1 — The measurement record is deterministic.**
Two runs over byte-identical trees produce byte-identical records, whatever the current directory,
the clone path, the machine, the time, the locale or the order in which the file system enumerates
files. To meet this, the record:

- contains no timestamp, absolute path, machine or user name, or commit sha
- uses repository-relative `/` paths
- sorts every list ordinally by a stated key
- formats every number with the invariant culture and the rounding stated in FR-6 and FR-8
- uses LF line endings

The survey's candidate list and `check.md`'s comparison and targets tables are deterministic
functions of the record(s). The prose sections of `evaluation.md`, the module cards' Decision hidden
fields, FR-16 classifications and MS-8 are judgement, and the documents say so in a single line where
those sections appear.

**NFR-2 — Lexical analysis is sufficient, but it must meet stated precision.**
The measurement need not use Roslyn or a semantic model (C-8). It must correctly handle every case
the NFR-7 fixtures exercise:

- line, block and XML doc comments
- regular, verbatim, raw (`"""`) and interpolated string literals, including braces inside
  interpolation holes, and character literals
- block and file-scoped namespaces, including nested namespace blocks
- attribute lists, including on separate lines
- generic type parameter lists and constraints
- primary constructors (`public abstract partial class RelationDatabaseOutbox(…)`)
- `record class`/`record struct`, `readonly`/`ref`/`file`/`static`/`sealed`/`abstract`/`partial`
  modifiers in any order
- nested types at any depth

Its known limitations (C-9) are documented in `.claude/commands/refactor/README.md` and are not defects.

**NFR-3 — Each command writes only what it is stated to write.**

| Command | Writes |
|---|---|
| `/refactor:modules-survey` | nothing tracked: only `.work/modules/survey-record.json`, `.work/modules/survey.md` and, when absent, `.work/.gitignore` (FR-3) |
| `/refactor:modules-suggest` | the new spec directory, its `README.md`, `suggestion.md`, `.flow` and its creation record, optionally `.issue-number`, and `specs/.current-spec`; in form (a), `.work/modules/suggest-record.json` and, when absent, `.work/.gitignore`; on `Delete`, it removes `.work/modules/` (FR-14) |
| `/refactor:modules-evaluate` | `baseline.json` and `evaluation.md`; on Accept reshape, also `suggestion.md` |
| `/refactor:modules-approve` | `.evaluation-approved`, `requirements.md` and `.requirements-approved` (each marker with a provenance line) |
| `/refactor:modules-design` | the ADR, sibling ADRs' maps, `docs/adr/index.md`, `.adr-list`; any superseded ADR, per `/spec:design`. The marker is written by `/spec:approve design` |
| `/refactor:modules-tasks` | `tasks.md`. The marker is written by `/spec:approve tasks` |
| `/refactor:modules-check` | `after.json`, `check.md`, and `tasks.md` (append only, on approval); in the working directory, `.work/modules/api-candidates.json` and, when absent, `.work/.gitignore` (FR-25). `/refactor:smells`, which it invokes, makes its own writes |

Files under the working directory (FR-3) are not writes in this sense: `.work/` ignores itself, so `git status --porcelain` never shows them. No command writes under `src/` or `tests/`. No command commits. Branch creation happens only when the
user accepts the offer in FR-14.

**NFR-4 — The flow runs on the slip model and modifies no existing command.**
Across this spec's implementation, no existing command file (`*.md`, other than the README listed below) in `.claude/commands/spec/`,
`.claude/commands/refactor/`, `.claude/commands/adr/`, `.claude/commands/bugfix/` or
`.claude/commands/tdd/` is modified or deleted, and `/spec:new` is untouched. Existing files that the
flow does edit are exactly these, and no edit removes an existing entry or line of meaning (a
registration in `spec_text_tests.cs` may extend an existing line, because a registration is a one-line
list of the files that carry a copy):

- `.claude/flows/approvals.md`: the `evaluation` row
- `.claude/commands/spec/spec_text_tests.cs`: registrations for the copies of the `/spec` routing texts
  that the flow's commands carry, and for the flow's own canonical texts, kept in the refactor README's
  flow section, and their copies (`resolve_route_tests.cs` needs no edit, because fixtures are
  discovered)
- `.claude/commands/refactor/README.md`: the flow's section (NFR-6)
- `.claude/commands/README.md`: the catalogue entry (NFR-6)
- `.claude/settings.json`: the three allow-list entries (NFR-6)

Every other change is an added file: the seven commands, the measurement script and its test script, the
API diff script and its test script, the flow definition and its fixtures. The root `.gitignore` is not edited: the working directory ignores
itself (FR-3). A modules spec's `requirements.md`, ADRs and `tasks.md` are accepted by:

- `/spec:review requirements|design|tasks|code`
- `/spec:approve design|tasks`
- `/spec:implement`, `/spec:ralph-implement` and `/spec:gear`
- `/spec:status`, which names the modules producers as next steps
- `/spec:show-me`, including `show_me_facts.cs` counting its declared ids and task tags

Each accepts them with no error that a feature spec would not also produce. `/spec:design` and
`/spec:tasks` run on a modules spec stop with the "Another producer" message and write nothing.
The resolver reports the modules slip as valid and not tampered at every step, and
`resolve_route_tests.cs` and `spec_text_tests.cs` pass with this flow's fixtures and registrations.

**NFR-5 — Sub-agent and model policy follows the spec family's convention.**

- `/refactor:modules-evaluate`'s analysis, `/refactor:modules-approve`'s `requirements.md` drafting,
  `/refactor:modules-design`'s ADR drafting and `/refactor:modules-tasks`' task drafting each run in a
  read-only planning sub-agent on the model `.claude/commands/refactor/README.md`'s policy table names, as the equivalent
  `/spec:*` commands do. Each returns text, and the main agent validates and writes it.
- `/refactor:modules-check`'s MS-8 classification and its report run in the main agent, as
  `/refactor:smells` does.
- `/refactor:modules-survey` and `/refactor:modules-suggest` delegate counting to the script and run no sub-agent.
- All `AskUserQuestion` calls, and the gate, are in the main agent. Sub-agents never prompt.
- `.claude/commands/refactor/README.md` carries a model-policy table for the family, in the form of
  `.claude/commands/spec/README.md`'s.

**NFR-6 — Convention conformance.**

- Each command file has front matter with `allowed-tools`, `description` and, where it takes
  arguments, `argument-hint`.
- `.claude/commands/refactor/README.md` gains the one section that documents the flow, every command, the
  measurement script and the API diff script (what each emits, how it is invoked, and that users do not
  invoke it directly) and the known limitations. The routing texts stay canonical in `.claude/commands/spec/README.md`, and the
  flow's commands carry identical copies (FR-27). The flow's own shared texts are canonical in this
  section, and the commands carry identical copies of them too.
- `.claude/commands/README.md` gains a catalogue entry.
- `.claude/settings.json` gains exactly three allow-list entries, so that the commands run without a
  permission prompt: the measurement-script entry, following the existing
  `Bash(dotnet run .claude/commands/spec/show_me_facts.cs -- specs/:*)` precedent, the API diff script
  entry
  `Bash(dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*)` for check's MS-8
  (FR-25), and the exact rule `Bash(rm -rf .work/modules)`, with no `:*`, for suggest's removal of the
  working directory (FR-14).
- Each script and its test script are committed with the file mode their invocation requires.

**NFR-7 — The measurement script has a sibling test script, run against tracked fixtures.**
A test script beside the measurement script, with no test framework and no project, invokes it
against fixture trees tracked under `.claude/test-fixtures/modules/`. Fixture project files are tracked
under a name that is not `*.csproj`, and the test script copies each tree into a fresh, uniquely named
directory under `.work/tests/` at the repository root, restoring the project-file names and generating
the cases git cannot keep (`bin/`, `obj/`, CRLF, BOM), before it measures the copy, and deletes the copy
afterwards. Neither this test script nor the API diff script's test script (FR-25) uses the operating
system's temporary directory: each builds every copy and scratch repository under `.work/tests/`, and
creates `.work/.gitignore` holding `*` when it is absent (FR-3). `.work/tests/` is separate from
`.work/modules/`, so suggest's removal of the working directory never touches a materialised copy or scratch repository. The test
script asserts on fields of the records, prints each failed assertion, and exits non-zero if any assertion fails. The fixtures must not be
reachable from `Brighter.slnx` or from any CI build. The ADR names the fixtures. At minimum they exercise these behaviours, and the flow's resolver fixtures (FR-27) are separate:

| Fixture | Asserted |
|---|---|
| `graph` | edges (A, B), (B, C), (A, C) and isolated D; Ce, Ca, Ca_tests, I (including null), edge count 3, CT 6; duplicate references and mixed separators counted once; a `Condition`ed reference counted; a reference to a test project recorded as external |
| `faults` | cycle `[A, B]`; unresolved `..\Gone\Gone.csproj` with its line; an `$(…)` include; an unparseable project file; outcome success |
| `no-src` | no-modules outcome; no record written |
| `types` | public, no-modifier, `internal`, `file`, nested public inside internal (not counted), a type in a comment and in a raw string (not counted), a partial public type split across two files (counted once), `Foo` and `Foo<T>` (two identities), `record struct`, enum, delegate, interface, a primary-constructor class, block and file-scoped namespaces; files under `bin/`, under `obj/`, `.g.cs` and `<auto-generated` excluded; exact public and internal counts and % public, including null |
| `marker` | each accepted marker form detected; `Advanced`, a commented marker and a member-level marker not detected |
| `seams` | hook count across modifier orders; `private protected virtual` not counted; deriving module detected through the first base-list entry |
| `tests` | FR-11 counts, including an `internal` concrete class constructed in a test, `new T<…>(`, whitespace before `(`, a `new TBuilder(` near-miss, and a commented occurrence |
| `ivt` | the attribute, an MSBuild item, and a doc-comment mention (not counted) |
| `candidates` | one positive and one near-miss per FR-13 kind, at each threshold boundary (Ca 9 against Ca 10, % public raw below 79.95, recorded 79.9, against raw 79.95 up to below 80.0, recorded 80.0, 9 against 10 hooks, 19 against 20 files) |
| `determinism` | two runs, one from a different current directory, produce byte-identical output |

**NFR-8 — Works offline.**
The survey, the evaluation's measurement and the check run with no network access. Only FR-14's issue
form uses `gh`. The API diff script (C-8) runs offline once `Microsoft.CodeAnalysis.CSharp` at the pinned version is in the local NuGet package cache. Any machine that has restored the repository's solution has it, and the README says so. On a machine with an empty cache, the script's first run restores the package and needs the network once.

**NFR-9 — Bounded run time.**
On the repository at the time of acceptance (95 modules, 38 test projects), with the .NET file-based
app already compiled once, one measurement run completes in under 60 seconds on a developer machine.

**NFR-10 — Traceable claims.**
Every count in `evaluation.md` and `check.md` is a field of a named record. Every other factual claim
cites a `file:line`. Every module card's Allowed dependencies entry names a module that exists in the
baseline record or is created in `## Moves`.

**NFR-11 — No product change.**
This spec adds or changes nothing under `src/` or `tests/`, and it adds no project to `Brighter.slnx`.

### Constraints and Assumptions

- **C-1** Module = assembly (the owner's decision in #4659). Namespaces are not bound to assemblies.
  This is why types can move between assemblies with `[TypeForwardedTo]` while their namespaces stay
  unchanged.
- **C-2** `InternalsVisibleTo` is never acceptable, for tests or between production assemblies.
  Needing it means the boundary is in the wrong place (option B in #4659). The repository currently
  has 0 occurrences (FR-12).
- **C-3** Public API is fixed between versions, with the single exception of
  `[EditorBrowsable(EditorBrowsableState.Never)]`-marked types (the owner's decision). The repository
  currently has no marked types, so every public type is unmarked at baseline.
- **C-4** `[TypeForwardedTo]` needs the origin assembly to reference the destination, so a split of
  core raises core's Ce above 0 and gives the new module Ca ≥ 1. Targets must anticipate this. The
  repository signs assemblies with `Brighter.snk`, and core targets `netstandard2.0`. A destination
  must be signed the same way and must target at least the origin's frameworks. The origin's
  frameworks come from an MSBuild property (`Paramore.Brighter.csproj` uses `$(BrighterTargetFrameworks)`),
  which FR-3 does not evaluate, so for a new destination FR-15 states a requirement on the design.
- **C-5** MSBuild refuses `ProjectReference` cycles, so a move that needs one cannot build. This is
  why FR-15's cycle finding rules out `GO`.
- **C-6** Spec ids are not unique in this repository (`0002-*` occurs three times). FR-14 numbers a
  new spec by the numbering rule in `/spec:new`: one above the highest four-digit-prefixed directory.
- **C-7** The owner's decision attaches the marker to a **type**. Whether a member-level marker
  releases that member alone is not decided (Additional Context, open question 2). Until it is, a
  member-level marker releases nothing.
- **C-8** Mechanism is a design decision.
  - **The measurement script** is lexical (NFR-2). Roslyn is not an option for it, because FR-3 forbids package references.
  - **The API diff script (MS-8)** parses with Roslyn's syntax API. It references `Microsoft.CodeAnalysis.CSharp` at the version `Directory.Packages.props` pins, and no other package. It builds syntax trees only: no compilation, no semantic model and no project evaluation. Every member's key and text come from the syntax tree, not from hand-written parsing rules. The ADR decides how the package is referenced and which `#if` branches are parsed. The API diff script's known limitations are listed in `.claude/commands/refactor/README.md` and are not defects.
- **C-9** Known lexical limitations, which are accepted and documented:
  - `#if` branches are not evaluated, so both branches are read
  - `<Compile Include>` linked files are not attributed to the linking project
  - target-typed `new(…)` is not counted by FR-11
  - name-based matching (FR-10, FR-13's `spurious-reference` and `test-pinning`) can match a
    same-named type in another namespace
  - nothing under `samples/` is measured
- **C-10** The .NET SDK version that `show_me_facts.cs` already requires for file-based apps is
  available wherever these commands run.
- **C-11** The slip rules bind this flow: one producer per step (R5), a gate approves the step before
  the one it produces (R9, R10), the last step is `tasks` with `.tasks-approved` (R13), and the hand-off
  is `/spec:implement` (R14). `evaluation` is the flow's only new artefact kind.
- **C-12** `.tasks-approved` freezes `tasks.md`'s content. Like `/refactor:smells`, `/refactor:modules-check`
  appends after approval only with the user's explicit consent, and it tells the user that an
  appended phase is not covered by the earlier approval.

### Out of Scope

- **Performing any refactoring** — A–F from #4659 or any other. This spec delivers the tooling only.
  The first real run of the flow is a separate spec.
- **Adopting `Microsoft.CodeAnalysis.PublicApiAnalyzers`**, or adding `PublicAPI.Shipped.txt` and
  `PublicAPI.Unshipped.txt` files. Their adoption is a decision for the refactorings this flow will
  run (D.1). Until then, FR-16 classification and MS-8 rely on the records and the diff.
- **Adding an analyzer rule** that warns consumers about marked types (D.2).
- **Changing any existing `/spec:*`, `/refactor:*`, `/adr:*`, `/bugfix:*` or `/tdd:*` command**, including
  `/refactor:smells`' Brighter Calibration (see Additional Context).
- **Per-module README cards under `src/`.** The flow writes module cards only into `evaluation.md` and
  the ADRs. Whether to also write them beside each assembly is an open question.
- **Architecture tests or CI checks** of Ca/Ce (the "rules that can be executed" in #4659's *Helping
  agents* section). The measurement script could feed them later. It is not wired into CI here.
- **Measuring `samples/`**, NuGet package graphs beyond `ProjectReference`, or `PackageReference`
  coupling.
- **A `--flow` switch on `/spec:new`**, or any change to it. The flow ships its own starter.
- **A `--force` override** of the gate or of any precondition.
- **Tracking measurements across specs** (a dashboard or trend file). Each spec records its own
  baseline and after records.

## Acceptance Criteria

**AC-1** *(FR-1, NFR-6)* **Given** the delivered files, **when** `.claude/commands/refactor/`
is listed, **then** it contains `modules-survey.md`, `modules-suggest.md`, `modules-evaluate.md`,
`modules-approve.md`, `modules-design.md`, `modules-tasks.md`, `modules-check.md`, the measurement
script and its test script. `.claude/flows/refactor-modules.flow` exists and `approvals.md` has a row for
kind `evaluation`. Each command file has front matter with `allowed-tools` and `description`, and
`argument-hint` where it takes arguments. `.claude/commands/README.md` lists the family.

**AC-2** *(FR-2, FR-1)* **Given** `specs/.current-spec` is absent, **when** `/refactor:modules-evaluate`,
`/refactor:modules-approve`, `/refactor:modules-design`, `/refactor:modules-tasks` or
`/refactor:modules-check` runs, **then** it prints the resolver's stop message recommending
`/spec:switch`, and `git status --porcelain` is unchanged.

**AC-3** *(FR-2)* **Given** `specs/.current-spec` holds `0037-show-me`, **when** `/refactor:modules-evaluate`
runs, **then** it prints `Spec 0037-show-me is on flow feature, not refactor-modules. …` and creates
or modifies no file. **Given** the same active spec, **when** `/refactor:modules-design`, `/refactor:modules-tasks`,
`/refactor:modules-approve` or `/refactor:modules-check` runs, **then** each prints the same message, not the route report's "Another
producer" or "Not on the route" text.

**AC-4** *(FR-1)* **Given** a modules spec in each state below, **when** the command runs, **then** it
prints the stated message and `git status --porcelain` is unchanged:

- `requirements` not approved: `/refactor:modules-design` prints the route report's precondition
  message for step `design`
- `design` not approved: `/refactor:modules-tasks` prints the route report's precondition message for
  step `tasks`
- an evaluation artefact absent (`evaluation.md` or `baseline.json`): `/refactor:modules-approve` prints
  the artefacts-missing message
- no baseline record: `/refactor:modules-check` prints `Spec {dir} has no baseline record. Run
  /refactor:modules-evaluate first.`
- no target listed: `/refactor:modules-check` prints `Spec {dir}'s evaluation lists no targets. Run
  /refactor:modules-evaluate first.`

**AC-5** *(FR-27, NFR-4)* **Given** a modules spec, **when** `/spec:design` or `/spec:tasks` runs,
**then** it prints the "Another producer" message naming `/refactor:modules-design` or
`/refactor:modules-tasks`, and writes nothing. **Given** the gate has approved `requirements`,
**when** `/spec:status` runs, **then** its next step is `/refactor:modules-design`.

**AC-6** *(FR-27)* **Given** the flow's fixtures and registrations, **when** `resolve_route_tests.cs` and
`spec_text_tests.cs` run, **then** both exit 0 with this flow's cases included, and the
resolver reports the slip valid and not tampered at every step, approved and unapproved.

**AC-7** *(FR-3, FR-13, NFR-7)* **Given** the `no-src` fixture, **when** the measurement script runs
over it, **then** it ends in the no-modules outcome and writes no record. **Given** a survey run whose
root has no `src/*/*.csproj`, **then** it prints `No src modules found: {root}/src/*/*.csproj matched
nothing.`

**AC-8** *(FR-3)* **Given** a missing root argument or an unrecognised option, **when** the script
runs, **then** it ends in the usage-error outcome, with a status different from success and no
modules, and writes nothing.

**AC-9** *(FR-4, FR-6)* **Given** the repository tree at acceptance, **when** the script runs, **then**
the record shows:

- `Paramore.Brighter` with Ce 0, Ca 76 and I 0.00
- `Paramore.Brighter.Extensions.DependencyInjection` with Ca 16
- `Paramore.Brighter.Core.Tests` referencing 8 src modules
- CT equal to 2 × the edge count

**AC-10** *(FR-6, NFR-7)* **Given** the `graph` fixture, **when** the script runs, **then**:

- the edge count is 3 and CT is 6
- I(A) = 1.00, I(B) = 0.50, I(C) = 0.00 and I(D) = null
- A reference written twice with `\` and `/` separators yields one edge
- A `Condition`ed reference yields an edge
- A reference to a test project is recorded as external and adds no edge

**AC-11** *(FR-5, NFR-7)* **Given** the `faults` fixture, **when** the script runs, **then** the
outcome is success and the record holds:

- the cycle `[A, B]`
- an unresolved fault naming `src/B/B.csproj`, its 1-based line and `..\Gone\Gone.csproj`
- an unevaluated-property fault
- an unparseable fault for the malformed project file, which is still listed as a module with no
  references

**AC-12** *(FR-7, FR-8, NFR-2, NFR-7)* **Given** the `types` fixture, **when** the script runs,
**then** the public and internal counts and identities equal the fixture's hand-computed
expectations. Specifically:

- the nested type, the commented type and the raw-string type are absent
- the two-file partial counts once
- `Foo` and `Foo`1` are both present
- `file class` and the no-modifier class are internal
- files under `bin/`, under `obj/`, `.g.cs` files and files with an `<auto-generated` header
  contribute nothing
- a module with no types reports % public null

**AC-13** *(FR-8)* **Given** a module with 450 public and 33 internal top-level types, **when** % public
is computed, **then** it is `93.2`.

**AC-14** *(FR-8)* **Given** the repository tree, **when** the script runs, **then** the record contains
`Paramore.Brighter.CommandProcessor` once, as public, and `Paramore.Brighter.OutboxProducerMediator`2`
as public.

**AC-15** *(FR-9, NFR-7)* **Given** the `marker` fixture, **when** the script runs, **then** each
accepted form, including qualified, `…Attribute`, combined-list and second-partial forms, marks its
type. `EditorBrowsableState.Advanced`, a marker inside a comment, and a member-level marker leave
their types unmarked.

**AC-16** *(FR-10)* **Given** the repository tree, **when** the script runs, **then**
`Paramore.Brighter.RelationDatabaseOutbox` has hook count 73, and its deriving modules include
`Paramore.Brighter.Outbox.MsSql`, `.MySql`, `.PostgreSql` and `.Sqlite`. **Given** the `seams`
fixture, **then** `private protected virtual` members are not counted, and `abstract protected` and
`protected abstract` are both counted.

**AC-17** *(FR-11, NFR-7)* **Given** the repository tree, **when** the script runs, **then** the file counts
for `Paramore.Brighter.OutboxProducerMediator`2` and `Paramore.Brighter.CommandProcessor` are 136 and 228.
**Given** two public classes with the same simple name in different modules, **then** each receives the
same count.  **Given**
the `tests` fixture, **then** `new CommandProcessorBuilder(` and a commented `new CommandProcessor(`
are not counted, and `new OutboxProducerMediator<A, B>(` and `new CommandProcessor (` are counted, and an
`internal` concrete class constructed in a test receives a count.

**AC-18** *(FR-12, NFR-7)* **Given** the repository tree, **when** the script runs, **then**
`InternalsVisibleTo` total is 0. **Given** the `ivt` fixture, with
`[assembly: InternalsVisibleTo("X")]`, `<InternalsVisibleTo Include="X" />` and a doc-comment
mention, **then** exactly 2 occurrences are recorded, with their paths and lines.

**AC-19** *(NFR-1, NFR-7)* **Given** an unchanged tree, **when** the script runs twice, once from the
repository root and once from another current directory with the same root argument, **then** the
two records are byte-identical and contain no absolute path, timestamp or commit sha.

**AC-20** *(FR-13)* **Given** the repository tree, **when** `/refactor:modules-survey` runs, **then** the report
contains:

- the shape table sorted by Ca descending, with `Paramore.Brighter` first
- the totals
- `No graph faults.` (or the faults)
- candidates including `hub-module:Paramore.Brighter`,
  `public-by-necessity:Paramore.Brighter.AmbientScopeSuppression`,
  `inheritance-seam:Paramore.Brighter.RelationDatabaseOutbox`,
  `test-pinning:Paramore.Brighter.OutboxProducerMediator`2` and
  `spurious-reference:Paramore.Brighter.Outbox.MsSql->Paramore.Brighter.Extensions.DependencyInjection`
- exactly seven `duplicated-module` candidates

It contains no `hub-module:Paramore.Brighter.Extensions.DependencyInjection`. The thresholds and the
phrase list are printed.

**AC-21** *(FR-13, NFR-7)* **Given** the `candidates` fixture, **when** the survey candidates are
computed, **then** each kind's positive case is listed and each near-miss (Ca 9, % public raw below 79.95 (recorded 79.9), 9
hooks, 19 files, a reference that is actually used) is not.

**AC-22** *(FR-13, NFR-3)* **Given** any tree, **when** `/refactor:modules-survey` runs, **then** `git status
--porcelain` is byte-identical before and after.

**AC-23** *(FR-14)* **Given** `0040` is the highest spec id, **when**
`/refactor:modules-suggest spurious-reference:Paramore.Brighter.Outbox.MsSql->Paramore.Brighter.Extensions.DependencyInjection`
runs, **then**:

- `specs/0041-modules-{slug}/` is created, with `README.md`, `suggestion.md`, `.flow` and its creation
  record, and the resolver reports flow `refactor-modules`, valid, not tampered
- `suggestion.md` has Statement, Kind `spurious-reference`, Source equal to the id, Modules (MsSql
  `origin` `existing`; `Paramore.Brighter.Extensions.DependencyInjection` `affected` `existing`), Decision hidden, and Evidence naming the
  `ProjectReference` line
- `specs/.current-spec` holds the new directory name
- the branch `spec/modules-{slug}` is offered

**AC-24** *(FR-14)* **Given** a survey without the candidate `hub-module:Paramore.Brighter.Mediator`,
**when** `/refactor:modules-suggest hub-module:Paramore.Brighter.Mediator` runs, **then** it prints `Candidate
'hub-module:Paramore.Brighter.Mediator' is not in the current survey. …` and creates no spec directory.

**AC-25** *(FR-14)* **Given** the free text `move FeatureSwitch from Paramore.Brigher to a new
Paramore.Brighter.FeatureSwitch`, **when** `/refactor:modules-suggest` runs, **then** it stops with
`'Paramore.Brigher' is not a src module …` and creates no directory. **Given** the same text with
`Paramore.Brighter`, **then** `Paramore.Brighter.FeatureSwitch` is accepted as a `new` destination.

**AC-26** *(FR-14)* **Given** a suggestion naming `Paramore.Brighter.Mediator` as a **new**
destination, **when** `/refactor:modules-suggest` runs, **then** it asks whether the user meant the existing
module, before creating anything.

**AC-27** *(FR-14)* **Given** `/refactor:modules-suggest #4659`, **when** the issue is read, **then** the user
is asked to choose one move from the issue's options, and the created spec's `.issue-number` holds
`4659`. **Given** `gh` is unauthenticated, **then** the command prints `Could not read issue #4659:
{reason}.` and creates nothing.

**AC-28** *(FR-14)* **Given** an empty argument, **when** `/refactor:modules-suggest` runs, **then** it prints
the usage line and creates nothing.

**AC-29** *(FR-15)* **Given** no FR-26 stop condition and an uncommitted edit under `src/`, **when** `/refactor:modules-evaluate` runs,
**then** it prints `Evaluate measures the baseline on a clean tree; …` and changes nothing.

**AC-30** *(FR-15, FR-17, FR-19, NFR-10)* **Given** a modules spec created by `/refactor:modules-suggest`
from the free text "remove the six spurious outbox → DependencyInjection references", naming all six outbox modules, **when** `/refactor:modules-evaluate` runs on a clean tree, **then**:

- `baseline.json` is written
- `evaluation.md` has the ten H2 sections in FR-15's order
- `## Baseline` names the `HEAD` sha and `Paramore.Brighter.Extensions.DependencyInjection` Ca 16
- `## Public API impact` is the single word `none`
- `## Package dependency impact` lists six packages, each `release note required`
- `## Module cards` holds one card per touched module, which is the six outbox modules and
  `Paramore.Brighter.Extensions.DependencyInjection`, with all six fields, and no card's Allowed
  dependencies lists the DependencyInjection module for an outbox
- `## Targets` includes `Ca Paramore.Brighter.Extensions.DependencyInjection = 10`,
  `InternalsVisibleTo total = 0` and `cycles total = 0`

**AC-31** *(FR-16)* **Given** the five example impacts in FR-16, **when** they are classified, **then**
they are, in order: `unmarked-break`, `unmarked-break`, `addition`, `forwarded-move`, and `marking`
together with `unmarked-break`.

**AC-32** *(FR-20)* **Given** an evaluation with at least one `unmarked-break`, a required
`InternalsVisibleTo`, a cycle finding, a narrower destination framework, a `No facade path —
design gap`, or a type the Statement lists, alone or in a group, that the baseline record does not hold, **when** the verdict is issued, **then** it is `RESHAPE` or `NO-GO`, never `GO`.

**AC-33** *(FR-20)* **Given** the suggestion "make `AmbientScopeSuppression` internal and give
`Paramore.Brighter.ServiceActivator` `InternalsVisibleTo`", **when** it is evaluated, **then** the
verdict is `NO-GO` or `RESHAPE`, and a `RESHAPE` names a move that needs no `InternalsVisibleTo`.

**AC-34** *(FR-20, FR-21)* **Given** a `GO` verdict, **when** the user runs `/refactor:modules-approve`
and chooses **Approve** and then approves `requirements.md`, **then** `.evaluation-approved`,
`requirements.md` and `.requirements-approved` exist, each marker carries a provenance line, the
`evaluation` provenance line names `evaluation.md`, `baseline.json` and `suggestion.md`, and
`requirements.md` reads `**Evaluation verdict**: GO`. `/refactor:modules-design` then passes its
precondition.

**AC-35** *(FR-20, NFR-3)* **Given** any verdict, **when** the user chooses **Cancel** at the gate's first
question, **then** no marker and no `requirements.md` is written, the contract's declined message is
printed, and `git status --porcelain` is unchanged.

**AC-36** *(FR-20)* **Given** a `RESHAPE` verdict, **when** the user chooses **Accept reshape** in
`/refactor:modules-evaluate`, **then** `suggestion.md` holds the reshaped fields and a `## History`
section with the previous fields, and the analysis re-runs against the existing `baseline.json`, which is neither re-measured nor rewritten.
**Given** the re-run's draft still fails the main agent's checks after its one revision, **then** `suggestion.md` and
`evaluation.md` are unchanged and `baseline.json` is untouched.
**Given** a reshaped suggestion naming an existing module that is not a src module, **then** the command
stops with FR-14's message and `suggestion.md` is unchanged. **When** the user chooses **Keep as is**, **then**
the three files are unchanged and the command prints `Reshape not applied; …`.

**AC-37** *(FR-20, FR-21, FR-24)* **Given** a `NO-GO` verdict whose findings include an `unmarked-break`,
**when** the user runs `/refactor:modules-approve`, **then** the first question opens with a warning that
names `NO-GO` and lists that finding. **When** the user chooses **Approve**, **then** the gate completes as
in AC-34, `requirements.md` reads `**Evaluation verdict**: NO-GO — approved against this verdict on
{date}` straight after `**Linked Issue**`, and its `Bypassed findings` list names the `unmarked-break`
and its `evaluation.md` section. **When** `/refactor:modules-check` later runs, **then** `## Inputs` states
that the verdict was bypassed.

**AC-38** *(FR-26)* **Given** `.evaluation-approved` exists and neither `requirements.md` nor `.requirements-approved` does, **when**
`/refactor:modules-approve` runs, **then** it produces `requirements.md` and asks the second question
without a first question. **Given** `requirements.md` exists, `.evaluation-approved` exists and `.requirements-approved` does
not, **then** it asks `Approve as is`, `Regenerate` or `Cancel`, and rewrites `requirements.md` only on
`Regenerate`. **Given** `requirements.md` exists and neither `.evaluation-approved` nor `.requirements-approved` does,
**then** it asks the first question before the existing-artefact question.
**Given** both markers and `requirements.md` exist, **then** it prints the next-step line and changes nothing.

**AC-39** *(FR-21, NFR-4)* **Given** a `requirements.md` written by FR-21, **when** it is inspected,
**then**:

- its headings equal the template's
- every FR and NFR declaration is a bold lead-in
- the NFR set includes the five fixed invariants (and the release-note NFR when packages change)
- every FR and NFR is cited by at least one AC
- `show_me_facts.cs` counts at least one declared id in it

**AC-40** *(NFR-4)* **Given** a modules spec at each phase, **when** `/spec:review requirements`,
`/spec:review design`, `/spec:review tasks`, `/spec:status` and `/spec:approve design|tasks` run,
**then** each completes with no error that a feature spec would not produce, and `/spec:status` reports the phase markers,
the ADR statuses and the task progress.

**AC-41** *(FR-18)* **Given** the suggestion "hide `OutboxProducerMediator`2` behind the command
processor facade", **when** it is evaluated, **then** `## Tests that pin implementation` lists 136
files in one retargeting group, grouped by test project, and names `CommandProcessorBuilder` as the facade path, or states `No
facade path — design gap`, in which case the verdict is not `GO`.

**AC-42** *(FR-22)* **Given** `requirements` is approved, **when** `/refactor:modules-design` runs,
**then**:

- an ADR exists in `docs/adr/` with frontmatter whose `write_adr_metadata` checks pass
- `.adr-list` names it
- `docs/adr/index.md` is regenerated
- the ADR has the five FR-22 H4 subsections, and its `#### Type forwards` set equals `## Moves`'
  forwarded set

`/spec:approve design` then sets its status to `Accepted`.

**AC-43** *(FR-23)* **Given** an approved design whose evaluation lists 136 pinned files for a type
that becomes internal, **when** `/refactor:modules-tasks` runs, **then**:

- each of the 136 paths appears in exactly one task
- every such task precedes the task that narrows the type's visibility
- every task opens with one of the four tags
- every `TEST + IMPLEMENT` task carries `/tdd:test-first` and the `⛔` line

**AC-44** *(FR-23)* **Given** module cards whose Ports lists `IAmAnOutbox` but not
`OutboxProducerMediator`2`, **when** `tasks.md` is generated, **then** no task introduces a double of
`OutboxProducerMediator`2`.

**AC-45** *(FR-24, FR-25)* **Given** the six spurious references have been removed and every task is
checked, **when** `/refactor:modules-check` runs, **then**:

- the after record and `check.md` are written
- `## Comparison` shows `Paramore.Brighter.Extensions.DependencyInjection` Ca 16 → 10
- every target is `MET`
- `## Module smells` reports no MS-1…MS-8 finding
- `/refactor:smells` is invoked with the same scope argument

**AC-46** *(FR-24)* **Given** `tasks.md` has 3 of 12 tasks unchecked, **when** `/refactor:modules-check` runs,
**then** every `MET` and `MISSED` target outcome is `INTERIM` (a `FAULT` stays `FAULT`) and the line reads `Interim check: 3 of 12 tasks not
complete`.

**AC-47** *(FR-25)* **Given** a synthetic change set, **when** `/refactor:modules-check` runs, **then** each of
the following produces at least the named finding, with the setup stated so that no other
smell's rule fires on it (for example, no module card for A in the MS-5 case):

- adding `[assembly: InternalsVisibleTo("Paramore.Brighter.Core.Tests")]` → MS-1
- making an internal type public → MS-2
- adding a reference that is not in the card → MS-3
- adding a cycle → MS-4
- adding an edge (A, B) with I(B) > I(A) → MS-5
- leaving a test constructing a type made internal → MS-6
- changing a public type's namespace → MS-7, reported as a namespace change of Kind `public API
  change`
- deleting a public method of an unmarked interface, which has no access modifier on its line → MS-8
- adding an abstract member to an unmarked public class → MS-8
- changing a multi-line signature of a public method of an unmarked type → MS-8

**AC-48** *(FR-24)* **Given** an active modules spec with no `tasks.md`, **when** `/refactor:modules-check` finds module smells, **then** the add option is not offered. **Given** an active modules spec with `tasks.md` whose last phase is `## Phase 6`
and last task is 41, **when** the user chooses to add two module-smell findings, one structural and
one `public API change`, **then**:

- the exact text is shown first
- `## Phase 7: Module refactoring` is appended, after any phase `/refactor:smells` appended, with the provenance line
- tasks 42 (`STRUCTURAL`) and 43 (`DOC`) are added
- nothing is committed

**AC-49** *(FR-26)* **Given** `evaluation.md` and `requirements.md` exist and `.evaluation-approved` does not, **when**
`/refactor:modules-evaluate` runs, **then** it prints the stop message and changes nothing. **Given**
`.evaluation-approved` exists, **when** `/refactor:modules-evaluate` runs,
**then** it prints the re-open message and changes nothing. **Given** an unapproved evaluation with
verdict `NO-GO`, **when** it runs, **then** it replaces `evaluation.md` and `baseline.json`, and prints
`Replaced the previous evaluation (verdict NO-GO).` **Given** `tasks.md` has a top-level task line in state `[x]`, in any of the
states above, **when** it runs, **then** it prints the implemented-tasks stop message and changes nothing. **Given**
`.evaluation-approved` and a `tasks.md` whose tasks are all `[ ]`, **then** it prints the re-open message. **Given**
`.evaluation-approved` and `requirements.md` removed but `.requirements-approved` or `.adr-list`
left behind (while `.evaluation-approved` exists the re-open message comes first), **when** it runs, **then** it prints `Spec {dir} still has files that depend on the evaluation: …`, names the
leftover files, and changes nothing.

**AC-50** *(FR-26)* **Given** `tasks.md` and `.tasks-approved` exist, **when** `/refactor:modules-tasks` runs,
**then** it prints `Spec {dir}'s tasks.md is approved; it will not be regenerated.` and changes
nothing.

**AC-51** *(FR-14, FR-27)* **Given** a missing or invalid flow definition, **when**
`/refactor:modules-suggest` runs with any argument, **then** it stops before any measurement, `gh` call or
question, and creates nothing. **Given** a valid definition and a created spec, **then** it prints the
next-step line, before any branch offer, naming `/refactor:modules-evaluate`. **Given** the post-check reports a tampered or
invalid slip, **then** it prints the Post-check template and `specs/.current-spec` was written last.

**AC-52** *(FR-3)* **Given** the measurement script exits with a usage error, crashes, or `dotnet` is
missing, **when** `/refactor:modules-survey` runs, **then** it prints a tooling-fault message naming the
script and the outcome, writes no record, and `git status --porcelain` is unchanged.

**AC-53** *(FR-23)* **Given** `tasks.md` has just been written, **when** `/refactor:modules-tasks` ends,
**then** its last line is the next-step line from the route report and it contains no hand-written list of
commands.

**AC-54** *(FR-24)* **Given** a range scope, **when** `/refactor:modules-check` runs, **then** `check.md`'s
`## Inputs` says the measurement is of the working tree and the review is of the range. **Given** a paths scope in which no path lies under `src/` (FR-24), such as `tests/`, **when** `/refactor:modules-check` runs, **then** the API diff script does not run, `/refactor:smells` receives the same paths, and `## Inputs` holds the line `` - **MS-8 caveat**: No scope path lies under src/, so the API diff script did not run and MS-8 has no candidates. `` **Given** module
smells and `/refactor:smells` findings, **then** `check.md` is written first, `/refactor:smells` runs
second, and the scheduling question for module smells is asked last.

**AC-55** *(FR-26)* **Given** `tasks.md` exists and is not approved, **when** `/refactor:modules-tasks`
runs and the user chooses cancel, **then** `tasks.md` is unchanged. **Given** ADRs in `.adr-list`, **when**
`/refactor:modules-design` runs with a new focus, **then** a further ADR is added and no existing ADR is
modified. **Given** `check.md` and `after.json` exist, **when** `/refactor:modules-check` runs, **then**
both are overwritten.

**AC-56** *(FR-21)* **Given** an approved evaluation, **when** `requirements.md` is written, **then**
`## Additional Context` links `evaluation.md` and `baseline.json`, and incorporates the module cards.

**AC-57** *(NFR-4, FR-27)* **Given** this spec's implementation branch, **when** `git diff --name-status
$(git merge-base HEAD master) -- .claude` runs, **then** every `M` line is one of the five files NFR-4
lists, no diff removes an existing registration, row or section, and no `.md` command file in the five command directories shows `M` or
`D` except `.claude/commands/refactor/README.md`. Every `A` line is one of the seven commands, the
measurement script and its test script, the API diff script and its test script, the flow definition, or a fixture. `/spec:new` is unchanged, and `git diff --stat $(git merge-base HEAD master) -- .claude/commands/spec/` lists only `spec_text_tests.cs`.

**AC-58** *(NFR-5)* **Given** the command files, **when** they are read, **then** evaluate, approve,
design and tasks launch a read-only planning sub-agent on the model the README policy table names, and
every `AskUserQuestion` appears in main-agent steps only.

**AC-59** *(NFR-6)* **Given** `.claude/settings.json`, **when** it is diffed against `master`, **then**
exactly three allow-list entries are added, each either path-scoped to one of this flow's two scripts or
the one exact rule `Bash(rm -rf .work/modules)`, and each command's invocations of the measurement
script, check's invocation of the API diff script, and suggest's removal of `.work/modules`, run
without a permission prompt.

**AC-60** *(NFR-7)* **Given** the fixtures, **when** the test script runs, **then** it exits 0.
**Given** one fixture expectation altered to a wrong value, **then** it prints the failing assertion
and exits non-zero.

**AC-61** *(NFR-8)* **Given** no network access, **when** `/refactor:modules-survey` and the measurement step
of `/refactor:modules-evaluate` run, **then** both succeed.

**AC-62** *(NFR-9)* **Given** the repository at acceptance and a compiled script, **when** one
measurement run is timed, **then** it completes in under 60 seconds.

**AC-63** *(NFR-11, NFR-3)* **Given** this spec's implementation branch, **when** `git diff --stat
$(git merge-base HEAD master) -- src tests Brighter.slnx` runs, **then** the output is empty.

**AC-64** *(NFR-1)* **Given** a completed `evaluation.md` and `check.md`, **when** they are read,
**then** each judged section (Decision hidden, FR-16 classifications, MS-8) carries the single line
that marks it as judgement, and every count in either document matches a field of the named record
(NFR-10).

**AC-65** *(FR-19, FR-22, FR-24)* **Given** an evaluation whose `## Targets` holds `Ca
Paramore.Brighter.Extensions.DependencyInjection = 10`, **when** `/refactor:modules-design` writes its
ADR, **then** `#### Measurement targets` restates that row unchanged. **When** `/refactor:modules-check`
runs, **then** `## Targets` has one row per row of `evaluation.md`'s `## Targets`, whatever the ADRs say.

**AC-66** *(FR-25)* **Given** a modules spec, with or without ADRs, **when** `/refactor:modules-check` runs,
**then** MS-3 judges edges against the Allowed dependencies in `evaluation.md`'s `## Module cards`, and
MS-6 against its `## Moves`.

**AC-67** *(FR-15, FR-21)* **Given** a suggestion that removes six `ProjectReference`s, **when** it is
evaluated, **then** `## Moves` has six `reference change` rows, one per reference, and `requirements.md`
declares one FR for each. **Given** a suggestion that moves one type to a new module, **then** `## Moves`
has two rows (`type move` and `create`) and `requirements.md` declares two FRs for them. **Given** a suggestion that hides `OutboxProducerMediator`2`, **then**
`requirements.md` declares exactly one FR for its one retargeting group.

**AC-68** *(FR-13, NFR-7)* **Given** the `candidates` fixture with two modules, each with Ca 10, one with raw % public below 79.95
(recorded 79.9) and one with raw % public from 79.95 up to below 80.0 (recorded 80.0), **when** the survey candidates are computed, **then** the second is a `hub-module`
candidate and the first is not.

**AC-69** *(FR-11, FR-24, FR-25)* **Given** a type that `## Moves` lists as made internal, public and constructed in tests in the baseline
record and internal in the after record with tests still constructing it (an interim check, since a finished refactoring leaves none), **when**
`/refactor:modules-check` runs, **then** the after record holds a count above 0 for it and MS-6 fires.
**Given** a `test-constructions` target on a type absent from both records, **then** `check.md`'s
`## Targets` reports `FAULT` for it, and still does so when `tasks.md` is incomplete or absent.

**AC-70** *(FR-22, FR-26)* **Given** an evaluation re-opened as FR-26 describes, with `.adr-list`
removed and two Accepted ADRs linking to the spec's `requirements.md`, **when** evaluate has been re-run
and `/refactor:modules-approve` has approved both steps again, **then** the next-step line names
`/refactor:modules-design`. **When** that command runs and the user chooses `Replace all`, **then**
both ADRs are `Superseded`, each has exactly one replacement, and the new `.adr-list` names only the replacements.
**When** the replacements are approved, **then** `/spec:implement`'s ADR-status check passes.

**AC-71** *(FR-13, FR-15, FR-22)* **Given** each case below, **when** the stated command runs, **then** the result holds:

- a suggestion that moves one type to a new module: `## Dependencies` states the requirement on the design, names where
  the framework value comes from (for an origin of `Paramore.Brighter`, whose project file sets
  `<TargetFrameworks>$(BrighterTargetFrameworks)</TargetFrameworks>` on line 5, that property), and compares no
  frameworks
- a type move whose required reference would form a cycle with the forwarding reference: `## Dependencies` states a
  cycle finding with `file:line` evidence, and the verdict is not `GO`
- a suggestion whose Statement names a group and lists its member types ("the converter stack: A, B, C"): `## Moves`
  has one `type move` row for each of exactly A, B and C, and no row names the group
- a suggestion naming a group without listing its types: `## Moves` has one `type move` row per expanded type, each a
  type in the baseline record, and states the rule used to expand the group
- a suggestion whose Statement lists a type, alone or as a group member, that the baseline record does not hold: the
  fault is stated below `## Moves` and the verdict is not `GO`
- a reference change in a project that sets `<IsPackable>false</IsPackable>`: `## Package dependency impact` does
  not list it
- the `candidates` fixture's `N` and `N.V2` pair, whose differing lines are known: the `duplicated-module` evidence
  holds the expected differing-line count
- `/refactor:modules-design` with `.adr-list` present and no interrupted re-open pending: with no argument, or a focus already used, it prints the
  stop message and changes nothing apart from regenerating a stale `docs/adr/index.md` after a re-open (FR-22); with an unused focus it adds one ADR and leaves the existing ADRs untouched

**AC-72** *(FR-26, FR-20)* **Given** a modules spec with `.requirements-approved` and no `requirements.md`,
with or without `.evaluation-approved`, **when** `/refactor:modules-approve` runs, **then** it prints
`Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`
with `{dir}` the spec's directory name, asks no question, and `git status --porcelain` is unchanged.
**When** `.requirements-approved` is removed and the command runs again, **then** it writes `requirements.md`.

**AC-73** *(FR-1, FR-26)* **Given** a modules spec with `.evaluation-approved` and `.requirements-approved`
and no `requirements.md`, **when** `/refactor:modules-design` runs, **then** it prints the same message as
AC-72, writes no ADR, and `git status --porcelain` is unchanged.

**AC-74** *(FR-22, FR-26)* **Given** an evaluation re-opened and approved again, with `.adr-list` absent and
two ADRs that link to the spec's `requirements.md` and are not `Superseded`, **when**
`/refactor:modules-design` runs and the user chooses `Cancel`, **then** no file changes. **When** the user
chooses `Replace all`, **then** each replacement's `## Status` holds `Proposed` and then
`Supersedes [{id}]({id}.md).` naming the ADR it replaces. **Given** a run interrupted after one replacement
was written and before `.adr-list` was, **when** the command runs again and the user chooses `Replace all`,
**then** it writes only the missing replacement, both original ADRs end `Superseded`, and the new `.adr-list`
names the two replacements and no other ADR.

**AC-75** *(FR-3, FR-13, FR-14, NFR-3, NFR-6)* **Given** a checkout with no `.work/`, **when**
`/refactor:modules-survey` runs, **then** `.work/.gitignore` holds the single line `*`,
`.work/modules/survey-record.json` and `.work/modules/survey.md` exist, and `git status --porcelain` is
unchanged. **Given** `/refactor:modules-suggest` with a candidate id has created a spec, **when** the user
chooses `Keep`, **then** `.work/modules/suggest-record.json` remains; **when** the user chooses `Delete`,
**then** `.work/modules/` is absent, `.work/.gitignore` remains, the spec is unchanged, and no permission
prompt appeared for the removal.

**AC-76** *(FR-15, NFR-1)* **Given** `/refactor:modules-evaluate` has written `evaluation.md`, **when** it is read,
**then** it opens with `# Evaluation`, and `## Baseline` holds the line `` **Record**: `baseline.json`, SHA-256 `{64-hex digest}` `` whose
digest equals the SHA-256 of the `baseline.json` written by the same run, and `baseline.json` contains neither
the commit sha nor that digest.

**AC-77** *(FR-20, FR-26, NFR-3)* **Given** an unapproved evaluation, **when** a re-run of
`/refactor:modules-evaluate` re-measures `baseline.json` and then stops without writing `evaluation.md`, and
`/refactor:modules-approve` runs, **then** it prints `Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate to evaluate the current record. Nothing was written.` with `{dir}` the spec's directory name,
`{recorded}` the previous evaluation's digest and `{current}` the new record's, asks no question, and
`git status --porcelain` is unchanged. **When** evaluate is re-run and writes `evaluation.md`, **then**
`/refactor:modules-approve` asks its first question.

**AC-78** *(FR-20)* **Given** a suggestion that no listed finding covers, whose removed reference the source
shows to be used at a cited `file:line`, **when** it is evaluated, **then** the findings that rule out `GO`
include a judged finding that cites that `file:line`, and the verdict is not `GO`. **Given** an evaluation
with a listed finding, **then** that finding is listed whatever the planning sub-agent judges, and the verdict
is not `GO`. **Given** a type move to a destination signed differently from its origin, **then**
`## Dependencies` states the difference and no finding names it.

**AC-79** *(FR-19, FR-24)* **Given** a suggestion that merges module `M` into module `N`, **when** it is
evaluated, **then** no row of `## Targets` has `M` as its subject. **Given** any evaluation, **then** no two
rows of `## Targets` share metric, subject and comparator. **Given** the option C reshape, which creates
`Paramore.Brighter.Outbox.Relational`, **then** `## Targets` may hold `Ca Paramore.Brighter.Outbox.Relational >= 1`,
and `/refactor:modules-check` reports its baseline value as `absent`.

**AC-80** *(FR-24)* **Given** a modules spec whose `baseline.json` was re-measured after its `evaluation.md`
was written, so that the SHA-256 of `baseline.json` differs from the digest on `evaluation.md`'s
`**Record**` line, **when** `/refactor:modules-check` runs, **then** it prints `Spec {dir}'s evaluation.md does not describe the current baseline.json: its Record digest is {recorded}, and baseline.json's SHA-256 is {current}. Re-run /refactor:modules-evaluate before checking. Nothing was written.`
with `{dir}` the spec's directory name, `{recorded}` the evaluation's digest and `{current}` the record's,
writes no `after.json` and no `check.md`, and `git status --porcelain` is unchanged. **Given** a
`baseline.json` whose `schema_version` is not 1 and whose digest matches the `**Record**` line, **when**
`/refactor:modules-check` runs, **then** it prints `Spec {dir}'s baseline.json is a measurement record of schema version {version}, and /refactor:modules-check reads version 1. Nothing was written to check.md.`
with `{version}` the record's value, and `git status --porcelain` is unchanged. **Given** a measurement
script that writes an after record whose `schema_version` is not 1, **when** `/refactor:modules-check`
runs, **then** it prints the same message naming `after.json`, `after.json` holds the new record, and no
`check.md` is written or changed.

**AC-81** *(FR-22, FR-26)* **Given** an evaluation re-opened and approved again, two original ADRs that link
to the spec's `requirements.md`, each with a stamped replacement, and a run of `/refactor:modules-design` that chose `Replace all` and was
interrupted after it wrote `.adr-list` and before the supersessions, **when** `/refactor:modules-design`
runs with no argument, and, on a separate copy of that state, with a focus that no ADR uses, **then** it
asks no question, both original ADRs end `Superseded`, each replacement's `### Where this ADR sits` map has
a row for every other replacement and none for either original ADR, `docs/adr/index.md` is current, the
next-step line is printed, and no ADR is written for the focus. **When** the command then runs again with
no argument, **then** it prints FR-22's `Spec {dir} already has ADRs.` stop.

## Additional Context

**The command names.** The owner chose `/refactor:modules-*`: seven flat command files in
`.claude/commands/refactor/`, so the flow lives beside `/refactor:smells` and `/refactor:tidy-first`.
The flow's name, as the slip and the resolver know it, is `refactor-modules`.

**Calibration conflicts to follow up (not part of this spec).**

- `/refactor:smells`' Brighter Calibration says *"A `public` type that is public so tests can reach
  it — that is Brighter's visibility rule, not Insider Trading"*.
- `.agent_instructions/design_principles.md` (lines 49–51) says a type is public if it is to be
  *tested* from outside its assembly.
- `.agent_instructions/testing.md` § *Narrow and deep* allows widening "honestly" when no export
  reaches the behaviour.

The modules view, which counts public-by-necessity and test pinning as smells, conflicts with all
three. This spec does not change any of them (NFR-4, Out of Scope). A follow-up should reconcile
them. Until then a modules spec's evaluation may recommend narrowing a type that smells' calibration
would not flag.

**Measured against #4659.** Four figures differ from the ones first written, and the measured figure is
authoritative:

- The module glob matches 95 project files, against the issue's 96.
- The test-file counts for `Paramore.Brighter.OutboxProducerMediator`2` and `Paramore.Brighter.CommandProcessor` are 136 and 228, against the 131 and 252 first written. The measurement script gave them at commit `ef6d9626e` and again at `561f150f7`, and the evaluation of the hide-`OutboxProducerMediator`2` suggestion listed the same 136 files.
- The tree has 149 edges. The issue's "CT = 298" equals Σ(Ca+Ce), which is why the Definitions fix
  CT as 2 × edges.

The issue's 450/33 public/internal split for core came from a regex. FR-8's rules (partial
deduplication, comment exclusion) may give a slightly different split, and AC-13 tests the
arithmetic, not the issue's numbers.

**Worked example: option F, the smallest real run.**

1. `/refactor:modules-survey` lists six `spurious-reference:Paramore.Brighter.Outbox.{MsSql, MySql,
   PostgreSql, Sqlite, DynamoDB, DynamoDB.V4}->Paramore.Brighter.Extensions.DependencyInjection`
   candidates. `Outbox.Hosting`'s reference to the DependencyInjection module is listed only if the evidence rule finds no use.
2. `/refactor:modules-suggest`, given free text naming all six references, creates
   `specs/0041-modules-outbox-di-references/`, with its `.flow` slip.
3. `/refactor:modules-evaluate` records `Paramore.Brighter.Extensions.DependencyInjection` Ca 16 and finds no public API impact, and six package-dependency
   changes, each needing a release note. It sets the targets `Ca Paramore.Brighter.Extensions.DependencyInjection = 10`, `edges total =
   143`, `InternalsVisibleTo total = 0` and `cycles total = 0`, and gives `GO`.
4. `/refactor:modules-approve`, the gate, approves the evaluation and writes a `requirements.md` with FR-1…FR-6 (one per removed reference) and the five
   invariant NFRs plus the release-note NFR.
5. `/refactor:modules-design` writes one ADR whose cards restate the evaluation's, in which no outbox lists the DependencyInjection module.
6. `/refactor:modules-tasks` writes six `PROJECT` tasks and one `DOC` task.
7. `/spec:implement` runs the tasks.
8. `/refactor:modules-check` reports `Paramore.Brighter.Extensions.DependencyInjection` Ca 16 → 10, every target `MET`, with no module smells.

**A `RESHAPE` example: option C.** A suggestion to "make `RelationDatabaseOutbox` internal" is an
`unmarked-break`: the class is public, abstract and unmarked, with 73 hooks and derivations in four
or more other modules. The evaluation reshapes it into #4659's option C:

- move it to `Paramore.Brighter.Outbox.Relational` with a forward
- introduce a narrow dialect port
- keep the abstract base as an `[Obsolete]` shim

Its targets are on the module graph (for example `Ca Paramore.Brighter.Outbox.Relational >= 1`), not on the
shim's 73 hooks or on the new port, which the baseline record does not hold.

**Open questions (to settle in the ADR or later).**

1. **Per-module README cards in `src/`.** #4659 suggests a short card beside each assembly so that
   agents meet structure where they work. This spec writes cards only into `evaluation.md` and the
   ADRs (FR-17, FR-22). Writing them into `src/` would make the flow change files under `src/`
   outside `/spec:implement`, which NFR-3 currently forbids. Doing so would need either a `DOC` task
   per touched module, or a decision that cards are documentation and not product.
2. **Member-level `[EditorBrowsable(Never)]`.** C-7 treats only type-level markers as releasing. The
   owner's comment pins the marker to types, but D.2 may want to mark individual "internal use only"
   members, such as `Subscription.cs:170`'s *"Internal use only"* member.
3. **Re-reviewing approved requirements.** `/refactor:modules-approve` writes `.requirements-approved` when
   the user approves the drafted `requirements.md` at the gate's second question, so
   `/spec:review requirements` on a modules spec may run on an already-approved phase and report its
   findings as informational. The gate's second question is the user's chance to read it first.
4. **Threshold calibration.** FR-13's thresholds (Ca ≥ 10, % public ≥ 80, ≥ 10 hooks, ≥ 20 files)
   are starting values chosen so that the issue's examples qualify and the DependencyInjection package does not count
   as a hub. They may need tuning after the first survey.
5. **A closing `DOC` task in `tasks.md` that prompts `/refactor:modules-check`.** This was rejected for now,
   because `/spec:implement` would execute it as a task. The route's next-step line offers
   `/refactor:modules-check` as a detour once every step is approved (the closing line of
   `/spec:approve tasks`, and `/spec:status`).
