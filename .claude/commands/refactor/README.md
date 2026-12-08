# Refactoring Commands

This directory contains Claude Code commands for safe, disciplined refactoring following Brighter's code style principles.

## Commands

### `/refactor:tidy-first <description of desired change>`

Implements Kent Beck's "Tidy First" methodology by separating structural changes from behavioral changes into distinct commits.

**Purpose**: Ensures refactoring (structural changes) are separated from functionality changes (behavioral changes), making code reviews easier, git history clearer, and reducing bugs.

**Usage:**
```bash
/refactor:tidy-first optimize the message processing in KafkaConsumer
```

### `/refactor:smells [base-ref | base..head | path...]`

An opt-in review, run after a unit of work completes (a task, a spec section, or a branch) and its
tests are green, that looks for Martin Fowler's code smells (*Refactoring*, 2nd ed.) in the changed
code — for example Long Function, Feature Envy, Data Clumps, Primitive Obsession, Shotgun Surgery,
Speculative Generality and Message Chains — calibrated against Brighter's design principles.

**Purpose**: Turn "this could be tidier" into scheduled, named refactorings. Each finding gives the
smell, its location and evidence, and the refactoring from Fowler's catalogue that removes it, and is
marked `structural` (a `/refactor:tidy-first` job) or `public API change` (needs a decision first).

**It reports and schedules; it does not refactor.** Findings become a `/refactor:tidy-first` run, or
`STRUCTURAL` tasks appended to the active spec's `tasks.md`, as you choose.

**Usage:**
```bash
/refactor:smells                 # current branch vs master, plus uncommitted changes
/refactor:smells HEAD~3          # changes since a ref
/refactor:smells abc123^1..abc123  # changes between two refs, e.g. a merged PR's merge commit
/refactor:smells src/Paramore.Brighter/CommandProcessor.cs
```

### `/refactor:tidy-comments [base-ref | base..head | path...]`

Brings the comments in a unit of work into line with
[documentation.md § Comments in Code](../../../.agent_instructions/documentation.md#comments-in-code):
XML docs on public members only, at most a comment above the signature elsewhere, and none inside
method bodies.

**Purpose**: Remove comments that narrate the code, record its history, cite issues or specs, or talk
to a reviewer; replace comments that explain a block or expression with Extract Method, Extract
Variable, a named constant or a rename. Comments that were written *instead of* a refactoring
("must be called first", "can be null when…") are reported and scheduled, as `/refactor:smells` does.

**It changes code, structurally only**: a comment-only `refactor:` commit, then an extraction
`refactor:` commit, with tests green and no public signature changed. Reviewer rationale missing from
the ADR is shown to you rather than deleted.

Recurring cases (issue links in XML docs, AAA markers carrying text, XML docs on test doubles, wrong
ADR section references, magic literals in tests, …) are settled in the skill's *Settled Decisions*
section and applied without asking. A large range is worked in slices, one PR each, tracked in
`PROMPT.md`.

Two file-based helpers sit beside the skill, each with a sibling test script
(`dotnet run .claude/commands/refactor/<name>_tests.cs`):

- `comment_census.cs <range> [path...] [--liquid]` sizes the comments a range added, per project, for
  slicing.
- `comment_only_check.cs [git diff arguments]` exits 2 if a diff changes anything but comments and
  blank lines in code files — the check for a comment-only commit.

**Usage:**
```bash
/refactor:tidy-comments                 # comments this branch added or changed
/refactor:tidy-comments HEAD~3          # comments changed since a ref
/refactor:tidy-comments src/Paramore.Brighter/CommandProcessor.cs  # every comment in a file with no changes
/refactor:tidy-comments 83e0e5e47^1..83e0e5e47 src/Paramore.Brighter.BoxProvisioning  # one slice of a merged range
```

## The Core Principle

From [.agent_instructions/code_style.md](../../../.agent_instructions/code_style.md):

> **Never mix structural and behavioral changes in the same commit**

**Structural Changes** (refactoring):
- Renaming for clarity
- Extracting methods
- Reducing nesting/indentation
- Moving code between files
- Converting primitives to expressive types
- Simplifying conditionals (same logic, clearer structure)

**Behavioral Changes** (functionality):
- Adding features
- Changing algorithms
- Modifying error handling
- Adding validation
- Changing I/O or caching
- Modifying business logic

## Workflow

The `/refactor:tidy-first` command guides you through 9 phases:

### 1. **Analysis**
Reads code and categorizes changes into structural vs behavioral

### 2. **Plan**
Presents categorization to user for approval

### 3. **Structural Changes**
Makes refactoring changes WITHOUT altering behavior

### 4. **Validate Structural**
Runs tests to prove behavior unchanged

### 5. **Commit Structural**
Creates commit: `refactor: [description]`

### 6. **Behavioral Changes**
Makes functionality changes

### 7. **Validate Behavioral**
Runs tests to ensure changes work

### 8. **Commit Behavioral**
Creates commit: `feat:` or `fix:` or `perf:` [description]

### 9. **Summary**
Shows both commits and suggests next steps

## Why Separate Structural and Behavioral?

**Benefits:**

- **Easier Code Review**:
  - Reviewers can quickly approve structural changes (just refactoring)
  - Can focus deep attention on behavioral logic changes

- **Clearer Git History**:
  - Each commit has single purpose
  - Easy to see when behavior actually changed
  - Bisecting bugs is easier

- **Safer Refactoring**:
  - Tests validate structural changes didn't break anything
  - If behavior breaks, you know it was the behavioral commit

- **Better Debugging**:
  - When behavioral change causes bug, structural changes aren't suspected
  - Can revert behavioral commit without losing structural improvements

- **Disciplined Development**:
  - Forces thinking about "how the code looks" vs "what the code does"
  - Prevents "while I'm here" scope creep

## Example: Optimizing Message Processing

```bash
$ /refactor:tidy-first optimize the message processing in KafkaConsumer

Analyzing KafkaConsumer.cs...

I've identified these changes:

STRUCTURAL (refactoring):
- Extract nested conditional into IsValidMessage() method
- Rename 'msg' variable to 'message'
- Reduce indentation in ProcessBatch method
- Move magic number 1000 to constant MAX_BATCH_SIZE

BEHAVIORAL (new functionality):
- Add caching for deserialized messages
- Implement early exit for empty batches
- Change retry from linear to exponential backoff

Proceed with structural changes first?
> Yes

🔧 Making structural changes...
[Shows refactoring]

Running tests... ✓ All 47 tests pass (behavior unchanged)

✓ Committed: refactor: simplify message processing structure

Proceed with behavioral changes?
> Yes

✨ Adding functionality...
[Shows feature additions]

Running tests... ✓ All 47 tests pass

✓ Committed: feat: add caching and exponential backoff

Done! Two commits created:
1. refactor: simplify message processing structure
2. feat: add caching and exponential backoff
```

## When to Use Tidy First

**Good Fit:**
- Need to refactor code AND add/change functionality
- Existing code is hard to understand before adding feature
- Changes touch messy code that needs cleanup
- Large methods need breaking down before modification

**Not a Good Fit:**
- Pure refactoring with no functionality changes (just do it and commit as `refactor:`)
- Pure feature addition (use `/tdd:test-first` instead for TDD)
- Trivial changes that don't need structural cleanup

## Best Practices

### Structural Phase (Refactoring)

**Do:**
- Extract methods to express intent
- Rename for clarity
- Reduce nesting and indentation
- Replace magic numbers with constants
- Convert primitives to expressive types
- Simplify conditional logic structure

**Don't:**
- Change algorithms or logic
- Add new features
- Modify error handling
- Add validation
- Change I/O behavior
- Add caching or optimization

**Validate:**
- ALL tests must pass after structural changes
- If tests fail, you changed behavior - fix it

### Behavioral Phase (Functionality)

**Do:**
- Add new features
- Change algorithms
- Modify error handling
- Add validation
- Optimize performance
- Add caching

**Consider:**
- Using `/tdd:test-first` for significant new features
- Writing tests before behavioral changes (TDD)
- Breaking large behavioral changes into smaller commits

**Validate:**
- Tests should pass (or new tests added for new behavior)
- May need to write new tests for new functionality

## Categorization Guide

Sometimes it's unclear if a change is structural or behavioral. Here's guidance:

**Structural (if behavior stays EXACTLY the same):**
```csharp
// Before
if (msg != null && msg.IsValid == true && msg.Size < 1000)

// After (structural - same logic, clearer)
if (IsValidMessage(message))
```

**Behavioral (if behavior changes):**
```csharp
// Before
if (message.Size < 1000)

// After (behavioral - different validation logic)
if (message.Size < GetMaxSizeForTopic(message.Topic))
```

**When in doubt:** If tests could potentially fail from the change, it's behavioral.

## Integration with Other Workflows

**With TDD (`/tdd:test-first`):**
- Use tidy-first when refactoring existing code before adding features
- Use test-first when adding pure new functionality
- Can combine: tidy-first to clean up, then test-first to add features

**With Specifications (`/spec:implement`):**
- Spec implementation may need tidy-first approach
- Clean up existing code (structural) before implementing new spec (behavioral)

**With ADRs (`/adr`):**
- Significant refactoring may warrant an ADR
- Document WHY structural changes were made
- Reference ADR in refactor commit message

## Git Commit Messages

### Structural Commits

Format: `refactor: [brief description]`

Examples:
- `refactor: extract method to simplify error handling`
- `refactor: rename variables for clarity in KafkaConsumer`
- `refactor: reduce nesting in message processing loop`
- `refactor: convert magic numbers to named constants`

### Behavioral Commits

Format: `[type]: [brief description]`

Types and examples:
- `feat: add exponential backoff to retry logic`
- `fix: correct offset acknowledgment timing`
- `perf: implement caching for message deserialization`
- `refactor:` (if structural changes only, after all)

## Validation Strategy

**Structural validation:**
```bash
# All existing tests must pass
dotnet test

# No new tests needed (behavior unchanged)
# If tests fail, you broke behavior - fix it
```

**Behavioral validation:**
```bash
# Tests should pass with new behavior
dotnet test

# May need to write new tests for new functionality
# Consider using /tdd:test-first for test-driven approach
```

## Related Documentation

- [Code Style Guide](../../../.agent_instructions/code_style.md) - Tidy First principles (lines 74-83)
- [Testing Guidelines](../../../.agent_instructions/testing.md) - TDD workflow for behavioral changes
- [Kent Beck's Tidy First Book](https://www.oreilly.com/library/view/tidy-first/9781098151232/) - Source methodology

## Related Commands

- **`/refactor:smells`** - Find code smells in a completed unit of work and schedule refactorings
- **`/tdd:test-first`** - TDD workflow for pure feature additions
- **`/spec:implement`** - Specification-driven implementation (uses TDD)
- **`/commit`** - Standard commit (doesn't enforce separation)
- **`/adr`** - Document significant refactoring decisions

## The modules flow

The `refactor-modules` flow takes a proposed change to Brighter's module boundaries from a measured survey of the tree, through an evaluated suggestion and an approval gate, into the ordinary `design`, `tasks` and implementation steps, and then checks the finished change against the baseline it started from. Its seven `/refactor:modules-*` commands carry the spec along the route that `.claude/flows/refactor-modules.flow` defines.

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### The flow

```mermaid
flowchart TD
    SV["/refactor:modules-survey<br/>optional: lists candidates"] -.-> SG
    SG["/refactor:modules-suggest<br/>starter: creates the spec and its slip"] --> EV
    EV["/refactor:modules-evaluate<br/>step: evaluation"] --> AP
    AP{{"/refactor:modules-approve<br/>the gate: approves evaluation, writes requirements"}} --> DS
    DS["/refactor:modules-design<br/>step: design"] --> TK
    TK["/refactor:modules-tasks<br/>step: tasks"] --> IM
    IM["/spec:implement or /spec:ralph-implement<br/>the hand-off, unchanged"] --> CK
    CK["/refactor:modules-check<br/>optional detour: re-measures against the baseline"] -.-> IM
```

| Command | Role on the route |
| --- | --- |
| `/refactor:modules-survey` | Not on the route. Optionally lists evidence-backed candidate suggestions from the measurement record. |
| `/refactor:modules-suggest` | The flow's starter. Creates `specs/NNNN-modules-{slug}/`, `suggestion.md` and the `.flow` slip. |
| `/refactor:modules-evaluate` | Producer of `evaluation`. Measures the baseline, assesses the move, sets targets and gives a `GO`, `NO-GO` or `RESHAPE` verdict. |
| `/refactor:modules-approve` | The gate. Approves the evaluation (the verdict is advisory: a warning on `NO-GO` or `RESHAPE`), then writes `requirements.md` and approves it. |
| `/refactor:modules-design` | Producer of `design`. Writes the ADRs, recorded in `.adr-list`. |
| `/refactor:modules-tasks` | Producer of `tasks`. Writes `tasks.md`. |
| `/refactor:modules-check` | An optional detour from the hand-off. Re-measures, compares with the baseline and targets, flags module smells, runs `/refactor:smells` and schedules follow-ups. |

### The slip

Each run keeps its state in an ordinary spec directory, `specs/NNNN-modules-{slug}/`, which carries a `.flow` slip for the flow `refactor-modules`. The flow is defined once, in `.claude/flows/refactor-modules.flow`:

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

`evaluation` is a flow-specific artefact kind, so `.claude/flows/approvals.md` gains the row `| evaluation | (empty) |`: approving an evaluation runs no sub-flow. Past `tasks.md` the existing commands work unchanged: `/spec:approve`, `/spec:review`, `/spec:implement`, `/spec:ralph-implement`, `/spec:gear`, `/spec:status` and `/spec:show-me`.

### The flow check

Each of `/refactor:modules-evaluate`, `/refactor:modules-approve`, `/refactor:modules-design`, `/refactor:modules-tasks` and `/refactor:modules-check` carries an identical copy of the flow check. It is rung L3 of the resolution ladder: it runs after L2's stop, violations and tamper cases, and before L4, so a spec on another flow never reaches the "Not on the route" or "Another producer" template.

<!-- routing-text:modules-flow-check:begin -->
1. Read `flow.name` from the route report. It is `feature` for a legacy spec with no `.flow`.
2. When `flow.name` is `refactor-modules`, continue to the next rung.
3. Otherwise create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec` and `{flow}` the value of `flow.name`:

`Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules spec with /refactor:modules-suggest.`
<!-- routing-text:modules-flow-check:end -->

### The leftover-marker row

`/refactor:modules-approve` and `/refactor:modules-design` each carry an identical copy of the leftover-marker row. Approve applies it as row 5a, after its flow check and before the gate run contract; design applies it after its precondition. It stops a spec whose `requirements` step is approved while `requirements.md` is absent, so design is never left with no requirements to link to.

<!-- routing-text:modules-leftover-marker:begin -->
1. Read `steps[requirements].approved` and `steps[requirements].artefacts_present` from the route report. The state of `evaluation` does not matter.
2. When `steps[requirements].approved` is true and `steps[requirements].artefacts_present` is false, create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec`:

`Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`

3. Otherwise continue.
<!-- routing-text:modules-leftover-marker:end -->

### The measurement run

`/refactor:modules-survey`, `/refactor:modules-suggest`, `/refactor:modules-evaluate` and `/refactor:modules-check` each carry an identical copy of the measurement run. It holds the working-directory preparation, the invocation, the outcome mapping and the tooling-fault message. Each command states its own `{out}`, a literal relative path.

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

### The evaluation forms

`/refactor:modules-evaluate`, `/refactor:modules-approve`, `/refactor:modules-design`, `/refactor:modules-tasks` and `/refactor:modules-check` each carry an identical copy of the evaluation forms. They hold the skeleton of `evaluation.md`, the four conventions that bind every section, and the form, example and field table of each section except the module cards and the targets, which have their own blocks.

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

### The module card

`/refactor:modules-evaluate`, `/refactor:modules-design`, `/refactor:modules-tasks` and `/refactor:modules-check` each carry an identical copy of the module card form. It holds the card's example and its field table.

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

### The target row

`/refactor:modules-evaluate`, `/refactor:modules-approve`, `/refactor:modules-design` and `/refactor:modules-check` each carry an identical copy of the target row form. It holds the target table example, its one-line rendering, its field table and the rules for what evaluate may write.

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

### Use rules U1–U4

`/refactor:modules-survey` quotes this section as it stands. The use rules decide whether A uses B, for the `spurious-reference` candidate. The rules read A's counted source files' code tokens only, never comments or literal text. Interpolation holes are code.

- **U1, using directive.** A `using`, `global using` or `using static` directive, or an alias target, whose name equals a namespace declared in B.
- **U2, qualified name.** A dotted name in A's code, after an optional `global::`, that is not a namespace declaration or a using directive, and that has a proper prefix at a dot boundary equal to a namespace declared in B.
- **U3, simple name.** An identifier token in A, outside A's own namespace declarations, equal to the simple name of a public top-level type of B. For a type whose name ends `Attribute`, the name without the suffix also matches.
- **U4, shared namespace.** A declares a namespace whose full name equals one that B declares.

A namespace declared in B is the full name of a namespace declaration in B's counted source files, not each of its prefixes. Every rule errs towards "used". A false "used" only hides a candidate, while a false "unused" would suggest removing a reference that the build needs.

### The measurement script

`.claude/commands/refactor/modules_measure.cs` is a dependency-free C# file-based app. It lexes every counted source file once, derives every quantity from the code tokens and the project files' XML, and writes one deterministic JSON record, one entry per line, atomically to a confined output path. The record holds the totals, the module and test-project figures, the dependency edges and their faults, the types, the inheritance seams, the test constructions, the `InternalsVisibleTo` occurrences, the thresholds it applied, and the candidates. A search for `"identity":"Paramore.Brighter.CommandProcessor"` returns the one line that holds everything the record knows about that type. The record carries no timestamp, absolute path, machine or user name, or sha.

The commands invoke it, from the repository root, as:

```
dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out {file}
```

The `--` is load-bearing: without it `dotnet run` reads later options as its own. The script refuses to write anywhere except a spec directory or `.work/modules/`, and a single `permissions.allow` entry in `.claude/settings.json` permits its invocations. **Users do not invoke the script directly.** Survey, suggest, evaluate and check run it through the measurement run above, and the commands map its outcomes onto their messages.

| Outcome | Exit status | Writes | Standard error |
| --- | --- | --- | --- |
| success | `0` | the record at `--out`, replaced atomically | zero or more `modules-measure: warning {path}:{line}: {text}` lines |
| usage error | `2` | nothing | one line, `modules-measure: usage: {reason}`, then the usage line |
| no modules | `3` | nothing | one line, `modules-measure: no modules: {root as given}/src/*/*.csproj matched nothing.` |
| internal fault | `70` | nothing; a previous record at `--out` is unchanged | one line, `modules-measure: fault: {exception type}: {message}` |
| any other status | `1` from `dotnet run`, `127` from a missing `dotnet`, or a runtime abort | nothing | whatever the toolchain wrote |

The script writes nothing to standard output. Exit `3` is the commands' no-modules message, and every status other than `0` and `3` is their tooling-fault message.

### The API diff script

`.claude/commands/refactor/modules_api_diff.cs` is a C# file-based app, used by `/refactor:modules-check` alone. It reads the changed and untracked `src/**/*.cs` files of the check's scope with Roslyn's syntax API, through a version-less `#:package Microsoft.CodeAnalysis.CSharp` that `Directory.Packages.props` pins, and compares each public type's surface at the scope base with its surface at the scope head. It decides only what changed, never whether the change is allowed. It runs offline once the package is in the local NuGet cache, which any machine that has restored the solution has. On an empty cache the first run restores the package and needs the network once. It writes one candidate file, `.work/modules/api-candidates.json`, with the scope, the files it read, the types public at the base that the baseline record does not hold, and one candidate per removed, narrowed, re-shaped or newly abstract member or type, each with its normalised declaration text and `file:line` evidence. Each candidate also names the `#if` symbol sets it holds under, in `conditions`, which is `null` when it holds under all of them. Check classifies each candidate under FR-16 from the declaration it reads. The file is a transient input, not a record, and a re-run overwrites it.

Check invokes it at P6, from the repository root, as:

```
dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline specs/{dir}/baseline.json --base {sha} [--head {sha}] [--path {path}]...
```

The `--` is load-bearing, and `--out` comes first so that the single `permissions.allow` entry in `.claude/settings.json` can fix its value. The script refuses to write anywhere except `.work/modules/`. It runs `git` for reads only, which the measurement script does not. **Users do not invoke the script directly.** Check runs it, and maps its outcomes onto its API diff tooling-fault message.

| Outcome | Exit status | Writes | Standard error |
| --- | --- | --- | --- |
| success | `0`, with or without candidates | the candidate file, replaced atomically | zero or more `modules-api-diff: warning {path}:{line}: {text}` lines |
| usage error | `2` | nothing | one line, `modules-api-diff: usage: {reason}`, then the usage line |
| internal fault | `70` | nothing; a previous candidate file is unchanged | one line, `modules-api-diff: fault: {exception type}: {message}`, naming the `git` command when one failed |
| any other status | `1` from `dotnet run`, `127` from a missing `dotnet`, or a runtime abort | nothing | whatever the toolchain wrote |

The script writes nothing to standard output. It has no "no modules" outcome, so status `3` is unused and an empty scope is a success with no candidates. Every status other than `0` is check's tooling-fault message.

### Known limitations of the two scripts

These items are documentation, not defects. The first nine are the measurement script's. The last eleven are the API diff script's.

- `#if` branches are not evaluated. Every branch is read, and the nesting after a group follows its first branch.
- `<Compile Include>` links are not attributed to the linking project, and `<Using Include>` items in a project file are not evidence of use.
- The test-construction count does not count target-typed `new(…)`, a qualified `new N.Foo(…)`, or an initializer-only `new Foo { … }`. It does count `public new Foo<T> Bar()`, which hides a member and constructs nothing.
- Name-based matching can match a same-named type in another namespace. This affects the deriving modules of an inheritance seam, the test-construction counts, `test-pinning`'s prefix test, and U3.
- A use that appears only in a doc comment's `cref`, or a reference that exists only for the build (an analyzer, or `ReferenceOutputAssembly="false"`), has no code token, so its edge can be a `spurious-reference` candidate.
- The script reads the file system, not `git`. Any file present is measured, apart from `bin`, `obj` and generated forms.
- In a file whose only line breaks are lone CRs, every declaration reports line 1.
- Two project files with the same name make every name-keyed field ambiguous. The script writes a warning and does not refuse.
- Nothing under `samples/` is measured.
- A change inside a string or character literal is not seen by the API diff script. This includes a string constant's value, a string default value and an attribute message.
- Members that a source generator adds are not in any tracked file, so the API diff script does not see them.
- A type whose symbol universe holds more than four symbols is compared under a bounded number of symbol sets. A warning says so when the type passes the baseline filter and is public at either side. A change that holds only under a combination the bound skips is not seen.
- A symbol combination that no build uses is still compared. It can produce a warning, and a candidate whose `conditions` describe no shipped build.
- Two overloads that change together cannot be paired, so they show as removals.
- Removing or reordering enum members can shift the implicit value of a later member. The API diff script does not see that shift: it reports only a removal.
- A type whose declarations the baseline record does not list, and whose unchanged partial declaration holds a modifier, can report that modifier as added, and, for `abstract`, a change to its primary constructor's modifiers.
- Positional record parameters are read as the primary constructor only. The properties that C# generates from them have no key of their own.
- Converting a classic extension method, such as `Foo(this string s, int n)`, into an extension-block member keeps the compiled method, so callers do not break. The API diff script reads it as `member-removed` of `method Foo(this string,int)`.
- Roslyn counts a lone CR, U+2028 and U+2029 as line breaks. In a file that uses them, a line the API diff script reports can differ from `git`'s line.
- On a machine whose NuGet cache does not hold `Microsoft.CodeAnalysis.CSharp` at the pinned version, the first run of the API diff script restores it and needs the network.

### Model policy

| Command | Sub-agent (type) | Model | Rationale |
|---------|-----------|-------|-----------|
| `/refactor:modules-survey` | No | — | Counting is the measurement script's; the main agent presents the record |
| `/refactor:modules-suggest` | No | — | Counting is the measurement script's; the rest is mechanical bookkeeping |
| `/refactor:modules-evaluate` | Yes — `Plan` (read-only) | **opus** | Analysis of the move and its verdict |
| `/refactor:modules-approve` | Yes — `Plan` (read-only drafting) | **opus** | Drafting `requirements.md` at the gate |
| `/refactor:modules-design` | Yes — `Plan` (read-only) | **opus** | Architecture / design, as `/spec:design` |
| `/refactor:modules-tasks` | Yes — `Plan` (read-only) | **opus** | Planning / coverage mapping, as `/spec:tasks` |
| `/refactor:modules-check` | No | — | MS-8's classification and the report run in the main agent, as `/refactor:smells` runs |

Every `AskUserQuestion`, and the gate's question, is in the main agent, and no sub-agent prompts.

### Maintenance and recovery

After an interrupted re-open of the design, run /refactor:modules-design again before following the route: it finishes the re-open.

After an interrupted first run of /refactor:modules-design, which leaves one ADR with no Supersedes line naming a linked ADR, and no .adr-list, add the ADR's file name to the spec's .adr-list, running /adr:write_adr_metadata {path} init first if the ADR has no frontmatter, then follow the route. Or, if the ADR has no frontmatter, delete the ADR file and run /refactor:modules-design again.

Notes for maintainers of the flow:

- **Re-run the installation steps after editing the definition.** The `mod-*` cases under `.claude/test-fixtures/routing/specs/` each hold a `.flow` and a `.flow.record`, written with the slip installation steps in `.claude/commands/spec/README.md` (*Slip creation and route change*) against `.claude/flows/refactor-modules.flow`. After any edit to the definition, re-run those steps for every `mod-*` case. The test that compares each case with its own record checks only that the two agree, so a stale fixture is not caught. Never write a slip by hand.
- **Design and tasks depend on named steps of `/spec:design` and `/spec:tasks`.** `/refactor:modules-design` and `/refactor:modules-tasks` read those steps at run time, by heading and number together, rather than copying or invoking them. `design.md` and `tasks.md` carry no marked blocks, so `spec_text_tests.cs` cannot pin them. A review of any change that renumbers or renames a step in either file must check this flow.
