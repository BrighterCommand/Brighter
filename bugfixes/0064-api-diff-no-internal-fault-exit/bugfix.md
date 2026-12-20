# Bugfix: API diff script aborts on an unexpected exception instead of exiting 70

**Linked Issue**: none (found by /refactor:smells and bugfix 0063's confirmation, spec 0039)
**Status**: Verified

## Symptom

**Observed:** any exception other than `UsageException` in `modules_api_diff.cs` aborts the process: exit 134 and a .NET unhandled-exception stack trace on stderr. Bugfix 0063 saw this with `ArgumentOutOfRangeException` from `SurfaceComparer.KindAndName` (see `bugfixes/0063-api-diff-removed-property-crash/bugfix.md`, Evidence and Scope Notes).

**Expected:** ADR 0096's outcome table (`docs/adr/0096-modules-check.md:428`) says an internal fault:

- exits `70`
- writes nothing, and a previous output file stays unchanged
- prints one stderr line, `modules-api-diff: fault: {exception type}: {message}`, naming the `git` command when one failed
- writes nothing to stdout (`:433`)

ADR 0096 says the statuses follow ADR 0093's vocabulary. ADR 0093 says "An exception at any later step exits 70 with no record, and a previous record at the output path is unchanged" (`docs/adr/0093-modules-measurement-script.md:138`), and its outcome table gives `modules-measure: fault: {exception type}: {message}` (`:231`).

**Consumer impact:** `/refactor:modules-check` P6 maps `70` to `internal fault` and anything else to `exited {n}` (`.claude/commands/refactor/modules-check.md:89`; ADR 0096 `:195`, following ADR 0094 `docs/adr/0094-refactor-modules-flow-commands-and-gate.md:361`). Today a script defect is reported as "exited 134", which ADR 0096 `:429` puts in the category for toolchain or runtime aborts. The user is pointed at the wrong cause.

**Candidate repro (read, not yet run):** in a scratch repository with valid arguments, use a `--baseline` that passes `BaselineCheck` but has a malformed `types` entry. Either works:

- `{"schema":"refactor-modules-record","schema_version":1,"types":[{"identity":1}]}`
- two entries with the same `identity` string

`BaselineCheck.Verify` only checks that `types` is a `JsonArray` (`modules_api_diff.cs:139`). After that, `BaselineFilter.From` calls `GetValue<string>()` on a number (`:841`), which throws `InvalidOperationException`; a duplicate identity makes `ToDictionary` (`:846`) throw `ArgumentException`. `BaselineFilter.From` runs on every run, even with no changed files (`:22`).

A second trigger mirrors the measure tests: run with no `--head` and an untracked `src/**/*.cs` file set to mode 000. `ContentOf` then calls `File.ReadAllText`, which throws `UnauthorizedAccessException` (`:240`).

## Suspected Location

- `.claude/commands/refactor/modules_api_diff.cs:11-37`: the top-level `try` has only `catch (UsageException)` (`:32`).
- `.claude/commands/refactor/modules_api_diff.cs:44`: `ExitStatus.InternalFault = 70`, declared but never returned.
- `.claude/commands/refactor/modules_api_diff.cs:279-282`: `ScopeFiles.Git` throws `InvalidOperationException("git … failed")`. ADR 0096 calls that an internal fault (`:422`), but nothing catches it at the top level.
- `.claude/commands/refactor/modules_api_diff.cs:832-847`: `BaselineFilter.From`, where the candidate repro throws.
- Reference behaviour: `.claude/commands/refactor/modules_measure.cs:37-41` has `catch (Exception exception)`, writes `modules-measure: fault: {Type}: {Message}` and returns `InternalFault`.
- `.claude/commands/refactor/modules_api_diff_tests.cs:11`, `:801-804`: 70 appears only in the pre-check's list of allowed statuses. No row checks for an internal fault; the measure tests do, with the `internal-fault` row (`modules_measure_tests.cs:96`, `:2585-2633`), which makes a file mode 000.
- `specs/0039-refactor-modules/tasks.md:1572` (T16.2, ticked) asked only for "the constants `0`, `2` and `70`" (ADR 0096 step 2, `:750`). No Phase 16 or 17 task asks for an exit-70 handler or row; compare measure's T2.9 (`tasks.md:365-375`).
- The atomic write itself is in place: `CandidateWriter.Write` (`modules_api_diff.cs:338-353`) writes a temp file, then moves it, and deletes the temp file in a `finally`.

## Root-Cause Hypothesis

The top-level statements in `modules_api_diff.cs` catch only `UsageException`. ADR 0096 calls for a catch-all that maps every other exception to stderr `modules-api-diff: fault: {type}: {message}` and exit `70`, as `modules_measure.cs:37-41` does, but no task asked for it. T16.2 shipped only the constant, and no test row asks for 70, so the gap went unnoticed. Every non-usage exception therefore escapes to the .NET host, which aborts with SIGABRT (exit 134) and a stack trace.

Falsifiable predictions for the candidate repro:

- exit 134, not 70
- stderr holds `Unhandled exception. System.InvalidOperationException` and a stack trace, and no `modules-api-diff: fault:` line
- stdout is empty
- no `--out` file and no `.tmp` file, because the exception is thrown before `CandidateWriter.Write` (`:29`), so a previous output stays byte-identical

**Suggested fix (restated only): UNVERIFIED — to be proven or refuted in /bugfix:confirm.** Add a `catch (Exception)` after the `UsageException` handler, in the measure script's form. Since the fault happens before the write, the atomic-write guarantee should hold with no other change.

## Confirmed Root Cause

`.claude/commands/refactor/modules_api_diff.cs`'s top-level statements are `const USAGE_LINE` (`:9`), then a `try` (`:11-31`), then only `catch (UsageException)` (`:32-37`). `ExitStatus.InternalFault = 70` (`:43`) is never returned. The file has no `AppDomain.UnhandledException` handler, no `Environment.Exit` and no wrapper. Its other catches are narrow:

- `:151` turns `JsonException` into `UsageException`.
- `:216` maps a failed `git show` to `""`.

So any exception other than a usage error reaches the .NET host, which aborts with exit 134 and a stack trace. The `try` covers every step from parsing (`:13`) to the write (`:29`), so a catch-all there leaves no path uncovered. The reference script `modules_measure.cs:37-41` has the missing `catch (Exception)`.

## Evidence

- [x] **Red repro**, run on 2026-12-04 in a throwaway git repo in the session scratchpad (no source written). Arguments were valid, `.work/modules/x.json` held `PREVIOUS` beforehand, and the scope had no changed files.

  | Baseline | Exit | stderr | stdout | Previous output |
  | --- | --- | --- | --- | --- |
  | `"types":[{"identity":1}]` | 134 | `Unhandled exception. System.InvalidOperationException: An element of type 'Number' cannot be converted to a 'System.String'.` and a stack trace; no `modules-api-diff: fault:` line | empty | `PREVIOUS`, no `.tmp` |
  | two entries with `"identity":"A.X"` | 134 | `Unhandled exception. System.ArgumentException: An item with the same key has already been added. Key: A.X` | — | — |

- [x] **Code trace** (sub-agent, read-only):
  1. `BaselineCheck.Verify` tests only that `types` is a `JsonArray` (`:139`).
  2. `BaselineFilter.From`'s `held` (`:837-839`) calls `GetValue<string>()` on a number and throws. A duplicate identity throws at `ToDictionary` (`:846`).
  3. The exception propagates through `:22`, is not matched by `:32`, and reaches the host unhandled.

## Scope Notes

- **Suggested fix: CONFIRMED.** Add `catch (Exception exception)` after the `UsageException` handler, writing `modules-api-diff: fault: {exception.GetType().Name}: {exception.Message}` to stderr and returning `ExitStatus.InternalFault`, as `modules_measure.cs:37-41` does. This matches ADR 0096 `:428`.
  - **Naming the git command:** this is already satisfied. `ScopeFiles.Git` throws `InvalidOperationException("git {arguments} failed")` (`:279-282`), so the fault line names the command.
  - **Root and revision checks:** a non-zero git exit there is a `UsageException`, per the ADR (`:418`, `:421`). Their only fault paths are failures to start `git`.
  - **"A previous output is unchanged":** this holds. `CandidateWriter.Write` (`:338-353`) writes a temp file, renames it with an atomic move, and deletes the temp file in a `finally`, and nothing but `return` follows the write.
  - **Stdout:** nothing writes to it.
- **The regression row should mirror** the measure script's `internal-fault` row (`modules_measure_tests.cs:96`, `:2585-2633`). Use the malformed-baseline trigger, which is deterministic and needs no read-permission skip. Assert:
  - exit 70
  - exactly one stderr line starting `modules-api-diff: fault: InvalidOperationException: `
  - empty stdout
  - the previous output byte-identical, with no `.tmp`
- **Nothing else to change.**
  - `modules_measure.cs` already complies, and no other spec-0039 script declares the 70 contract.
  - `/refactor:modules-check` (`modules-check.md:89`) already maps 70 to `internal fault`.
  - The test script's pre-check (`modules_api_diff_tests.cs:11`, `:801-804`) already allows 0, 2 and 70.
  - No existing row asserts 134 or `Unhandled`.
- **Noted, not in scope.**
  - `ShowOrEmpty` (`:216`) also swallows real `git show` failures as an empty file, a separate concern.
  - A non-string `schema` (`:128`) and an unreadable baseline file (`:149`) will become faults (exit 70), not usage errors. That is consistent with ADR 0096 `:420`.
  - ADR 0096's step 2 (`:750`) and T16.2 name only the constants, which is how the handler was missed.

## Regression Test

Row `internal-fault` in `.claude/commands/refactor/modules_api_diff_tests.cs` (`InternalFaultFailures`, registered after `empty-scope`). It uses a synthetic scratch repository, a baseline that passes `BaselineCheck` but has `"types":[{"identity":1}]`, `--base HEAD`, and a previous `out.json`. It asserts:

- exit 70
- exactly one stderr line starting `modules-api-diff: fault: InvalidOperationException: `
- empty stdout
- the previous output byte-identical
- no `out.json.tmp`

The row mirrors `modules_measure_tests.cs`'s `internal-fault` row, without its read-permission skip.

RED (2026-12-04): `expected exit 70, got 134`, and the stderr held `Unhandled exception. System.InvalidOperationException: …` with a stack trace. The other three checks pass already, and the other 61 rows pass. The test was approved at the `/tdd:test-first` gate.

## Fix

- `.claude/commands/refactor/modules_api_diff.cs:38-42`: a `catch (Exception exception)` after the `UsageException` handler writes `modules-api-diff: fault: {exception type}: {message}` to stderr and returns `ExitStatus.InternalFault` (70), in the form of `modules_measure.cs:37-41` and per ADR 0096's internal-fault row.

GREEN (2026-12-04): `modules_api_diff_tests.cs`, 62 rows passed, including `internal-fault`.
