---
allowed-tools: Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*), Bash(cat:*), Bash(test:*), Bash(touch:*), Bash(ls:*), Bash(echo:*), Bash(git:*), Bash(awk:*), Bash(date:*), Bash(basename:*), Bash(grep:*), Bash(mkdir:*), Bash(npx:*), Bash(python3:*), Read, Write, Edit, Glob, Agent, AskUserQuestion, Skill
description: Create technical design specification (ADR)
argument-hint: [adr-focus-area]
---

## Context

Architecture Decision Records: [Described by Michael Nygard](http://thinkrelevance.com/blog/2011/11/15/documenting-architecture-decisions)
ADR directory: `docs/adr/`

**Workflow**: Issue → Requirements → **ADR(s)** → Tasks → Tests → Code

**Note**: You can create multiple ADRs for the same requirement. Each ADR should focus on a single architectural decision.

**Frontmatter**: Every ADR carries a YAML frontmatter block (`id`, `title`, `status`, `author`,
`created`, `summary`, `tags`) — see [`.agent_instructions/adr_frontmatter.md`](../../../.agent_instructions/adr_frontmatter.md).
This command reads existing ADRs' frontmatter to surface prior art (Step 4) and stamps the new ADR's
frontmatter on write (Step 7) via the `read_adr_metadata` / `write_adr_metadata` skills.

**Sub-agent**: The codebase-grounded drafting of the ADR is delegated to a sub-agent
(`subagent_type: "Plan"`, **`model: "opus"`**). `Plan` has no `Write`/`Edit`/`NotebookEdit`,
which makes it much harder to accidentally write the file (the prompt still forbids writing
via `Bash`), while still allowing Read/Glob/Grep to verify references. The sub-agent reads the inputs, verifies references
against the real codebase, and RETURNS the ADR body as text — plus a proposed frontmatter `summary`
and `tags`. The main agent owns numbering, file writing, frontmatter stamping, and `.adr-list`
bookkeeping. See `.claude/commands/spec/README.md` → "Sub-agents & model policy".

## Your Task

### Step 1: Resolve the Route

Resolve the route first, before reading inputs or launching any sub-agent. `{command}` is `/spec:design`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The active specification directory is the report's `spec`. Never read the approval marker files
yourself: the route report is the only source of the spec's flow, steps and next step.

- If `known_kinds.design` is `null`, stop and create or modify no file. Print the Not on the route template.
- If `known_kinds.design.producer` is not `/spec:design`, stop and create or modify no file. Print the Another producer template, with `{step}` as `known_kinds.design.step` and `{producer}` as `known_kinds.design.producer`.
- Otherwise read the `steps` entry named `known_kinds.design.step`. If its `precondition.holds` is false, print its `precondition.message` and stop, creating or modifying no file.

The ADR's parent: if `known_kinds.requirements` is not `null`, the parent is
`specs/{current-spec}/requirements.md`. Otherwise the parent is `specs/{current-spec}/.issue-number` if that
file exists (the issue it names), else `specs/{current-spec}/README.md`.

### Step 2: Check Existing ADRs for this Spec

1. Check if `specs/{current-spec}/.adr-list` exists
2. If it exists, read it to see which ADRs are already associated with this spec
3. Show user the existing ADRs to avoid duplication

### Step 3: Determine ADR Number and Focus

1. Check existing ADRs: `ls docs/adr/ | grep -E "^[0-9]{4}-" | sort | tail -1`
2. Calculate next number (format: 0001, 0002, 0003, etc.)
   - Example: if last is `0042-some-feature.md`, next is `0043`
   - The number is an **ordering hint, not an identity** — the `id`/slug is the identity, and a
     number collision with a concurrent branch is acceptable (see `adr_frontmatter.md`).
3. Determine the ADR focus:
   - If $ARGUMENTS provided: Use that as the specific focus area (e.g., "message-serialization", "error-handling")
   - If not provided: Ask user what aspect of the requirement this ADR addresses
4. Create ADR filename: `docs/adr/{NNNN}-{focus-area}.md`
   - Use kebab-case for focus area
   - Example: `docs/adr/0043-order-dlq-message-serialization.md`

   **Do NOT write the ADR file or update `.adr-list` yet** — that happens in Step 7 after
   the sub-agent returns and you have validated its output.

   > **Note**: the number is computed here but only *reserved* (written to `.adr-list`) in
   > Step 7 after the sub-agent returns. Two `/spec:design` runs started concurrently could
   > therefore pick the same number. This is a theoretical race for a single-user dev tool
   > and is accepted; if you ever run designs in parallel, double-check the number in Step 7
   > against `docs/adr/` before writing.

### Step 4: Surface Prior-Art ADRs (before drafting)

Before drafting, find existing decisions relevant to **{focus-area}** so the new ADR reuses them,
avoids contradicting them, or deliberately supersedes them — rather than re-deciding in ignorance.

Use the `read_adr_metadata` skill (`.claude/commands/adr/read_adr_metadata.md`), passing the focus
area as the query plus any obvious tags from the taxonomy:

```
read_adr_metadata "{focus-area}" --tags "{likely-tags}"
```

It reads only frontmatter (cheap) and by default **skips `Deprecated` and `Superseded`** ADRs, so
retired decisions are not offered as live prior art. Keep the returned candidates (`id` + `title` +
`status` + `summary`) — you feed them to the drafting sub-agent in Step 6 so it can cite or
distinguish them, and you flag any that this ADR would supersede.

`read_adr_metadata` is the query interface over the same frontmatter that `docs/adr/index.md`
tabulates — a ranked, retired-filtered, capped view for exactly this discovery step. Prefer it over
reading `index.md`, which is an un-ranked full-corpus table meant for human browsing, not for loading
into design context.

If no prior art is found, note that and proceed.

### Step 5: Gather Inputs for the Sub-Agent

The sub-agent starts with a clean context — it only knows what you put in its prompt.
Gather (read) the inputs it needs so you can pass their text or paths:

- The parent chosen in Step 1 — `specs/{current-spec}/requirements.md` when `known_kinds.requirements` is not `null`, else the issue named in `.issue-number` if present, else `specs/{current-spec}/README.md`. The ADR must address it.
- Each existing ADR listed in `specs/{current-spec}/.adr-list` (read from `docs/adr/`) —
  so the new ADR stays focused on a *distinct* decision and references siblings correctly.
- The **prior-art candidates from Step 4** (`id` + `title` + `summary`) — so the sub-agent
  references related decisions correctly and does not contradict or silently duplicate one.
- `.agent_instructions/documentation.md` — **read it yourself**; you paste four of its sections
  into the sub-agent prompt in Step 6 (see *Readability and diagram requirements*).
- `.agent_instructions/design_principles.md` — pass the path; the sub-agent reads it itself.
- `.agent_instructions/adr_frontmatter.md` — pass the path; the sub-agent reads the tag taxonomy
  from it to propose `tags`.

If any required document is missing (e.g. the parent), stop and tell the user to
run the appropriate command first. Do NOT launch the sub-agent with missing inputs.

### Step 6: Launch Sub-Agent to Draft the ADR

**Verify inputs with the user before launching (MAIN agent).** The `Plan` sub-agent is
one-shot and has no `AskUserQuestion` — it cannot ask the user anything once launched. So
before launching, review the gathered inputs for ambiguity or open design decisions (which
architectural direction to take, the intended scope of this single ADR, trade-off
preferences, anything under-specified in `requirements.md`) and resolve them with the user
via `AskUserQuestion`. Then launch the sub-agent with the clarified inputs folded in. All
user interaction stays in the main agent — never the sub-agent.

Launch an `Agent` with `subagent_type: "Plan"` and **`model: "opus"`**. The
prompt MUST include all of the following:

1. The full text of the parent (or its path if too large to inline).
2. The full text of each existing ADR for this spec (or their paths), and an instruction
   that the new ADR addresses a DISTINCT decision: **{focus-area}**. Also pass **one line per
   sibling ADR stating the single thing it decides** — the sub-agent needs those to build the
   `### Where this ADR sits` map table, and a map built from a summary it inferred will drift
   from the one the sibling states about itself.
3. The **prior-art candidates from Step 4** (`id` + `title` + `summary`), with an instruction to
   reference related ones under `Related ADRs`, and to state explicitly if this ADR supersedes any
   of them (so the main agent can mark the old one `Superseded` in Step 7).
4. The proposed number and filename (`{NNNN}-{focus-area}.md`) and today's date — so the
   header and `Related ADRs` references are correct.
5. The ADR template (below) — the sub-agent fills it in.
6. The **Drafting guidance** and **Grounding requirements** blocks below, verbatim, plus the four
   `documentation.md` sections named under **Readability and diagram requirements** — pasted in,
   not referenced by path.
7. An explicit instruction: **RETURN the completed ADR as markdown text. Do NOT write any
   file.** Use Read/Glob/Grep to verify references; do not use Write/Edit.
8. An explicit instruction to **also return, clearly separated from the ADR body, a proposed
   frontmatter `SUMMARY:` (1–2 sentences stating WHAT was decided, so a reader can decide whether
   to open the ADR) and `TAGS:` (1–4 tags drawn from the controlled taxonomy in
   `.agent_instructions/adr_frontmatter.md` — do not invent ad-hoc tags).** The main agent uses
   these to stamp the frontmatter in Step 7.

#### ADR Template (the sub-agent fills this in)

```markdown
# {Number}. {Title}

Date: {YYYY-MM-DD}

## Status

Proposed

## Context

{2–4 sentences, in plain language: what exists today, what is wrong with it, and why that
matters. Do NOT open by naming four interfaces — a reader cannot hold type names before they
know what the problem is. Name the defect in terms a user would recognise.}

**Parent Requirement**: {the parent from Step 1: [specs/{spec-dir}/requirements.md](../../specs/{spec-dir}/requirements.md), else the issue from `.issue-number`, else [specs/{spec-dir}/README.md](../../specs/{spec-dir}/README.md)}

**Scope**: This ADR decides one thing — {the decision, in one bold clause}. It discharges {FR/NFR/constraint ids — only when `known_kinds.requirements` is not `null`; otherwise claim no FR ids}.

{What this ADR deliberately does NOT decide, and which sibling ADR decides each of those things.}

### Where this ADR sits

{INCLUDE THIS SECTION ONLY IF THE SPEC HAS MORE THAN ONE ADR. A table mapping every ADR for
this spec to the one thing it decides — this one bolded and marked *(this one)*:}

| ADR | Decides |
| --- | --- |
| 00NN | {the one thing it decides} |
| **00NN** *(this one)* | {the one thing THIS ADR decides} |

{Then, if the ADRs share one, the single sentence that unifies them — stated identically in
every sibling that applies it. If you cannot write it in one sentence, they are not one story.}

### {The problem, named as a behaviour rather than as a structure}

{Lead with the artefact that orients — a comparison table or a diagram — then state the
consequences that follow from it, and only then the mechanism that produces them. A reader
wants to know what goes wrong before they want to know which class does it.}

### The forces

{Bulleted. Each force is one constraint that narrows the solution space, and the reader should
be able to see why the Decision below is the shape it is. Keep `file:line` citations to the
minimum that makes the force checkable — density belongs in Implementation Approach.}

## Decision

**{The decision, in one bold sentence. A reader who reads only this sentence should know what
was decided and be able to recognise it in the code.}**

{One short paragraph on the shape that takes, and why. Still no type signatures, still no file
paths.}

### The mechanism, end to end

{BEHAVIOUR FIRST. What happens, in what order, at run time or at registration time. Lead with
the orienting artefact — a mermaid `sequenceDiagram`, a `flowchart`, or a decision-ladder table
— then two or three sentences reading the load-bearing invariants off it. This section is the
one a human reviewer will actually read; it is why the ADR exists.}

### Where the pieces live

{STRUCTURE SECOND. A mermaid `flowchart` with one `subgraph` per assembly or package, showing
what is new, what changes, and which way the dependencies point.}

### Key Components

#### The roles, and what each is responsible for

{A table, per Responsibility-Driven Design — this is where the design principles become an
artefact rather than an aspiration:}

| Role | Type | Stereotype | Responsibility |
| --- | --- | --- | --- |
| {role} | {type} ({where it lives}) | **knowing** / **doing** / **deciding** | {what it is answerable for} |

{Follow the table with a sentence on the split that matters most — usually the one a reader
would otherwise collapse.}

#### {Each significant type}

{The signature, then a contract table: Member | Input | Output | Error conditions.}

#### Where each type is touched

{A table: Assembly | Type | Change. Then a paragraph naming what is deliberately UNCHANGED,
so a reviewer does not read an omission as an oversight.}

### Technology Choices

{Why this mechanism and not the obvious one. Each as a bolded question — "Why X rather than
Y." These are the paragraphs a future maintainer comes back for.}

### Implementation Approach

{The implementor's section, and the ONLY place where `file:line` citation density belongs.
Numbered steps, in the order they would be committed, with structural changes separated from
behavioural ones per Tidy First.}

## Consequences

### Positive

- {What becomes easier or better with this decision?}
- {Benefits specific to this architectural choice}

### Negative

- {What becomes harder or more complex?}
- {What tradeoffs are we making?}
- {Additional complexity introduced}

### Risks and Mitigations

- {Identify technical risks specific to this decision}
- {Describe how we'll mitigate them}

## Alternatives Considered

{Describe other approaches that were considered for this specific aspect and why they were not chosen}

## References

- Parent: {as in Parent Requirement above}
- Related ADRs: {List related ADRs, especially others for the same requirement}
- External references: {Links to relevant documentation, articles, etc.}
```

#### Drafting guidance (include in the sub-agent prompt)

When creating the ADR:
- Focus on **one specific architectural decision** - keep it focused
- Focus on the **why** of decisions, not just the **what**
- Use mermaid diagrams (see *Diagram requirements* below) — prefer them to ASCII art
- Consider:
  - Data model and schema changes
  - API design (public interfaces)
  - Security implications
  - Performance considerations
  - Testing strategy
  - Deployment considerations
  - Backward compatibility

**Responsibility-Driven Design** — read `.agent_instructions/design_principles.md` and apply it:
- Check for a design focused on behavior: does the ADR think about *roles* and *responsibilities*?
- Responsibilities are "knowing", "doing", and "deciding".
- Allocate responsibilities into roles, focusing on cohesion.
- Roles are interfaces or abstract types.
- A class can implement one or more roles. If it implements multiple roles, they should be related.

#### Readability and diagram requirements (include in the sub-agent prompt)

These live in [`.agent_instructions/documentation.md`](../../../.agent_instructions/documentation.md)
§ *Architecture Decision Records*, which is the single source shared with the standalone `/adr`
command so the two cannot drift. **Read that file yourself and paste these sections into the
sub-agent prompt verbatim** — do not paraphrase them, and do not merely pass the path, because the
shape of what the sub-agent returns depends on them:

- § *ADR structure* — the skeleton, and what belongs under each heading
- § *ADR readability* — general to specific, behaviour before structure, lead with the orienting
  artefact, concentrate `file:line` citations, name what is unchanged
- § *Diagrams in ADRs* — which diagram form to use, when a decision-ladder table beats a
  flowchart, and the mermaid traps that pass review and then fail to render
- § *Writing tone for design documents* — write for a future reader, not for this conversation

The template above is that skeleton as a fill-in form. If the two ever disagree,
`documentation.md` is authoritative and the template is what needs fixing.

#### Grounding requirements (include in the sub-agent prompt)

The ADR must be grounded in the real codebase — an ADR that references files, classes, or
namespaces that don't exist misleads everyone who reads it. Therefore:
- USE Glob and Grep to verify every file path, class name, type name, and namespace the ADR
  references actually exists. Do not guess from a name.
- Reference real existing patterns in the codebase; if you propose a new pattern, justify
  why the existing ones don't fit.
- Specify interface contracts with inputs, outputs, and error conditions.
- Document consequences honestly (both positive AND negative). A design with only positive
  consequences is suspicious.
- List genuine alternatives with real rationale for rejection (not strawmen).

### Step 7: Validate, Write the ADR, Stamp Frontmatter, and Update Tracking

After the sub-agent returns:

1. **Validate** the returned ADR before writing:
   - It contains all template sections (Status, Context, Decision, Consequences with both
     Positive AND Negative, Alternatives Considered, References).
   - The header number/date and `Parent Requirement` / `Related ADRs` links are correct.
   - The sub-agent returned a `SUMMARY:` and 1–4 `TAGS:` from the taxonomy. If missing or a tag is
     outside the taxonomy, fix it (or ask the sub-agent to revise) before stamping frontmatter.
   - **Re-check the ADR number** (closes the concurrent-run race noted in Step 3): re-run
     `ls docs/adr/` and confirm `{NNNN}-{focus-area}.md` does not already exist. If it does,
     increment to the next free number and update the ADR header before writing.
   - Spot-check at least one codebase reference the sub-agent cited (Glob/Grep) — if a
     referenced file/class doesn't exist, send it back to the sub-agent to fix rather than
     writing a misleading ADR.
   - **The headings match the template** — same wording, same order, same nesting level. Drift
     here is what makes a corpus unnavigable, and it is free to fix before the file is written.
   - If anything is missing or wrong, ask the sub-agent to revise, or fix it yourself before writing.

2. **Write** the validated ADR body to `docs/adr/{NNNN}-{focus-area}.md` using the Write tool.

3. **Run the mechanical checks** — specified in
   [`.agent_instructions/documentation.md`](../../../.agent_instructions/documentation.md)
   § *Before an ADR is committed*. Both, every time; they catch defects that survive a careful
   read. Roughly one diagram in six fails to render on first draft, and a diagram that does not
   render is a broken ADR that looked fine in review.

   ```bash
   npx -y -p @mermaid-js/mermaid-cli@11 mmdc -i diagram.mmd -o diagram.svg
   grep -c '&lt;\|&gt;\|&amp;' docs/adr/{NNNN}-{focus-area}.md   # must be 0
   ```

   Render the most complex diagram to PNG (`-o diagram.png -w 1600 -b white`) and actually *look*
   at it with Read — a diagram can parse cleanly and still be unreadable, which is the signal to
   convert it to a decision-ladder table. If the render check cannot run (no network for `npx`),
   say so plainly rather than reporting the diagrams as verified.

4. **Stamp frontmatter** with the `write_adr_metadata` skill
   (`.claude/commands/adr/write_adr_metadata.md`), passing the sub-agent's proposed summary and tags:

   ```
   write_adr_metadata docs/adr/{NNNN}-{focus-area}.md init --summary "{summary}" --tags "{tags}"
   ```

   This derives `id`/`title`/`created` from the file, sets `status: Proposed`, and keeps the
   frontmatter in sync with the body `## Status`. Confirm the six checks the skill reports pass
   (`id` == filename stem, `status` ∈ enum, tags ⊆ taxonomy, valid date, all seven keys, frontmatter
   status matches body).

   If this ADR **supersedes** a prior ADR you identified in Step 4, also mark that older ADR on disk:

   ```
   write_adr_metadata docs/adr/{old-id}.md supersede --by {NNNN}-{focus-area}
   ```

5. **Regenerate the ADR index** so `docs/adr/index.md` reflects the new ADR (and any supersession).
   This is the single canonical command (documented in
   [`.agent_instructions/adr_frontmatter.md`](../../../.agent_instructions/adr_frontmatter.md)):

   ```bash
   awk -f .claude/commands/adr/generate_adr_index.awk docs/adr/[0-9]*.md > docs/adr/index.md
   ```

   `docs/adr/index.md` is a regenerable cache — never hand-edit it; always regenerate from frontmatter.

6. **Update tracking**: `echo "{NNNN}-{focus-area}.md" >> specs/{current-spec}/.adr-list`

7. **Back-fill the sibling map.** If `.adr-list` now holds more than one ADR, every *earlier*
   ADR's `### Where this ADR sits` table is stale — it does not list the one you just wrote.
   Add the new row to each, keeping each file's own row bolded and marked *(this one)*. Where
   an earlier ADR was written before this section existed, add the whole section.

   This costs one table row per file and it is the step that decides whether the map is worth
   anything: a map that is right for the newest ADR and wrong for all the others is worse than
   no map, because a reader who checks it once and finds it stale will not check it again.

8. **Recommend `/spec:write_release_notes` when this ADR breaks something.** If the ADR you just
   wrote or amended records, in its `## Consequences`, a change that breaks an existing behaviour
   or interface, tell the user so and recommend running `/spec:write_release_notes` for this spec.
   Do **not** run that command yourself — recommend it, and let the user choose when to run it.

### Step 8: Next Steps

1. Remind user to:
   - Review and complete the ADR with technical details
   - Commit the ADR, the regenerated index, and any sibling ADRs whose map you back-filled in
     Step 7.7: `git add docs/adr/{NNNN}-{focus-area}.md docs/adr/index.md {back-filled siblings} && git commit -m "docs: add ADR for {focus-area}"`
   - The first ADR should typically be the first commit on the feature branch
   - Can create/update draft PR with ADR for early feedback
2. Multiple ADRs:
   - If requirement needs more architectural decisions, run `/spec:design [another-focus-area]` again
   - Each ADR should address a distinct architectural concern
3. When all ADRs are complete, tell the user they are ready for review.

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
