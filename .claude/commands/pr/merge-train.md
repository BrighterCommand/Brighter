---
allowed-tools: Bash(dotnet run .agents/crave/scripts/pr/merge_train.cs:*), Bash(gh repo view:*), Bash(gh pr list:*), Bash(gh pr view:*), Bash(gh pr checks:*), Bash(gh pr diff:*), Bash(gh run list:*), Bash(gh run view:*), Bash(gh run watch:*), Bash(git fetch:*), Bash(git rev-parse:*), Bash(git update-ref -d refs/merge-train/:*), Bash(git worktree remove .work/merge-train/:*), Bash(mkdir -p .work/merge-train), Bash(test:*), Read, Write, Edit, Grep, AskUserQuestion
description: Plan, order and merge a batch of done PRs, telling known flaky failures from real ones
argument-hint: "[resume] [<pr-number>...]"
---

# Merge Train

Merges a batch of done pull requests into the base branch one at a time. It plans first: which PRs
are eligible, whether they merge and build together, and in what order. It stops at a ✋ gate for
the owner to approve the plan, then for each PR updates the branch, watches CI, merges and checks
the base branch's CI. When a check fails, it decides whether the failure is a known flake it may
rerun past, or a real failure that stops the train.

Merging is outward-facing and cannot be taken back. The train never merges what the owner has not
approved in this session.

**Arguments**: `$ARGUMENTS`

- No arguments: plan every open PR that carries the ready label.
- PR numbers: plan only those PRs.
- `resume`: carry on with the train recorded in `PROMPT.md` (see *Leave state for the next
  session*). Skip to *Run*, starting from the first row that is not `merged`, after checking that
  each `merged` row is merged (`gh pr view <n> --json state`).

## Rules

- **Never merge a PR that is not approved**, has not passed its required checks on its current head,
  or is not in the plan the owner approved.
- **Never use `--admin`** to merge past a failing check, a missing review or branch protection,
  unless the owner says so for that PR in this session. Asking is fine; assuming is not.
- **Never change labels, branch protection, repository settings or the known flaky tests list**
  without asking. Report what you would change instead.
- **Rerun a known flake once.** A second failure of the same head stops the train.
- **Stop the train, don't skip a PR**, when one fails for a reason the script does not call a known
  flake. Report it and ask how to go on: drop that PR and carry on, wait, or stop.
- **Wait with `gh run watch`, not polling.** A watch can outlast a tool call's time limit when
  runners queue: run it in the background, or watch again.

## Project facts

Read these first. They are the project's, not Crave's:

1. **`.agent_instructions/build_and_development.md` § *Merge train***: the ready label, the merge
   method, and the combined build and test commands. If the section is missing, ask the owner for
   the label and the merge method, and skip the combined build. Suggest adding the section; don't
   add it unasked.
2. **`.agent_instructions/known_flaky_tests.md` § *Known flaky tests***: the known flakes. If the
   file is missing or lists none, every failure stops the train.
3. **`.agent_instructions/testing.md`**: what the test runner prints for a failed test, which you
   need to pull failing tests out of a job's log.

Working files go under `.work/merge-train/`. Before writing one, run `mkdir -p .work/merge-train`;
if `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`.

## Plan

Read-only. Nothing in this phase leaves the machine.

### 1. The base branch and its rules

1. `gh repo view --json nameWithOwner,defaultBranchRef` gives the repository and its base branch.
2. **Is there a merge queue?** Ask GraphQL, which sees a queue however it was set up:

   ```
   gh api graphql -f query='{repository(owner:"<owner>",name:"<repo>"){mergeQueue(branch:"<base>"){url configuration{mergeMethod maximumEntriesToMerge checkResponseTimeout}}}}'
   ```

   A non-null `mergeQueue` means the train runs in **queue mode** (see *Run*). Its
   `mergeMethod` is the method the queue merges with; if it differs from § *Merge train*, say so
   in the plan. Don't rely on the REST rules API for this: a queue turned on in classic branch
   protection does not appear in `rules/branches/<base>`.
3. **The required checks and reviews.** `gh api repos/<owner>/<repo>/branches/<base>/protection`
   gives `required_status_checks` (its `contexts`, and `strict`, which makes each PR be up to date
   before it merges) and `required_pull_request_reviews` (the approving review count).
   `gh api repos/<owner>/<repo>/rules/branches/<base>` gives the same from rulesets
   (`required_status_checks`, with `strict_required_status_checks_policy`, and `pull_request`).
   Read both; a branch can have either or both. If neither call says (they can need admin
   access), treat the branch as strict and say so in the plan.

### 2. Candidates and eligibility

1. Write the candidates' facts to a file:

   ```
   gh pr list --state open --label "<ready label>" --limit 100 --json number,title,isDraft,mergeable,reviewDecision,labels,files,closingIssuesReferences,isCrossRepository,maintainerCanModify,headRefName,headRefOid > .work/merge-train/prs.json
   ```

2. Run the plan script, with `--only <n,n,...>` when PR numbers were given:

   ```
   dotnet run .agents/crave/scripts/pr/merge_train.cs -- plan --prs .work/merge-train/prs.json --label "<ready label>"
   ```

   It prints the eligible PRs in order, the excluded ones with the reason for each, and a last line
   `order: <n> <n> ...`. It excludes drafts, PRs that conflict with the base, PRs whose
   mergeability GitHub has not computed yet, unapproved PRs and PRs without the label. It puts
   fixes for known flaky tests first (a PR that closes an issue the flakes list names, or whose
   title says it fixes a flake), and keeps PRs that change the same files next to each other.
   Exit 1 means no PR is eligible: report the excluded table and stop. Exit 2 is a usage error:
   report it and stop.
3. For each eligible PR, gather what the script cannot see:
   - the required checks on its current head: `gh pr checks <n> --required`;
   - workflow runs waiting for approval, which fork PRs often have:
     `gh run list --branch <headRefName> --status action_required --json databaseId,workflowName,headSha`,
     keeping only runs whose `headSha` is the PR's `headRefOid`;
   - whether it changes anything under `.github/` (from its `files`). A fork PR that changes a
     workflow must not have its runs approved without the owner reading that change. Flag it.

### 3. Do they merge and build together?

1. Fetch the base and each eligible PR's head into a private namespace:

   ```
   git fetch origin <base> +refs/pull/<n>/head:refs/merge-train/<n> ...
   ```

2. Run the conflicts check, with the refs in the planned order:

   ```
   dotnet run .agents/crave/scripts/pr/merge_train.cs -- conflicts --base origin/<base> --keep .work/merge-train/combined refs/merge-train/<n> ...
   ```

   It merges each PR into the base, each pair of PRs, and all of them in order, without touching the
   working tree. Leave out `--keep` when § *Merge train* says "none" for the combined build or the
   section is missing. A conflicting pair is not excluded by the script: say which PRs conflict and
   on which files, and propose taking one of the two out of this train, or putting the second after
   its author has rebased onto the first.
3. If `--keep` made a worktree and nothing conflicted, run § *Merge train*'s combined build and
   tests in `.work/merge-train/combined`. A failure there that neither PR shows on its own is the
   reason this step exists: report it, with the PRs involved, as a blocker. Then remove the worktree:
   `git worktree remove .work/merge-train/combined --force`.

### 4. ✋ Approve the plan

Present:

- the mode: **direct** (update, CI, merge) or **queue**, and whether the branch is strict;
- the eligible table in order, with each PR's required checks (passing, failing, pending), runs
  waiting for approval, and any `.github/` change;
- the excluded table, with reasons;
- conflicts and combined-build results;
- what the train will do that leaves the machine: update branches, approve waiting runs (name
  them), rerun failed jobs of known flakes, merge with the project's merge method.

Ask with `AskUserQuestion`: run the train as planned, change the order or drop PRs, or stop. Do
nothing outward-facing before the answer. If the owner changes the order or the set of PRs, run the
conflicts check again for the new order before you start.

Then write the progress table (*Leave state for the next session*).

## Run

Work the approved PRs one at a time, in order. Before each one, re-read it
(`gh pr view <n> --json state,headRefOid,mergeStateStatus,reviewDecision,mergeable`): if it was
merged, closed, re-reviewed or given a new head since the plan, say so. A new head needs the owner's
approval again, because the plan approved the old one.

### Direct mode

1. **Update the branch** when the base has moved on and the branch is strict
   (`mergeStateStatus` is `BEHIND`): `gh pr update-branch <n>`. A fork that does not allow
   maintainer edits cannot be updated: ask its author to rebase, and go on to the next PR.
2. **Approve waiting runs** that the owner approved in the plan: `gh run approve <id>`. Only those.
3. **Watch CI** on the new head: `gh run list --commit <headRefOid> --json databaseId,workflowName,status`,
   then `gh run watch <id> --exit-status` for each run. Then `gh pr checks <n> --required`.
4. **If a required check fails**, sort the failure (below).
5. **Merge** when every required check passes and the PR is still approved:
   `gh pr merge <n> --<method>` with the project's merge method. No `--admin` (see *Rules*).
6. **Check the base branch's CI** on the merge commit
   (`gh pr view <n> --json mergeCommit`, then `gh run list --commit <sha>` and `gh run watch`).
   A failure there stops the train: sort it as below, against the files of the PR just merged, and
   report it whatever the result. The base is broken for everyone else too.
7. Update the progress table, then go on to the next PR.

### Queue mode

The merge queue updates, tests and merges. The train adds each approved PR to the queue in order
(`gh pr merge <n> --<method> --auto`), approving its waiting runs first if the owner agreed, and
watches it (`gh pr view <n> --json state,autoMergeRequest`, `gh run watch` on the queue's runs).
A PR the queue removes after a failed check is sorted as below; rerunning a known flake there means
adding it to the queue again, once.

### Sorting a failure

1. Find the failing jobs and their logs: `gh run view <id> --json jobs`, then
   `gh run view <id> --log-failed`.
2. Pull out each failing test: its name as the runner reports it, and the first lines of its
   failure message. Use what `testing.md` says the runner prints. Write them to
   `.work/merge-train/<n>-failures.txt`, one per line: the name, a tab, the message. A job that
   failed before any test ran (restore, build, setup) names no test: write the file empty.
3. Write the PR's changed files to `.work/merge-train/<n>-changed.txt`: `gh pr diff <n> --name-only`.
4. Run:

   ```
   dotnet run .agents/crave/scripts/pr/merge_train.cs -- flakes --failures .work/merge-train/<n>-failures.txt --changed .work/merge-train/<n>-changed.txt
   ```

   - Exit 0, `flakes: rerun`: every failure is a known flake the PR does not touch. If this head
     has not been rerun yet, `gh run rerun <id> --failed`, watch it again, and record the rerun. If
     it has, stop the train.
   - Exit 1, `flakes: stop`: report each line the script printed (`unknown`, `touched`), with the
     failing job, and stop the train. A known flake that fails with a new signature is news: suggest
     the owner update the issue it names.
   - Exit 2: a usage error, often a missing or malformed flakes list. Report it and stop.

Never decide past the script. If you think it is wrong, say why and let the owner decide.

## Leave state for the next session

Keep the train's state in `PROMPT.md`, the project's local work-state file, under a heading
`## Merge train (<date>)`, and update it after every step that changes a PR's state. If `PROMPT.md`
does not exist, offer to create it. If the project commits it, ask before writing it.

```markdown
## Merge train (2026-12-24)

Mode: direct, strict. Base: master. Approved order: #4921, #4919, #4927.

| Order | PR | State | Head | Reruns | Note |
|---|---|---|---|---|---|
| 1 | #4921 | merged | 1a2b3c4 | 0 | master CI green on 9f8e7d6 |
| 2 | #4919 | ci | 5d6e7f8 | 1 | known flake #4939 rerun |
| 3 | #4927 | waiting | | 0 | |
```

`State` is one of `waiting`, `updating`, `ci`, `merging`, `merged`, `stopped` or `dropped`.

When the train ends, remove the refs it fetched (`git update-ref -d refs/merge-train/<n>` for each),
report the final table, and mark the section finished. Leave `.work/merge-train/` in place: it is
ignored, and holds the evidence for any stop.
