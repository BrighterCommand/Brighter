# Pull Request Commands

Commands for working with a project's pull requests once they are written and reviewed.

## Commands

### `/pr:merge-train [resume] [<pr-number>...]`

Merges a batch of done pull requests into the base branch, one at a time.

**When to use**: several PRs are approved and ready together. On a branch that must be up to date
before a merge (`strict`), every merge leaves the next PR behind, and two PRs can each pass alone
but break when combined. The train does the update → CI → merge loop for you, and decides when a
failure is a known flake it may rerun past.

**Workflow**:

1. **Plan** (read-only): finds the PRs with the project's ready label, excludes drafts, conflicting,
   unapproved and not-yet-computed PRs with the reason for each, checks the rest merge with the
   base, with each other and all together, and optionally builds and tests the combination. It
   orders them: fixes for known flaky tests first, PRs that change the same files next to each
   other.
2. ✋ **Approve**: you approve the order, and every outward step the train will take (updating
   branches, approving waiting fork runs, rerunning known flakes, merging).
3. **Run**: for each PR, update the branch, approve its waiting runs, watch CI, merge, and check the
   base branch's CI. With a merge queue enabled it adds each PR to the queue instead.
4. **Sort failures**: the failing tests of a failed job are matched against the project's known
   flaky tests. A failure is a known flake only when its name and its signature match an entry and
   the PR changes none of the paths that entry covers. Then the failed jobs are rerun, once.
   Anything else stops the train and reports.

The train's progress is kept in `PROMPT.md`, so `/pr:merge-train resume` carries on in a new
session.

**What it never does**: merge an unapproved PR or one outside the approved plan, use `--admin`
unless you say so for that PR, or change labels, settings or the flakes list without asking.

**Project facts it reads**:

- `.agent_instructions/build_and_development.md` § *Merge train*: the ready label, the merge
  method, and the combined build and tests.
- `.agent_instructions/known_flaky_tests.md` § *Known flaky tests*: the known flakes, one row each
  with the test's name, its failure signature, the paths it covers and its issue.
- `.agent_instructions/testing.md`: what the test runner prints for a failed test.

**Script**: `.agents/crave/scripts/pr/merge_train.cs` does the deciding (`plan`, `conflicts`,
`flakes`); the command gathers the facts with `gh` and `git` and makes every call that leaves the
machine. Its tests: `dotnet run .agents/crave/scripts/pr/merge_train_tests.cs`.

See ADR 0101 in Crave's `docs/adr/` for the design.
