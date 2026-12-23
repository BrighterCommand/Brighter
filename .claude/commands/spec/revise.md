---
allowed-tools: Bash(cat:*), Bash(ls:*), Bash(test:*), Bash(grep:*), Bash(git diff:*), Bash(git status:*), Bash(git log:*), Bash(git add:*), Bash(git commit:*), Read, Edit, Glob, Grep, Agent, AskUserQuestion
description: Work a spec review's findings — fix issues not lines, then run the contradiction check
argument-hint: [requirements|design|tasks] [finding numbers]
---

## Context

Current spec: !`cat specs/.current-spec 2>/dev/null || echo "(none — run /spec:switch or /spec:new)"`
Findings files, newest first: !`ls -t specs/*/review-*.md 2>/dev/null | head -10 || echo "(none — run /spec:review first)"`
Uncommitted changes: !`git status --porcelain 2>/dev/null | head -20`

## Your Task

**Workflow**: Requirements / ADR(s) / Tasks → `/spec:review` → **`/spec:revise`** → `/spec:review`
… → `/spec:approve`

Work the findings of a `requirements`, `design` or `tasks` review into the document, so the fixes
converge instead of creating new contradictions. This command is a tool, not a step on the spec's
route: no marker records it, and editing by hand is fine. If the user has already made the edits,
run it to sweep and check them (Step 2, from item 4).

**Why it exists.** A finding quotes one sentence, but the concept that sentence states is usually
stated in several places: a definition, an FR, an NFR, a constraint, Out of Scope, one or more ACs,
a worked example, and, for a design, sibling ADRs. Editing only the quoted sentence leaves the other
places saying the old thing, so the fix becomes a new contradiction. The next pass then finds it,
often scored *higher* than the original finding, because a contradiction outranks a vagueness.
Fixing lines instead of issues is how a review loop stops converging.

### Step 1: Load the Findings

1. If there is no current spec, tell the user to run `/spec:switch` and stop.
2. Parse $ARGUMENTS: the **phase** (`requirements`, `design` or `tasks`), then any **finding
   numbers** to work. With no phase, use the current spec's newest `review-{phase}.md` of those
   three in the context above. `code` is out of scope: code findings are fixed test-first (`/tdd:test-first`).
3. Read `specs/{current-spec}/review-{phase}.md`. If it does not exist, tell the user to run
   `/spec:review {phase}` and stop.
4. Decide which findings to work: the numbers given; otherwise every finding at or above the
   review's threshold, plus any the user named in the conversation. Where a finding needs a choice
   that is the user's (the review or the conversation leaves it open), ask with `AskUserQuestion`
   before editing.
5. Read the phase's documents: `requirements.md`; for `design`, every ADR in `.adr-list` and
   `requirements.md`; for `tasks`, `tasks.md`, `requirements.md` and the ADRs.

### Step 2: Fix Issues, Not Lines

1. **Name the issue, not the sentence.** For each finding being worked, write down in a few words
   the concept it is about: "who may add a release-notes marker", not "line 121". Findings that
   turn out to be about the same concept are worked together.
2. **Find every statement of the concept.** Grep the whole document with several search terms, not
   only the words the finding quoted. For a design, grep every ADR in `.adr-list` and
   `requirements.md` too. Check Definitions, FRs, NFRs, Constraints, Out of Scope, the ACs and any
   worked examples. List the sites before editing any of them.
3. **Edit every site together**, so the concept is stated one way everywhere. When a fix needs a
   choice, prefer the option that does not contradict a rule stated elsewhere. If every option
   does, or the choice is the owner's, ask the user before editing.
4. **Re-sweep the old phrasings.** Grep for the wording you replaced and read every hit. Fix any
   survivor that is now false.

When the user made the edits by hand, start at item 4: take the concepts from the diff and the
findings they address.

### Step 3: Run the Contradiction Check

Always run it, however small the edit: it is why this command exists. Launch a sub-agent
(`general-purpose`, `model: "opus"`, forbidden to ask the user anything or to write files). Give it
the diff of the edit (`git diff` of the spec's documents), the findings file and the list of
concepts touched. Its job is narrow and is not a re-review of the document. For each concept it:

- greps every statement of the concept;
- reports any sentence, edited or untouched, that now disagrees with another;
- confirms which findings are resolved;
- flags new wording that two implementers would read differently;
- scores each item 0–100 on the review's scale.

Fix anything it scores **≥ 50**, repeating Step 2 for that concept, then run the check again on the
new diff. You may fix lower items in the same edit when they sit in a concept already touched.
Stop after three rounds and report what is left rather than looping.

### Step 4: Commit and Hand Back

1. Show the user the concepts worked, the findings resolved, and what the check raised and how it
   was settled.
2. Commit the spec's documents by name (never `git add specs/{current-spec}/`, and never the
   untracked `review-*.md`). The message names the issues worked, not only the finding numbers.
   Ask first if the user has not said to commit.
3. Print: `Next: /spec:review {phase}` for the next pass, or `/spec:approve {phase}` if the user
   judges the findings settled.
