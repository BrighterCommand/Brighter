---
allowed-tools: Bash(cat:*), Bash(test:*), Bash(ls:*), Bash(echo:*), Bash(dotnet:*), Bash(git:*), Bash(gh:*), Read, Write, Edit, Glob, Grep, AskUserQuestion
description: Run the suite to confirm the fix holds and no regressions; prepare commit/PR
argument-hint: (no arguments — operates on the active bug)
---

## Context

Current bug: !`cat bugfixes/.current-bug 2>/dev/null || echo "No active bug"`

## Your Task

**Workflow**: Issue → Triage → Confirm (✋ gate) → Test-first and fix (✋ gate) → **Verify**

Final step: prove the fix holds and broke nothing, then capture the confirmed root cause in the
commit/PR.

### Step 1: Load State

1. Read `bugfixes/.current-bug`. If absent, tell the user to run `/bugfix:triage` and stop.
2. Read `bugfixes/{current-bug}/bugfix.md` — note the **Regression Test** path(s) and the
   **Confirmed Root Cause** (for the commit/PR body).
3. Read `bugfixes/{current-bug}/.issue-number` for `{issue-number}`. If it is absent, use
   `bugfix.md`'s **Linked Issue**; if that names none either, the commit and PR have no
   `Fixes #` line.

### Step 2: Run the Suite

1. Run the regression test(s), with the command `.agent_instructions/build_and_development.md` § *Running Tests* gives for running one test, and confirm they pass. If no tests matched the filter, that is a setup error, not a pass or a failure: fix the filter and run again.
2. Run the broader suite for the touched project(s) to check for regressions, with the command
   `.agent_instructions/build_and_development.md` § *Running Tests* gives for one project's tests.
   (For integration tests that need infrastructure, such as containers or cloud services, use the
   command that `.agent_instructions/build_and_development.md` names for them; if it names none,
   note that the run requires that infrastructure.)
3. **Report results faithfully.** If anything fails, say so with the output and stop — do not
   declare the bug fixed. The regression test must stay (never delete or `[Skip]` it).

### Step 2a: Check the Comments the Fix Added

A bug fix is where comments like "fix for #4519" or "previously this threw" creep in. Before marking
the bug verified, size the comments the branch added, including uncommitted work:

```bash
dotnet run .agents/crave/scripts/refactor/comment_census.cs -- $(git merge-base HEAD master)
```

If the `refs` column is non-zero, or the fix put comments inside method bodies (other than
`//Arrange` `//Act` `//Assert`), bring them into line with
[documentation.md § Comments in Code](../../../.agent_instructions/documentation.md#comments-in-code)
— for more than a line or two, run `/refactor:tidy-comments` with no arguments. The confirmed root
cause belongs in the commit and PR body (Step 4), not in a comment. Re-run Step 2 afterwards; the
regression test must pass unedited.

### Step 3: Mark Verified

Use `Edit` to set Status to `Verified` in `bugfixes/{current-bug}/bugfix.md`.

### Step 4: Suggest Commit and PR (capture root cause, link, don't auto-close)

Propose a `fix:` commit and PR that **capture the confirmed root cause** and **link** the issue so
merging closes it — but do **not** close the issue from this command.

Suggested commit message:
```
fix: {one-line summary of the behavioural fix}

Root cause: {confirmed root cause, 1–2 lines}
{if scope widened: also fixes {additional defect} surfaced during confirmation}

Fixes #{issue-number}

Co-Authored-By: Claude <noreply@anthropic.com>
```

(Use the actual session model in the `Co-Authored-By` trailer if your environment specifies one;
the line above is a stable placeholder so the template doesn't misattribute as models change.)

If structural cleanup was done via `/refactor:tidy-first`, there will already be a separate `refactor:`
commit — keep them distinct.

Suggested PR body should include: the symptom, the **confirmed root cause** and its evidence, the
scope (including any additional defects), and `Fixes #{issue-number}`.

**What the commit holds.** The fix, its regression test(s), and the bug's record:
`bugfixes/{current-bug}/` (`bugfix.md`, `.issue-number`, `.confirm-approved`). The record is
tracked, so the diagnosis and its evidence travel with the fix. `bugfixes/.current-bug` is local
and never committed.

Ask the user (via `AskUserQuestion`) whether to commit / open the PR now, or review first. In the
question, list what the commit will hold, naming `bugfixes/{current-bug}/`, so the user can leave
the record out. Include it unless they do. Do not push or open a PR without the user's go-ahead.

### Step 5: Done

The bug is verified. Closure happens when the PR merges (via `Fixes #N`) — the command never
closes the issue directly.
