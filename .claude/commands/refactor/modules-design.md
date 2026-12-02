---
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(cat:*), Bash(test:*), Bash(touch:*), Bash(ls:*), Bash(echo:*), Bash(git:*), Bash(awk:*), Bash(date:*), Bash(basename:*), Bash(grep:*), Bash(mkdir:*), Bash(npx:*), Bash(python3:*), Read, Write, Edit, Glob, Agent, AskUserQuestion, Skill
description: Write the design ADRs of a modules refactoring spec
argument-hint: [focus-area]
---

# Modules Design

Resolve the route first. `{command}` is `/refactor:modules-design`.

<!-- routing-text:route-instructions:begin -->
Run `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --current`. If the exit status is not `0`, or standard output has no line beginning `route-report: `, or the JSON after that prefix on the last such line does not parse, stop. Print `{command} could not run the route resolver (.claude/commands/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.` Create or modify no file. Otherwise hold that JSON object as the route report. If `stop` is not `null`, print `stop.message` and stop, creating or modifying no file.
<!-- routing-text:route-instructions:end -->

The flow check:

<!-- routing-text:modules-flow-check:begin -->
1. Read `flow.name` from the route report. It is `feature` for a legacy spec with no `.flow`.
2. When `flow.name` is `refactor-modules`, continue to the next rung.
3. Otherwise create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec` and `{flow}` the value of `flow.name`:

`Spec {dir} is on flow {flow}, not refactor-modules. Use that flow's commands, or start a modules spec with /refactor:modules-suggest.`
<!-- routing-text:modules-flow-check:end -->

The resolution ladder. Apply these rungs in order. The first rung that fails prints its message and stops the command, and a stop at L1 to L4 creates or modifies no file.

1. **L1.** Apply the route instructions above. When the resolver does not run, or prints no parseable `route-report:` line, print the resolver tooling-fault sentence they give, and stop.
2. **L2.** The route instructions' last sentence applies: when `stop` is not `null`, print `stop.message` and stop. An invalid or tampered slip is reported here, before its flow name is trusted.
3. **L3.** Apply the flow check above. When `flow.name` is not `refactor-modules`, print the flow-mismatch message and stop. A spec on another flow never reaches L4.
4. **L4.** Find the step by its name, `design`: the entry of `steps` named `design`. When no step has that name, the step is not on the slip: print the Not on the route template, with `{command}` as `/refactor:modules-design` and `{flow}` as `flow.name`, and stop. When that step's `producer` is not `/refactor:modules-design`, print the Another producer template, with `{step}` as `design`, `{producer}` as that step's `producer`, `{command}` and `{flow}` as above, and stop.
5. **L5.** The step's precondition and the leftover-marker block, D1 and D2 of *The design ladder* below. Each prints its message and stops, creating or modifying no file.
6. **L6.** The re-run rows, D3 to D6 of *The design ladder* below, which are FR-26's design rows. They run in order, and the first that matches decides what the command does.
7. **L7.** The work, D7 of *The design ladder* below, which is also what D5 and D6 do for each ADR they write: *The work* below reads `/spec:design`'s procedure at run time. Then the closing instructions above.

A stop at L1 to L4 writes nothing.

The leftover-marker block:

<!-- routing-text:modules-leftover-marker:begin -->
1. Read `steps[requirements].approved` and `steps[requirements].artefacts_present` from the route report. The state of `evaluation` does not matter.
2. When `steps[requirements].approved` is true and `steps[requirements].artefacts_present` is false, create or modify no file, print the following, and stop, with `{dir}` the last path segment of `spec`:

`Spec {dir} has .requirements-approved but no requirements.md, so /refactor:modules-design would have no requirements to link to. Remove .requirements-approved, then run /refactor:modules-approve again to write requirements.md. Nothing was written.`

3. Otherwise continue.
<!-- routing-text:modules-leftover-marker:end -->

The design ladder. `{dir}` is the last path segment of `spec`. The step is the `design` entry of `steps` that L4 found. Apply these rows in order, after L4:

| # | Condition | Effect |
| --- | --- | --- |
| D1 | `steps[design].precondition.holds` is false | Print `precondition.message`, create or modify no file, and stop. |
| D2 | the leftover-marker block's condition holds | Apply the leftover-marker block above: print its message, create or modify no file, and stop. |
| D3 | a draft or replacement exists, every predecessor is the `{p}` of one, and a Finish item other than the index is pending (*Re-open: replace all* below) | Run *Finish* below, which ends with the closing instructions, and stop. D4's message is not printed, and the argument is not used. When a draft or replacement exists and the index is the only pending item, D3 does not fire: regenerate the index by Step 7 item 5's command (`awk -f .claude/commands/adr/generate_adr_index.awk docs/adr/[0-9]*.md > docs/adr/index.md`), print nothing for it, give no release-notes advice, and go on to D4. |
| D4 | `steps[design].artefacts_present`, and the argument is empty or its slug is the focus of an ADR in `.adr-list` | Print the following, create or modify no file apart from the index regeneration that D3 describes, and stop: `Spec {dir} already has ADRs. Give /refactor:modules-design a focus that none of them uses.` |
| D5 | `steps[design].artefacts_present` and the focus is distinct | Add one ADR by *The work* below. |
| D6 | `.adr-list` is absent and a predecessor is the `{p}` of no draft or replacement | Ask `Replace all` or `Cancel`, then replace each such predecessor and run *Finish*, as *Re-open: replace all* below states. |
| D7 | otherwise | Write the first ADR by *The work* below, with the focus from the argument, or asked as `/spec:design` Step 3 item 3 asks. |

The argument's slug is the argument in kebab-case. A focus is the `{focus}` part of an ADR file name `{NNNN}-{focus}.md` named in `.adr-list`, and the argument's focus is distinct when its slug is not the focus of any of them. D4 never overwrites an ADR named in `.adr-list`.

The work. A run that writes an ADR from D5 or D7 follows `/spec:design`'s procedure, read from `.claude/commands/spec/design.md` at run time and not copied here. Read from the heading `### Step 3: Determine ADR Number and Focus` to the line before `### Step 8: Next Steps`. The steps are these, each named by its heading and its number together:

- **Step 3: Determine ADR Number and Focus.** The next number from `docs/adr/`, the file name `docs/adr/{NNNN}-{focus}.md`, and the focus from the argument, or asked as item 3 asks.
- **Step 4: Surface Prior-Art ADRs (before drafting).** The prior-art candidates, by `read_adr_metadata`.
- **Step 5: Gather Inputs for the Sub-Agent.** Its inputs, with these changes: the parent is `specs/{dir}/requirements.md`, the route report's `known_kinds.requirements` being set; the existing ADRs are those named in `.adr-list`; and `specs/{dir}/evaluation.md` is also an input, whole, with the card form and the target row form above.
- **Step 6: Launch Sub-Agent to Draft the ADR.** The `Plan` sub-agent on `opus`, read-only, which returns the ADR as text, with the `SUMMARY:` and `TAGS:`. Its prompt carries what Step 6 lists and these additions: the five subsections below, the card form and the target row form above, and the rules for each subsection. The main agent resolves any open decision with `AskUserQuestion` before the launch, and the sub-agent asks nothing.
- **Step 7: Validate, Write the ADR, Stamp Frontmatter, and Update Tracking.** Items 1 to 8, with the validation of *The five subsections* added to item 1. Item 6 appends to `.adr-list`, which then names this ADR.

Step 1 and Step 2 are replaced by L1 to L4 and D1 to D4. Step 8 does not run: the closing instructions above end the command in its place.

The five subsections. The ADR template's headings stay as `/spec:design` gives them. Under `### Key Components` the ADR holds these five H4 subsections, in this order, after the template's own H4 subsections:

1. `#### Module cards`: one card for every touched module, that is one for each row of `evaluation.md`'s `## Baseline` module table, each in the card form above under an H5 heading holding the bare module name (`##### Paramore.Brighter.Outbox.MsSql`), so that the template's H3 structure stays intact. A card is carried over from `evaluation.md`'s `## Module cards`, or revised, and a revision states its reason in a sentence directly below the card. A card's **Allowed dependencies** line is never revised: it is restated unchanged from the evaluation's card for the same module.
2. `#### Type forwards`: a table with the columns Type, Origin and Destination, one row for each row of `evaluation.md`'s `## Moves` whose Kind is `type move` and whose Forwarded is `yes`, or `none`.
3. `#### Compatibility shims`: each shim, its `[Obsolete]` message, and the version in which it may be removed, or `none`.
4. `#### Test project changes`: the test projects that are new, split or retargeted, and which tests move, or `none`.
5. `#### Measurement targets`: the rows of `evaluation.md`'s `## Targets`, in the target row form, restated unchanged. The ADR never revises a target. A target that the design shows to be wrong is changed only by re-opening the evaluation, which replaces every ADR (FR-26).

Validation, as part of Step 7 item 1, before the ADR is written. Find each card by its module-name heading text under `#### Module cards` in the ADR, and under `## Module cards` in `evaluation.md`, never by heading level. The ADR fails when any of these holds:

- one of the five H4 subsections is missing under `### Key Components`, or a touched module has no card under `#### Module cards`
- the set of rows of `#### Type forwards` differs from the forwarded set of `evaluation.md`'s `## Moves`
- the rows of `#### Measurement targets` differ from the rows of `evaluation.md`'s `## Targets`
- a card's **Allowed dependencies** line differs from that of `evaluation.md`'s card for the same module

On a failure, ask the sub-agent to revise, or fix it yourself, before anything is written, as Step 7 item 1 says. The command writes no ADR that fails.

Re-open: replace all. D3 and D6 find the spec's ADRs by the `Parent Requirement` link, and these definitions say which of them a re-open concerns:

- **Linked ADRs** are the files under `docs/adr/` whose `**Parent Requirement**` line contains `specs/{dir}/requirements.md`.
- A linked ADR is **live** when its frontmatter `status` is not `Superseded`.
- A linked ADR whose `## Status` carries the line `Supersedes [{p}]({p}.md).`, where `{p}` is a linked ADR, **belongs to the re-open** when `{p}` is live or `.adr-list` names the ADR itself. `{p}` is then the `{p}` of that ADR.
- Such an ADR is a **draft** while it has no frontmatter, that is while its first non-empty line, `awk 'NF{print; exit}'`, is not `---`. It is a **replacement** once `write_adr_metadata … init` has stamped it. A draft is not yet a replacement. Where this command says "a draft or replacement", it means either.
- The **predecessor set** is every live linked ADR that neither belongs to the re-open nor is named in `.adr-list`, and "predecessor" means a member of that set. An ADR that D5 adds after a re-open is named in `.adr-list`, so it is not a predecessor. A later re-open replaces an earlier one's replacements and D5 additions alike: with `.adr-list` removed and their own `{p}` `Superseded`, they neither belong to a re-open nor are listed, so they are predecessors.

D6 runs three steps:

1. Ask `Replace all` or `Cancel`, listing every predecessor, which, with `.adr-list` absent, is every linked ADR not already `Superseded` outside the re-open, as FR-22 requires. Mark a predecessor that is already the `{p}` of a draft or replacement `already drafted, will be superseded`. `Cancel` writes nothing.
2. For each predecessor `{p}` that is the `{p}` of no draft or replacement, in id order, write one draft, which becomes its replacement when Step 7 item 4 stamps it. Only these parts of `/spec:design` apply while drafting it, read from `.claude/commands/spec/design.md` at run time:
   - **Step 3: Determine ADR Number and Focus**, items 1, 2 and 4: the number is the next free number under `docs/adr/`, and the file name is `{NNNN}-{focus}.md` with the focus fixed to `{p}`'s (its file name without the number). Item 3 does not apply, so no focus is asked.
   - **Step 4: Surface Prior-Art ADRs (before drafting)**, **Step 5: Gather Inputs for the Sub-Agent** and **Step 6: Launch Sub-Agent to Draft the ADR**: prior art, inputs and the `Plan` sub-agent's draft, with `{p}`'s text as an extra input, and with the changes that *The work* above makes to them. In Steps 5 and 6, the siblings are the replacements and drafts already written in this run or an earlier interrupted run, passed as text, and, for each predecessor still without either, its one-line decision. The draft's `### Where this ADR sits` map has a row for each replacement or draft already written and none for one not yet written, and has no row for any predecessor. Finish adds the missing rows.
   - **Step 7: Validate, Write the ADR, Stamp Frontmatter, and Update Tracking**, item 1 (validate, including its re-check of the number against `docs/adr/` just before writing, and *The five subsections*' validation), item 2 (write) and item 3 (the mechanical checks), and item 4 only as `write_adr_metadata … init`.

   The draft's `## Status` holds `Proposed`, then the line `Supersedes [{p}]({p}.md).` Its `## References` names no other ADR after "Supersedes". Step 7 item 4's `supersede`, item 5 (the index), item 6 (the `.adr-list` append), item 7 (the sibling back-fill) and item 8 (the release-notes recommendation) do not run here. *Finish* runs each of them once, after every draft is written, so no `.adr-list` exists until then.
3. Run *Finish*.

Finish completes a re-open. Each of its items is safe to repeat, so D6 runs it at the end of every run, and D3 runs it on a later run that finds one of its items pending:

1. For each draft, run Step 7 item 3's mechanical checks. When they pass, run `write_adr_metadata … init` with a summary and one to four tags that the main agent takes from the draft's text, under Step 7 item 1's summary-and-tags check. When they fail, redraft it for its `{p}` by step 2's parts other than Step 3 and other than Step 7 item 1's number re-check. The redraft overwrites its own file, so it keeps its number, and is then stamped there.
2. Write `.adr-list` in a single Write. When it is absent, the file names exactly the replacements, in id order. When it is present, the file holds its existing lines unchanged, then each replacement they do not name, so that an ADR that D5 added since stays listed. A partly written list therefore cannot occur.
3. For each replacement whose `{p}` is not yet `Superseded`, run `write_adr_metadata docs/adr/{p}.md supersede --by {replacement}`.
4. Regenerate `docs/adr/index.md` by Step 7 item 5's command.
5. Back-fill every replacement's `### Where this ADR sits` map so that it has a row for every other replacement and none for the `{p}` of any replacement: add each missing row, and remove each row for such a `{p}`. A row is found by the map-row test below, which also decides what is missing. No other row is removed, so a D5 ADR's row stays. Each file's own row stays bolded and marked *(this one)*.
6. Give Step 7 item 8's release-notes recommendation when any replacement records a break. The recommendation is advisory, and a run interrupted after item 5 does not repeat it, because nothing is then pending.
7. Run the closing instructions below, which print the next-step line, then stop.

D3 fires only when Finish would change a file other than the index, so that a re-open that finished normally leaves a later run with no argument to D4's already-has-ADRs stop, as FR-22 says. Each item is tested mechanically:

| Finish item | Pending when |
| --- | --- |
| a draft | the first non-empty line of an ADR that belongs to the re-open is not `---` |
| `.adr-list` | `test -f "specs/{dir}/.adr-list"` fails, or no line of it names some replacement by the ADR selection rule's step 1 (trimmed, a leading `docs/adr/` removed), tested by the list test below |
| a supersession | `grep -q '^status: Superseded$'` fails on the `{p}` of some replacement |
| a sibling map | by the map-row test below, a replacement's map has no row for some other replacement, or has a row for the `{p}` of some replacement |
| the index | the regenerated index differs from `docs/adr/index.md`, by the index test below. This item alone never makes D3 fire |

The tests, with `{NNNN}` an ADR's four-digit number, `{file}` the replacement's path and `{name}` a replacement's file name:

```bash
# map-row test: the map of {file} has a row for the ADR numbered {NNNN}; the row's first cell holds the number, bolded or not
awk '/^### Where this ADR sits/{f=1;next} /^#/{f=0} f' {file} | grep -Eq '^\| (\*\*)?{NNNN}(\*\*)? '
# list test: .adr-list names {name}
grep -Eqx '[[:space:]]*(docs/adr/)?{name}[[:space:]]*' "specs/{dir}/.adr-list"
# index test: exits non-zero when the index is stale
awk -f .claude/commands/adr/generate_adr_index.awk docs/adr/[0-9]*.md | git diff --no-index --quiet -- docs/adr/index.md -
```

Map rows hold the number, not the id. A replacement or D5 ADR takes the next free number, so no other ADR in the map shares its number. A spec with no ADR that belongs to a re-open never reaches the items.

An interrupted run leaves either a predecessor that is the `{p}` of no draft or replacement, so that D6 asks again and drafts only those, or every predecessor covered, so that D3 completes the rest without asking again. A replacement or draft already written keeps its number, and only a missing one takes a new number. The number is an ordering hint, not an identity, so a gap left by an interrupted run is acceptable. Step 2's id order keeps the replacements in their predecessors' order. Every ADR in the final `.adr-list` is `Proposed` or `Accepted`, as `/spec:implement` requires.

The closing instructions:

<!-- routing-text:closing-instructions:begin -->
After your last write, run `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --current` again, and apply the same test for a tooling fault as above. If it passes, print the next-step line, built from `next` in this second report. If it fails, print the tooling-fault message in place of the next-step line. Undo no write.
<!-- routing-text:closing-instructions:end -->

The evaluation forms:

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

The templates this command prints:

<!-- routing-text:templates:begin -->
| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Not on the route | the producing commands | ``{command} is not on flow `{flow}`'s route.`` followed by the next-step line |
| Another producer | the producing commands | ``Step `{step}` on flow `{flow}` is produced by `{producer}`, not {command}. Run `{producer}`.`` |

<!-- routing-text:templates:end -->
