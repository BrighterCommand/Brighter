---
allowed-tools: Bash(dotnet run .claude/commands/spec/resolve_route.cs -- specs/:*), Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*), Bash(rm -rf .work/modules), Bash(gh issue view:*), Bash(test:*), Bash(ls:*), Bash(mkdir:*), Bash(tr:*), Bash(shasum:*), Bash(sha256sum:*), Bash(date:*), Bash(cat:*), Bash(grep:*), Bash(git check-ignore:*), Bash(git switch -c:*), Read, Write, Grep, Glob, AskUserQuestion
description: Start a modules refactoring spec from a candidate, an issue or a description
argument-hint: <candidate-id | issue-number | description>
---

# Modules Suggest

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

The resolver tooling fault, with `{command}` as `/refactor:modules-suggest`:

`{command} could not run the route resolver (.claude/commands/spec/resolve_route.cs): {state}. This is a tooling fault, not a fault in the spec — re-run after restoring the script.`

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
