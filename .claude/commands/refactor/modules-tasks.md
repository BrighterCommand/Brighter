---
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(cat:*), Bash(grep:*), Bash(test:*), Bash(find:*), Bash(touch:*), Bash(ls:*),  Bash(echo:*), Read, Write, Glob, Agent, AskUserQuestion
description: Write the tasks.md of a modules refactoring spec
---

# Modules Tasks

Resolve the route first. `{command}` is `/refactor:modules-tasks`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.claude/commands/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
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
4. **L4.** Find the step by its name, `tasks`: the entry of `steps` named `tasks`. When no step has that name, the step is not on the slip: print the Not on the route template, with `{command}` as `/refactor:modules-tasks` and `{flow}` as `flow.name`, and stop. When that step's `producer` is not `/refactor:modules-tasks`, print the Another producer template, with `{step}` as `tasks`, `{producer}` as that step's `producer`, `{command}` and `{flow}` as above, and stop.
5. **L5.** The step's precondition, T1 of *The tasks ladder* below. It prints its message and stops, creating or modifying no file.
6. **L6.** The re-run rows, T2 and T3 of *The tasks ladder* below, which are FR-26's tasks rows. They run in order, and the first that matches decides what the command does.
7. **L7.** The work, T4 of *The tasks ladder* below: *The work* below reads `/spec:tasks`' procedure at run time. Then the closing instructions above.

A stop at L1 to L4 writes nothing.

The tasks ladder. `{dir}` is the last path segment of `spec`. The step is the `tasks` entry of `steps` that L4 found. Apply these rows in order, after L4:

| # | Condition | Effect |
| --- | --- | --- |
| T1 | `steps[tasks].precondition.holds` is false | Print `precondition.message`, create or modify no file, and stop. |
| T2 | `steps[tasks].artefacts_present` and `steps[tasks].approved` | Print the following, create or modify no file, and stop: `Spec {dir}'s tasks.md is approved; it will not be regenerated.` |
| T3 | `steps[tasks].artefacts_present` | Ask `Replace` or `Cancel`. `Cancel` writes nothing and stops. `Replace` goes on to T4. |
| T4 | otherwise, or after `Replace` | Draft by *The work* below, validate, write, then apply the closing instructions only. |

The work. T4 follows `/spec:tasks`' procedure, read from `.claude/commands/spec/tasks.md` at run time and not copied here. Read from the heading `### Step 2: Launch Sub-Agent to Draft the Task List` to the line before `### Step 4: Next Steps`. The steps are these, each named by its heading and its number together:

- **Step 2: Launch Sub-Agent to Draft the Task List.** Resolve any open decision with `AskUserQuestion` before the launch, then launch the `Plan` sub-agent on `opus`, read-only, which returns the task list as text and writes no file. Its prompt carries what Step 2 lists: `requirements.md`, each ADR named in `.adr-list`, the task-drafting rules, the task template, the task-type tag form, the gate line and the review gear, and the coverage cross-reference. `specs/{dir}/evaluation.md` is also an input, whole, and the prompt carries the rules of *The drafting rules* below.
- **Step 3: Validate Coverage and Write the File.** Item 1 validates, with the checks of *The drafting rules* below added, and item 2 writes `specs/{dir}/tasks.md`.

Step 1 is replaced by L1 to L4 and T1 to T3. Step 4 does not run: the closing instructions above end the command in its place.

The drafting rules. `tasks.md` follows every `/spec:tasks` rule: the four task-type tags first in the bold lead-in, the `TEST + IMPLEMENT` template with `/tdd:test-first` and the `⛔ APPROVAL GATE` line, section headings that `/spec:gear` can scope to, and the coverage cross-reference. In addition:

- **Each pinned path in exactly one task.** Every file listed in `evaluation.md`'s `## Tests that pin implementation` appears, by path, in exactly one task.
- **Retargeting before the narrowing.** For a type that becomes internal, the tasks that retarget its pinning tests come before the task that narrows its visibility. For a type that moves or becomes marked, they are in the same section as the move or in an earlier one.
- **The task kinds, by move type.**
  - moving a test onto the facade while asserting the same property: `STRUCTURAL`
  - a test for new behaviour, such as a new test builder in `Paramore.Brighter.Testing` or a new facade member: `TEST + IMPLEMENT`
  - a type move, forwarded or not, including the origin to destination `ProjectReference` it needs: `STRUCTURAL`
  - creating a project, merging modules or any other `ProjectReference` change: `PROJECT`
  - narrowing visibility or adding or removing a marker, without a move: `STRUCTURAL`
  - replacing a seam by delegation, which introduces a port: `TEST + IMPLEMENT`
  - release notes and ADR follow-ups: `DOC`
- **No test double for a type that is not another module's port.** No task introduces a test double for a type that no module card lists as a port of another module. A module's card is the one under `#### Module cards` in the highest-numbered ADR in `.adr-list` that carries a card for the module, and otherwise the one under `evaluation.md`'s `## Module cards`. Find a card by the heading text that names its module, whatever the heading's level, never by level.

Validation, as part of Step 3 item 1, before `tasks.md` is written. The draft fails when any of these holds, in addition to Step 3's own checks:

- a path listed in `## Tests that pin implementation` appears in no task, or in more than one
- a retargeting task follows the task that narrows the visibility of the type it pins, or, for a type that moves or becomes marked, lies in a later section than the move
- a task introduces a test double for a type that no card lists as a port of another module
- a task's tag is not the kind that its move type requires

On a failure, ask the sub-agent to revise, or fix it yourself, before anything is written, as Step 3 item 1 says. The command writes no `tasks.md` that fails.

The closing instructions:

<!-- routing-text:closing-instructions:begin -->
After your last write, run `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --current` again, and apply the same test for a tooling fault as above. If it passes, print the next-step line, built from `next` in this second report. If it fails, print the tooling-fault message in place of the next-step line. Undo no write.
<!-- routing-text:closing-instructions:end -->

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

The templates this command prints:

<!-- routing-text:templates:begin -->
| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Not on the route | the producing commands | ``{command} is not on flow `{flow}`'s route.`` followed by the next-step line |
| Another producer | the producing commands | ``Step `{step}` on flow `{flow}` is produced by `{producer}`, not {command}. Run `{producer}`.`` |

<!-- routing-text:templates:end -->
