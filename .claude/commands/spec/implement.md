---
allowed-tools: Bash(cat:*), Bash(test:*), Bash(ls:*), Bash(echo:*), Bash(date:*), Bash(grep:*), Bash(dotnet:*), Bash(git:*), Read, Write, Edit, Glob, Grep, Agent, AskUserQuestion, ScheduleWakeup
description: TDD implementation from the approved tasks.md — the gear decides the gate, the batch decides how far
argument-hint: [task-number] [--batch N|phase|all]
---

## Context

Current spec directory: specs/

**Workflow**: Issue → Requirements → ADR(s) → Tasks → **Tests → Code**

**TDD Cycle**: 🔴 Red → ✅ User Approval → 🟢 Green → 🔵 Refactor
(the approval step is armed or not according to the **review gear**, resolved before every task)

This is the one driver of `tasks.md` ([ADR 0099](../../../docs/adr/0099-one-implementation-driver.md)).
Two things decide a run:

- **The gear** decides, per task, whether the approval gate fires — and so how the task runs:
  `review-before` runs it **gated, inline** in this agent; `review-after` runs it **unattended**
  through a fresh sub-agent.
- **The batch** (`--batch`) decides how far this run goes: one task (the default), N tasks, the
  rest of the current section, or all. `tasks.md`'s checkboxes are the progress record, so the
  next run starts at the first unchecked task.

> **Model advice.** A gated run is interactive implementation work in the main agent: use
> **sonnet**. An unattended run is orchestration: use **opus** with **auto mode** (a permission
> mode set outside this command), while each task's cycle runs on a **sonnet** sub-agent. Step 0
> advises from the gear of the first task; it never blocks. See
> `.claude/commands/spec/README.md` → "Sub-agents & model policy".

## Critical Guidelines

**ALWAYS follow these instructions when writing code:**
- **Testing**: [.agent_instructions/testing.md](../../../.agent_instructions/testing.md)
- **Code Style**: [.agent_instructions/code_style.md](../../../.agent_instructions/code_style.md)

## The review gear

Whether the approval gate fires is the **gear** ([ADR 0071](../../../docs/adr/0071-tdd-review-gear.md),
full reference in [`gear.md`](gear.md)):

| Gear | Gate | Meaning |
|------|------|---------|
| `review-before` | ✅ armed | Stop after each test and get approval in the IDE before implementing. **The default.** |
| `review-after` | ➖ not armed | Prove RED, then implement without pausing. Reviewed as a batch afterwards. |

The gear is held in `specs/{current-spec}/.current-gear` — **gitignored** working state, per spec,
optionally scoped to one section of `tasks.md`. It is shifted **only** with `/spec:gear`; this
command reads it and never writes it.

**`review-after` removes the approval pause and nothing else.** RED-first, the full regression suite,
the two-commit shape, and every test-authoring convention hold in both gears. Do not let a gear shift
quietly take anything else with it.
How each gear runs a task:

| Gear | How the task runs | Questions |
|------|-------------------|-----------|
| `review-before` | Inline in this agent: Step 4 | The approval gate, and any stop-and-ask |
| `review-after` | A fresh `sonnet` sub-agent per task, the main agent keeping the bookkeeping: Step 5 | None once the run has started: a task that would need one is marked `- [!]` |

The gear is resolved **per task**, so one batch can mix them: a batch that runs past the end of
the gear's `scope:`, or meets a downshift made from another terminal, carries on **gated**, and
the next task waits at the approval question.


## What neither gear drops

Running unattended changes *who reviews when*. It changes nothing else. Every task:

- **Proves RED first** — the test is run and observed to fail *for the right reason* before any
  production code is written. A task whose test passes on first run is `ALREADY_COMPLETE`, never a
  licence to write the implementation anyway — **except** a `CHARACTERISE` task, whose RED is
  observed through the task's named production mutation instead, and a `GENERATE` task, whose
  generated tests pass on first run by design (see the dispatch table). Neither is ever
  `ALREADY_COMPLETE`; a characterisation test is never dropped and never rewritten. A
  `GENERATE + IMPLEMENT` task's RED is its rendered suite failing before any implementation.
- **Runs the full regression suite** for the affected project(s), not just the new test's own
  filtered run.
- **Produces two commits** — a `feat:`/`test:`/`fix:`/`refactor:` commit for the change, then a
  separate `docs:` commit ticking the task off in `tasks.md`.
- **Obeys every standing test-authoring convention** in [.agent_instructions/testing.md](../../../.agent_instructions/testing.md): naming, test doubles, and the
  conventions the project says hold in both gears.

## Your Task

### Step 0: Set Up the Run

This runs **once**. It is the only place an unattended run may ask the user anything.

1. **Parse `$ARGUMENTS`**: an optional **task number** (start at that task), an optional
   `--batch N` | `--batch phase` | `--batch all` (default: one task; `phase` means the rest of the
   `tasks.md` section the first task sits in, read as [`gear.md`](gear.md) → *Reading a `scope:`*
   reads one). A bare number is always the task number, never a batch size.
2. **The gear is not set here.** If `$ARGUMENTS` holds `--review-before` or `--review-after` (flags
   this command once had), stop and create or modify no file. Tell the user to set the gear with
   `/spec:gear review-after ["section"] --because "…"` (or `review-before`), then run
   `/spec:implement` again with the same task number and batch.
3. **Model advice**, from the gear the first task resolves to (Step 3): gated → suggest
   **sonnet**; unattended → suggest **opus** with auto mode. If the session is on another model,
   say so with `AskUserQuestion` (switch with `/model …`, or continue); if an unattended run is
   hitting permission prompts, warn that auto mode looks off and the run will pause for them.
   Advise, never block, and never switch on the user's behalf.
4. **Announce the run**: the batch, the starting task, and the resolved gear of the first task.

### Step 1: Resolve the Route and Gather Context

Resolve the route first, before reading anything else. `{command}` is `/spec:implement`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The active specification directory is the report's `spec`. Never read the approval marker files
yourself: the route report is the only source of whether implementation may start.

1. If `hand_off.precondition.holds` is false, print `hand_off.precondition.message` and stop,
   creating or modifying no file.
2. Read `specs/{current-spec}/tasks.md` to see task list
3. If `known_kinds.design` is not `null`, read `specs/{current-spec}/.adr-list` to see all ADRs, then
   read those ADRs from `docs/adr/` to understand design decisions
4. Read the arguments parsed in Step 0.

### Step 2: Verify Prerequisites

The hand-off precondition was checked in Step 1. If `known_kinds.design` is not `null`, check that
every ADR in `.adr-list` has Status "Accepted"; if any does not, inform the user and exit. With no
`design` step on the slip, run no ADR-status check.
### Step 3: Before Every Task — Stop, Select, Resolve, Dispatch

**Stop** (go to Step 8) when any of these holds:

1. `RALPH_STOP` exists at the repository root — the unattended kill-switch: `touch RALPH_STOP`
   from another terminal. (The name is kept from the old loop so the habit still works.)
2. The batch is complete: the tasks completed this run (`GREEN`, `CHARACTERISED`,
   `ALREADY_COMPLETE`, or a gated task committed) reached N; or, for `--batch phase`, the next
   unchecked task is in another section.
3. No unchecked task remains.
4. **Three tasks have failed this run** (`- [!]`), so a run of failures still ends.

A downshift is **not** a stop: the next task is simply gated.

**Select** the first task, top to bottom, that is unchecked (`- [ ]`); skip `- [x]` (done) and
`- [!]` (failed). With a task number, the first task of the run is that one.

**Resolve the gear for this task** — re-read `.current-gear` every time; it may have been shifted
from another terminal — using exactly this order (the canonical algorithm, also in
[`gear.md`](gear.md) — do not improvise):

1. No `.current-gear` in the spec directory → **`review-before`**.
2. File present but unparseable, or `gear:` is not one of the two known values →
   **`review-before`**, and say so out loud. Fail safe, never fail open.
3. `scope:` present and the selected task falls **outside** it → **`review-before`**. A `scope:`
   that matches nothing in `tasks.md` (renamed heading, range past the end) is rule 2, not "no
   scope" — resolve to `review-before` and say the scope did not match. See [`gear.md`](gear.md) →
   *Reading a `scope:`*; `tasks.md` files are not uniformly structured, so do not assume phases.
4. Otherwise → the gear named in the file.

**Announce the resolved gear** in one line before starting, e.g.

```
Gear: ➖ review-after  (specs/0027-…/.current-gear, scoped to "Phase 5 — Provider rejection tests")
Since: 2026-09-13 — Phase 4's six tests were all approved unchanged; the shape is settled
Shift down at any time with /spec:gear review-before — it takes effect at the next task.
```

or, in the default case, `Gear: ✅ review-before (default — approval gate armed)`.

**Dispatch on the task's shape.**

`tasks.md` is a general task list, and the labels in use across this repository vary. Match the
task's leading bold label **case-insensitively**, and treat the synonyms below as one shape — the
project's `/refactor:tidy-first` vocabulary and the `STRUCTURAL` label mean the same thing, and `DOC`,
`DOCS` and `DOCUMENT` likewise. Do not invent a new label; match what the file says.

| Task shape | Labels seen in `specs/` | Handling (`review-after`; a gated task follows the same rules inline, and asks where this marks `- [!]`) |
|------------|-------------------------|----------|
| **Behavioural** | `TEST + IMPLEMENT` | The normal case — the Red→Green→Refactor cycle (Step 4 gated, Step 5 unattended). The task's `⛔` line is a `review-before` instruction; under `review-after` it does not fire, and that is the *only* thing the gear changes about the task. |
| **Test only** | `TEST`, `TEST (RED)` | Write the test and prove it fails for the right reason. If the task's own text asks only for the test, stop there and commit as `test:`. If the very next task is the matching `IMPLEMENT`, do **not** run ahead into it — it is its own task and its own commit. |
| **Implementation only** | `IMPLEMENT` | Only run this when the test that specifies it already exists — i.e. the preceding `TEST` task is already `- [x]`, or the task names an existing failing test. Make that test pass, then the full suite. **If no such test exists, mark `- [!]`** with `IMPLEMENT-SKIPPED: IMPLEMENT task with no preceding test`. An unattended TDD loop must never write implementation that no test demanded. |
| **Structural** | `TIDY FIRST`, `TIDY`, `TIDY-FIRST`, `STRUCTURAL` | No new test. Require the **existing** suite green before *and* after. Commit as `refactor:`. Behaviour must not change; if a test's result changes, the refactoring was wrong — revert and mark `- [!]`. |
| **Characterisation** | `CHARACTERISE` | A test for behaviour an earlier task may already deliver (one task per acceptance criterion makes these unavoidable). Every test file the task names must be **observed RED** — either on first run, or under the task's **named RED mutation**. For each test file that passes on first run: apply the named mutation (a temporary change to *production* code, never to the test), confirm the test fails **on the assertion the task names** (not a compile error or an unrelated exception), **revert the mutation**, confirm green. If a test file fails on first run, the behaviour is missing: continue as Behavioural for that file, using the task's implementation notes. **Never revise the test and never return `ALREADY_COMPLETE`.** If a green-on-arrival file has no named mutation, or the mutation does not produce the named failure, return `FAILED`. Returns `CHARACTERISED` when no production code was kept, `GREEN` otherwise. |
| **Generated** | `GENERATE` | The test files are rendered by a generator and must **never** be hand-written. Run the generator exactly as the task says, build, run the generated tests and the task's named audit, and return the generated files under `TEST_FILES` with `STATUS: GREEN` (commit as `test:`). Never `ALREADY_COMPLETE` — generated files passing on first run is the expected case, and they must still be committed. If the generated tests fail, return `FAILED`. |
| **Generated, then implemented** | `GENERATE + IMPLEMENT` | The preferred shape for a **new backend**: the rendered suite is the specification. Run the generator exactly as the task says; the rendered files are never hand-written. Build and run them: they must **fail first** — either the build fails **only** on the types and members the task will add (name them), or it builds and the generated tests fail. That is RED. Then write the minimum implementation until the generated tests, any audit the task names, and the full suite pass. One change commit holds the rendered files and the implementation (`feat:`). A suite that passes before any implementation, or a build that fails for any other reason, is `FAILED` (gated: stop and ask). Never `ALREADY_COMPLETE`. |
| **Documentation** | `DOC`, `DOCS`, `DOCUMENT` | No test. Delegate the edit; commit as `docs:`. That is the change commit for the task — the checkbox tick still gets its own second commit. |
| **Scaffolding** | `SETUP` | Project/config/package scaffolding. No test, but the build of the affected project(s) (`.agent_instructions/build_and_development.md` § *Building the Solution*) MUST succeed. Commit as `chore:`. |
| **Checkpoint** | `VERIFY`, `VALIDATION` | Run the checks the task names and report. A checkpoint asserts the state is already correct, so it should need **no** source change: if it passes, tick it with the `docs:` bookkeeping commit alone. If it fails, or would require a change to pass, mark `- [!]` with the failure — do not "fix" it here, because whatever it caught belongs to some other task. |
| **Project** | `PROJECT` | The tag `/spec:tasks` requires for work that is not a feature test: phase verification, environment checks, project setup. Handle it by what the task asks for. **Verification or check** ("verification", "Check that ...", "Confirm ..."): run the checks the task names, with no source change; if they pass, tick it with the `docs:` bookkeeping commit alone, and put what was observed (versions, counts, outcomes) in that commit's body when the task asks to record it. **Setup** (the task asks for project, config or package changes): as Scaffolding, the build of the affected project(s) MUST succeed, commit as `chore:`. If a check fails, would need a source change to pass, or the task is a mix you cannot classify, mark `- [!]` with the failure or `IMPLEMENT-SKIPPED: PROJECT task needs a decision` — never "fix" it here, because whatever it caught belongs to some other task. A verification that finds a fixable gap (a missing test category, say) is `- [!]` too: the fix is for a person to approve. |
| **Anything else** | free prose, unlabelled | Do **not** guess: mark `- [!]` with `IMPLEMENT-SKIPPED: unrecognised task shape, needs a person to decide`, commit the marker, and continue. An unattended loop should skip what it does not understand, not improvise. |

These labels come from the task lists these skills have run so far. If you meet a label that is
not listed, that is the "anything else" row — let a human decide rather than mapping it to the
nearest row by guesswork: a gated task asks; an unattended one is marked `- [!]`.

Then run the task: **gated** (`review-before`) → Step 4, then Step 6; **unattended**
(`review-after`) → Step 5, which commits as it processes the result.

### Step 4: A Gated Task — the Cycle Inline

#### Load the task's command first

If the task has a `` **USE COMMAND**: `/a:b …` `` line, load that skill **before anything else** and
follow it for this task:

- Claude Code: the Skill tool, with skill `a:b` (for example `tdd:test-first`) and the rest of
  the line as its arguments.
- OpenCode: its `skill` tool, on skill `a-b` (for example `tdd-test-first`).
- Codex: `$a-b` (for example `$tdd-test-first`).
- Any agent, if loading fails: read the skill's file directly (`.claude/commands/<a>/<b>.md`).

Never skip this step because the cycle below looks familiar: the skill holds rules this command
does not repeat. You invoke it from `/spec:implement`, so the gear resolved in Step 3 decides
whether its approval gate fires.

For each task, follow this strict workflow:

#### 🔴 RED: Write a Failing Test

1. **Read Testing Guidelines**: Review [.agent_instructions/testing.md](../../../.agent_instructions/testing.md)

2. **Understand the Behavior**: Identify the specific behavior this task requires
   - What is the expected behavior?
   - What is the simplest test that demonstrates this behavior?

3. **Write the Test** following these rules from testing.md:
   - **Test naming**: `When_[condition]_should_[expected_behavior]`
   - **File naming**: Prefer one test case per file named `When_[condition]_should_[expected_behavior].cs`
   - **Structure**: Use Arrange/Act/Assert with explicit comments
   - **Evident Data**: Highlight the state that impacts the test outcome
   - **Test behavior, not implementation**: Test public exports only
   - **No mocks for isolation**: Use developer tests that implicate the most recent edit
   - **Use in-memory implementations**: For I/O, use the project's in-memory implementations (testing.md § *Test Doubles* names them)
   - **Only test public exports**: Don't test private or internal methods

4. **Create/Update Test File**: Use Write or Edit tool to create the test

5. **Run the Test**: run `When_[test_name]` with the command `.agent_instructions/build_and_development.md` § *Running Tests* gives for running one test
   - If the run reports that **no tests matched** the filter, that is a setup error (a wrong filter, or a test that was not discovered or built), not RED, whatever the exit code: `.agent_instructions/build_and_development.md` § *Running Tests* says how this project reports it. Fix the filter or the build and run again.
   - Verify the test FAILS (Red)
   - The failure should be for the expected reason (behavior doesn't exist yet)
   - **`CHARACTERISE` task, test passes on first run**: an earlier task already delivers the
     behaviour — that is expected, not a reason to rewrite the test. Apply the task's **named RED
     mutation** (a temporary change to *production* code, never to the test), confirm the test fails
     **on the assertion the task names**, **revert the mutation**, and confirm green again. That is
     RED observed. No named mutation, or a mutation that fails some other way, is a stop-and-ask.
     A `CHARACTERISE` test that fails on first run is simply RED — continue as normal.
   - **`GENERATE` task**: do not write the test with Write/Edit. Run the generator exactly as the
     task says, build, and run the generated tests and any audit the task names. The approval gate
     below is on the **generated files**, before they are committed.
   - **`GENERATE + IMPLEMENT` task**: do not write the test with Write/Edit. Run the generator
     exactly as the task says, then build and run the rendered tests. RED is either a build that
     fails **only** on the types and members the task will add (list them), or a build that
     succeeds with failing generated tests. Any other build error, or a suite that passes before
     any implementation, is a stop-and-ask. The approval gate below is on the **rendered suite**,
     before any implementation.

6. **Show Test to User**:
   - Display the test code
   - Explain what behavior it tests
   - Show the test failure output — for a characterisation test, the green-on-arrival run **and**
     the failure observed under the mutation, with the mutation named and confirmed reverted
   - Explain why this is the next logical step

#### ✅ USER APPROVAL: Get Approval for Test

This is a gated task: the gear resolved to `review-before` in Step 3.

**CRITICAL**: Before writing any implementation code, you MUST:

1. Use AskUserQuestion tool to ask: "I've written a failing test for [behavior]. The test verifies that [expected behavior]. Should I proceed to make this test pass?"
   For a characterisation test (green on arrival, RED observed via mutation) there is nothing to
   implement: ask instead "I've written a characterisation test for [behavior]; it went red under
   [mutation] and the mutation is reverted. Should I commit it?". On approval, run the **full test
   suite** for the affected project(s), then go to Step 6.
   For a `GENERATE` task ask: "I've generated [files]; the generated tests and [audit] pass. Should I
   commit them?". On approval, go to Step 6.
   For a `GENERATE + IMPLEMENT` task ask: "I've generated [files]; they fail [to build on the missing
   X, Y | with N failing tests]. Should I implement until they pass?". On approval, continue to GREEN:
   the generated tests are the test, and GREEN is when they, any audit the task names, and the full
   suite pass.

2. Wait for user approval

3. If user requests changes to the test:
   - Make the requested changes
   - Re-run the test to verify it still fails correctly
   - Ask for approval again

**DO NOT proceed to implementation without explicit user approval of the test.**

#### 🟢 GREEN: Make the Test Pass

1. **Read Code Style Guidelines**: Review [.agent_instructions/code_style.md](../../../.agent_instructions/code_style.md)

2. **Write Minimum Code** to make the test pass:
   - Only write code necessary for the test to pass
   - No speculative code
   - "Commit any sins necessary to move fast" - don't worry about perfect design yet
   - That comes in the Refactor step

3. **Follow Code Style** from code_style.md:
   - Use .NET C# naming conventions (PascalCase for public, camelCase for private)
   - Use ALL_CAPS for constants with underscores
   - Use expression-bodied members for simple properties/methods
   - Use readonly for fields that don't change after construction
   - Enable nullable reference types
   - Follow Responsibility Driven Design principles
   - Avoid primitive obsession
   - Comments: XML docs on public members only; no comments inside method bodies — extract a method to express intent; no issue/spec references, history or notes to a reviewer ([documentation.md § Comments in Code](../../../.agent_instructions/documentation.md#comments-in-code))

4. **Create/Update Implementation Files**: Use Write or Edit tool

5. **Run the Test Again**: run `When_[test_name]` the same way
   - Verify the test PASSES (Green)

6. **Run All Tests**: with the command `.agent_instructions/build_and_development.md` § *Running Tests* gives for all tests, to ensure no regressions

7. **Show Results to User**:
   - Show what code was added/changed
   - Show the test now passes
   - Show all tests still pass

#### 🔵 REFACTOR: Improve the Design

1. **Review the Code** for design improvements:
   - Is it tidy and simple?
   - Can complexity be reduced?
   - Are there any code smells (Fowler's catalogue, as listed in
     [`/refactor:smells`](../refactor/smells.md))? Fix a smell here only if it is a small, in-cycle
     tidy of the code this task added. Anything larger is left for the user to schedule: once a task or
     a section of `tasks.md` is complete and green, they may opt to run `/refactor:smells`, which
     schedules refactorings as `/refactor:tidy-first` runs or `STRUCTURAL` tasks. Do not run it on their behalf.
   - Does it follow Responsibility Driven Design?
   - Does it avoid primitive obsession?
   - Are methods small and focused?
   - Is there duplicated knowledge?
   - Is intention revealed clearly?

2. **Check the Comments This Task Added**:
   - Apply [documentation.md § Comments in Code](../../../.agent_instructions/documentation.md#comments-in-code)
     to every comment the task added: nothing inside method bodies beyond `//Arrange` `//Act`
     `//Assert`; no task, spec, PR or issue references ("Task 3.2", "#4207"); no RED/GREEN or
     "previously" history; no XML docs on non-public members.
   - `dotnet run .agents/crave/scripts/refactor/comment_census.cs -- HEAD` sizes them; a non-zero `refs`
     column means a reference crept in.
   - A comment that labels a block or explains a literal becomes an extraction or a named constant
     here, in REFACTOR, with the tests still green.

3. **Apply "Tidy First" Principles**:
   - Separate structural changes from behavioral changes
   - Make structural improvements (renaming, extracting methods, moving code)
   - Don't change behavior during refactoring

4. **Make Refactoring Changes**: Use Edit tool to improve the design
   - Keep methods small and focused on single responsibility
   - Extract methods if more than one level of indentation
   - Use expressive types instead of primitives
   - Distribute behavior appropriately

5. **Run All Tests After Each Refactoring**: Verify no behavioral changes
   - Tests should still pass
   - If a test breaks, the refactoring changed behavior (rollback)

6. **Show Refactoring to User**:
   - Explain what was refactored and why
   - Show the improved design
   - Confirm all tests still pass
### Step 5: An Unattended Task — Delegate, Then Process the Result

**First, record the baseline** for the leftover-mutation check below:
`git status --porcelain > {scratchpad}/implement-baseline.txt`. Anything already modified or untracked
before the task is the baseline, not a leftover.

Launch an `Agent` with `subagent_type: "general-purpose"` and **`model: "sonnet"`**. The
prompt MUST include:

1. The **full text of the selected task** from `tasks.md`, verbatim, including the heading of the
   section it sits under.
2. The context the task does not carry itself — because `tasks.md` tasks were written for an
   interactive session, they assume conversation context a fresh sub-agent does not have. Pass:
   - `specs/{current-spec}/requirements.md`, only if `known_kinds.requirements` is not `null`
   - every ADR path from `.adr-list`, only if `known_kinds.design` is not `null`
   - `.agent_instructions/testing.md` and `.agent_instructions/code_style.md`
   with an instruction to **read them before writing code**.
3. The **verify command(s)** to use. If the task text states its own commands (a `GENERATE` task
   does), pass those. Otherwise `tasks.md` tasks name a test location and test file(s) but not a
   filter command — derive **one per test file the task names** and state them explicitly, from
   the command `.agent_instructions/build_and_development.md` § *Running Tests* gives for running
   one test, applied to the test project from the task's test location and the test method name.
4. If the task has a `` **USE COMMAND**: `/a:b …` `` line, an instruction to **load that skill before
   anything else** and follow it, invoked from `/spec:implement` in `review-after`.
   Render it for the agent that runs the sub-agent:

   - Claude Code: the Skill tool, with skill `a:b` (for example `tdd:test-first`) and the rest of
     the line as its arguments.
   - OpenCode: its `skill` tool, on skill `a-b` (for example `tdd-test-first`).
   - Codex: `$a-b` (for example `$tdd-test-first`).
   - Any agent, if loading fails: read the skill's file directly (`.claude/commands/<a>/<b>.md`).

5. The cycle instructions, code-style rules, and hard constraints below — and, for a
   `CHARACTERISE`, `GENERATE` or `GENERATE + IMPLEMENT` task, the matching **shape cycle** below, which takes precedence
   over the plain RED rules where they differ.
6. The required return format below.

The sub-agent runs unattended — it has full tool access (Read, Write, Edit, Glob, Grep,
Bash) and DOES write the test and implementation source files. It just must not commit,
push, or touch the task list.

#### TDD Cycle for the sub-agent (include in the prompt)

**Before starting**: Read the requirements and the ADRs (those passed to you), `.agent_instructions/testing.md` and
`.agent_instructions/code_style.md`. This provides the context a fresh session would otherwise get
from conversation.

🔴 **RED — Write a Failing Test**
- Follow `.agent_instructions/testing.md`: naming, one test case per file, Arrange/Act/Assert,
  evident data (§ *TDD Style*); test through public exports (§ *Test Scope and Isolation*); double
  only another module's types, preferring `InMemory*` (§ *Test Doubles*); and the conventions the
  project says hold in both gears (§ *The review gear*).
- Write the test file at the path the task specifies.
- Run the verify command and confirm the test **FAILS** for the right reason (behavior doesn't
  exist yet). **Do not skip this.** Running unattended does not make this test-after.
- **If the test PASSES with no implementation change**: the behavior already exists. Either
  revise the test to verify something genuinely new, or RETURN status `ALREADY_COMPLETE`.
  **Not for a `CHARACTERISE`, `GENERATE` or `GENERATE + IMPLEMENT` task** — follow its shape cycle below instead.

🟢 **GREEN — Make the Test Pass**
- Write the MINIMUM code to pass — no speculative code. Follow the task's implementation notes.
- Code style: .NET C# conventions (PascalCase public / camelCase private), ALL_CAPS
  constants, expression-bodied members for simple members, `readonly` where appropriate,
  nullable reference types enabled, Responsibility-Driven Design, avoid primitive obsession.
  XML documentation on new public members; MIT licence header on new files.
  No comments inside method bodies — extract a method to express intent; no issue/spec
  references, history or notes to a reviewer (`documentation.md` § *Comments in Code*).
- Run the verify command and confirm the test **PASSES**.
- Run the **full suite** for the affected project(s) — the command `.agent_instructions/build_and_development.md` gives for one
  project's tests, not just the filtered run — to catch regressions. If a regression appears, fix it before finishing.

🔵 **REFACTOR — Improve the Design**
- Tidy First: structural changes only, no behavior changes. Keep methods small and focused;
  reduce complexity; remove duplication; reveal intent.
- Re-run tests after refactoring to confirm no behavioral change.

#### Characterisation cycle for the sub-agent (include for a `CHARACTERISE` task)

Work **per test file** the task names:

1. Write the test and run its verify command.
2. **Fails** → the behaviour is missing. Continue as the normal RED → GREEN → REFACTOR cycle for
   that file, using the task's implementation notes. Record `"<file>: failed on arrival: <assertion>"`.
3. **Passes** → apply the task's **named RED mutation** (its `🔁 RED mutation:` bullet) to production code, never to
   the test. Run the verify command: it must fail with the failure the task names. Revert the
   mutation exactly, run the verify command again and confirm green. Record
   `"<file>: mutation <what> → failed on <failure>; reverted; re-run green"`.
4. No named mutation, or the mutation does not produce the named failure → RETURN `FAILED`. Never
   revise the test to make it fail, and never return `ALREADY_COMPLETE`.
5. Run the **full suite** for the affected project(s).
6. RETURN `CHARACTERISED` if no production code was kept (`IMPL_FILES` empty), `GREEN` if any file
   needed an implementation (the mixed case), and in both cases fill `RED_EVIDENCE` for **every**
   test file.

#### Generated cycle for the sub-agent (include for a `GENERATE` task)

1. Never write or edit a generated file by hand. Build the generator and run it exactly as the task
   says.
2. Build, then run the verify commands and any audit the task names. Passing on first run is the
   expected case.
3. RETURN `GREEN` with **every** file the generator wrote or changed under `TEST_FILES`, including
   helper files the task says the generator also renders, and nothing under `IMPL_FILES`. Never
   `ALREADY_COMPLETE`. If a generated test or the audit fails → `FAILED`.

#### Generated-then-implemented cycle for the sub-agent (include for a `GENERATE + IMPLEMENT` task)

1. Never write or edit a rendered file by hand. Build the generator and run it exactly as the task
   says.
2. Build and run the rendered tests. They must fail first: either the build fails **only** on the
   types and members the task will add, or it builds and generated tests fail. Record which in
   `RED_EVIDENCE` (`"rendered suite: build failed on <missing types/members>"` or `"rendered suite:
   <N> tests failed, e.g. <assertion>"`).
3. A suite that passes before any implementation, or a build that fails for any other reason →
   RETURN `FAILED` with the reason. Never `ALREADY_COMPLETE`.
4. GREEN: write the minimum implementation until the rendered tests, any audit the task names, and
   the full suite for the affected project(s) pass. REFACTOR as usual.
5. RETURN `GREEN` with every rendered file under `TEST_FILES` and the implementation under
   `IMPL_FILES`.

#### Hard constraints for the sub-agent (include in the prompt)

- **NEVER** run `git commit`, `git add`, or `git push`.
- **NEVER** edit `tasks.md` or `.current-gear`.
- Only create/modify the test file(s) and implementation source file(s) — plus, for a `GENERATE`
  or `GENERATE + IMPLEMENT` task, the files the generator renders. A RED mutation is reverted before you return.
- Do not ask the user anything — this is unattended. Where `testing.md` or the task says
  "stop and ask", RETURN `FAILED` with the question as the reason.
- If the task cannot be done as written (it contradicts an ADR, depends on something absent, or
  needs a design decision), RETURN `FAILED` with the reason. Do not improvise a different task.

#### Required return format (the sub-agent RETURNS this as text)

```
STATUS: GREEN | FAILED | ALREADY_COMPLETE | CHARACTERISED
TEST_FILES:
  <one path per line, indented; empty if none>
IMPL_FILES:
  <one path per line, indented; empty if none>
DESCRIPTION: <one-line behavior description for the commit message>
REGRESSIONS: <none | description of any regression and how it was resolved>
FAILURE_REASON: <empty unless STATUS is FAILED — explain what went wrong>
RED_EVIDENCE: <for each test file: "failed on arrival: <assertion>" or "mutation <what> → failed on <assertion>; reverted">
```

Paths MUST be **one per line** (so they tokenise unambiguously regardless of spaces in a
path — no quoting or escaping needed). List nothing under `TEST_FILES:`/`IMPL_FILES:` if the
sub-agent created/modified no files of that kind. Do not use commas, JSON arrays, or a single
space-separated line.

**Main-agent parsing rules (apply before any `git` command):**
- Collect the indented lines under `TEST_FILES:` and `IMPL_FILES:` into one path list.
- If the sub-agent ignored the contract and returned a comma-separated, space-separated, or
  JSON-array value, normalise it to a clean list yourself rather than feeding the raw string
  to `git` — a mis-tokenised list silently stages the wrong files.
- **If the combined path list is empty, skip the `git` command entirely.** Never run a bare
  `git add` / `git checkout --` with no paths: `git checkout --` with no positional args
  errors ("Nothing specified"), and a blanket form would touch unrelated working-tree files.

#### Processing the result (MAIN agent)


Read the sub-agent's returned result and act on its `STATUS`. **Every outcome produces the
two-commit shape**: the change, then the bookkeeping.

**Before any outcome's commits — leftover-mutation check.** Run `git status --porcelain` and
compare it with the baseline recorded above. Any entry that is new since the baseline and lies outside
`TEST_FILES` ∪ `IMPL_FILES` (and is not `tasks.md`) means a mutation or scratch edit was not
reverted: do **not** commit; restore it with `git checkout -- <path>` only if it is a tracked
production file the sub-agent reported mutating in `RED_EVIDENCE`, otherwise mark the task `- [!]`
with the reason. The check cannot see a mutation left in a file that is *also* in `IMPL_FILES`;
there, rely on `RED_EVIDENCE`'s "reverted; re-run green" and the full-suite run, and treat
`RED_EVIDENCE` missing either as a contract violation.

**CHARACTERISED:**
1. `IMPL_FILES` must be empty and `TEST_FILES` non-empty; otherwise treat as a contract violation
   and send it back.
2. **Commit one — the test:**
   ```bash
   git add [TEST_FILES]
   git commit -m "test: [DESCRIPTION]

   - Test: When_[condition]_should_[expected_behavior]
   - Characterisation — RED observed via: [RED_EVIDENCE]
   - Task: [task number]/[total] ([section heading])

   Co-Authored-By: Claude Opus <noreply@anthropic.com>
   Co-Authored-By: Claude Sonnet <noreply@anthropic.com>"
   ```
3. **Commit two — the bookkeeping**, as for GREEN.
4. Count this task toward the batch.

**GREEN:**
1. **Sanity-check the file lists first.** A `GREEN` result with **empty** `TEST_FILES` *and*
   `IMPL_FILES` is a contract violation — a passing task should have written source. Do NOT
   commit a `feat:` with no source changes. Send it back to the sub-agent and ask whether it
   meant `ALREADY_COMPLETE` (behavior already existed) before proceeding.
2. **Commit one — the change:**
   ```bash
   git add [TEST_FILES] [IMPL_FILES]
   git commit -m "feat: [DESCRIPTION]

   - Test: When_[condition]_should_[expected_behavior]
   - Implementation: [brief description]
   - Characterisation — RED observed via: [RED_EVIDENCE]   (only when RED_EVIDENCE names a mutation)
   - Task: [task number]/[total] ([section heading])

   Co-Authored-By: Claude Opus <noreply@anthropic.com>
   Co-Authored-By: Claude Sonnet <noreply@anthropic.com>"
   ```
   Match the prefix to the task's shape (Step 3): `feat:`/`fix:` behavioural, `test:` test-only,
   `refactor:` structural, `docs:` documentation, `chore:` scaffolding.
   (Both models contributed: the main agent on **opus** orchestrated and committed; the
   sub-agent on **sonnet** wrote the test + implementation.)
3. **Commit two — the bookkeeping:** use Edit to change `- [ ]` to `- [x]` in `tasks.md`, then:
   ```bash
   git add specs/{current-spec}/tasks.md
   git commit -m "docs: mark task [N] complete

   Co-Authored-By: Claude Opus <noreply@anthropic.com>"
   ```
4. Count this task toward the batch.

**ALREADY_COMPLETE:**
1. The behavior already existed, so the sub-agent wrote **no** source — there is no change commit.
2. Mark the task complete (`- [ ]` → `- [x]`) and commit the tick **alone** (do NOT re-stage
   `[TEST_FILES]`/`[IMPL_FILES]`, which are empty):
   ```bash
   git add specs/{current-spec}/tasks.md
   git commit -m "docs: mark task [N] complete — behavior already existed

   - Task: [task number]/[total]

   Co-Authored-By: Claude Opus <noreply@anthropic.com>"
   ```
3. Count this task toward the batch.

**FAILED:**
1. Mark the task as failed: change `- [ ]` to `- [!]` in `tasks.md`.
2. Append a comment to the task line: ` <!-- IMPLEMENT-FAILED: [FAILURE_REASON] -->`
3. Commit the failure marker so the next iteration skips it:
   ```bash
   git add specs/{current-spec}/tasks.md
   git commit -m "chore: mark task [N] failed — [short reason]"
   ```
   If the sub-agent left partial source edits, the default is to **discard them** so only
   the failure marker is committed. Discard them with a **scoped** checkout limited to the
   exact files the sub-agent reported — never a blanket `git checkout --`, which would also
   throw away unrelated working-tree changes:
   ```bash
   git checkout -- [TEST_FILES] [IMPL_FILES]
   ```
   If `STATUS: FAILED` but the sub-agent reported **no** files (it failed before writing
   anything), the path list is empty — **skip this checkout entirely** (a bare
   `git checkout --` errors with "Nothing specified") and just commit the failure marker.
   Only KEEP the partial edits (and add them to the marker commit) if BOTH hold:
   the build of the affected project[s] succeeds, AND the edits are confined to the
   reported `TEST_FILES`/`IMPL_FILES` (no stray changes elsewhere). If either is in doubt,
   discard.
4. Count it toward the run's failures (Step 3 stops at three) and go on to the next task — do NOT get stuck.

> **On editing an approved `tasks.md`.** `.tasks-approved` freezes the *content* of the task list —
> what the tasks are. Checkbox state (`[ ]` → `[x]` / `[!]`) is progress bookkeeping, not content,
> and this command writes it in both gears. An unattended task never rewords, adds, removes or
> reorders a task, because nobody is present to approve the change; if a task is wrong, mark it
> `- [!]` and let the user decide. (The owner may amend the list in an interactive session, for
> example after a refactoring or smells review, and the loop then runs the amended list.)
>
> **Never stage `.current-gear`** — it is gitignored working state, not part of the change.
### Step 6: Commit a Gated Task — Two Commits

After completing Red-Green-Refactor for a behavior. **The two-commit shape is required in both
gears** — the behaviour and the bookkeeping are separate concerns, and a reviewer reading the
history should see the behaviour commit without a task-list tick mixed into it.

1. **Commit one — the behaviour.** Stage only the test and implementation files:
   ```bash
   git add [test-file] [implementation-files]
   git commit -m "feat: [behavior description]

   - Test: When_[condition]_should_[expected_behavior]
   - Implementation: [brief description]

   Co-Authored-By: Claude Sonnet 4.5 <noreply@anthropic.com>"
   ```
   Use `test:` instead of `feat:` when the task added only a test — including a characterisation
   test and generated test files — and `fix:` for a bug fix. For a characterisation test, add a
   `- Characterisation — RED observed via: [mutation]` line. **Before staging, run
   `git status --porcelain`** and confirm no production file is still modified by a mutation.

2. **Commit two — the bookkeeping.** Use Edit to check off the completed task in
   `specs/{current-spec}/tasks.md`, then commit that **alone**:
   ```bash
   git add specs/{current-spec}/tasks.md
   git commit -m "docs: mark task [N] complete

   Co-Authored-By: Claude Sonnet 4.5 <noreply@anthropic.com>"
   ```

Never stage `.current-gear` — it is gitignored working state, not part of the change.
### Step 7: Next Task

Return to **Step 3** for the next task. Within a batch, do **not** ask "continue to the next
task?" — the batch already answered. Step 3 decides whether to stop.

- **Unattended tasks** get a **fresh sub-agent** each (fresh context). Drive the loop yourself;
  do not wait for the user.
- **Self-pacing across context windows.** For a long unattended batch that would outgrow one
  context window, use `ScheduleWakeup` to re-enter later, carrying the batch, the starting point
  and the run's counters (completed, failed) in the wake-up prompt. For a short run, loop inline.
- **Interactive cancel.** The user can press **Esc** while a wake-up is pending. Three ways stop
  an unattended run: `RALPH_STOP`, `/spec:gear review-before` (which gates the next task rather
  than stopping), and Esc.

### Step 8: Summary

**ALWAYS** print this at the end, however the run stopped:

```
=== IMPLEMENT SUMMARY ===
Spec: specs/{current-spec}/
Batch: 1 | N | phase "{section}" | all
Gears this run: review-before ×G, review-after ×A
Tasks completed this run: N
Tasks failed this run: F
Total tasks complete: X/Y
Tasks remaining: Z
Status: BATCH_DONE | STOPPED | FAILURES | ALL_DONE
Next task: [task N — one-line description, or "none"]
=== END IMPLEMENT ===
```

- `BATCH_DONE`: the batch is complete; more tasks may remain — run `/spec:implement` again.
- `STOPPED`: halted by `RALPH_STOP` (or Esc).
- `FAILURES`: three tasks failed this run; look at the `- [!]` tasks before going on.
- `ALL_DONE`: no unchecked task remains.

**When no unchecked tasks remain**, size the comments the whole branch added before handing back —
`dotnet run .agents/crave/scripts/refactor/comment_census.cs -- $(git merge-base HEAD master)` —
and, if the `refs` column is non-zero or comments sit in method bodies, recommend
`/refactor:tidy-comments` (no arguments) before the PR. Report it; do not run it on the user's behalf.

## Important Reminders

### Test-First Requirements

- **NEVER write implementation before writing a failing test** — in either gear
- **Get user approval of the test before implementing whenever the gear is `review-before`** (the
  default). Only a deliberate, scoped, reasoned `review-after` gear removes that pause, and it
  removes nothing else
- Each test should represent the smallest possible behavioral step
- The next test should be the most obvious step toward implementing the requirement

### What `review-after` does NOT remove (see *What neither gear drops*)

- **RED first** — the test is observed failing for the right reason before any production code
- **The full regression suite** — not just the new test's own filtered run
- **The two-commit shape** — `feat:`/`test:` for the behaviour, then a separate `docs:` for the
  task-list tick
- **The test-authoring conventions** in [.agent_instructions/testing.md](../../../.agent_instructions/testing.md) — naming, test doubles, and the conventions the
  project says hold in both gears

### Code Quality Requirements

- Follow ALL guidelines in .agent_instructions/testing.md
- Follow ALL guidelines in .agent_instructions/code_style.md
- Keep changes small and incremental
- Each Red-Green-Refactor cycle should take minutes, not hours
- Commit frequently (after each successful cycle)

### Test Scope

- Only test public exports from assemblies
- Don't test private or internal implementation details
- Use in-memory implementations (InMemory*) for I/O, not mocks
- Tests should be coupled to behavior, not implementation

### Design Principles

- Responsibility Driven Design: Focus on "knowing", "doing", "deciding"
- Distribute behavior: Make objects smart
- Preserve flexibility: Interior details should be changeable
- Avoid primitive obsession: Use expressive types
- Keep methods small: Single responsibility, minimal indentation

### Running unattended

- **No questions once the run has started** — only Step 0 may ask
- **One task list**: `tasks.md`. Nothing regenerates a task list
- **Re-read the gear before every task** — a downshift is the user's way back in
- **NEVER push to remote** — the human decides when to push
- **Never stage `.current-gear`** — gitignored working state
- **The sub-agent never commits, never pushes, never edits `tasks.md`**

## Example Session

```
Gear: ✅ review-before (default — approval gate armed)

🔴 RED Phase:
Creating test: When_message_is_invalid_should_send_to_dead_letter_queue.cs
[Shows test code]
Test fails with: "Method SendToDeadLetterQueue not found"

✅ USER APPROVAL:
Asking: Should I proceed to make this test pass?
User: Yes, proceed

🟢 GREEN Phase:
Adding SendToDeadLetterQueue method to OrderMessageConsumer
[Shows implementation]
Test now passes ✓
All tests pass ✓

🔵 REFACTOR Phase:
Extracting message validation to IsValidMessage method
Renaming variable for clarity
[Shows refactored code]
All tests still pass ✓

✓ Committed: feat: add dead letter queue for invalid messages
✓ Committed: docs: mark task 7 complete

Ready for next behavior!
```

### An unattended batch

```
/spec:implement --batch phase
Gear: ➖ review-after (specs/0027-…/.current-gear, scoped to "Phase 5 — Provider rejection tests")
Batch: phase "Phase 5 — Provider rejection tests", from task 7

Task 7 → sub-agent (sonnet) … STATUS: GREEN, RED proved, full suite green
✓ Committed: feat: add dead letter queue for invalid messages
✓ Committed: docs: mark task 7 complete
Task 8 → sub-agent … STATUS: FAILED — needs a design decision the ADRs don't make
✓ Committed: chore: mark task 8 failed — needs a design decision
Task 9 → sub-agent … STATUS: GREEN
…
=== IMPLEMENT SUMMARY ===
Batch: phase "Phase 5 — Provider rejection tests"
Gears this run: review-before ×0, review-after ×4
Tasks completed this run: 3
Tasks failed this run: 1
Status: BATCH_DONE
Next task: task 11 — Phase 6, first task
=== END IMPLEMENT ===
```
