---
allowed-tools: Bash(cat:*), Bash(test:*), Bash(ls:*), Bash(echo:*), Bash(dotnet:*), Bash(git:*), Read, Write, Edit, Glob, Grep, AskUserQuestion
description: Write the failing regression test for a confirmed bug and fix it (delegates to /tdd:test-first)
argument-hint: (no arguments — operates on the active bug)
---

## Context

Current bug: !`cat bugfixes/.current-bug 2>/dev/null || echo "No active bug"`

## Your Task

**Workflow**: Issue → Triage → Confirm (✋ gate) → **Test-first and fix (✋ gate)** → Verify

Write the **failing regression test** that pins the confirmed bug, then make it pass. This step
runs `/tdd:test-first` from RED to REFACTOR: it carries the confirmed diagnosis and the fix's scope
in, `/tdd:test-first`'s own IDE-approval gate governs the test before any implementation, and
approving the test approves the fix.

> **Always gated.** The TDD review gear ([ADR 0071](../../../docs/adr/0071-tdd-review-gear.md)) is a
> spec-workflow mechanism: `/spec:gear` disarms the approval pause for one *spec*, and bugfixes are
> outside it. Never read `specs/*/.current-gear` here, and never infer a gear from an ungated spec
> run happening on the same branch. A regression test pins a defect a human already had to reason
> about at the Confirm gate; it gets read before the fix, every time.

> **Recommended model: `sonnet`.** This step writes a test in the main agent and runs `dotnet`,
> so it is implementation work — match the model policy for implementation
> (`.claude/commands/bugfix/README.md` → "Sub-agents & model policy"). If your session is on
> opus, consider switching to sonnet first.

### Step 1: Enforce the Confirm Gate

1. Read `bugfixes/.current-bug`. If absent, tell the user to run `/bugfix:triage` and stop.
2. Verify `bugfixes/{current-bug}/.confirm-approved` exists. **If it does not, stop** and tell the
   user to run `/bugfix:confirm` first — a regression test must pin a *confirmed* cause, not an
   assumed one.
3. Read `bugfixes/{current-bug}/bugfix.md` for the Confirmed Root Cause, Evidence, and **Scope
   Notes** (the test set must also cover any additional defects surfaced at Confirm).
4. **Resuming:** if the Status is already `Tested`, the regression test was approved in an earlier
   run. Run it to confirm it is still red, then continue `/tdd:test-first` from GREEN with the
   scope in Step 2.

### Step 2: Delegate to /tdd:test-first

Hand the confirmed behaviour to the `/tdd:test-first` workflow. Frame the behaviour from the
**Confirmed Root Cause**, not the raw symptom — e.g. for #4054:
`/tdd:test-first when a message with a SessionId header is round-tripped through the ASB
serializer the reserved header is read back case-insensitively and not leaked into
ApplicationProperties`.

Follow `/tdd:test-first` exactly:
- 🔴 RED: write the test per `.agent_instructions/testing.md` conventions
  (`When_[condition]_should_[behavior]`, one test per file, Arrange/Act/Assert, Evident Data,
  InMemory* for I/O, public exports only) and run it to confirm it fails for the right reason. If the run reports that **no tests matched** the filter, that is a setup error (a wrong filter, or a test that was not discovered or built), not RED, whatever the exit code: `.agent_instructions/build_and_development.md` § *Running Tests* says how this project reports it. Fix the filter or the build and run again.
- ✋ **APPROVAL GATE**: `/tdd:test-first` requires explicit user approval of the test before any
  implementation. Honour it. This gate is unconditional in the bugfix workflow; there is no gear
  to shift. On approval, record the test (Step 3) before going on.
- 🟢 GREEN and 🔵 REFACTOR, scoped by the diagnosis. Alongside `/tdd:test-first`'s rules:
  - **Scope**: the minimum change the Confirmed Root Cause and Scope Notes require. No speculative
    edits, no unrequested improvements, no default changes.
  - **Tidy first**: if the code needs structural cleanup *before* the fix is safe (a large method
    to break up, duplicated logic to consolidate), do it first through `/refactor:tidy-first`, as
    its own `refactor:` commit, then make the `fix:` change. Never mix the two in one commit
    (`.agent_instructions/code_style.md`).
  - **Parity**: if the cause touches one of the backends that `.agent_instructions/testing.md`
    § *Integration Tests* says must behave the same, and the Scope Notes flagged parity, apply the
    equivalent fix to the others.
  - **No explanatory comment**: the root cause and why this fix was chosen go in `bugfix.md`, the
    commit and the PR, not the code (`.agent_instructions/documentation.md` § *Comments in Code*).
    No issue or bugfix numbers in the source.

If the Scope Notes listed additional defects, write a failing test for each (run `/tdd:test-first`
once per behaviour) so the fix can't leave a known defect uncovered. Get every test approved
before writing any fix code.

### Step 3: Record the Test

When the user approves the test, use `Edit` to fill the **Regression Test** section of
`bugfixes/{current-bug}/bugfix.md` with the test file path(s), and set Status to `Tested`. If the
user stops here, a later `/bugfix:test` resumes from GREEN (Step 1).

### Step 4: Record the Fix

Run the regression test(s) with the command `.agent_instructions/build_and_development.md`
§ *Running Tests* gives for running one test. Once they pass, use `Edit` to fill the **Fix**
section of `bugfix.md` with the files changed and a one-line summary, and set Status to `Fixed`. Report the
result faithfully: if a test is still red, keep going; do not declare success. A run in which no
tests matched is neither red nor green: fix the filter and run again.

### Step 5: Next Steps

Remind the user to run `/bugfix:verify` to run the broader suite before committing and opening a PR.
