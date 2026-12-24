---
allowed-tools: Bash(cat:*), Bash(test:*), Bash(ls:*), Bash(echo:*), Bash(date:*), Bash(grep:*), Bash(dotnet:*), Bash(git:*), Read, Write, Edit, Glob, Grep, Agent, AskUserQuestion, ScheduleWakeup
description: Unattended TDD implementation from the approved tasks.md (review-after gear + self-driving loop)
argument-hint: [count]
---

## Context

Current spec directory: specs/

**Workflow**: Unattended TDD implementation from the spec's **approved `tasks.md`** — the same task
list `/spec:implement` works from, in the same format. A self-driving loop processes unchecked tasks
one after another until a user-chosen bound, a STOP signal, a downshift of the review gear, or all
tasks are done.

**TDD Cycle**: 🔴 Red → 🟢 Green → 🔵 Refactor (no approval pause)

### This command is the `review-after` driver

There is one task-list format (`tasks.md`) and one gate-state mechanism (the **review gear**, see
[ADR 0071](../../../docs/adr/0071-tdd-review-gear.md) and [`gear.md`](gear.md)). This command does
not have its own format and does not regenerate anything — it is simply the driver that runs
`tasks.md` in the `review-after` gear, in a loop, unattended.

- `/spec:implement` — one task at a time, honours whichever gear is set.
- `/spec:ralph-implement` — a loop, **always `review-after`**, and it writes that gear so the state
  on disk matches what is actually happening.

**`review-after` removes the human approval pause and nothing else.** RED-first, the full regression
suite, the two-commit shape, and every test-authoring convention hold here exactly as they do in
`/spec:implement`. See *What this loop must never drop*, below.

**Runtime model — Opus orchestrator + auto mode (advisory).** This command is designed to run
**unattended**:

- **Run it on Opus.** The orchestrator (this main agent) should be on **opus** — it is the
  required model for **auto mode**, and the policy for the unattended path. If the session is
  not on opus, advise the user to switch (`/model opus`) before a real unattended run.
- **Enable auto mode.** Auto mode is a *permission mode* configured outside this command
  (Claude Code settings, or `CLAUDE_CODE_ENABLE_AUTO_MODE` on cloud providers; Opus-gated). It
  lets the loop run without per-action permission prompts. This command **cannot** toggle it.
  **Advise, then proceed**: if it looks like auto mode is off (you are hitting permission
  prompts), warn the user that the loop will pause for approvals and is not truly unattended —
  but still run. Do not hard-block.

**AskUserQuestion — setup only.** This command may use `AskUserQuestion` **only** in the
up-front setup (Step 0): the auto-mode/Opus advisory, the gear reason, and choosing the run bound.
Once the loop starts it is fully unattended — **never** prompt the user mid-loop.

**Sub-agent (cost control): Sonnet.** Each task's Red→Green→Refactor cycle is delegated to a
sub-agent (`subagent_type: "general-purpose"`, **`model: "sonnet"`**). The orchestrator stays
on opus for cheap bookkeeping; the expensive per-task implementation churn runs on the cheaper
**sonnet** sub-agent and in its own context, keeping it out of the loop's opus context. The
sub-agent writes the test + implementation files and RETURNS a structured result. The MAIN
agent owns everything that must stay sequential and authoritative: the STOP-file check, the gear
check, task selection, the run count, marking the checkbox, **the git commits**, and the summary.
The sub-agent NEVER commits, NEVER pushes, and NEVER edits `tasks.md`. See
`.claude/commands/spec/README.md` → "Sub-agents & model policy".

Tasks are processed **strictly sequentially** — they are dependency-ordered and each gets
its own commits. Do not parallelise.

## What this loop must never drop

Running unattended changes *who reviews when*. It changes nothing else. Every task in this loop:

- **Proves RED first** — the test is run and observed to fail *for the right reason* before any
  production code is written. A task whose test passes on first run is `ALREADY_COMPLETE`, never a
  licence to write the implementation anyway — **except** a `CHARACTERISE` task, whose RED is
  observed through the task's named production mutation instead, and a `GENERATE` task, whose
  generated tests pass on first run by design (see the dispatch table). Neither is ever
  `ALREADY_COMPLETE`; a characterisation test is never dropped and never rewritten.
- **Runs the full regression suite** for the affected project(s), not just the new test's own
  filtered run.
- **Produces two commits** — a `feat:`/`test:`/`fix:`/`refactor:` commit for the change, then a
  separate `docs:` commit ticking the task off in `tasks.md`.
- **Obeys every standing test-authoring convention** in [.agent_instructions/testing.md](../../../.agent_instructions/testing.md): naming, test doubles, and the
  conventions the project says hold in both gears.

## Your Task

### Step 0: Advise Runtime, Set the Gear, Ask the Run Bound

This runs **once**, before the loop starts.

1. **Runtime advisory.** Confirm the orchestrator is on **opus** and that **auto mode** is
   expected for an unattended run. If the session is not on opus, advise `/model opus`. If
   auto mode appears off, warn that the loop will pause for permission prompts. Advise — do not
   block.

2. **Set the review gear.** This loop runs `review-after`, so make the state on disk say so —
   otherwise a session that inspects `/spec:gear` mid-run gets a false answer.
   - Read `specs/{current-spec}/.current-gear` if it exists.
   - If it already reads `gear: review-after`, keep it and note its `scope:` — the loop will honour
     that scope (see Step 3).
   - Otherwise ask the user, with `AskUserQuestion`, for the **reason** for the upshift (and offer
     to scope it to a section of `tasks.md` — a heading's text, or a `tasks N-M` range for a
     flat list), then write the file:
     ```
     # Working state — untracked. Shift with /spec:gear.
     gear: review-after
     scope: {heading text or `tasks N-M`, or omit for spec-wide}
     driver: ralph
     shifted: {today} — {reason}
     ```
   - Add or update the pointer line in `PROMPT.md` so a fresh session finds the gear (see
     [`gear.md`](gear.md) → *Record it in `PROMPT.md`*).

3. **Choose the bound.** The loop needs a stopping bound. If a numeric `count` was passed in
   `$ARGUMENTS`, take that as the **tasks** bound and skip the prompt. Otherwise use
   `AskUserQuestion` to ask the user which bound to use and its value:

   - **Tasks** — stop after **N tasks complete** this run (a task "completes" on `GREEN`,
     `CHARACTERISED` or `ALREADY_COMPLETE`; `FAILED` does not count). This is the `count` argument.
   - **Turns** — stop after **N loop iterations** attempted, regardless of outcome (so a run
     of failures still terminates). Use when you want to cap effort, not completions.
   - **Budget** — stop when roughly **N output tokens** have been consumed by the run. Use the
     turn's token budget (a `+Nk`-style directive) when one is set; otherwise approximate and
     stop once the loop has clearly consumed the requested budget.

   Record the chosen bound type and value. Default if the user gives nothing and no `count`
   was passed: **Tasks = 1**.

### Step 1: Check the Stop Conditions

Two independent ways to halt, both checked **before every task**:

1. **STOP file** — a file named `RALPH_STOP` at the repository root. The unattended kill-switch:
   `touch RALPH_STOP` from another terminal.
2. **Gear downshift** — `specs/{current-spec}/.current-gear` reads `gear: review-before` (or the
   file has been deleted, or is unparseable). The user has decided the work needs per-test review
   again. **This is not a failure.** Stop cleanly; nothing already completed is unwound or redone,
   and `/spec:implement` picks up from the next unchecked task under the restored gate.

If either holds:
```
=== RALPH SUMMARY ===
Tasks completed this run: 0
Total tasks complete: X/Y
Tasks remaining: Z
Status: STOPPED | DOWNSHIFTED
=== END RALPH ===
```
Then STOP immediately. On `DOWNSHIFTED`, also print the next unchecked task and the exact
`/spec:implement` command to resume with.

### Step 2: Resolve the Route and Gather Context

Resolve the route first, before reading anything else. `{command}` is `/spec:ralph-implement`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The active specification directory is the report's `spec`. Never read the approval marker files
yourself: the route report is the only source of whether the loop may start.

1. If `hand_off.precondition.holds` is false, print `hand_off.precondition.message` and exit,
   creating or modifying no file.
2. Read `specs/{current-spec}/tasks.md` — the task list. There is no `ralph-tasks.md`; do not
   create one.
3. If `known_kinds.design` is not `null`, read `specs/{current-spec}/.adr-list` — the ADR paths to
   hand to each sub-agent. With no `design` step on the slip, there are no ADR paths to hand over.

The main agent does **not** read the ADR bodies here — that is deliberate. Its role in this
command is bookkeeping (task selection, commits, marking, count); the per-task TDD context
(including the relevant ADRs) is read by the **sub-agent** from the paths the main agent passes.
This keeps the main agent's context lean.

### Step 3: Select the Next Task

Scan `tasks.md` top to bottom for the first task that is:

- unchecked (`- [ ]`) — skip `- [x]` (done) and `- [!]` (failed earlier this run), and
- **within the gear's `scope:`**, if one is set — see [`gear.md`](gear.md) → *Reading a `scope:`*.
  If the next unchecked task falls outside the scope, the loop's work is finished: stop with
  `Status: SCOPE_COMPLETE` and name the task it stopped before.

#### Dispatch on the task's shape

`tasks.md` is a general task list, and the labels in use across this repository vary. Match the
task's leading bold label **case-insensitively**, and treat the synonyms below as one shape — the
project's `/refactor:tidy-first` vocabulary and the `STRUCTURAL` label mean the same thing, and `DOC`,
`DOCS` and `DOCUMENT` likewise. Do not invent a new label; match what the file says.

| Task shape | Labels seen in `specs/` | Handling |
|------------|-------------------------|----------|
| **Behavioural** | `TEST + IMPLEMENT` | The normal case — Step 4's Red→Green→Refactor cycle. The task's `⛔` line is a `review-before` instruction; under `review-after` it does not fire, and that is the *only* thing the gear changes about the task. |
| **Test only** | `TEST`, `TEST (RED)` | Write the test and prove it fails for the right reason. If the task's own text asks only for the test, stop there and commit as `test:`. If the very next task is the matching `IMPLEMENT`, do **not** run ahead into it — it is its own task and its own commit. |
| **Implementation only** | `IMPLEMENT` | Only run this when the test that specifies it already exists — i.e. the preceding `TEST` task is already `- [x]`, or the task names an existing failing test. Make that test pass, then the full suite. **If no such test exists, mark `- [!]`** with `RALPH-SKIPPED: IMPLEMENT task with no preceding test`. An unattended TDD loop must never write implementation that no test demanded. |
| **Structural** | `TIDY FIRST`, `TIDY`, `TIDY-FIRST`, `STRUCTURAL` | No new test. Require the **existing** suite green before *and* after. Commit as `refactor:`. Behaviour must not change; if a test's result changes, the refactoring was wrong — revert and mark `- [!]`. |
| **Characterisation** | `CHARACTERISE` | A test for behaviour an earlier task may already deliver (one task per acceptance criterion makes these unavoidable). Every test file the task names must be **observed RED** — either on first run, or under the task's **named RED mutation**. For each test file that passes on first run: apply the named mutation (a temporary change to *production* code, never to the test), confirm the test fails **on the assertion the task names** (not a compile error or an unrelated exception), **revert the mutation**, confirm green. If a test file fails on first run, the behaviour is missing: continue as Behavioural for that file, using the task's implementation notes. **Never revise the test and never return `ALREADY_COMPLETE`.** If a green-on-arrival file has no named mutation, or the mutation does not produce the named failure, return `FAILED`. Returns `CHARACTERISED` when no production code was kept, `GREEN` otherwise. |
| **Generated** | `GENERATE` | The test files are rendered by a generator and must **never** be hand-written. Run the generator exactly as the task says, build, run the generated tests and the task's named audit, and return the generated files under `TEST_FILES` with `STATUS: GREEN` (commit as `test:`). Never `ALREADY_COMPLETE` — generated files passing on first run is the expected case, and they must still be committed. If the generated tests fail, return `FAILED`. |
| **Documentation** | `DOC`, `DOCS`, `DOCUMENT` | No test. Delegate the edit; commit as `docs:`. That is the change commit for the task — the checkbox tick still gets its own second commit. |
| **Scaffolding** | `SETUP` | Project/config/package scaffolding. No test, but the build of the affected project(s) (`.agent_instructions/build_and_development.md` § *Building the Solution*) MUST succeed. Commit as `chore:`. |
| **Checkpoint** | `VERIFY`, `VALIDATION` | Run the checks the task names and report. A checkpoint asserts the state is already correct, so it should need **no** source change: if it passes, tick it with the `docs:` bookkeeping commit alone. If it fails, or would require a change to pass, mark `- [!]` with the failure — do not "fix" it here, because whatever it caught belongs to some other task. |
| **Project** | `PROJECT` | The tag `/spec:tasks` requires for work that is not a feature test: phase verification, environment checks, project setup. Handle it by what the task asks for. **Verification or check** ("verification", "Check that ...", "Confirm ..."): run the checks the task names, with no source change; if they pass, tick it with the `docs:` bookkeeping commit alone, and put what was observed (versions, counts, outcomes) in that commit's body when the task asks to record it. **Setup** (the task asks for project, config or package changes): as Scaffolding, the build of the affected project(s) MUST succeed, commit as `chore:`. If a check fails, would need a source change to pass, or the task is a mix you cannot classify, mark `- [!]` with the failure or `RALPH-SKIPPED: PROJECT task needs a decision` — never "fix" it here, because whatever it caught belongs to some other task. A verification that finds a fixable gap (a missing test category, say) is `- [!]` too: the fix is for a person to approve. |
| **Anything else** | free prose, unlabelled | Do **not** guess: mark `- [!]` with `RALPH-SKIPPED: unrecognised task shape, needs /spec:implement`, commit the marker, and continue. An unattended loop should skip what it does not understand, not improvise. |

These labels were taken from the ~750 tasks currently in `specs/`. If you meet a label that is not
listed, that is the "anything else" row — skip it and let a human decide, rather than mapping it to
the nearest row by guesswork.

If no unchecked tasks remain:
```
=== RALPH SUMMARY ===
Tasks completed this run: 0
Total tasks complete: X/Y
Tasks remaining: 0
Status: ALL_DONE
=== END RALPH ===
```
Then STOP.

### Step 4: Delegate the Cycle to a Sub-Agent

**First, record the baseline** for Step 5's leftover-mutation check:
`git status --porcelain > {scratchpad}/ralph-baseline.txt`. Anything already modified or untracked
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
   anything else** and follow it, invoked from `/spec:ralph-implement` and so in `review-after`.
   Render it for the agent that runs the sub-agent:

   - Claude Code: the Skill tool, with skill `a:b` (for example `tdd:test-first`) and the rest of
     the line as its arguments.
   - OpenCode: its `skill` tool, on skill `a-b` (for example `tdd-test-first`).
   - Codex: `$a-b` (for example `$tdd-test-first`).
   - Any agent, if loading fails: read the skill's file directly (`.claude/commands/<a>/<b>.md`).

5. The cycle instructions, code-style rules, and hard constraints below — and, for a
   `CHARACTERISE` or `GENERATE` task, the matching **shape cycle** below, which takes precedence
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
  **Not for a `CHARACTERISE` or `GENERATE` task** — follow its shape cycle below instead.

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
3. **Passes** → apply the task's **named RED mutation** (the 🔁 bullet) to production code, never to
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

#### Hard constraints for the sub-agent (include in the prompt)

- **NEVER** run `git commit`, `git add`, or `git push`.
- **NEVER** edit `tasks.md` or `.current-gear`.
- Only create/modify the test file(s) and implementation source file(s) — plus, for a `GENERATE`
  task, the files the generator renders. A RED mutation is reverted before you return.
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

### Step 5: Process the Result, Commit, and Mark (MAIN agent)

Read the sub-agent's returned result and act on its `STATUS`. **Every outcome produces the
two-commit shape**: the change, then the bookkeeping.

**Before any outcome's commits — leftover-mutation check.** Run `git status --porcelain` and
compare it with the Step 4 baseline. Any entry that is new since the baseline and lies outside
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
4. Count this task toward the run count.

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
4. Count this task toward the run count.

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
3. Count this task toward the run count.

**FAILED:**
1. Mark the task as failed: change `- [ ]` to `- [!]` in `tasks.md`.
2. Append a comment to the task line: ` <!-- RALPH-FAILED: [FAILURE_REASON] -->`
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
4. Count it toward the run count and proceed to the next task — do NOT get stuck.

> **On editing an approved `tasks.md`.** `.tasks-approved` freezes the *content* of the task list —
> what the tasks are. Checkbox state (`[ ]` → `[x]` / `[!]`) is progress bookkeeping, not content,
> and both `/spec:implement` and this loop write it. This loop never rewords, adds, removes or
> reorders a task, because nobody is present to approve the change; if a task is wrong, mark it
> `- [!]` and let the user decide. (The owner may amend the list in an interactive session, for
> example after a refactoring or smells review, and the loop then runs the amended list.)
>
> **Never stage `.current-gear`** — it is gitignored working state, not part of the change.

### Step 6: Check Continuation (self-driving loop)

This is the loop. After each task, check ALL of these stop conditions — if **any** holds, go
to Step 7 and stop; otherwise continue the loop:

1. **STOP file**: `RALPH_STOP` exists at repo root → stop (`STOPPED`). The unattended kill-switch.
2. **Gear downshift**: `.current-gear` now reads `review-before`, is gone, or is unparseable →
   stop (`DOWNSHIFTED`). Re-read the file **every** iteration; this is how the user takes back
   per-test review mid-phase without losing the work already done.
3. **Bound reached** (the bound chosen in Step 0) → stop (`BOUND_REACHED`):
   - **Tasks**: completed tasks this run (GREEN + CHARACTERISED + ALREADY_COMPLETE) ≥ N
   - **Turns**: iterations attempted this run (including FAILED) ≥ N
   - **Budget**: output tokens consumed this run have reached ~N
4. **Scope exhausted**: the gear has a `scope:` and the next unchecked task is outside it → stop
   (`SCOPE_COMPLETE`).
5. **All done**: no more `- [ ]` tasks remain in `tasks.md` → stop (`ALL_DONE`).

If none hold, **continue to the next task**: return to **Step 1** with a **fresh sub-agent**
(fresh context). Drive this yourself — do not wait for the user.

**Self-pacing across context windows.** For a long run that would outgrow a single context
window, use `ScheduleWakeup` to re-enter the loop later (carry the same bound and the run
counters in the wake-up prompt) — this is the in-session equivalent of the old bash runner.
For a routine short run, just loop inline. Either way, the loop is unattended once Step 0 is
done.

**Interactive cancel.** Independent of `RALPH_STOP`, the user can press **Esc** while a
self-paced wake-up is pending to cancel the loop. Three mechanisms stop it: `RALPH_STOP` for a
fully unattended kill, `/spec:gear review-before` for a deliberate return to gated review, and Esc
for an at-the-keyboard cancel.

### Step 7: Print Summary

**ALWAYS** print this structured summary at the end, regardless of how you stopped:

```
=== RALPH SUMMARY ===
Spec: specs/{current-spec}/
Gear: review-after [scoped to "{phase}"]
Bound: tasks=N | turns=N | budget=N
Iterations this run: I
Tasks completed this run: N
Total tasks complete: X/Y
Tasks remaining: Z
Status: BOUND_REACHED | STOPPED | DOWNSHIFTED | SCOPE_COMPLETE | ALL_DONE
Next task: [task N — one-line description, or "none"]
=== END RALPH ===
```

Status meanings:
- `BOUND_REACHED`: Hit the chosen bound (tasks / turns / budget); more tasks may remain
- `STOPPED`: Halted due to `RALPH_STOP` file (or user Esc)
- `DOWNSHIFTED`: The gear was shifted to `review-before` — resume with `/spec:implement`; nothing
  completed was unwound
- `SCOPE_COMPLETE`: Every task under the gear's scoped phase is done; widen or move the scope with
  `/spec:gear` to continue
- `ALL_DONE`: No more tasks in `tasks.md`

## Important Reminders

- **AskUserQuestion is for Step 0 setup only** — never prompt the user once the loop is running
- **Run on opus with auto mode** for a true unattended run; the per-task sub-agent stays sonnet
- **One task list**: `tasks.md`. There is no `ralph-tasks.md` and nothing regenerates a task list
- **`.tasks-approved` is required** — this loop runs an approved list
- **Re-read the gear every iteration** — the downshift is the user's way back in
- **NEVER push to remote** — the human decides when to push
- **Two commits per task** — the change, then the checkbox tick
- **Never stage `.current-gear`** — gitignored working state
- **The gear removes the pause, not the discipline** — RED-first, full suite, conventions all hold
- Follow ALL guidelines in .agent_instructions/testing.md and .agent_instructions/code_style.md
