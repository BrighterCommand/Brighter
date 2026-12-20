---
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*), Bash(git status:*), Bash(git rev-parse:*), Bash(grep:*), Bash(test:*), Bash(shasum:*), Bash(sha256sum:*), Read, Write, Grep, Glob, Agent, AskUserQuestion
description: Evaluate a modules refactoring candidate and write its evaluation document
---

# Modules Evaluate

Resolve the route first. `{command}` is `/refactor:modules-evaluate`.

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
4. **L4.** Find the step whose `kind` is `evaluation` in the route report's `steps[]`. When no step has that kind, the step is not on the slip: print the Not on the route template, with `{command}` as `/refactor:modules-evaluate` and `{flow}` as `flow.name`, and stop. When that step's `producer` is not `/refactor:modules-evaluate`, print the Another producer template, with `{step}` as that step's `name`, `{producer}` as that step's `producer`, `{command}` and `{flow}` as above, and stop.
5. **L5.** The implemented-tasks stop, EV1. It runs after L1 to L4 and before EV2 to EV7, because a re-open is for work not yet implemented.
   - **EV1.** When `steps[tasks].artefacts_present` is true and `grep -E '^- \[[xX]\]' specs/{dir}/tasks.md` matches a line, print the following and stop, creating or modifying no file. `{dir}` is the last path segment of `spec`. A `tasks.md` whose tasks are all `[ ]` does not match, and neither does an absent one.

`Spec {dir} has implemented tasks, so its baseline cannot be re-measured. Start a new modules spec with /refactor:modules-suggest.`

6. **L6.** The re-run rows of FR-26, EV2 to EV4. Each prints its message and stops, creating or modifying no file. They are checked on every evaluate run, whether or not `evaluation.md` exists.
   - **EV2.** When `steps[evaluation].approved` is true, print the re-open message and stop:

`Spec {dir}'s evaluation is approved and requirements.md was written from it. Remove .evaluation-approved, .requirements-approved and requirements.md, and .design-approved, .adr-list, tasks.md, .tasks-approved, after.json, check.md and .current-gear if present, to re-open it. Then run /refactor:modules-evaluate again; once requirements are approved, /refactor:modules-design replaces the ADRs built on it.`

   - **EV3.** When `steps[requirements].artefacts_present` is true, print the drafted-requirements stop and stop:

`Spec {dir} has a requirements.md drafted from the previous evaluation. Remove it to re-run evaluate.`

   - **EV4.** When any of `steps[requirements].approved`, `steps[design].approved`, `steps[design].artefacts_present`, `steps[tasks].artefacts_present` or `steps[tasks].approved` is true, or `test -f specs/{dir}/after.json` or `test -f specs/{dir}/check.md` succeeds, print the dependent-files stop and stop. `{the files present}` lists, joined by `, `, each of `.requirements-approved`, `.design-approved`, `.adr-list`, `tasks.md`, `.tasks-approved`, `after.json` and `check.md` that exists in the spec directory, found by `test -f`:

`Spec {dir} still has files that depend on the evaluation: {the files present}. Remove them to re-run evaluate.`

7. **L7.** The work, EV5 to EV7, then the closing instructions above.
   - **EV5.** When `git status --porcelain -- src tests` prints anything, print the clean-tree stop and stop, creating or modifying no file:

`Evaluate measures the baseline on a clean tree; src/ or tests/ has uncommitted changes.`

   - **EV6.** When `specs/{dir}/evaluation.md` exists, read the previous verdict from the `**Verdict**` line of its `## Verdict` section and hold it as `{previous verdict}`, then run EV7. Only when EV7 wrote `evaluation.md`, print the following after that write. When EV7 stops at the checklist stop, print nothing of it:

`Replaced the previous evaluation (verdict {previous verdict}).`

   - **EV7.** Otherwise, and as the second half of EV6:
     1. Take `git rev-parse HEAD` with the measurement, and hold the sha. Measure once, by the measurement run below, with `{command}` as `/refactor:modules-evaluate` and `{out}` as `specs/{dir}/baseline.json`. The record is written there, replacing any earlier one, and the script runs this once in the run.
     2. Run the analysis sub-agent. Run it as the analysis step below states.
     3. Write `evaluation.md` only when the draft passes the agent checklist, E1 to E13. Run the validation below on the draft. Otherwise print that checklist's stop, write no `evaluation.md`, and keep the `baseline.json` that this run measured.
     4. Present the verdict, the moves, the public API impact, the targets and the next step, once, then the closing instructions above. Then ask the end-of-run question below, with its Accept reshape and Keep as is paths.

**The analysis step.** Run it for EV7's step 2 and for each Accept reshape. Its result is a draft `evaluation.md`, as text. The main agent judges nothing that the sub-agent judges. It checks the draft, and the checks are written after this step.

1. Take the inputs the prompt holds:
   - The six fields of `specs/{dir}/suggestion.md` in the field form, each on its own line. On Accept reshape, the reshaped fields in their place.
   - The path `specs/{dir}/baseline.json`, never its text. The sub-agent reads the record by search, one entry per line, with `Grep`.
   - The commit sha taken with the measurement, and the record's SHA-256, from `shasum -a 256 specs/{dir}/baseline.json` (or `sha256sum`). On Accept reshape, the same sha and the same hash, because the record is not measured again.
   - The three form blocks, `modules-evaluation-forms`, `modules-card-form` and `modules-target-form`, as the marked copies in this file. The prompt carries each registered copy's text and no second version of it.
2. Launch an `Agent` with `subagent_type: "Plan"` and `model: "opus"`. The prompt holds, in this order, with the text below standing for FR-16's classes, the touched-module rule, the detection table, the verdict ladder and E1 to E13:
   1. The inputs of step 1.
   2. **The classes.** Each public API impact is one of FR-16's seven classes: `none`, `forwarded-move`, `addition`, `marking`, `deprecation`, `marked-change` and `unmarked-break`. A type marked in this refactoring is still unmarked for classification. The sub-agent finds impacts in two passes:
      - **The record pass.** Each `## Moves` row implies type-level impacts, read from the type's `types[]` entry. A `type move` of a public type with Forwarded `yes` is `forwarded-move`. With `no`, it is removal from the origin assembly: `unmarked-break`, or `marked-change` for a baseline-marked type. A public type made internal is the same pair by marked state. A type that becomes marked is `marking`. A `merge` applies these rules to each public type of each merged module. E7 recomputes this pass, so a missing or misclassed row is a check failure.
      - **The source pass.** Member-level impacts need reading. The sub-agent reads each named type's declarations, at the paths in `types[].declarations`, for members that the move adds, removes or changes, abstract or interface members added, `[Obsolete]`, sealing, static and base-list changes. For a `seam replacement` it also reads each deriving class in `seams[].deriving_modules`. For a type made internal, it searches for public signatures elsewhere that name the type, each of which is an impact on that signature's type.
   3. **The touched-module rule.** The touched modules are each origin and destination of a move; each module whose project file's references change, including the origin of a forwarded move; each referenced module of a `reference change`; each module that is a target's subject or declares a target's type subject; and each module with a public API impact other than `none`. `## Baseline`'s module rows and `## Module cards` hold exactly these modules.
   4. **The detection table and the verdict ladder.** State the table and the ladder below, as ADR 0095 gives them. The sub-agent applies the five steps in order, and E13 repeats them on the draft.

      | Finding | Section | The row or value that is the finding |
      | --- | --- | --- |
      | `unmarked-break` | `## Public API impact` | each row whose Class is `unmarked-break` |
      | `needs InternalsVisibleTo` | `## Dependencies` | each entry under **InternalsVisibleTo findings** |
      | `cycle finding` | `## Dependencies` | each entry under **Cycle findings** |
      | `narrower frameworks` | `## Dependencies` | each **Frameworks and signing** row whose Finding is `narrower frameworks` |
      | `new destination requirement unmet` | `## Dependencies` | each **Frameworks and signing** row whose Finding is `requirement unmet` |
      | `no facade path` | `## Tests that pin implementation` | each entry whose Change includes `made internal` and whose Facade path is `No facade path — design gap` |
      | `listed type not in baseline` | `## Moves` | each **Fault** line below the table |
      | `judged` | the section its evidence is in | a row the sub-agent adds at step 2, with a citation in its Subject cell |

      | # | Step | Result |
      | --- | --- | --- |
      | 1 | Collect every finding the detection table derives from sections 3 to 7 | the mechanical findings |
      | 2 | Add a judged finding where cited evidence shows that the move cannot succeed and no mechanical finding covers it. Never remove or reword a mechanical finding | the full findings table |
      | 3 | No findings | `GO` |
      | 4 | Findings, and a reshaped suggestion in the field form, with a line for each finding saying how the reshape clears it | `RESHAPE` |
      | 5 | Otherwise | `NO-GO` |

      - `GO` is possible only with an empty findings table.
      - Only a judged finding can rule out `GO` beyond the mechanical findings, and it must name its evidence. The verdict may be stricter than the mechanical findings, never more lenient.
      - Signing is a fact, never a finding. It goes in the Signing cell of **Frameworks and signing**, and no detection-table row reads it, and the sub-agent adds no judged finding for it.
      - `RESHAPE` and `NO-GO` differ only in whether a reshaped suggestion exists that answers every finding. The reshaped suggestion's Source equals the current `suggestion.md`'s.
   5. **The checklist E1 to E13.** State the checklist table below, **The agent checklist**, with its `#`, `Check` and `Fails when` columns, as the prompt's checklist, and no second version of it. The `On the revised draft` column is for the main agent and the prompt does not carry it. The sub-agent checks its own draft against the thirteen checks before it returns it, and the main agent runs them on every draft.
   6. **The closing instruction.** End the prompt with: return the complete `evaluation.md` draft as markdown text, write no file, ask no question, and draft from the inputs given. `Plan` has no `AskUserQuestion`, so the instruction keeps the run non-interactive, as `/spec:requirements`' Step 3 does.
3. Hold the returned text as the draft. The sub-agent got no revision yet. Each analysis allows exactly one, so it launches at most two sub-agents.

**The validation.** Run it for each draft that the analysis step returns, in EV7's step 3 and in step 3 of each Accept reshape. It replaces `/spec:requirements`' looser rule, "ask the sub-agent to revise (or fix it yourself)" (`.claude/commands/spec/requirements.md:186-188`), with the one-revision rule below. The main agent never analyses for the sub-agent. A failure that needs judgement goes back to the sub-agent, never to the main agent's own reading of the source.

1. **Run every check.** Run all thirteen checks, E1 to E13, of **The agent checklist** on the draft, and collect every failure, as the failing check's id and its detail, before acting on any. Do not stop at the first failure.
2. **Compare with the record by an exact search.** Compare every value that the draft states with `baseline.json` by `Grep`, never by recounting or by reading the whole record. A module is found by `"name":"{module}"`, and a type, a seam or an edge by `"identity":"{id}"` (or the entry's own key, as the record's one-entry-per-line form gives it). A value that the search does not find, or finds with a different value, is a failure of the check that owns it. The commit is compared with the sha taken with the measurement, and the `**Record**` hash with the SHA-256 held from `shasum -a 256 specs/{dir}/baseline.json`.
3. **No failure.** The draft passes. Write it as EV7's step 3, or Accept reshape's step 3, states.
4. **Any failure on the first draft.** Send the draft back once, by launching the `Plan` sub-agent again with the same inputs, the draft, and the failing ids with each failure's detail. It returns a revised draft, as text, under the same closing instruction. An analysis gets exactly one revision, and the revised draft is never sent back.
5. **Run every check on the revised draft**, and collect every failure again. Then apply only the repairs that the last column of **The agent checklist** allows, and no other:

   | Check | The repair the main agent may apply |
   | --- | --- |
   | E1 | Reorder the ten sections, or correct their heading wording, when all ten sections are present. |
   | E2 | Add the judgement line to a judged section that lacks it, or remove it from a section that carries it. |
   | E3 | Replace `## Suggestion` with the six field lines of `suggestion.md`, or on Accept reshape the six reshaped field lines. |
   | E4 | Set each value and the `**Record**` hash from the record, and `**Commit**` from the `git rev-parse HEAD` taken with the measurement. A wrong module set is not repaired. |
   | E11 | Add the two invariant rows, `InternalsVisibleTo total = 0` and `cycles total = 0`. Nothing else in `## Targets` is repaired. |
   | E5 to E10, E12, E13 | None. |

6. **Judge the result.** When every check that failed on the revised draft was repaired by step 5, re-run the checks on the repaired text, and write the repaired text only when all thirteen pass. Otherwise, a check that is not repaired still fails, so print the checklist stop, with `{ids}` the ids of the checks that still fail, in order and joined by `, `, and write no `evaluation.md`:

`Evaluate stopped: the drafted evaluation still fails checks {ids} after one revision, so evaluation.md was not written. Re-run /refactor:modules-evaluate.`

The checklist stop writes no `evaluation.md`. On Accept reshape it writes no `suggestion.md` either. The `baseline.json` that this run measured stays.

**The agent checklist.** The main agent runs every check on every draft and collects every failure before it acts. The last column states what happens when a check still fails on the revised draft.

| # | Check | Fails when | On the revised draft |
| --- | --- | --- | --- |
| E1 | Skeleton | the first line is not `# Evaluation`, or the H2 headings are not exactly FR-15's ten, in order, with no other H2 | repaired when all ten sections are present and only their order or heading wording is wrong |
| E2 | Judgement lines | any of the five judged sections does not open with the judgement line, or any other section carries it | repaired |
| E3 | Suggestion | `## Suggestion` differs from the six field lines of `suggestion.md`, or, on Accept reshape, from the reshaped fields the sub-agent was given | repaired by copying the six lines |
| E4 | Baseline | `**Commit**` differs from the `git rev-parse HEAD` taken with the measurement; `**Record**`'s hash differs from the SHA-256 of `baseline.json`; the module rows are not exactly the touched modules that the cards name; a value differs from its record field; a new module's values are not all `absent`; the totals or the graph faults differ from the record | values and hash repaired from the record; commit repaired from the `git rev-parse HEAD` taken with the measurement; a wrong module set is not repaired |
| E5 | Moves | a Kind cell is not one of the six values; a cell breaks its kind's form; a `type move` or `visibility/marker change` identity is not in the record's `types[]` and no **Fault** line names it; a "before" visibility or marked state differs from the record; a new destination has no `create` row, or more than one; a forwarded move has a separate `reference change` row for its forwarding reference; the sub-agent expanded a group and wrote no **Group expansion** line | not repaired |
| E6 | Dependencies | a `type move` row has no block; a use row has no citation; the **Reference removals**, **Cycle findings**, **InternalsVisibleTo findings** or **Frameworks and signing** block is missing; a destination of a type move has no frameworks row; a Finding cell is not a fixed value | not repaired |
| E7 | Public API impact | a Class is not one of FR-16's seven; a Baseline-marked cell differs from the record's `marked`; a row that the record pass implies is missing or has a different class; `marked-change` on a type that is not baseline-marked, or `unmarked-break` on one that is; a row has no citation | not repaired |
| E8 | Package dependency impact | a reference that a `## Moves` row adds or removes in a packable module has no row; a module that is not packable has a row; a Note is not `release note required`; a Packable cell neither cites a `file:line` nor says `no file sets IsPackable`; the section is `none` while it has rows to hold, or the reverse | not repaired |
| E9 | Tests that pin implementation | a moved, hidden or marked type has no entry; a count or a file list differs from `test_constructions[identity]`; the files are not grouped by test project; **Retargeting group** is not `yes` exactly when the count is above 0; a Facade path is neither a type with a citation nor `No facade path — design gap` | not repaired |
| E10 | Module cards | the card set is not exactly the touched modules; a field is missing, out of order or blank instead of `none`; either fixed rule is missing; an Allowed dependencies entry is neither a module in `modules[]` nor the Subject of a `create` row | not repaired |
| E11 | Targets | a row breaks the target grammar; a metric is not one of FR-19's thirteen; a subject is the wrong kind for its metric under ADR 0093's map; a module subject is in neither `modules[]` nor a `create` row, or a `merge` row merges it away; a type subject has no value for the metric in the record; a value has the wrong format; a rationale's stated baseline value differs from the record; two rows share metric, subject and comparator; either invariant row is missing; there is no other row | the two invariant rows are added; nothing else is repaired |
| E12 | Citations | a claim in sections 4 to 8 has no citation; a cited path does not exist or has fewer lines than the cited line; a cited record field does not resolve to an entry in `baseline.json` | not repaired |
| E13 | Verdict | the block breaks its form; the findings table lacks a finding that the detection table derives, or lists a finding of a mechanical kind that no row holds; `GO` with findings; `RESHAPE` with no reshaped suggestion, with a Source different from `suggestion.md`'s, or with no clearing line for a finding; `NO-GO` with a reshaped suggestion | not repaired |

**The end-of-run question.** EV7 item 4 has presented the verdict, the moves, the public API impact, the targets and the next step, and then the closing instructions; this question comes after both and presents nothing again. On `RESHAPE`, ask with `AskUserQuestion` whether to **Accept reshape** or **Keep as is**. On `NO-GO`, offer no option. A `GO` verdict also offers none.

**Accept reshape.** Run these steps in order:

1. Apply `/refactor:modules-suggest`'s module checks to the reshaped Modules field: S5 to each existing module and S6 to each new module.
   - When S5 fails, print `'{name}' is not a src module (no src/{name}/{name}.csproj). Run /refactor:modules-survey to list modules.` and stop.
   - When the S6 question is cancelled, print `Reshape stopped: '{name}' already exists and no choice was made. suggestion.md and evaluation.md are unchanged.` and stop.
   - Either stop leaves `suggestion.md` and `evaluation.md` unchanged. An S6 answer amends the reshaped Modules field, and the amended fields are the ones passed and written.
2. Pass the reshaped fields to the analysis sub-agent as text, in place of `suggestion.md`'s fields, and run the analysis again against the existing `baseline.json`. Do not measure again, do not rewrite `baseline.json`, and do not run EV5. Each reshape analysis is a new analysis with its own one-revision budget, so it launches at most two sub-agents.
3. Only when the new draft passes the agent checklist, E1 to E13, write in this order:
   1. `suggestion.md`: the reshaped fields, then `## History` holding the previous fields. On a later reshape the previous fields go first under the single `## History`, followed by its existing entries unchanged.
   2. `evaluation.md`.
   A checklist stop writes neither file.
4. When the new verdict is `RESHAPE` again, present it and ask `Accept reshape` or `Keep as is` again; the next Accept reshape runs these steps from step 1, against the same `baseline.json` and still without EV5. The loop ends at `Keep as is`, at a verdict that is not `RESHAPE`, or at a stop.

**Keep as is.** Print `Reshape not applied; the RESHAPE evaluation stands and is unapproved.` and write nothing. `suggestion.md`, `evaluation.md` and `baseline.json` stay as written, and `/refactor:modules-approve` stays available.

A stop at L1 to L4 writes nothing.

The measurement run:

<!-- routing-text:modules-measure-run:begin -->
1. When `{out}` lies under `.work/modules/`, prepare the working directory before the script runs:
   1. `mkdir -p .work/modules`
   2. If `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.
2. Run `dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out {out}` from the repository root.
3. Map the outcome:
   - Exit `0`: read the record with Grep, one entry per line.
   - Exit `3`: print `No src modules found: ./src/*/*.csproj matched nothing.` and stop.
   - Any other exit, or a record that does not parse: print the following and stop, with `{command}` the command's name and `{outcome}` as below:

`{command} could not run the measurement script (.claude/commands/refactor/modules_measure.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script or the .NET SDK.`

4. `{outcome}` is `usage error` for `2`, `internal fault` for `70`, `record does not parse` for an unreadable record, and `exited {n}` otherwise, including `127` for a missing `dotnet`.
5. Every `{out}` is a literal relative path, so the command text matches the allow-list entry with no variable to expand.
<!-- routing-text:modules-measure-run:end -->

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
