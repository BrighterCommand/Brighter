---
allowed-tools: Bash(dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/:*), Bash(dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out :*), Bash(rm -rf .work/modules), Bash(gh issue view:*), Bash(test:*), Bash(ls:*), Bash(mkdir:*), Bash(tr:*), Bash(shasum:*), Bash(sha256sum:*), Bash(date:*), Bash(cat:*), Bash(grep:*), Bash(git check-ignore:*), Bash(git switch -c:*), Read, Write, Grep, Glob, AskUserQuestion
description: Start a modules refactoring spec from a candidate, an issue or a description
argument-hint: <candidate-id | issue-number | description>
---

# Modules Suggest

<!-- routing-text:modules-measure-run:begin -->
1. When `{out}` lies under `.work/modules/`, prepare the working directory before the script runs:
   1. `mkdir -p .work/modules`
   2. If `test -f .work/.gitignore` fails, write `.work/.gitignore` holding the single line `*`. An existing `.work/.gitignore` is left as it is.
2. Run `dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out {out}` from the repository root.
3. Map the outcome:
   - Exit `0`: read the record with Grep, one entry per line.
   - Exit `3`: print `No src modules found: ./src/*/*.csproj matched nothing.` and stop.
   - Any other exit, or a record that does not parse: print the following and stop, with `{command}` the command's name and `{outcome}` as below:

`{command} could not run the measurement script (.agents/crave/scripts/refactor/modules_measure.cs): {outcome}. This is a tooling fault, not a fault in the tree — re-run after restoring the script or the .NET SDK.`

4. `{outcome}` is `usage error` for `2`, `internal fault` for `70`, `record does not parse` for an unreadable record, and `exited {n}` otherwise, including `127` for a missing `dotnet`.
5. Every `{out}` is a literal relative path, so the command text matches the allow-list entry with no variable to expand.
<!-- routing-text:modules-measure-run:end -->

The resolver tooling fault, with `{command}` as `/refactor:modules-suggest`:

`{command} could not run the route resolver (.agents/crave/scripts/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.`

The installation steps:

<!-- routing-text:installation-steps:begin -->
1. `tr -d '\r' < "{S}" > "{D}/.flow"`
2. `shasum -a 256 < "{D}/.flow"`. If the command is not found, use `sha256sum < "{D}/.flow"`. The slip hash is the first field of the output, and it must match `^[0-9a-f]{64}$`.
3. `date +%Y-%m-%d`
4. Write the record with a quoted here-document, so that nothing is expanded:
   `cat > "{D}/.flow.record" <<'FLOW_RECORD'` followed by the three lines, then `FLOW_RECORD`.

If any step fails, stop and print a failure template. `/spec:new` and the starters carry the steps in this order. `/spec:route` carries the same four steps verbatim, then runs them in the order its write order sets.
<!-- routing-text:installation-steps:end -->

The templates this command prints:

<!-- routing-text:templates:begin -->
| Template | Printed by | Text |
| --- | --- | --- |
| Next-step line | the closing instructions, `/spec:status`, `/spec:switch`, `/spec:review`'s closing reminder, the route-changed template (0091), `/spec:new`'s post-check (0091), and the three templates below that end in it | ``Next: {next.commands joined with " then "}.``, or ``No next step: the slip is invalid (see violations).`` when `next.commands` is empty. Then ``Unattended: {next.unattended_driver}.`` when it is not `null`, and one ``Optional: {detour.command}, then return to {detour.return_to}.`` for each entry of `next.detours`, in order, all on the same line. With empty `next.commands` there is no driver and no detour |
| Post-check | `/spec:route`, `/spec:new` | ``{command} wrote the slip, but the resolver reports flow `{flow.name, or "none"}`, valid {valid}, tampered {tampered.case, or "no"}. Re-run /spec:route {target} <reason> to repair.`` |
| New spec failed | `/spec:new`, starters | ``{command} stopped: {step} failed. `specs/{dir}/` was created and holds: {files}. Delete it and run {command} {name} again.`` |
| Start failed | `/spec:new`, starters | ``{command} stopped: {step} failed. Nothing was created.`` |
| Spec name | `/spec:new`, starters | ``{command} needs a spec name that is not empty and has none of / \ $ ` ". Nothing was created.`` |
| Spec exists | `/spec:new`, starters | ``Cannot start a spec: `specs/{dir}/` already exists. Nothing was created. Re-run {command} to take the next number.`` |
| Spec ignored | `/spec:new`, starters | ``Cannot start a spec named `{name}`: git would ignore `specs/{dir}/.flow`. Nothing was created. Choose a name that does not match a .gitignore rule.`` |

<!-- routing-text:templates:end -->

# Procedure

`{command}` is `/refactor:modules-suggest`. The argument is `$ARGUMENTS`. Suggest is the starter of the `refactor-modules` flow and follows `/spec:new`'s shape. Steps S1 to S6 validate before any spec directory exists, so every stop among them creates no spec. Form (a) leaves only its working record, which is ignored. Each step that prints a message stops the run after it.

1. **S1 — Check the `refactor-modules` definition.** Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --definition refactor-modules` before anything else, whatever the argument. Never read the flow or approval files yourself: the resolver is the only judge of whether the definition is usable.
   - It is a tooling fault when the exit status is not `0`, or no line beginning `route-report: ` parses. Print the resolver tooling fault above, with `{state}` as `exited {code}`, `no route-report line` or `route-report line does not parse`, and stop. Create or modify no file.
   - Otherwise, when the report's `valid` is `false`, print `stop.message` and stop. Create or modify no file and do not touch `specs/.current-spec`.
   - Only when `valid` is `true` carry on.
2. **S2 — Usage.** Take `$ARGUMENTS` whole and trim it. When it is empty, print `Usage: /refactor:modules-suggest <candidate-id | issue-number | description>.` and stop.
3. **S3 — Classify.** The trimmed argument is exactly one of:
   - (a) a candidate id: it matches `^[a-z-]+:` and the part before the colon is one of the candidate kinds `hub-module`, `public-by-necessity`, `inheritance-seam`, `test-pinning`, `spurious-reference` or `duplicated-module`.
   - (b) a GitHub issue number: `#{n}` or `{n}`, with `{n}` digits only.
   - (c) free text: anything else.
4. **S4 — Validate the input form.**
   - **S4a — form (a).** Apply the measurement run above, with `{out}` `.work/modules/suggest-record.json`. When it stops, with the no-modules message or the measurement tooling-fault message, suggest stops with it. Then search the record's `candidates[]` with `grep -F` for the line holding `"id":"{argument}"`, the argument exactly as typed, so that no character of the id is read as a pattern. An id is `{kind}:{subject}` in the subject form that the measurement script gives for its kind, for example `spurious-reference:{A}->{B}` or `duplicated-module:{N}+{N}.V{digits}`. When no line holds it, print `Candidate '{id}' is not in the current survey. Run /refactor:modules-survey to list candidates.` and stop. The record is kept. Take the suggestion's fields from the matching candidate.
   - **S4b — form (b).** Run `gh issue view {n} --json number,title,body,comments`. When it fails, because `gh` is unavailable or unauthenticated, or the issue does not exist, print `Could not read issue #{n}: {reason}.` and stop. When the issue proposes more than one move, ask the user with `AskUserQuestion` to choose exactly one. Take the suggestion's fields from the chosen move.
   - **S4c — form (c).** Restate the text as a structured suggestion, with the fields of `suggestion.md`, and ask the user with `AskUserQuestion` to confirm it or to correct it. Use the confirmed or corrected suggestion.
5. **S5 — Existing modules.** For each module the suggestion names as **existing**, run `test -f "src/{name}/{name}.csproj"`. When it fails, print `'{name}' is not a src module (no src/{name}/{name}.csproj). Run /refactor:modules-survey to list modules.` and stop.
6. **S6 — New modules.** For each module the suggestion names as **new**, the same `test -f` must fail. When it succeeds, ask with `AskUserQuestion` whether the user meant the existing module or a different new name:
   - **The existing module** re-marks that Modules entry as existing, which S5's test already accepts.
   - **A different new name** takes the name the user gives in place of the entry's, and S6 runs again on it.
   - The question is **cancelled** when the user dismisses it or gives no choice. Print `No spec created: '{name}' already exists and no choice was made.` and stop.

Steps S7 to S12 create and fill the spec. Each step that prints a template stops the run after it.

7. **S7 — Name and number.** Derive `{slug}` from the validated suggestion: kebab-case, at most 50 characters, drawn from `[a-z0-9-]` only. When the slug is empty, print the Spec name template with `{command}` as `/refactor:modules-suggest` and stop, creating nothing. Number `{NNNN}` by `/spec:new`'s rule: list the immediate subdirectories of `specs/` whose names match `^[0-9]{4,}-`, take the highest number, add one and zero-pad to at least four digits, or `0001` when there are none. `{dir}` is `{NNNN}-modules-{slug}`.
8. **S8 — Ignore check and directory.** Run `git check-ignore -q --no-index "specs/{dir}/.flow"`. Exit `0` means git would ignore the spec's files: print the Spec ignored template, with `{name}` as `modules-{slug}`, and stop. Exit `1` means it would not. Any other exit prints the Start failed template. Then run `mkdir "specs/{dir}"`, with no `-p`. When it fails because the directory exists, including one that arrived after S7, print the Spec exists template and stop. Any other failure prints the Start failed template. Every later step is skipped. From here on the spec directory exists.
9. **S9 — Write the spec.** Write these in this order, and `specs/.current-spec` last, so that the current spec changes only once the new spec is complete:
   1. `specs/{dir}/README.md`, naming the suggestion's Statement, the creation date and the `/refactor:modules-*` next steps.
   2. The installation steps above, with `{S}` as `.agents/crave/flows/refactor-modules.flow` and `{D}` as `specs/{dir}`. The record's `flow:` line is `refactor-modules`.
   3. For form (b) only, `specs/{dir}/.issue-number` holding the issue number, digits only.
   4. `specs/{dir}/suggestion.md`, in the field form: six list items, in this order, each a bold label followed by a colon and its value.
      - `- **Statement**: ` one sentence.
      - `- **Kind**: ` one of the candidate kinds, or `other`.
      - `- **Source**: ` the candidate id, `#{n}`, or `free text`.
      - `- **Modules**: ` each entry written `` `{name}` ({role}, {existing or new}) `` with `{role}` one of `origin`, `destination` or `affected`, and the entries joined by `; `.
      - `- **Decision hidden**: ` one sentence, or `Unstated — evaluate must propose one`.
      - `- **Evidence**: ` copied from the candidate or the issue, or `none`.
   5. `specs/.current-spec`, holding `{dir}`.

   A failure at S9 prints the New spec failed template, with `{command}` as `/refactor:modules-suggest`, `{step}` as the failed write and `{files}` as the files written so far. It writes no later file and undoes no write.
10. **S10 — Post-check.** Run `dotnet run .agents/crave/scripts/spec/resolve_route.cs -- specs/ --spec "{dir}"` and apply S1's tooling-fault test. On a fault, print the resolver tooling fault in place of the rest of this step, and undo no write. When the report shows flow `refactor-modules` from `slip`, `valid` `true` and `tampered.value` `false`, print the Next-step line built from `next`, which names `/refactor:modules-evaluate`. Otherwise print the Post-check template, with `{command}` as `/refactor:modules-suggest`, `{target}` as `refactor-modules` and `{flow.name}`, `{valid}` and `{tampered.case}` read from this report. No write is undone.
11. **S11 — Branch offer.** Only after a successful S10, offer the branch `spec/modules-{slug}` with `AskUserQuestion`, and run `git switch -c "spec/modules-{slug}"` only on acceptance. Declining, or a dismissed question, creates no branch.
12. **S12 — Working directory.** When S9 completed and `test -d .work/modules` succeeds, list the files in `.work/modules/` and ask with `AskUserQuestion` whether to `Keep` or `Delete` it. On `Delete`, run `rm -rf .work/modules`. `Keep`, or a dismissed question, leaves it. Never remove `.work/.gitignore`. When the removal fails, print `Could not remove .work/modules: {reason}. The spec is created; remove the directory by hand.` and undo nothing.
