---
allowed-tools: Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*), Bash(cat:*), Bash(grep:*), Bash(test:*), Bash(find:*), Bash(touch:*), Bash(ls:*),  Bash(echo:*), Read, Write, Glob, Agent, AskUserQuestion
description: Create implementation task list
---

## Context

Current spec directory: specs/

**Workflow**: Issue → Requirements → ADR(s) → **Tasks** → Tests → Code

**Sub-agent**: Drafting the task list is delegated to a sub-agent
(`subagent_type: "Plan"`, **`model: "opus"`**). `Plan` has no `Write`/`Edit`/`NotebookEdit`,
which makes it much harder to accidentally write the file (the prompt still forbids writing
via `Bash`), while still allowing Read/Glob/Grep to verify file paths. The sub-agent reads the requirements and ADRs and
RETURNS the task list as text. The main agent validates coverage and writes `tasks.md`. See
`.claude/commands/spec/README.md` → "Sub-agents & model policy".

## Your Task

### Step 1: Resolve the Route and Gather Context

Resolve the route first, before reading inputs or launching any sub-agent. `{command}` is `/spec:tasks`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The active specification directory is the report's `spec`. Never read the approval marker files
yourself: the route report is the only source of the spec's flow, steps and next step.

- If `known_kinds.tasks` is `null`, stop and create or modify no file. Print the Not on the route template.
- If `known_kinds.tasks.producer` is not `/spec:tasks`, stop and create or modify no file. Print the Another producer template, with `{step}` as `known_kinds.tasks.step` and `{producer}` as `known_kinds.tasks.producer`.
- Otherwise read the `steps` entry named `known_kinds.tasks.step`. If its `precondition.holds` is false, print its `precondition.message` and stop, creating or modifying no file.

Then read the inputs the tasks must cover:

- If `known_kinds.requirements` is not `null`, read `specs/{current-spec}/requirements.md` (the FRs/ACs the tasks must cover).
- If `known_kinds.design` is not `null`, read `specs/{current-spec}/.adr-list` and each ADR from `docs/adr/` (the design
  decisions the tasks must implement).

If an input the route names is missing, stop and tell the user. Do NOT launch the sub-agent with missing inputs.

### Step 2: Launch Sub-Agent to Draft the Task List

**Verify inputs with the user before launching (MAIN agent).** The `Plan` sub-agent is
one-shot and has no `AskUserQuestion` — it cannot ask the user anything once launched. So
before launching, review the requirements and ADRs for ambiguity or open decisions that
affect decomposition (how granular the tasks should be, sequencing/dependencies, scope
boundaries between what's in and out of this spec) and resolve them with the user via
`AskUserQuestion`. Then launch the sub-agent with the clarified inputs folded in. All user
interaction stays in the main agent — never the sub-agent.

Launch an `Agent` with `subagent_type: "Plan"` and **`model: "opus"`**. The
prompt MUST include:

1. The full text of `requirements.md`, only when `known_kinds.requirements` is not `null`.
2. The full text of each ADR (or their paths to read), only when `known_kinds.design` is not `null`.
3. The task-drafting rules and the **mandatory TDD task template** below.
4. An explicit instruction: **RETURN the complete task list as markdown text. Do NOT write
   any file.** The sub-agent may use Read/Glob/Grep to verify only the **existing** paths it
   cites — code/classes and ADRs in a task's `References` section. The **new** test and
   implementation files a task plans to create do NOT exist yet and MUST NOT be Glob-verified
   or flagged as missing; they are expected to be absent.

#### Task-drafting rules (include in the sub-agent prompt)

- Produce `tasks.md` content with:
  - A detailed task list with markdown checkboxes (`- [ ] Task description`)
  - Explicit task dependencies
  - Risk-mitigation tasks
- Each task MUST be specific and actionable.
- A task MUST represent implementing a **behavior**, NOT an implementation detail.
- Organize tasks to enable incremental development and testing.
- Order tasks so dependencies come first; structural/tidy tasks before behavioral ones.

#### CRITICAL: TDD Task Format (include verbatim in the sub-agent prompt)

**MANDATORY**: When creating TEST tasks, you MUST format them to enforce `/tdd:test-first` skill usage.

##### Task Template

```markdown
- [ ] **TEST + IMPLEMENT: [Behavior description]**
  - **USE COMMAND**: `/tdd:test-first [behavior description for command]`
  - Test location: "[test directory path]"
  - Test file: `[When_condition_should_behavior.cs]`
  - Test should verify:
    - [verification point 1]
    - [verification point 2]
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - [implementation point 1 with specific file/line numbers where applicable]
    - [implementation point 2]
```

##### Example Task

```markdown
- [ ] **TEST + IMPLEMENT: Rejection with no channels configured acknowledges message**
  - **USE COMMAND**: `/tdd:test-first when rejecting message with no channels configured should acknowledge and log`
  - Test location: "tests/Acme.Shop.Orders.Tests/MessagingGateway/Reactor"
  - Test file: `When_rejecting_message_with_no_channels_configured_should_acknowledge_and_log.cs`
  - Test should verify:
    - Consumer created without DLQ or invalid message routing keys
    - Message rejected with DeliveryError reason
    - Message acknowledged (can consume next message)
    - Warning logged
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In OrderMessageConsumer.Reject() check if both producers are null
    - Log warning via NoChannelsConfiguredForRejection
    - Acknowledge message anyway to prevent reprocessing
    - Return true
```

##### Characterisation and generated tasks

Three more shapes, each with its own template. `/spec:implement` dispatches on the tag, so the tag
must say which one a task is.

**`CHARACTERISE`** — a test for behaviour an **earlier task may already deliver**. One task per
acceptance criterion makes these unavoidable: once T3.2 adds the store, the tests for T3.3–T3.7 may
all pass on arrival. Under `TEST + IMPLEMENT` a test that passes on arrival is `ALREADY_COMPLETE`, and
the test is dropped or rewritten until it fails; under `CHARACTERISE` its RED is observed through a
**named production mutation** instead, and the test is kept as written. Use `CHARACTERISE` whenever
an earlier task in the list is expected to deliver the behaviour; use `TEST + IMPLEMENT` when the
behaviour is new. If unsure, `CHARACTERISE`: a characterisation test that fails on arrival simply
continues as a normal RED → GREEN.

```markdown
- [ ] **CHARACTERISE: [Behavior description]**
  - **USE COMMAND**: `/tdd:test-first [characterised behavior for command]`
  - Test location: "[test directory path]"
  - Test file: `[When_condition_should_behavior.cs]`
  - Expected to be delivered by: [the earlier task, e.g. T3.2]
  - Test should verify:
    - [verification point 1]
  - 🔁 RED mutation: in `[production file]`, [the temporary change, e.g. "make IsTripped return false"] — the test must then fail on [the assertion that should fail]
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before committing** *(fires in the `review-before` gear, which is the default)*
  - If the test fails on arrival, implementation should:
    - [implementation point 1]
```

The `🔁 RED mutation:` bullet is required: `/spec:implement` applies it to **production code, never
the test**, checks the test fails **on the named assertion**, reverts it and checks green again. A
mutation that would only cause a compile error or an unrelated exception proves nothing — name a
change that makes the asserted behaviour wrong.

**Generated suites** — test files **rendered by a generator**, never written by hand. Two shapes:

- **`GENERATE + IMPLEMENT`** — the **preferred process for a new backend** (a new store, outbox or
  transport): the rendered suite is the specification
  ([ADR 0100](../../../docs/adr/0100-generated-suites-drive-a-new-backend.md)). The task renders the suite first, sees it
  fail, then implements until it passes. Use it whenever the generator's suite describes behaviour
  the task is about to build.
- **`GENERATE`** — re-render a suite for behaviour that already exists, to confirm it: the rendered
  tests are expected to pass when rendered.

```markdown
- [ ] **GENERATE + IMPLEMENT: [What is rendered, and what it specifies]**
  - Generator: `[the command that renders the tests]`
  - Renders: [the files or folder it writes — never edited by hand]
  - RED: [what fails first — the build, on the types and members this task adds (name them), or the generated tests]
  - Verify: build, then `[the command that runs the generated tests]`[, and the audit `[…]`]
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - [implementation point 1]
```

A build failure counts as RED only when it fails **solely** on the types and members the task will
add, which the `RED:` bullet names; any other build error, or a suite that passes before any
implementation, stops the task for a person to look at.

```markdown
- [ ] **GENERATE: [What is rendered]**
  - Generator: `[the command that renders the tests]`
  - Renders: [the files or folder it writes — never edited by hand]
  - Verify: build, then `[the command that runs the generated tests]`[, and the audit `[…]`]
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before committing** *(fires in the `review-before` gear, which is the default)*
```

`/spec:implement` expects a `GENERATE` suite to build and pass when it is rendered, and fails the
task otherwise, so place a `GENERATE` task **after** the tasks that add what its tests use. A
`GENERATE + IMPLEMENT` task is the opposite: it comes **before** the hand-written tasks for the same
backend, which then cover what the generated suite does not. Do not tag a generator run `PROJECT`: a
`PROJECT` setup task must build, and is not committed as tests.

##### Why This Format?

1. **Visible command**: The `/tdd:test-first` command is prominently displayed
2. **Stop sign**: The ⛔ emoji and "STOP HERE" makes the approval gate unmissable
3. **Single task**: Combines TEST + IMPLEMENT so workflow is clear
4. **Complete context**: All details needed for test and implementation
5. **IDE review**: Explicitly states user will review in IDE, not CLI

##### The gate line and the review gear

Write the `⛔` line on **every** behavioral task. It states the default: the gate is armed unless
the spec has been deliberately shifted into the `review-after` gear
([ADR 0071](../../../docs/adr/0071-tdd-review-gear.md)).

Do **not** try to encode the gear in `tasks.md` — no per-task or per-phase "no gate" annotations,
and no omitting the `⛔` line for tasks you expect to run unattended. `tasks.md` is frozen once
`.tasks-approved` lands, so a gear written into it could not be shifted afterwards without lifting
that freeze. The gear lives in the untracked `specs/{spec}/.current-gear` file and is shifted with
`/spec:gear`. The `⛔` line is a statement of the default, not a per-task switch.

Do keep **section headings** meaningful and stable, though: `/spec:gear` can scope a gear to a
single heading, so a well-named section ("Phase 5 — Provider rejection tests", "Task 6-11 — Provider
coverage") is what makes a narrow, self-expiring gear shift possible. Any heading convention works —
`## Phase N`, `## Task N`, a named group — and the depth does not matter; a scope can also be a
`tasks N-M` range. What does not work is a single flat `## Tasks` heading over forty tasks, because
there is then nothing to scope to short of the whole spec.

##### Task-type tag form (required)

Every task checkbox opens its bold lead-in with exactly one of the seven tags, followed
immediately by a colon, with any task id after the colon — one template line per tag:

```markdown
- [ ] **TEST + IMPLEMENT: T1.1 — …**
- [ ] **CHARACTERISE: T1.2 — …**
- [ ] **GENERATE + IMPLEMENT: T1.3 — …**
- [ ] **GENERATE: T1.4 — …**
- [ ] **STRUCTURAL: T1.5 — …**
- [ ] **PROJECT: T1.6 — …**
- [ ] **DOC: T1.7 — …**
```

The tag must come first, immediately after `**`. Never write the id before the tag — see the
drifted form in the *DO NOT* block below, which `/spec:show-me` counts as `untagged`.

##### DO NOT Format Tasks Like This

❌ **BAD - Separates test and implementation:**
```markdown
- [ ] **TEST: Rejection with no channels configured**
  - Write test...
  - **APPROVAL REQUIRED BEFORE IMPLEMENTATION**

- [ ] **IMPLEMENT: No channels configured behavior**
  - Handle null producers...
```

This format allows Claude to skip the approval by treating them as independent tasks.

❌ **BAD - Puts the task id before the tag:**
```markdown
- [ ] **T1.1 — STRUCTURAL: Extract shared helper**
```

This drifts from the tag-first form above. `/spec:show-me` does not recognise it as a
`STRUCTURAL` task — it counts as `untagged`.

#### Coverage cross-reference (include in the sub-agent prompt)

- When `known_kinds.requirements` is not `null`: map EVERY functional requirement (FR-N) from
  `requirements.md` to at least one task. List any FR with no task.
- When `known_kinds.design` is not `null`: map EVERY ADR decision to at least one task. List any
  decision with no task. When there is no `requirements` step, check coverage against these ADR decisions only.
- Flag any task that does not trace back to a requirement or ADR decision (scope creep).

### Step 3: Validate Coverage and Write the File

After the sub-agent returns:

1. **Validate** before writing. The sub-agent owns the coverage mapping (its "Coverage
   cross-reference" output); the main agent **sanity-checks** that report rather than
   re-deriving it:
   - The sub-agent's coverage report lists every FR and every ADR decision against a task,
     with no gaps flagged. Spot-check a couple of entries against `requirements.md` or the
     ADRs rather than re-mapping the whole set; if the report flags any uncovered FR/decision
     or is missing, send it back to the sub-agent. This spot-check is deliberately a
     **sampling check, not full verification** — it is not expected to catch every
     inconsistency or hallucinated coverage claim. The exhaustive adversarial coverage review
     is `/spec:review tasks` (Step 4), which the user is prompted to run before approval; that
     is where any remaining gaps are caught.
   - Each behavioral task uses the `TEST + IMPLEMENT` template with `/tdd:test-first` and the
     `⛔ APPROVAL GATE` line — none are split into separate TEST/IMPLEMENT tasks, and none omit
     the gate line.
   - A task whose behaviour an earlier task delivers is `CHARACTERISE`, not `TEST + IMPLEMENT`,
     and carries its `Expected to be delivered by:` and `🔁 RED mutation:` bullets.
   - A generator run that specifies a new backend is `GENERATE + IMPLEMENT`, with its `RED:` and
     `Implementation should:` bullets; one that confirms existing behaviour is `GENERATE`, after
     the tasks that make its tests pass. Both name the generator command and what it renders.
   - No task is an implementation detail rather than a behavior.
   - If coverage is incomplete or a task is malformed, ask the sub-agent to revise (or fix
     it yourself) before writing.

2. **Write** the validated task list to `specs/{current-spec}/tasks.md` using the Write tool.

### Step 4: Next Steps

Tell the user to review `tasks.md`.

<!-- routing-text:closing-instructions:begin -->
After your last write, run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current` again, and apply the same test for a tooling fault as above. If it passes, print the next-step line, built from `next` in this second report. If it fails, print the tooling-fault message in place of the next-step line. Undo no write.
<!-- routing-text:closing-instructions:end -->

The templates this command prints:

<!-- routing-text:templates:begin -->
| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Not on the route | the producing commands | ``{command} is not on flow `{flow}`'s route.`` followed by the next-step line |
| Another producer | the producing commands | ``Step `{step}` on flow `{flow}` is produced by `{producer}`, not {command}. Run `{producer}`.`` |

<!-- routing-text:templates:end -->

`tasks.md` is the **single** task list, and `/spec:implement` runs it: gated where the gear is
`review-before` (the default), unattended where it is `review-after`.

Attended or unattended is a gear change (`/spec:gear`), not a different task list — so do not
draft tasks "for unattended execution". Draft them once, well.
