# Tasks — 0039 refactor-modules

**Spec**: [requirements.md](requirements.md) · **Design**: [ADR 0093](../../docs/adr/0093-modules-measurement-script.md), [ADR 0094](../../docs/adr/0094-refactor-modules-flow-commands-and-gate.md), [ADR 0095](../../docs/adr/0095-modules-evaluation-document.md), [ADR 0096](../../docs/adr/0096-modules-check.md), [ADR 0097](../../docs/adr/0097-modules-api-diff-roslyn-syntax.md) (all Accepted) · **Issue**: [#4659](https://github.com/BrighterCommand/Brighter/issues/4659)

## How to read this list

### Test-first for this spec

- **Script-assertable behaviour is `TEST + IMPLEMENT`, test-first, behind the ⛔ gate.** That covers:
  - every row of `modules_measure_tests.cs` and `modules_api_diff_tests.cs`, with its fixture;
  - every registration in `spec_text_tests.cs` (canonical blocks, copies, templates, tooling-fault files);
  - every `mod-*` case and the definition expectation that `resolve_route_tests.cs` discovers.

  Each such task names `/tdd:test-first`. When the test is a data row (a registration, or an expectation file), you write the row, run the script and watch it fail for the stated reason before you write any text or code.
- **Command procedures are `DOC`, followed by `PROJECT`.** Each `/refactor:modules-*` procedure is a `DOC` task that writes the procedure the ADRs state. A `PROJECT` hand-verification task follows it and names the exact ACs it exercises, as the ADRs' *Implementation Approach* steps describe. A command file whose canonical blocks are registered gets its block-copy task first, as `TEST + IMPLEMENT` (Phase 9).
- **Characterisation.** Sometimes a new row passes the first time it runs. When that happens, see it fail under the **named mutation** the task gives, applied to production code (`modules_measure.cs`, `modules_api_diff.cs`, a command file or the shipped flow definition) and never to the test. Then revert, and confirm that `git status` shows the production file unmodified. Never commit the mutation to the implementation branch (testing.md *Characterisation*); a task that needs a mutation committed (T9.8, T21.8) commits it on a scratch branch it then deletes (S6). A **Characterise** bullet names the mutation. If a row is unexpectedly green and its task names no mutation, stop and ask.
- **The gear.** The gear defaults to `review-before`. This list does not encode the gear. Shift it only with `/spec:gear`, which can be scoped to one of the `## Phase N — …` headings below. Keep those headings stable.

### Tags

- `TEST + IMPLEMENT` is a behaviour, with a ⛔ gate.
- `STRUCTURAL` adds files or entries that nothing reads yet, or copies code that nothing calls yet (Tidy First).
- `DOC` is command-procedure or README prose with no comparison row.
- `PROJECT` is a baseline, a hand verification or a repository check. It adds no committed artefact other than the tick, except where it says so.

### Shared rules (cited as S1–S11)

- **S1 — Regression suite.** Before each `test:`/`feat:`/`refactor:` commit, run every one of these that exists, from the repository root:
  - `dotnet run .claude/commands/spec/resolve_route_tests.cs`
  - `dotnet run .claude/commands/spec/spec_text_tests.cs`
  - `dotnet run .claude/commands/spec/show_me_facts_tests.cs`
  - `dotnet run .claude/commands/refactor/comment_census_tests.cs`
  - `dotnet run .claude/commands/refactor/comment_only_check_tests.cs`
  - `dotnet run .claude/commands/refactor/modules_measure_tests.cs`, from T1.2 on
  - `dotnet run .claude/commands/refactor/modules_api_diff_tests.cs`, from T16.2 on

  Each must be green, apart from the FAIL lines that the task's **Expected red** bullet names and the *Known red windows* table below. Any other FAIL stops the task. Nothing under `src/` or `tests/` changes on the implementation branch, so no solution build or xUnit run is needed. A task that would touch either on the implementation branch must stop and ask (NFR-11); the hand steps that change them do so on a scratch branch (S6).
- **S2 — Commit shape.** Every task ends with a separate `docs:` commit that ticks its box in this file. The commits before that tick are:

  | Task | Commits before the tick |
  | --- | --- |
  | `TEST + IMPLEMENT` | one `feat:` holding the test and the code, after the gate |
  | registration or expectation task (Phases 7–9) | a `test:` holding the red row, then a `feat:` holding the text or files that answer it |
  | characterised row | `test:` alone, naming the mutation |
  | `STRUCTURAL` | `refactor:` |
  | `DOC` | `docs:` |
  | `PROJECT` | the tick only, plus any amendment commit the task names |
- **S3 — Staging by name.** Stage each path with `git add <path>`, never `git add -A`, `git add .` or `git commit -a`. Never stage any of these:
  - anything under `.work/`
  - `specs/0039-refactor-modules/baselines.md`
  - `specs/.current-spec`, when a hand step changed it
  - a probe file
- **S4 — Line citations.** ADR line anchors refer to files as they are before this spec. Once an earlier task has edited a file, find the cited text by its content, not its number. This matters most in `spec_text_tests.cs`, `.claude/settings.json` and the refactor README.
- **S5 — Restart after a command or settings edit.** Restart the Claude Code session after you edit a command file or `.claude/settings.json`, and before any hand step that runs a command or checks for a permission prompt.
- **S6 — Scratch branches.** Run every hand step that writes under `specs/`, `src/`, `tests/` or `docs/adr/` on a scratch branch:
  - Create it with `git switch -c scratch/0039-{task}` from the implementation branch's `HEAD`.
  - Commit each state you need on the scratch branch. Never use `git stash`, `git clean` or `git checkout .`.
  - Return with `git checkout {implementation branch}`, then delete the branch with `git branch -D scratch/0039-{task}`.
  - For a change that must be undone, branch again from the state's commit, and delete that branch after use.
  - Never push or merge a scratch branch into another branch; merging the implementation branch into a kept scratch branch (T21.7) is allowed.
  - Notes that one task needs go in the session scratchpad. Notes a later session needs go in the untracked `specs/0039-refactor-modules/baselines.md` (S3).
- **S7 — Fixture names against `.gitignore`.** No path segment under `.claude/test-fixtures/modules/` or `.claude/test-fixtures/modules-api-diff/` may match a root `.gitignore` pattern:
  - The trap is `*.sqlite` (`.gitignore:255`). With `core.ignorecase=true`, the macOS default, it ignores a directory named like `Acme.Outbox.Sqlite`. `*.db` and `*.log` are similar traps.
  - `bin/` and `obj/` (`.gitignore:23-24`) are generated by the test scripts and are never tracked.
  - Before committing a fixture, run `git check-ignore -v --no-index` on every new path, and expect no output. After committing, `git ls-files` must list every file you added.
- **S8 — No MSBuild file is tracked under `.claude/`.** After any fixture commit, `git ls-files -- '*.csproj' '*.props'` must equal T0.1's snapshot. Fixture project and props files are tracked as `*.csproj.fixture` and `Directory.Build.props.fixture` (`check_solution_projects.sh:35`).
- **S9 — Script conventions.** Both scripts and both test scripts follow the same rules:
  - Each is a file-based app at mode `100644`, with no shebang, no `#:package` directive and no project file, using the base class library only. The one exception is `modules_api_diff.cs`, from T25.1 on. It carries the version-less directive `#:package Microsoft.CodeAnalysis.CSharp`, whose version `Directory.Packages.props` pins, and it uses that package beside the base class library (ADR 0097, C-8). `modules_measure.cs` and both test scripts keep the rule.
  - Child processes run through `ArgumentList`, with `--` after the script path (`show_me_facts_tests.cs:522-524`, `comment_census_tests.cs:133-134`).
  - Neither script writes to standard output. Every test row asserts that the script's stdout is empty.
- **S10 — Fixture slips.** Write every `mod-*` case's `.flow` and `.flow.record` with the installation steps (`.claude/commands/spec/README.md:956-964`), run against the shipped `.claude/flows/refactor-modules.flow`. Never write a slip by hand.
- **S11 — Lexer copies stay in step.** From T18.1 until T25.14, `modules_api_diff.cs` carries a copy of `CSharpLexer`. While both copies exist, a change to either copy is made to both in the same commit, and the change gets a fixture case in each test script. From T25.3 on, the API diff script no longer calls its copy, and no task between T25.3 and T25.14 changes either copy. The rule stops applying to `modules_api_diff.cs` at T25.14's commit, which deletes that copy (ADR 0097 step 4). From then on `CSharpLexer` exists only in `modules_measure.cs`, and a change to it gets a fixture case in `modules_measure_tests.cs` alone.
- **ADR 0097's step labels.** Inside Phase 25, wherever `SymbolSets`, symbol sets or a symbol universe are discussed, S1–S6 name ADR 0097's steps in *Which `#if` branches are read*, not these shared rules. Elsewhere, S1–S11 are always the shared rules. The ADR's steps U1, P1–P4 and C1–C4 do not clash.

### Known red windows

| Script | Red from | Until | FAIL lines expected |
| --- | --- | --- | --- |
| `resolve_route_tests.cs` | T7.2 | T9.7 | `definition-refactor-modules` and every `mod-*` expectation, because R4 fires while a step command the definition names does not exist (`resolve_route.cs:359-368`), and R15 while the detour command `/refactor:modules-check` does not (`resolve_route.cs:495-518`) |
| `spec_text_tests.cs` | T8.2 | T9.7 | `copy missing from .claude/commands/refactor/modules-*.md` for each registered copy whose command file Phase 9 has not created yet |

Phase 25 adds no window. Each of its tasks turns its own red rows green in the same `feat:` commit. That includes T25.3's re-pinned READMEs and T25.15's `"conditions":null` lines, so no FAIL line carries over from one task to the next.

## Open items needing a ruling (before the phase named)

None. Two items were ruled before this list was approved:

- **O-1 (ruled): two API-candidate kinds get fixture cases.** ADR 0096's *candidate kinds* table defines `type-removed` and `type-header-changed`, which none of its seventeen cases exercises. T19.8 (`type-removed`: an unmarked public type deleted) and T19.9 (`type-header`: a type-parameter constraint changed, and a delegate's signature changed) add them, so the API diff fixtures hold nineteen cases and the fixtures README states that count.
- **O-2 (ruled): the end-to-end run implements option F in full, with databases.** In T23.7, on the scratch branch, `/spec:implement` carries out every task of the modules spec's `tasks.md` (the six reference removals and the `DOC` task), with the database containers up through `/test-infra:run-tests` so that the affected outbox test projects run. This shows NFR-4's "`/spec:implement` accepts the spec" by a full implementation run.

## Risks and mitigations

| # | Risk | Mitigation (task) |
| --- | --- | --- |
| K1 | The mod-* rows' first RED is R4/R15, not the field they pin, so a wrong expectation could pass once the commands exist. | T9.8 characterises each with a named mutation of the definition, re-installed into the affected cases' slips on a scratch branch. |
| K2 | A fixture path is silently ignored by `*.sqlite` or `*.db` on macOS. | S7 on every fixture task. |
| K3 | A fixture `.csproj` is tracked and fails CI's solution check. | S8; T1.1, T16.1. |
| K4 | The requirements' current-tree figures have drifted, for example AC-17's 252 and 131 and AC-41's 131 (ADR 0093 *Risks*). | T23.1 and T23.9 measure them, and T23.12 amends the requirements to the measured figures. |
| K5 | A permission prompt appears for a script or for the `rm`. | T6.3 and T20.1 check hand-typed invocations; T12.5, T15.1, T21.7, T23.3 and T23.7 check each command's real invocations after S5; T23.11 collects them. |
| K6 | *Retired by ADR 0097.* The lexer copies drift apart (ADR 0093 and ADR 0096 *Negative*). | S11 until T25.14, which deletes the API diff script's copy. T25.30 removes T22.5's pairing note from the README. No second copy remains to drift. |
| K7 | `/spec:design` or `/spec:tasks` renumbers the steps that design and tasks read at run time. | T14.1 and T14.3 name each step by its heading and number. T22.5 documents the dependency for reviewers. |
| K8 | The fixture slips go stale when the definition changes. | S10. T22.5 tells maintainers to re-run the installation steps for every `mod-*` case. |
| K9 | The `--all` summary-line or size limit breaks (`resolve_route_tests.cs:352-372`). | The short `mod-` names; T9.8 confirms that the size checks pass. |
| K10 | A lone CR in the definition crashes the resolver (`resolve_route.cs:230`). | T7.1 checks with `grep -c $'\r'` = 0. T3.12 turns the lone-CR case into a measurement fixture. |
| K11 | The behaviour of the agent checklists (E1–E13, V1–V9, C1–C12) has no automated test. | Hand verification in T12.5–T12.10, T13.4 and T21.7, each named by AC. Accepted by ADRs 0095 and 0096. |
| K12 | Some candidate kinds or detection rules have no fixture case. | O-1 ruled: T19.8 and T19.9 add the two kinds the ADR's cases miss. |
| K13 | Behaviour on Windows is untested (ADR 0093 *Negative*). | Accepted. No task. |
| K14 | The `.work/.gitignore` of another flow does not ignore `.work/modules/`. | The block never rewrites an existing file. T11.2 confirms that `git status --porcelain` is unchanged. |
| K15 | A cold restore of `Microsoft.CodeAnalysis.CSharp` writes to standard output, which S9 and every row forbid (ADR 0097 *Risks*). | T25.1 runs the test script once against an empty NuGet package directory and checks the `api-diff-runs` pre-check. If the restore writes to standard output, the pre-check runs `dotnet build` on the script first, so every later row starts warm. |
| K16 | The pinned package lags the SDK's compiler, so syntax that builds gives a parse diagnostic (ADR 0097 *Risks*). | T25.26 turns each error diagnostic into a warning line and still reads members from the recovered tree. T25.27 pins this for a stray directive. The fix is a version bump in `Directory.Packages.props`, which S1's fixture suite then checks. |
| K17 | Central package management stops supplying the version, for example when `ManagePackageVersionsCentrally` is off or the script is copied out of the repository (ADR 0097 *Risks*). | The restore then fails with a NuGet error, and check reports `exited 1` as a tooling fault. T25.1 confirms that the version-less directive restores exactly the version `Directory.Packages.props` pins. T25.31 item 2 runs offline from the cache. |
| K18 | `NormalizeWhitespace`'s output changes between package versions and breaks the fixture texts (ADR 0097 *Risks*, *Negative*). | The version is pinned, and both sides of one run use one version. T25.3 stops after implementing, whatever the gear, and the owner reviews every text where the printer differs from the hand-derived form against the rules before the `feat:` commit. A package bump runs the fixture suite under S1. |
| K19 | Some ADR 0097 decisions have no fixture row, because ADR 0097 *The acceptance suite* names no case for them: `not_in_baseline` holds a type public at the scope base under any of its symbol sets (T25.16); `record class` reads as `record` in type-level texts (T25.3); a `#define` or `#undef` applies in every parse (T25.16); warnings are deduplicated across parses and sides (T25.25). A finaliser being never public API (T25.11) cannot be told apart by any row, because a finaliser carries no access modifier and an interface cannot declare one. | Accepted with no targeted check. T25.31's smoke run over `src/` reads files with `#if` and fails on any warning line that appears twice, but it sees `record class` texts only if a type-level text changes, and it tests deduplication only if `src/` holds a syntax error. |

---

## Phase 0 — Baselines

*Dependencies: none.*

- [x] **PROJECT: T0.1 — Record baselines before any change**
  - Do:
    - Record `BASE=$(git merge-base HEAD master)` in the untracked `specs/0039-refactor-modules/baselines.md` (S3, S6).
    - Confirm that `dotnet --version` is 10.x (C-10), and that `git config core.ignorecase` is recorded.
    - Confirm that none of these exists: the seven `modules-*.md` files, `modules_measure*.cs`, `modules_api_diff*.cs`, `.claude/flows/refactor-modules.flow`, `.claude/test-fixtures/modules*`, `.work/`.
    - Snapshot `git ls-files -- '*.csproj' '*.props' | sort` and the `permissions.allow` entries of `.claude/settings.json` into `baselines.md`.
    - Run S1 and record that all five existing scripts pass.
  - Verification: every fact is recorded. Only the tick is committed.
  - Traces to: NFR-4, NFR-11, AC-57, AC-59 and AC-63 (diff baselines); S8. Depends on: none.

## Phase 1 — Measurement test harness and command line

*ADR 0093 steps 1–2. Depends on T0.1.*

- [x] **STRUCTURAL: T1.1 — Add the `graph`, `faults` and `no-src` fixture trees**
  - Do:
    - Under `.claude/test-fixtures/modules/`, add one directory per tree, each with a `README.md` stating its purpose and its hand-computed expectations. Every project file is tracked as `{name}.csproj.fixture`.
    - `graph`:
      - `src/A` references `..\B\B.csproj` and `../B/B.csproj`, and `..\C\C.csproj` under an `ItemGroup` with a `Condition`.
      - `src/B` references `..\C\C.csproj` and `..\..\tests\A.Tests\A.Tests.csproj`.
      - `src/C` references `..\..\tools\X\X.csproj`, an existing project outside `src/` and `tests/`.
      - `src/D` is isolated.
      - `tests/A.Tests` references `..\..\src\A\A.csproj`.
    - `faults`:
      - `src/A` and `src/B` reference each other.
      - `src/B` also references `..\Gone\Gone.csproj`.
      - `src/C` references `$(Foo)\X.csproj`.
      - `src/D/D.csproj.fixture` is malformed XML.
    - `no-src`: a `README.md` and `tests/T/T.csproj.fixture` only.
  - Acceptance: S7 and S8 hold. Nothing reads the trees yet.
  - Traces to: ADR 0093 step 1, *The test script and its fixtures*; FR-5 example; NFR-7. Depends on: T0.1.

- [x] **TEST + IMPLEMENT: T1.2 — The test script fails with "the measurement script did not run" when the script cannot run, and the script exists and runs**
  - **USE COMMAND**: `/tdd:test-first when modules_measure_tests runs and the measurement script is missing or does not run it should print FAIL the measurement script did not run, skip every row and exit 1`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (new; pre-check row `measure-runs`)
  - Test should verify:
    - The pre-check runs the script with no arguments. A status outside {0, 2, 3, 70}, or any stdout, gives one `FAIL measure-runs: …`, and every later row is skipped.
    - A run today, with no script, prints that FAIL, then the summary line, and exits `1`.
    - With the script present, the pre-check passes.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create `modules_measure_tests.cs` with `MeasureRun` (it captures exit status, stderr, stdout and the record's raw text), a `FAIL`/`INFO`/`WARN` reporter and a summary (S9).
    - Create `.claude/commands/refactor/modules_measure.cs` with the exit constants `0`, `2`, `3` and `70`, not `resolve_route.cs:9-11`'s shared `1`, and with an `Invocation` that returns `2` for an empty argument list.
  - Traces to: ADR 0093 step 2, *The test script* member table; NFR-7. Depends on: T1.1.

- [x] **TEST + IMPLEMENT: T1.3 — `FixtureMaterialiser` copies a tracked tree into a fresh root under `.work/tests/` with every `.fixture` suffix removed, and deletes it afterwards**
  - **USE COMMAND**: `/tdd:test-first when a fixture tree is materialised it should contain src/A/A.csproj and no file ending .fixture, lie under the repository's .work/tests directory, and be gone after the row`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `materialise-graph`); fixture `graph`
  - Test should verify:
    - The materialised root holds `src/A/A.csproj` and `tests/A.Tests/A.Tests.csproj`, and no name ends in `.fixture`.
    - The root lies under `{repository}/.work/tests/`, not under `Path.GetTempPath()`, and is absent after the row's `finally`.
    - `.work/.gitignore` exists after the row; when it existed before, its content is unchanged.
    - A missing fixture name is a `FAIL`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `FixtureMaterialiser`, which resolves `.work/tests/` from the repository root (the script's own location), creates `.work/` and `.work/tests/` as needed, writes `.work/.gitignore` holding `*` only when it is absent, creates a fresh, uniquely named subdirectory `.work/tests/{random}` (not `Directory.CreateTempSubdirectory()`), and deletes it in a `finally`. Every later row over a materialised root writes its record under that root's own `.work/modules/`, creating it first, which the output check accepts (ADR 0093 *The test script and its fixtures*).
  - Traces to: ADR 0093 *The test script and its fixtures*, *Why fixtures are materialised*; ADR 0094 (the `.work/.gitignore` rule); NFR-7. Depends on: T1.2.

- [x] **TEST + IMPLEMENT: T1.4 — A missing option, or an option with no value, is a usage error that writes nothing**
  - **USE COMMAND**: `/tdd:test-first when the measurement script is run without --root or --out or with an option lacking its value it should exit 2 print modules-measure usage then the usage line and write nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (rows `usage-missing-root`, `usage-missing-out`, `usage-no-value`); fixture `graph`
  - Test should verify:
    - Each run exits `2`.
    - Stderr's first line starts `modules-measure: usage: `, and the usage line follows.
    - Stdout is empty, and no file exists at the would-be output path (AC-8).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: make `Invocation.Parse` require `--root` and `--out` exactly once, in either order, and make both paths absolute against the current directory (ADR 0093 *The command line and its outcomes*).
  - Traces to: FR-3; ADR 0093 member table; AC-8. Depends on: T1.3.

- [x] **TEST + IMPLEMENT: T1.5 — An unknown option, or a repeated option, is a usage error**
  - **USE COMMAND**: `/tdd:test-first when the measurement script gets an unknown option or --root twice it should exit 2 and write nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (rows `usage-unknown-option`, `usage-repeated-root`); fixture `graph`
  - Test should verify:
    - `--bogus x` exits `2`.
    - `--root {root} --out {root}/.work/modules/r.json --root /elsewhere` exits `2`, with `{root}/.work/modules/` created first, so that the repeated option is the only reason.
    - Neither run writes a file (AC-8).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: reject unknown and repeated options in `Invocation.Parse`. This is the refusal that scopes the allow-list entry (ADR 0093 *Why one allow-list entry*).
  - Traces to: FR-3; NFR-6; AC-8, AC-59 (support). Depends on: T1.4.

- [x] **TEST + IMPLEMENT: T1.6 — A root that is not an existing directory is a usage error**
  - **USE COMMAND**: `/tdd:test-first when --root names a missing path or a file it should exit 2 and write nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (rows `usage-root-missing`, `usage-root-file`)
  - Test should verify: exit `2`, the usage reason names the root, and no file is written.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the root check after parsing.
  - Traces to: FR-3; AC-8. Depends on: T1.5.

- [x] **TEST + IMPLEMENT: T1.7 — An output path outside `{root}/specs/` and `{root}/.work/modules/` is a usage error, and the two places are accepted**
  - **USE COMMAND**: `/tdd:test-first when --out lies outside both the root's specs directory and the root's .work/modules directory, including in the OS temp directory, it should exit 2 and write nothing, and inside each of the two it should pass the output check`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (rows `usage-out-outside`, `out-accepted-*`); fixture `no-src` (so an accepted path reaches the glob and exits `3`, not `2`)
  - Test should verify:
    - Refused: `--out {root}/out.json`, `--out {root}/src/x.json` (with `{root}/src/` created first, since `no-src` has none) and `--out {Path.GetTempPath()}/{unique}.json` each exit `2`, and nothing is written at any of them. The materialised root lies under `.work/tests/`, not under the temporary directory, and each parent exists, so confinement is the only reason for each refusal.
    - Accepted: `{root}/specs/s/r.json` and `{root}/.work/modules/r.json` each exit `3` over `no-src`, with each parent created first.
    - No file is written in any of these runs.
  - **Characterise**: once the check is in place, show that each accepted place depends on its own clause. Named mutations, one at a time, each reverted:
    - (i) remove the `{root}/specs/` clause from the confinement test: the `{root}/specs/s/r.json` accepted row must fail.
    - (ii) remove the `{root}/.work/modules/` clause: the `{root}/.work/modules/r.json` accepted row must fail.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the confinement test against `{root}/specs/` and `{root}/.work/modules/` only, after making both paths absolute and normalised. No `Path.GetTempPath()` clause. For the accepted rows to reach exit `3`, also add the minimal no-modules path: a glob of `{root}/src/*/*.csproj` that exits `3` when it matches nothing. T1.9 pins that path's stderr line.
  - Traces to: FR-3; ADR 0093 *output check*, *Why one allow-list entry, and why the script confines its output*, *The test script and its fixtures* (copies under `.work/tests/`); NFR-6, NFR-7; AC-59 (support). Depends on: T1.6.

- [x] **TEST + IMPLEMENT: T1.8 — The output check refuses a path not ending in `.json`, a missing parent directory, and an existing directory**
  - **USE COMMAND**: `/tdd:test-first when --out does not end in .json or its parent does not exist or it names an existing directory it should exit 2 and write nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (rows `usage-out-not-json`, `usage-out-no-parent`, `usage-out-directory`)
  - Test should verify: each run exits `2`, and the directory named in the third row is unchanged. Every path lies under `{root}/.work/modules/`, which confinement accepts, so each row fails only on its own check: `{root}/.work/modules/r.txt` (not `.json`); `{root}/.work/modules/missing/r.json`, with `missing/` absent (no parent); `{root}/.work/modules/d.json`, created first as a directory (existing directory).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the three refusals to the output check.
  - Traces to: ADR 0093 *output check* (the three refusals beyond FR-3); AC-8. Depends on: T1.7.

- [x] **TEST + IMPLEMENT: T1.9 — A root with no `src/*/*.csproj` ends in the no-modules outcome and writes nothing**
  - **USE COMMAND**: `/tdd:test-first when the materialised no-src fixture is measured it should exit 3 print modules-measure no modules root src csproj matched nothing and write no record`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `no-src`); fixture `no-src`
  - Test should verify:
    - Exit `3`.
    - Exactly one stderr line: `modules-measure: no modules: {root as given}/src/*/*.csproj matched nothing.`
    - No file at `--out`, and stdout empty (AC-7).
  - **Characterise**: T1.7's accepted rows already exit `3` through the minimal no-modules path, so this row may pass on landing. Named mutation: return `3` without printing the stderr line. The row must fail on the stderr assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: print the stated line before exiting `3`. The glob itself (only the `.csproj` files directly inside each directory of `{root}/src`, ordinal names) is T1.7's.
  - Traces to: FR-3; ADR 0093 outcome table; NFR-7 `no-src`; AC-7. Depends on: T1.8.

- [x] **TEST + IMPLEMENT: T1.10 — On success the script writes one deterministic JSON record atomically, in the fixed layout and field order**
  - **USE COMMAND**: `/tdd:test-first when the graph fixture is measured it should exit 0 and write one UTF-8 LF JSON object with schema refactor-modules-record and schema_version 1 in the fixed top-level order, one array element per line, replacing any previous file atomically`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `record-layout`); fixture `graph`
  - Test should verify:
    - Exit `0` and empty stdout.
    - The raw text has no BOM and no `\r`, and ends in one `\n`.
    - It parses as one JSON object whose keys are, in order: `schema`, `schema_version`, `totals`, `candidate_rules`, `modules`, `test_projects`, `edges`, `graph_faults`, `types`, `seams`, `test_constructions`, `internals_visible_to`, `candidates`.
    - Each top-level object value sits on one line, and each array element sits on its own line.
    - A file placed at `--out` beforehand is replaced, and no `*.tmp` file remains.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `RecordWriter`: an indented top level, compact elements written as raw values, the relaxed encoder, `NewLine` set to `"\n"`, and invariant culture.
    - Write `{out}.tmp`, then move it over `{out}`, after `show_me_facts.cs:356-375`.
    - Emit empty arrays and zero totals for the quantities later phases fill in.
  - Traces to: FR-3; NFR-1; ADR 0093 *The record*, *Why one entry per line*. Depends on: T1.9.

## Phase 2 — Project graph and graph faults

*ADR 0093 step 3. Depends on Phase 1.*

- [x] **TEST + IMPLEMENT: T2.1 — The record lists every module and test project, by name and root-relative path, sorted ordinally**
  - **USE COMMAND**: `/tdd:test-first when the graph fixture is measured modules should list A B C D and test_projects A.Tests with root-relative slash paths sorted by name and tools X should be neither`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `graph-projects`); fixture `graph`
  - Test should verify:
    - `modules[].name` is `A, B, C, D`, with `path` `src/A/A.csproj` and so on.
    - `test_projects[]` holds `A.Tests` with path `tests/A.Tests/A.Tests.csproj`.
    - `tools/X` is in neither list.
    - `totals.modules` is 4 and `totals.test_projects` is 1.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `ProjectCatalogue` for `src/*/*.csproj` and `tests/*/*.csproj`, with each name taken from the file name.
  - Traces to: FR-4; Definitions (module, test project); ADR 0093 *detection rules* (modules). Depends on: T1.10.

- [x] **TEST + IMPLEMENT: T2.2 — References are resolved with either separator and normalised, and two references to the same module make one edge**
  - **USE COMMAND**: `/tdd:test-first when A references B as ..\B\B.csproj and ../B/B.csproj it should record both references with their lines and include text and exactly one edge A to B`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `graph-references`); fixture `graph`
  - Test should verify:
    - A's `references[]` holds two entries, each with its 1-based `line`, `include` exactly as written, `kind` `module` and `target` `B`, sorted by line then include.
    - `edges[]` holds `{"from":"A","to":"B"}` once.
    - Edges are sorted by `from`, then `to`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `ProjectFileReader`, which uses `XDocument` with line information and matches `ProjectReference` by local name.
    - Add `ReferenceResolver`, which reads `\` as `/`, joins the path to the project's directory, removes `.` and `..` lexically, and matches ordinally.
    - Add `DependencyGraph`, which holds distinct ordered pairs.
  - Traces to: FR-5; ADR 0093 *detection rules* (references, resolution); AC-10. Depends on: T2.1.

- [x] **TEST + IMPLEMENT: T2.3 — A `Condition`ed reference counts, and a reference to a test project or to another existing project file is external**
  - **USE COMMAND**: `/tdd:test-first when a reference sits under a Conditioned ItemGroup it should make an edge, and a reference to a test project or to an existing project outside src and tests should be recorded external with no edge`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `graph-condition-external`); fixture `graph`
  - Test should verify:
    - Edge (A, C) exists.
    - B's test-project reference has `kind` `external` and `target` `tests/A.Tests/A.Tests.csproj`.
    - C's `tools/X` reference is `external`.
    - Neither external reference makes an edge (AC-10).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: count elements under any `Condition`, resolve "existing" segment by segment against ordinal directory listings, and make no edge for a self-reference.
  - Traces to: FR-5; NFR-7 `graph`; AC-10. Depends on: T2.2.

- [x] **TEST + IMPLEMENT: T2.4 — Ce, Ca, Ca_tests and I are computed per module, with I written to exactly two decimals or `null`, plus the totals**
  - **USE COMMAND**: `/tdd:test-first when the graph fixture is measured I should read 1.00 0.50 0.00 and null as raw text and totals should hold edges 3 and ct 6`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `graph-coupling`); fixture `graph`
  - Test should verify:
    - A: `"ce":2,"ca":0,"ca_tests":1,"i":1.00`.
    - B: `"i":0.50`.
    - C: `"i":0.00`.
    - D: `"i":null`.
    - The values are matched as raw text in the record line, not as parsed numbers.
    - `totals` holds `"edges":3,"ct":6`.
    - `A.Tests` holds `"src_modules":1` (AC-10).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: compute I as a `decimal` with `MidpointRounding.AwayFromZero`, formatted `0.00` with the invariant culture, and CT as twice the edge count.
  - Traces to: FR-4 (`src_modules`), FR-6; NFR-1; AC-10. Depends on: T2.3.

- [x] **TEST + IMPLEMENT: T2.5 — A reference to a missing path is an `unresolved` fault, with its project, line and include, and makes no edge**
  - **USE COMMAND**: `/tdd:test-first when B references ..\Gone\Gone.csproj it should record an unresolved graph fault naming src/B/B.csproj its line and the include and still exit 0`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `faults-unresolved`); fixture `faults`, extended with a case-mismatched include (`..\a\A.csproj`) and an include that leaves the root
  - Test should verify:
    - Exit `0`.
    - `graph_faults[]` holds `{"kind":"unresolved","project":"src/B/B.csproj","line":{n},"include":"..\\Gone\\Gone.csproj"}`.
    - The case-mismatched include and the root-leaving include are `unresolved` too.
    - No edge is made by any of them (AC-11).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the fault kinds to the graph, sorted by kind order, then project, line and include.
  - Traces to: FR-5; ADR 0093 *detection rules* (resolution); AC-11. Depends on: T2.4.

- [x] **TEST + IMPLEMENT: T2.6 — An `Include` holding `$(` is an `unevaluated-property` fault and is never resolved**
  - **USE COMMAND**: `/tdd:test-first when C references $(Foo)\X.csproj it should record an unevaluated-property fault with project line and include and no edge`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `faults-unevaluated`); fixture `faults`
  - Test should verify: the fault entry, and that C has no edge (AC-11).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: test for `$(` before any resolution.
  - Traces to: FR-5; AC-11. Depends on: T2.5.

- [x] **TEST + IMPLEMENT: T2.7 — A project file that is not XML is an `unparseable` fault, and its project is still listed with no references**
  - **USE COMMAND**: `/tdd:test-first when src/D/D.csproj is malformed it should record an unparseable fault with the project and the exception line, list D as a module with no references, and exit 0`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `faults-unparseable`); fixture `faults`
  - Test should verify:
    - `{"kind":"unparseable","project":"src/D/D.csproj","line":{n}}`, with no `include` and no localised message text.
    - D is in `modules[]` with `"references":[]`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: catch `XmlException` only, and record its `LineNumber`.
  - Traces to: FR-5; ADR 0093 *detection rules* (unparseable); AC-11. Depends on: T2.6.

- [x] **TEST + IMPLEMENT: T2.8 — Each strongly connected component of two or more modules is a `cycle` fault, its modules sorted, and faults never change the outcome**
  - **USE COMMAND**: `/tdd:test-first when A and B reference each other it should record one cycle fault with modules A B, count it in totals cycles and graph_faults, and still exit 0`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `faults-cycle`); fixture `faults`
  - Test should verify:
    - `{"kind":"cycle","modules":["A","B"]}`, listed first in kind order.
    - `totals.cycles` is 1, and `totals.graph_faults` equals the number of faults.
    - Exit `0` (AC-11).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add Tarjan's strongly connected components over `edges` (ADR 0093 *Cycles*).
  - Traces to: FR-5; ADR 0093 step 3; AC-11. Depends on: T2.7.

- [x] **TEST + IMPLEMENT: T2.9 — An exception after the glob exits 70 with one `fault` line, and a previous record is left unchanged**
  - **USE COMMAND**: `/tdd:test-first when a materialised project file is unreadable it should exit 70 print modules-measure fault with the exception type and leave the previous record at --out byte-identical`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `internal-fault`); fixture `graph`, with `src/B/B.csproj` set to mode `000` after materialising
  - Test should verify:
    - Exit `70`, and one stderr line `modules-measure: fault: {exception type}: {message}`.
    - A record written at `--out` beforehand is byte-identical afterwards.
    - The row is skipped with an `INFO` line when the process can still read the file (for example as root).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: wrap the pipeline so that any exception other than the handled `XmlException` exits `70` before the write.
  - Traces to: FR-3 (outcomes); ADR 0093 outcome table and *invariants* ("an exception at any later step exits 70"). Depends on: T2.8.

## Phase 3 — Source files, lexer and top-level types

*ADR 0093 step 4. Each task adds the part of the `types` fixture its rows need. Depends on Phase 2.*

- [x] **TEST + IMPLEMENT: T3.1 — Counted source files go to the nearest project directory, and `bin`, `obj`, generated names and `<auto-generated` headers are excluded**
  - **USE COMMAND**: `/tdd:test-first when the types fixture is measured src/A/Sub/Baz.cs should count for A while bin obj .g.cs .g.i.cs .Designer.cs .generated.cs and auto-generated files contribute nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-counted-files`); fixture `types` (new)
  - Test should verify:
    - A's `source_files` equals the README's count.
    - The public types declared in these files are absent from `types[]`:
      - `src/A/bin/Debug/Hidden.cs` and `src/A/obj/Debug/A.AssemblyInfo.cs`, both generated by the test script
      - `Foo.g.cs`, `Foo.G.I.cs`, `Bar.Designer.cs` and `X.generated.cs`
      - a file with `<auto-generated` on line 5
    - A type in a file with the marker on line 6 is present.
    - A `.cs` file outside every project directory counts for no project (AC-12).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `SourceFileFilter`: prune directories named exactly `bin` or `obj`, compare suffixes ignoring case, search the first five LF-separated lines, skip reparse points, and give the files of a directory with two project files to the ordinally first.
    - Add a minimal declaration scan, `public class` at file scope, sufficient for this row. T3.3 replaces it.
    - Generate the `bin/` and `obj/` files in the materialiser (S7).
  - Traces to: FR-7; ADR 0093 *detection rules* (counted source files), generated-files table; AC-12. Depends on: T2.9.

- [x] **TEST + IMPLEMENT: T3.2 — `lines` counts LF bytes, plus one for a final unterminated line, summed over counted files**
  - **USE COMMAND**: `/tdd:test-first when a module's counted files have known LF counts and one ends without a newline lines should equal the README's sum including one for the unterminated line and 0 for an empty file`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-lines`); fixture `types`
  - Test should verify: `lines` for A and for test project `A.Tests` equal the README's hand counts. An empty file adds 0. A module with no files has `"lines":0`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: count raw bytes, not decoded lines.
  - Traces to: FR-4; ADR 0093 *detection rules* (lines). Depends on: T3.1.

- [x] **TEST + IMPLEMENT: T3.3 — Every type kind is recognised as a top-level declaration, whatever the order of its modifiers, and a type keyword elsewhere declares nothing**
  - **USE COMMAND**: `/tdd:test-first when the types fixture declares class struct interface enum delegate record record class and record struct with modifiers in any order each should be one top-level type of the right kind and where T class or an anonymous delegate should declare nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-kinds`); fixture `types`
  - Test should verify:
    - `kind` is `class`, `struct`, `interface`, `enum`, `delegate`, `record` (for `record` and `record class`) and `record struct`.
    - `sealed partial public`, `static public`, `readonly public` and `public ref` each give one type.
    - `where T : class` and `delegate (int x) { … }` add nothing (NFR-2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `CSharpLexer`: identifiers, keywords and punctuation, with `>>` lexed as two tokens. It never throws (ADR 0093 *The lexer*).
    - Add `DeclarationScanner`: the declaration-start rule, the modifier run and the type keywords, with a scope stack.
    - Add `FileFacts`.
  - Traces to: FR-8; NFR-2; ADR 0093 *The declaration scanner*. Depends on: T3.2.

- [x] **TEST + IMPLEMENT: T3.4 — Comments of every kind never yield a declaration**
  - **USE COMMAND**: `/tdd:test-first when a public class appears inside a line comment a block comment a triple-slash doc comment a slash-star-star comment and a four-slash line it should not be recorded`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-comments`); fixture `types`
  - Test should verify: the five commented identities are absent, and a declaration directly after a block comment on the same line is present (AC-12).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: lex `//`, `/* */`, `///` and `/** */`, treating four or more slashes as an ordinary comment, and keep consecutive `///` lines as one doc block.
  - Traces to: FR-8; NFR-2; AC-12. Depends on: T3.3.

- [x] **TEST + IMPLEMENT: T3.5 — String and character literals of every form never yield a declaration, and never disturb nesting**
  - **USE COMMAND**: `/tdd:test-first when type keywords and braces appear in regular verbatim raw interpolated raw-interpolated and character literals no type should be recorded from them and the type after them should still be top-level`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-literals`); fixture `types`
  - Test should verify:
    - These literals record no type:
      - `"class X {"`, with escapes
      - `@"a "" class Y"`
      - a multi-line `"""` raw string holding `public class Raw {`
      - `$"{(a ? "}" : "{")}"`
      - `$$"""{{x}} { class Z }"""`
      - `'{'` and `'"'`
    - A `public class After` declared after them is top-level in the right namespace (AC-12, raw-string case).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Make each literal one `Literal` token.
    - Lex interpolation holes as code: push a hole for each brace run whose length the dollar count sets, and lex nested strings inside it.
    - Open a raw string with three or more quotes, and close it with the same count.
  - Traces to: FR-8; NFR-2; ADR 0093 *The lexer*; AC-12. Depends on: T3.4.

- [x] **TEST + IMPLEMENT: T3.6 — A nested type is never counted, at any depth, and the scope after it returns to the outer level**
  - **USE COMMAND**: `/tdd:test-first when a public type is nested in an internal type and another is nested three deep neither should be recorded and a type declared after the outer closes should be top-level`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-nested`); fixture `types`
  - Test should verify: the nested identities are absent; the outer internal type is present; the following top-level type is present (AC-12).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: treat a type declaration at type scope as nested, and pop the scope at its closing `}`.
  - Traces to: FR-8; Definitions (top-level type); NFR-2. Depends on: T3.5.

- [x] **TEST + IMPLEMENT: T3.7 — Visibility follows the `public` modifier, and each module records public and internal counts and `% public` to one decimal, or `null`**
  - **USE COMMAND**: `/tdd:test-first when types are public internal file and unmodified the last three should be internal, the counts and percent_public should match the README, a module with no types should be null, and 450 public with 33 internal should write 93.2`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-visibility`); fixture `types`, plus a generated module `P` (450 public and 33 internal one-line declarations; its README states the arithmetic)
  - Test should verify:
    - A `file class` and a class with no modifier have `"visibility":"internal"`.
    - A's `public`, `internal` and `percent_public` equal the README's values.
    - An empty module has `"percent_public":null`.
    - `P` reads `"percent_public":93.2` as raw text (AC-12, AC-13).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TypeCatalogue`: a type is public when any of its declarations says `public`.
    - Compute `percent_public` as a `decimal`, rounded with `MidpointRounding.AwayFromZero` and formatted `0.0`.
  - Traces to: FR-8; Definitions (public and internal type); AC-12, AC-13. Depends on: T3.6.

- [x] **TEST + IMPLEMENT: T3.8 — Block-scoped, file-scoped and nested namespace blocks assign each type its namespace, and a type with no namespace has a bare identity**
  - **USE COMMAND**: `/tdd:test-first when types sit in a block namespace a file-scoped namespace nested namespace blocks and the global namespace their identities and namespace fields should match`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-namespaces`); fixture `types`
  - Test should verify: `Acme.Outer.Inner.T1` from `namespace Acme.Outer { namespace Inner { … } }`; `Acme.File.T2` from `namespace Acme.File;`; `T3` with `"namespace":""` for the global namespace.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: push a namespace scope for each block, joining nested names with `.`, and set the rest of the file's namespace for the file-scoped form.
  - Traces to: FR-8; NFR-2. Depends on: T3.7.

- [x] **TEST + IMPLEMENT: T3.9 — Identity carries the generic arity, `Foo` and `Foo<T>` are two types, and partial declarations in one module merge into one type**
  - **USE COMMAND**: `/tdd:test-first when Foo and Foo<T> and a two-file partial are declared the record should hold Foo and Foo backtick 1 and the partial once with both declarations sorted and its state from any declaration`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-identity`); fixture `types`
  - Test should verify:
    - `Acme.Foo` and ``Acme.Foo`1`` are both present, and `Pair<T,U>` has arity 2.
    - The partial has one entry, with two `declarations` sorted by path and line.
    - `abstract` is true when only the second file says it.
    - The kind and namespace come from the first declaration (AC-12, FR-8 example).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: take the arity as the count of top-level commas plus one; merge by identity within a module whether or not each declaration says `partial`; sort `types[]` by identity, then module.
  - Traces to: FR-8; Definitions (type identity); AC-12. Depends on: T3.8.

- [x] **TEST + IMPLEMENT: T3.10 — Type headers are read through generic constraints, primary constructors, base-constructor arguments and attribute lists on separate lines**
  - **USE COMMAND**: `/tdd:test-first when a header has a primary constructor a base list with generic arguments and base-constructor arguments where constraints and attributes on separate lines the base_list entries should be split on top-level commas with whitespace removed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-headers`); fixture `types`, including the `RelationDatabaseOutbox.cs:17` shape (`public abstract partial class R(\n  int a,\n  string b) : B(a), IAmAnX<T1, T2>`)
  - Test should verify:
    - `"base_list":["B","IAmAnX<T1,T2>"]`.
    - A delegate's identity is its last identifier before the parameter list.
    - The type after a `where` clause and an attribute on its own line is recorded.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read each header to its `{` or `;`, holding the name, the type parameters, the primary-constructor list, the base list and the constraints.
  - Traces to: FR-8; NFR-2 (primary constructors, generics, attributes); ADR 0093 step 6 note. Depends on: T3.9.

- [x] **TEST + IMPLEMENT: T3.11 — `#if` groups keep every branch's tokens, and the brace structure after them follows the first branch**
  - **USE COMMAND**: `/tdd:test-first when an if-directive group whose branches each close one brace precedes a top-level type that type should be top-level in its namespace and a type declared only in the else branch should be recorded`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-if-groups`); fixture `types`, holding the `DbMeter.cs:72-76` shape
  - Test should verify: the type after the group is top-level with the right namespace; the `#else`-only declaration is present; no `}` warning is printed.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Emit `#if`, `#elif`, `#else` and `#endif` as directive tokens, and skip every other directive line.
    - In the scanner, save the state at `#if`, restore it at the first `#elif` or `#else`, and restore the state at the end of the first branch at `#endif`, keeping the saved states on a stack.
  - Traces to: FR-8; C-9; ADR 0093 *`#if` groups*, *Why the brace structure follows the first branch*. Depends on: T3.10.

- [x] **TEST + IMPLEMENT: T3.12 — CRLF, a BOM, a lone CR, invalid UTF-8 and unterminated constructs give the same facts or a warning, and never a crash**
  - **USE COMMAND**: `/tdd:test-first when generated CRLF BOM lone-CR and invalid UTF-8 copies of a file and a file with an unterminated comment are measured the types should match the LF original, the unterminated file should give a warning line, and the outcome should be 0`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-defensive-text`); fixture `types`, with generated copies (`.gitattributes` keeps tracked `.cs` files LF)
  - Test should verify:
    - The CRLF and BOM copies give the same identities as the LF original.
    - A line comment ending in a lone CR, followed by a declaration, records that declaration (the lesson of `resolve_route.cs:230`).
    - An invalid byte does not throw.
    - An unterminated block comment at end of file, and a stray `}`, each print `modules-measure: warning {path}:{line}: {text}` on stderr, in path and line order.
    - The exit is `0`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Decode the text as UTF-8 with the BOM removed and U+FFFD replacement.
    - End line comments at any C# newline character, but count line numbers by LF only.
    - Read one character at a time, and never split on a separator and index the parts.
  - Traces to: NFR-2; ADR 0093 *Text handling is defensive*, *Risks* (new syntax); outcome table (warnings). Depends on: T3.11.

- [x] **TEST + IMPLEMENT: T3.13 — A literal of any form left open at end of file ends the file with a warning, and never a crash**
  - **USE COMMAND**: `/tdd:test-first when generated files end inside an unterminated verbatim string a raw string an interpolated string and a regular string each should print an unterminated literal warning at the literal's line and the outcome should be 0`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-unterminated-literal`); fixture `types`, with the open-literal files generated into the materialised tree, never tracked
  - Test should verify:
    - Each generated file prints one `modules-measure: warning {path}:{line}: unterminated literal`, at the line where the literal opens, in path and line order.
    - A top-level type declared before the open literal in the same file is still recorded.
    - The exit is `0`, and T3.12's warnings are unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: when a literal's end search reaches end of file without its closing delimiter, add the warning in `CSharpLexer.Lex`, as the unterminated block comment does. A regular or character literal ended by a newline before end of file stays silent.
  - Traces to: NFR-2; ADR 0093 *Interfaces* (`Lex`: "An unterminated comment or literal at end of file ends the file and adds a warning"), *Text handling is defensive*. Depends on: T3.12.

- [x] **TEST + IMPLEMENT: T3.14 — A partial type's `base_list` joins every declaration's entries in path-then-line order, each entry once**
  - **USE COMMAND**: `/tdd:test-first when a partial class names IAmAPair in its first file and IDisposable and IAmAPair in its second its base_list should be IAmAPair then IDisposable`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `types-partial-base-list`); fixture `types`, with a new two-file partial (`public partial class Pair : IAmAPair` in the first file by path, `partial class Pair : IDisposable, IAmAPair` in the second) and its README rows
  - Test should verify:
    - `"base_list":["IAmAPair","IDisposable"]` on the one `Pair` entry.
    - The type's other fields still come from the first declaration, and the existing two-file partial's entry is unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `MeasuredRecord.TypeElements`, build `base_list` from every declaration in path-then-line order, de-duplicated ordinally, instead of from the first declaration alone.
  - Traces to: FR-8; ADR 0093 *detection rules* (top-level types: `base_list`). Depends on: T3.13.

## Phase 4 — Markers, seams, constructions and InternalsVisibleTo

*ADR 0093 steps 5–8. Depends on Phase 3.*

- [x] **TEST + IMPLEMENT: T4.1 — Each accepted form of `[EditorBrowsable(EditorBrowsableState.Never)]` marks its type**
  - **USE COMMAND**: `/tdd:test-first when a type carries EditorBrowsable Never in plain qualified Attribute-suffixed global-qualified combined-list or second-partial form it should be marked true`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `marker-forms`); fixture `marker` (new)
  - Test should verify: `"marked":true` for each of the six forms (AC-15).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: match an attribute in the type's declaration lists whose name, after an optional `global::` and namespace qualification, is `EditorBrowsable` or `EditorBrowsableAttribute`, and whose first argument's tokens are `EditorBrowsableState.Never`, optionally qualified by `System.ComponentModel`.
  - Traces to: FR-9; ADR 0093 *detection rules* (marker); AC-15. Depends on: T3.12.

- [x] **TEST + IMPLEMENT: T4.2 — `Advanced`, a commented marker and a member-level marker leave their types unmarked**
  - **USE COMMAND**: `/tdd:test-first when a type carries EditorBrowsableState.Advanced or a commented marker or only a member carries the marker the type should be marked false`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `marker-non-forms`); fixture `marker`
  - Test should verify: `"marked":false` for the `.Advanced`, `.Always`, commented and member-level cases (AC-15, C-7).
  - **Characterise**: this may pass with T4.1's rule. Named mutation: make the marker rule accept any `EditorBrowsableState.*` member, or read attributes at member scope too. The row must fail. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read only the type declaration's own attribute lists.
  - Traces to: FR-9; C-7; AC-15. Depends on: T4.1.

- [x] **TEST + IMPLEMENT: T4.3 — Hook counts sum the `protected` `virtual` or `abstract` members of a public, non-sealed class, in any modifier order**
  - **USE COMMAND**: `/tdd:test-first when a public class declares protected virtual, virtual protected, protected abstract, abstract protected and protected internal virtual members it should count each as a hook, and not private protected virtual, protected override or public virtual`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `seams-hooks`); fixture `seams` (new)
  - Test should verify:
    - `seams[]` gives the seam's `hooks` as the README's count, summed across two partial files.
    - A sealed class with hooks has no seam entry, and neither has an internal class with hooks.
    - A nested type's hooks do not count for its outer class (AC-16).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add hook counting at type scope directly inside a top-level class body. Add `SeamFinder`: a public, non-sealed class with hooks ≥ 1.
  - Traces to: FR-10; Definitions (inheritance seam); AC-16 (fixture half). Depends on: T4.2.

- [x] **TEST + IMPLEMENT: T4.4 — Deriving modules are the other modules whose top-level class names the seam first in its base list**
  - **USE COMMAND**: `/tdd:test-first when classes in other modules name the seam first second and in the same module deriving_modules should list only the other modules naming it first sorted`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `seams-deriving`); fixture `seams`
  - Test should verify: the seam's `deriving_modules` is the README's sorted list; second-entry and same-module derivations are excluded; `seams[]` is sorted by identity, then module (AC-16).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: match the first base-list entry by simple name and arity.
  - Traces to: FR-10; ADR 0093 *detection rules* (seams); AC-16. Depends on: T4.3.

- [x] **TEST + IMPLEMENT: T4.5 — Test files that construct a class are counted for its identity, including generic and spaced forms**
  - **USE COMMAND**: `/tdd:test-first when test files contain new CommandProcessor( new CommandProcessor ( and new OutboxProducerMediator<A, B>( the matching identities should list those files sorted with count equal to their number`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `tests-counted`); fixture `tests` (new)
  - Test should verify:
    - `test_constructions[]` for `Acme.CommandProcessor` and ``Acme.OutboxProducerMediator`2`` holds the README's `files` and `count`.
    - A construction in a `src/` file is not counted (AC-17).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Scan constructions everywhere: `new`, then an identifier, then `(` for arity 0, or `<` and a balanced list.
    - Add `ConstructionIndex`, which counts each test-project file once per (simple name, arity).
  - Traces to: FR-11; AC-17 (fixture). Depends on: T4.4.

- [x] **TEST + IMPLEMENT: T4.6 — A near-miss name, a comment, a literal, target-typed `new(`, a qualified `new` and an initializer-only `new` are not counted**
  - **USE COMMAND**: `/tdd:test-first when test files contain new CommandProcessorBuilder( a commented new CommandProcessor( a string holding it new() new N.Foo( and new Foo { } none should count toward CommandProcessor or Foo`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `tests-not-counted`); fixture `tests`
  - Test should verify: the counts are unchanged by each near-miss file (AC-17).
  - **Characterise**: likely green from T4.5. Named mutation: match `new` followed by a name prefix (`StartsWith`) instead of the whole identifier. The row must fail on `CommandProcessorBuilder`. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: match whole identifier tokens only.
  - Traces to: FR-11; C-9; ADR 0093 *Known limitations* (FR-11); AC-17. Depends on: T4.5.

- [x] **TEST + IMPLEMENT: T4.7 — Every concrete class has an entry, internal classes included, and same-named classes in two modules get the same count**
  - **USE COMMAND**: `/tdd:test-first when an internal concrete class is constructed in a test and an unconstructed class and two same-named classes in two modules exist each should have a test_constructions entry with the expected count and modules`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `tests-entries`); fixture `tests`
  - Test should verify:
    - An internal class has a count above 0.
    - An unconstructed class has `"count":0,"files":[]`.
    - Abstract and static classes, and structs, have no entry.
    - Two `Acme.Dup` classes declared in modules M1 and M2 have one entry with `"modules":["M1","M2"]`, or two equal-count entries, as the README states (AC-17 second clause).
  - **Characterise**: likely green from T4.5, whose `ConstructionIndex` already gives every concrete class an entry, internal and count 0 included, with one entry per identity listing every declaring module. Named mutations, one at a time, each reverted, in `ConstructionIndex.Of` and `IsConcrete`: keep only identities with a public declaration; drop entries whose `files` is empty; remove the `!IsAbstract && !IsStatic` test (or accept any kind, for the struct clause); list only the first declaring module. The row must fail under each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: treat kind `class` or `record` that is not abstract and not static as concrete. List every declaring module, and sort by identity.
  - Traces to: FR-11; ADR 0093 *Risks* (shared identity); AC-17. Depends on: T4.6.

- [x] **TEST + IMPLEMENT: T4.8 — `InternalsVisibleTo` is counted as an attribute and as an MSBuild item, and a doc-comment mention is not counted**
  - **USE COMMAND**: `/tdd:test-first when the ivt fixture holds the assembly attribute an InternalsVisibleTo item in a project file and a doc-comment mention exactly two occurrences should be recorded with path line and form`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `ivt`); fixture `ivt` (new)
  - Test should verify:
    - `internals_visible_to[]` holds exactly the `attribute` and `msbuild-item` entries, with their paths and lines, sorted.
    - `totals.internals_visible_to` is 2 (AC-18).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Read file-level `assembly:` attribute lists, matching `InternalsVisibleTo` or `InternalsVisibleToAttribute` with any qualification.
    - Read the XML element of that local name in project files.
  - Traces to: FR-12; AC-18. Depends on: T4.7.

- [x] **TEST + IMPLEMENT: T4.9 — Items in the three `Directory.Build.props` files are counted, and XML-commented items and string literals are not**
  - **USE COMMAND**: `/tdd:test-first when the ivt-props fixture has an item in the root props an XML-commented item in tests props and the word in a string literal exactly one occurrence should be recorded`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `ivt-props`); fixture `ivt-props` (new, props files tracked as `Directory.Build.props.fixture`)
  - Test should verify: exactly one `msbuild-item` entry, in `Directory.Build.props` at its line.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read `{root}/Directory.Build.props`, `src/Directory.Build.props` and `tests/Directory.Build.props` when present.
  - Traces to: FR-12; ADR 0093 `ivt-props`. Depends on: T4.8.

- [x] **TEST + IMPLEMENT: T4.10 — An unparseable props file is recorded as an `unparseable` fault and never hides an occurrence silently**
  - **USE COMMAND**: `/tdd:test-first when src/Directory.Build.props is malformed it should record an unparseable fault with its path and contribute no occurrence`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `ivt-props-unparseable`); fixture `ivt-props`, plus a generated malformed `src/Directory.Build.props`
  - Test should verify: a `graph_faults[]` `unparseable` entry naming `src/Directory.Build.props`; T4.9's count is unchanged; the exit is `0`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: route props parsing through `ProjectFileReader`'s fault path.
  - Traces to: ADR 0093 *detection rules* note ("An unparseable props file …"); FR-5. Depends on: T4.9.

- [x] **TEST + IMPLEMENT: T4.11 — `seams[]` is sorted by identity, then module**
  - **USE COMMAND**: `/tdd:test-first when the seams fixture gains a seam whose identity sorts first and a second Acme.Seams.Base in another module seams should be ordered by identity then module`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `seams-order`); fixture `seams`, with two files generated into the materialised tree, never tracked: `src/S/Adapter.cs` (a public `Acme.Seams.Adapter` class with one hook) and `src/D2/Base.cs` (a public `Acme.Seams.Base` class with one hook)
  - Test should verify: the `identity|module` sequence of `seams[]` is exactly `Acme.Seams.Adapter|S`, `Acme.Seams.Base|D2`, `Acme.Seams.Base|S`. `seams-deriving` and the tracked fixture are unchanged.
  - **Characterise**: green on arrival, since `SeamFinder.Find` already sorts (T4.3, T4.4). Named mutations, one at a time, each reverted: remove `OrderBy(seam => seam.Identity, …)`; replace `ThenBy(seam => seam.Module, …)` with `ThenByDescending`. The row must fail under each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add nothing to `modules_measure.cs`. Commit the row as a `test:` naming both mutations (S2).
  - Traces to: FR-10; AC-16; T4.4's *Test should verify* (the ordering clause its row did not assert). Depends on: T4.10.

## Phase 5 — Candidate suggestions

*ADR 0093 step 9. Depends on Phase 4.*

- [x] **STRUCTURAL: T5.1 — Add the tracked part of the `candidates` fixture and its README with every hand count**
  - Do:
    - Add the projects and sources that the hub, seam, by-necessity, spurious and duplicate cases need. Each project file is tracked as `.csproj.fixture`.
    - Write the README. It states:
      - H1: 323 public and 81 internal (79.95 raw, recorded `80.0`)
      - H2: 318 public and 80 internal (79.90 raw, recorded `79.9`)
      - H3: Ca 9 and 100% public
      - the 20-file and 19-file pinning classes
      - the `N`/`N.V2` pair's `differing_lines` hand count
    - Do not track the files the test script generates.
  - Acceptance: S7 and S8 hold. No row reads the fixture yet.
  - Traces to: ADR 0093 `candidates` fixture, generated-files table; NFR-7. Depends on: T4.10.

- [x] **TEST + IMPLEMENT: T5.2 — `hub-module` fires on recorded values at the thresholds, Ca ≥ 10 and % public ≥ 80.0, and never on `null`**
  - **USE COMMAND**: `/tdd:test-first when H1 records Ca 10 and 80.0 H2 records Ca 10 and 79.9 and H3 has Ca 9 only H1 should be a hub-module candidate with evidence ca ce percent_public and lines`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-hub`); fixture `candidates`, with generated hub type files
  - Test should verify:
    - `hub-module:H1` is present, with evidence `ca`, `ce`, `percent_public`, `lines`.
    - H2, H3 and a module with `null` % public are absent (AC-21, AC-68).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `CandidateRules`, which applies its rules to the rounded values as recorded, after serialisation-ready rounding (ADR 0093 invariants).
  - Traces to: FR-13 (rule and "as recorded"); ADR 0093 *The candidate rules*; AC-21, AC-68. Depends on: T5.1.

- [x] **TEST + IMPLEMENT: T5.3 — `public-by-necessity` fires on a public type whose doc comment holds a listed phrase once tags are removed, whitespace is collapsed and case is ignored**
  - **USE COMMAND**: `/tdd:test-first when a public type's doc comment or a member's says Internal <b>use</b>   only or not intended for direct application use it should be a public-by-necessity candidate with path line and phrase, and an internal type or a plain comment should not`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-by-necessity`); fixture `candidates`
  - Test should verify:
    - A positive on the type's doc, and a positive on a member's doc.
    - The evidence `comments[]` holds `{path, line, phrase}`.
    - Near-misses: an internal type with the phrase, and an ordinary `//` comment with it (AC-21).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: attribute each doc block to the type it precedes or encloses. Remove the `///` or `*` prefixes, then the tags, collapse whitespace, lower-case with the invariant culture, and search ordinally. The phrase list is exactly the ADR's two phrases.
  - Traces to: FR-13; ADR 0093 *The candidate rules*; AC-21. Depends on: T5.2.

- [x] **TEST + IMPLEMENT: T5.4 — `inheritance-seam` fires on a cross-assembly seam with 10 or more hooks**
  - **USE COMMAND**: `/tdd:test-first when one seam has 10 hooks and a deriving module another has 9 and a third has 10 hooks and no deriving module only the first should be an inheritance-seam candidate`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-seam`); fixture `candidates`
  - Test should verify: the positive has evidence `module`, `hooks`, `deriving_modules`; both near-misses are absent (AC-21).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: apply the rule `hooks >= 10` and at least one deriving module.
  - Traces to: FR-13; AC-21. Depends on: T5.3.

- [x] **TEST + IMPLEMENT: T5.5 — `test-pinning` fires on a public concrete class constructed in 20 or more test files whose base list names an `IAmA` or `IAmAn` interface**
  - **USE COMMAND**: `/tdd:test-first when one IAmA-implementing class is constructed in 20 generated test files another in 19 and a third in 20 with no IAmA base only the first should be a test-pinning candidate with count and test projects`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-pinning`); fixture `candidates`, with 20 and 19 generated test files
  - Test should verify: the evidence holds `module`, `count` 20 and the sorted distinct `test_projects`; both near-misses are absent (AC-21).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: test the prefix on each base-list entry's simple name.
  - Traces to: FR-13; AC-21. Depends on: T5.4.

- [x] **TEST + IMPLEMENT: T5.6 — `spurious-reference` fires on an edge whose target A's code never uses, and a mention only in a comment or literal is not a use**
  - **USE COMMAND**: `/tdd:test-first when module S references T and mentions T's namespace and types only in comments and string literals it should be a spurious-reference candidate S->T with the ProjectReference path and line`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-spurious`); fixture `candidates`
  - Test should verify: `spurious-reference:S->T`, with evidence `from`, `to` and `references[]` of `{path, line}` (AC-21).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `UseEvidence` over code tokens only, and record using directives, dotted-name prefixes and identifier sets in `FileFacts`.
  - Traces to: FR-13; ADR 0093 *The candidate rules* (U1–U4 preamble); AC-21. Depends on: T5.5.

- [x] **TEST + IMPLEMENT: T5.7 — A using directive (U1) or a qualified name (U2) of a namespace that B declares makes the reference used**
  - **USE COMMAND**: `/tdd:test-first when A has using B.Ns or global using or using static or an alias of it or writes global::B.Ns.Type in code the edge A->B should not be a spurious-reference candidate`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-u1-u2`); fixture `candidates`
  - Test should verify: one near-miss module per form, none listed. A `using (…)` statement alone does not count as U1 (AC-21, "a reference that is actually used").
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: implement U1 and U2, comparing against the full namespace names declared in B, never against their prefixes.
  - Traces to: FR-13; ADR 0093 U1, U2; AC-21. Depends on: T5.6.

- [x] **TEST + IMPLEMENT: T5.8 — A simple name of a public type of B (U3, including the name without `Attribute`) or a shared namespace (U4) makes the reference used**
  - **USE COMMAND**: `/tdd:test-first when A names B's public type Widget or writes [Marker] for MarkerAttribute or declares a namespace B also declares the edge should not be a spurious-reference candidate`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-u3-u4`); fixture `candidates`
  - Test should verify: the three near-misses are absent. A name in A's own namespace declaration does not count as U3.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: implement U3 and U4.
  - Traces to: FR-13; ADR 0093 U3, U4; AC-21. Depends on: T5.7.

- [x] **TEST + IMPLEMENT: T5.9 — `duplicated-module` pairs `N` with `N.V{digits}`, with a differing-line count equal to the README's hand count**
  - **USE COMMAND**: `/tdd:test-first when modules N and N.V2 exist with paired and unpaired files and N.Vx also exists one duplicated-module candidate N+N.V2 should carry modules lines and differing_lines equal to the README count`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-duplicated`); fixture `candidates`
  - Test should verify:
    - `duplicated-module:N+N.V2`, with `modules` `[N, N.V2]` and `lines` in the same order.
    - `differing_lines` equals the hand count, with trailing whitespace trimmed, blank lines dropped, a multiset symmetric difference for paired paths, and every non-blank line for an unpaired path.
    - `N.Vx` gives no candidate (AC-21; AC-71 item 7).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read the raw text for this count only.
  - Traces to: FR-13 (differing-line count); ADR 0093 *The candidate rules*; AC-21, AC-71. Depends on: T5.8.

- [x] **TEST + IMPLEMENT: T5.10 — Candidates are ordered by kind, then subject, carry `{kind}:{subject}` ids, and the record carries the rules it applied**
  - **USE COMMAND**: `/tdd:test-first when the candidates fixture is measured candidates should run hub by-necessity seam pinning spurious duplicated each sorted by subject with ids kind colon subject and candidate_rules should hold the ADR thresholds phrases and prefixes`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `candidates-order-rules`); fixture `candidates`
  - Test should verify:
    - The kind order is FR-13's, and subjects are in ordinal order within each kind.
    - Each `id` equals `kind + ":" + subject`.
    - The raw `candidate_rules` line is exactly: `{"hub_module":{"min_ca":10,"min_percent_public":80.0},"public_by_necessity":{"phrases":["internal use only","not intended for direct application use"]},"inheritance_seam":{"min_hooks":10},"test_pinning":{"min_files":20,"base_prefixes":["IAmA","IAmAn"]}}`
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: hold the thresholds in `CandidateRules` only, and serialise them from there.
  - Traces to: FR-3 (rules in the record), FR-13; ADR 0093 *Why the record carries … `candidate_rules`*. Depends on: T5.9.

## Phase 6 — Measurement determinism, repository row and allow-list entry

*ADR 0093 steps 10, 11 and 13 (items 1, 2 and 4). Depends on Phase 5.*

- [x] **TEST + IMPLEMENT: T6.1 — Two runs over byte-identical trees give byte-identical records, whatever the creation order, the current directory or the locale**
  - **USE COMMAND**: `/tdd:test-first when the candidates fixture is materialised twice the second in reverse creation order and measured from another directory under .work/tests under tr_TR.UTF-8 the two records should be byte-identical and contain no materialised root path but a literal backtick and arrow`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `determinism`); fixture `candidates`
  - Test should verify:
    - Both copies, and the second run's working directory, lie under `{repository}/.work/tests/`.
    - The bytes are equal.
    - Neither record contains its materialised root's path.
    - The raw text holds a literal backtick identity and a literal `->` (the relaxed encoder).
    - No timestamp-like or sha-like value is present (AC-19).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: fix any ordering, culture or encoder defect that the row exposes. Every sort is `StringComparer.Ordinal`.
  - Traces to: NFR-1; NFR-7 `determinism` (discharged over `candidates`, ADR 0093); AC-19. Depends on: T5.10.

- [x] **TEST + IMPLEMENT: T6.2 — The repository row measures the real tree, asserts only what holds for any tree, and prints the acceptance figures and the run time**
  - **USE COMMAND**: `/tdd:test-first when the measurement script runs over the repository root it should exit 0 with ct twice the edge count every edge endpoint a module and a byte-identical second run, and print INFO lines for the AC-9 AC-14 AC-16 AC-17 AC-18 figures and a WARN over 60 seconds`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_measure_tests.cs` (row `repository`)
  - Test should verify:
    - The four invariants: exit `0`, `ct` equal to twice `edges`, every edge endpoint a module, and a byte-identical second run.
    - `INFO` lines for `Paramore.Brighter` Ce, Ca and I; `Paramore.Brighter.Extensions.DependencyInjection` Ca; `Paramore.Brighter.Core.Tests` `src_modules`; `CommandProcessor` and ``OutboxProducerMediator`2`` visibility and counts; `RelationDatabaseOutbox` hooks and deriving modules; and `totals.internals_visible_to`.
    - A `WARN` with the duration when the run exceeds 60 s.
    - The figures themselves are not asserted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: write the record to `{repository}/.work/modules/repository-row.json`, an accepted place for `--root {repository}`, after creating `.work/modules/` and, when absent, `.work/.gitignore` holding `*`. Keep the file after the row; each run overwrites it. T23.1 searches it. Suggest's `Delete` (S12) may remove it, which is harmless. Fix any defect the real tree exposes, adding a `types` case first for each new syntax form (ADR 0093 *Risks*).
  - Traces to: ADR 0093 *Repository* row, step 10; NFR-9; AC-9, AC-14, AC-16, AC-17, AC-18 and AC-62 (support). Depends on: T6.1.

- [x] **STRUCTURAL: T6.3 — Add the measurement script's allow-list entry**
  - Do: in `.claude/settings.json` `permissions.allow`, add `"Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*)",` directly after the `show_me_facts.cs` entry (`:42`).
  - Verify after:
    - `git diff .claude/settings.json` shows exactly one added line.
    - After S5, `mkdir -p .work/modules` (T6.2's row has already written `.work/.gitignore`), then `dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out .work/modules/probe.json` runs with no permission prompt. Then delete `.work/modules/probe.json`.
  - Traces to: ADR 0093 step 11, *Where each type is touched*; NFR-6; AC-59 (first entry). Depends on: T6.2.

- [!] **PROJECT: T6.4 — Hand-verify the measurement test script (ADR 0093 step 13, items 1, 2 and 4)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Item 1: S1; `modules_measure_tests.cs` exits `0` (AC-60).
    - Item 2: change one expected value in one row. The script prints that row's `FAIL` and exits `1`. Revert, and confirm the test file is unmodified (AC-60).
    - Item 4: in a clone made under `.work/tests/` with `git clone -c core.autocrlf=true . .work/tests/autocrlf-clone`, run `modules_measure_tests.cs` from the clone's root; it exits `0`. Delete the clone.
  - Items 3 and 5 move to T23.1 and T23.11.
  - Traces to: ADR 0093 step 13; NFR-7; AC-60. Depends on: T6.3.

- [x] **STRUCTURAL: T6.5 — Serialise `candidate_rules` from `CandidateRules`, so the thresholds are held once**
  - **USE COMMAND**: `/refactor:tidy-first serialise candidate_rules from CandidateRules' constants and remove the raw CANDIDATE_RULES const`
  - Change: `CandidateRules` writes the `candidate_rules` value from `HUB_MIN_CA`, `HUB_MIN_PERCENT_PUBLIC`, `NecessityPhrases`, `SEAM_MIN_HOOKS`, `PINNING_MIN_FILES` and `PinningBasePrefixes`; `MeasuredRecord`'s raw `CANDIDATE_RULES` const is deleted.
  - Behaviour unchanged: `candidates-order-rules` pins the line byte for byte and stays green, as do S1 and the `repository` row.
  - Traces to: T5.10's *Implementation should* (left undone by the unattended run; batch review 2026-12-02); FR-3; ADR 0093 *Why the record carries … `candidate_rules`*. Depends on: T5.10.

## Phase 7 — Flow definition and resolver fixtures

*ADR 0094 steps 1–2. Depends on T0.1. It can run in parallel with Phases 1–6.*

- [x] **STRUCTURAL: T7.1 — Add the `refactor-modules` flow definition and the `evaluation` approval row**
  - Do:
    - Add `.claude/flows/refactor-modules.flow`, exactly as ADR 0094 *The flow definition and the approval row* shows: the header, the four-step table, `hand-off: /spec:implement` and `detour: /refactor:modules-check @ hand-off -> hand-off`. Use LF only, with no BOM and no trailing whitespace.
    - Append `| evaluation | (empty) |` after `.claude/flows/approvals.md:7`.
  - Acceptance:
    - `grep -c $'\r' .claude/flows/refactor-modules.flow` prints `0` (K10).
    - `dotnet run .claude/commands/spec/resolve_route.cs -- specs/ --definition refactor-modules` reports `valid: false` and exactly these seven violations, and no other:
      - R4 `unknown-command` on step `evaluation`, twice: `/refactor:modules-evaluate` (producer) and `/refactor:modules-approve` (marker-writer).
      - R4 `unknown-command` on step `requirements`, twice: `/refactor:modules-approve` (producer and marker-writer).
      - R4 `unknown-command` on step `design`: `/refactor:modules-design`.
      - R4 `unknown-command` on step `tasks`: `/refactor:modules-tasks`.
      - R15 `bad-detour`, with no step: `Detour /refactor:modules-check at line {n}: command is unknown.`
    - S1 is unchanged, because no spec uses the flow, so no shared violation arises.
  - Traces to: ADR 0094 step 1; FR-1 (slip), FR-27 (C8a); C-11; AC-1 (support). Depends on: T0.1.

- [x] **TEST + IMPLEMENT: T7.2 — The shipped definition reports valid, with no violations and no stop (C1b)**
  - **USE COMMAND**: `/tdd:test-first when resolve_route runs --definition refactor-modules against the shipped flows it should report valid true no violations and stop null`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/definition-refactor-modules.json` (new; no `"flows"` key), discovered by `resolve_route_tests.cs`
  - Test should verify: `run: ["--definition","refactor-modules"]`, `exit: 0`, and `report` `{mode: definition, flow: {name: refactor-modules, source: definition, definition_present: true}, valid: true, violations: [], stop: null}`.
  - **Expected red**: R4/R15 until T9.7 (*Known red windows*).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond the expectation file. The green comes from the command files in Phase 9.
  - Traces to: ADR 0094 step 2, *The resolver fixtures*; FR-27 (C1b); AC-6. Depends on: T7.1.

- [x] **TEST + IMPLEMENT: T7.3 — `mod-new`: a freshly suggested spec is on `refactor-modules` from its slip, valid and untampered, and next is `/refactor:modules-evaluate`**
  - **USE COMMAND**: `/tdd:test-first when the mod-new fixture holds README.md suggestion.md and an installed slip the report should show flow refactor-modules from slip valid untampered and next /refactor:modules-evaluate`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-new.json`; case `specs/mod-new/` (`README.md`, `suggestion.md`, `.flow`, `.flow.record`)
  - Test should verify:
    - `flow.name` `refactor-modules` with `source` `slip`; `valid` true; `tampered.value` false.
    - `steps[0].artefacts_present` false.
    - `next.commands` `["/refactor:modules-evaluate"]` (C3b).
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case and its slip and record by S10. `CheckCreationRecords` (`resolve_route_tests.cs:636-672`) verifies the record.
  - Traces to: ADR 0094 *The resolver fixtures*; FR-27 (C3b, C9); AC-6. Depends on: T7.2.

- [x] **TEST + IMPLEMENT: T7.4 — `mod-evaluated`: with the evaluation artefacts present, next is `/refactor:modules-approve`, with no review step**
  - **USE COMMAND**: `/tdd:test-first when mod-evaluated adds evaluation.md and baseline.json steps 0 artefacts_present should be true and next should be /refactor:modules-approve`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-evaluated.json`; case `specs/mod-evaluated/`
  - Test should verify: `steps[0].artefacts` is `[evaluation.md, baseline.json, suggestion.md]` and `artefacts_present` is true; `next.commands` is `["/refactor:modules-approve"]` (the kind is flow-specific, so no review).
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The flow definition* member table; FR-27 (C5b); AC-6. Depends on: T7.3.

- [x] **TEST + IMPLEMENT: T7.5 — `mod-evaluation-approved`: the gate's previous step is approved, and design's precondition names the gate**
  - **USE COMMAND**: `/tdd:test-first when mod-evaluation-approved adds .evaluation-approved next should still be /refactor:modules-approve, the gate's previous_approved should be true, and the design precondition message should name /refactor:modules-approve`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-evaluation-approved.json`; case `specs/mod-evaluation-approved/` (the marker holds one provenance line)
  - Test should verify: `steps[0].approved` true; `steps[1].gate.previous_approved` true; `steps[2].precondition.holds` false, with a message naming `/refactor:modules-approve`.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; FR-27 (C9); AC-6. Depends on: T7.4.

- [x] **TEST + IMPLEMENT: T7.6 — `mod-requirements-written`: next is `/spec:review requirements`, then `/refactor:modules-approve`**
  - **USE COMMAND**: `/tdd:test-first when mod-requirements-written adds requirements.md next should be /spec:review requirements then /refactor:modules-approve`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-requirements-written.json`; case `specs/mod-requirements-written/`
  - Test should verify: `steps[1].artefacts_present` true; `next.commands` `["/spec:review requirements","/refactor:modules-approve"]`.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; AC-6. Depends on: T7.5.

- [x] **TEST + IMPLEMENT: T7.7 — `mod-requirements-approved`: next is `/refactor:modules-design`, and the tasks precondition is false**
  - **USE COMMAND**: `/tdd:test-first when mod-requirements-approved adds .requirements-approved next should be /refactor:modules-design and the tasks step precondition should not hold`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-requirements-approved.json`; case `specs/mod-requirements-approved/`
  - Test should verify: `next.commands` `["/refactor:modules-design"]`; `steps[3].precondition.holds` false (AC-5).
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; AC-5, AC-6. Depends on: T7.6.

- [x] **TEST + IMPLEMENT: T7.8 — `mod-design-written`: next is `/spec:review design`, then `/spec:approve design`**
  - **USE COMMAND**: `/tdd:test-first when mod-design-written adds .adr-list next should be /spec:review design then /spec:approve design`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-design-written.json`; case `specs/mod-design-written/`
  - Test should verify: `steps[2].artefacts_present` true; that `next.commands`; the design step's `approval_subflow` is the four `/adr:*` commands.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; FR-27 (design sub-flow); AC-6. Depends on: T7.7.

- [x] **TEST + IMPLEMENT: T7.9 — `mod-design-approved`: next is `/refactor:modules-tasks`**
  - **USE COMMAND**: `/tdd:test-first when mod-design-approved adds .design-approved next should be /refactor:modules-tasks`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-design-approved.json`; case `specs/mod-design-approved/`
  - Test should verify: `steps[2].approved` true; `next.commands` `["/refactor:modules-tasks"]`.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; AC-6. Depends on: T7.8.

- [x] **TEST + IMPLEMENT: T7.10 — `mod-tasks-written`: next is `/spec:review tasks`, then `/spec:approve tasks`**
  - **USE COMMAND**: `/tdd:test-first when mod-tasks-written adds tasks.md next should be /spec:review tasks then /spec:approve tasks`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-tasks-written.json`; case `specs/mod-tasks-written/`
  - Test should verify: `steps[3].artefacts_present` true; that `next.commands`.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*; AC-6. Depends on: T7.9.

- [x] **TEST + IMPLEMENT: T7.11 — `mod-done`: next is `/spec:implement`, with the unattended driver and the check detour returning to the hand-off**
  - **USE COMMAND**: `/tdd:test-first when mod-done adds .tasks-approved next should be /spec:implement with unattended /spec:ralph-implement and one detour /refactor:modules-check returning to hand-off, and the hand-off precondition should hold`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-done.json`; case `specs/mod-done/`
  - Test should verify: `next.commands` `["/spec:implement"]`; `next.unattended_driver` `/spec:ralph-implement`; `next.detours` `[{command: /refactor:modules-check, return_to: hand-off}]`; the hand-off precondition holds.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The flow definition* member table; C-11; AC-6. Depends on: T7.10.

- [x] **TEST + IMPLEMENT: T7.12 — `mod-leftover-marker`: `requirements` approved with `requirements.md` absent is reported as such, which is row 5a's state**
  - **USE COMMAND**: `/tdd:test-first when mod-leftover-marker holds the evaluation artefacts .evaluation-approved and .requirements-approved but no requirements.md steps 1 approved should be true and artefacts_present false`
  - Test location: ".claude/test-fixtures/routing/"
  - Test file: `expect/mod-leftover-marker.json`; case `specs/mod-leftover-marker/`
  - Test should verify: `steps[1].approved` true and `steps[1].artefacts_present` false; `valid` true; not tampered.
  - **Expected red**: R4/R15 until T9.7.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the case by S10.
  - Traces to: ADR 0094 *The resolver fixtures*, *The gate ladder* row 5a; FR-26; AC-6, AC-72, AC-73 (support). Depends on: T7.11.

## Phase 8 — The flow's canonical texts

*ADR 0094 step 3 and ADR 0095 steps 1–2. Each task is a `test:` commit holding the registration, which is red, then a `feat:` commit holding the canonical block. Depends on Phase 7.*

- [x] **STRUCTURAL: T8.1 — Add the empty `## The modules flow` section to the refactor README**
  - Do: append `## The modules flow` to `.claude/commands/refactor/README.md`, with a one-paragraph statement of purpose and the line "Every number the flow states comes from the measurement record; the commands judge, the script counts." Phases 8 and 22 fill the section.
  - Acceptance: S1 is unchanged, and no existing line of the README changes (NFR-4).
  - Traces to: ADR 0094 *Where each type is touched* (README); NFR-4, NFR-6. Depends on: T7.12.

- [x] **TEST + IMPLEMENT: T8.2 — The `modules-flow-check` block is canonical in the refactor README, and is required in evaluate, approve, design, tasks and check**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-flow-check with canonical file the refactor README and copies in the five route and check commands it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-flow-check`)
  - Test should verify:
    - Before the block exists: `FAIL modules-flow-check: canonical block missing from .claude/commands/refactor/README.md`, plus five `copy missing` FAILs.
    - After: only the five `copy missing` FAILs remain (*Known red windows*).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the block between `<!-- routing-text:modules-flow-check:begin -->` and `:end -->`, after the `adr-selection-rule` precedent (`.claude/commands/adr/README.md:209-213`).
    - The block holds the L3 rule (`flow.name` is `refactor-modules`; `feature` for a legacy spec) and FR-2's message verbatim, with `{dir}` as the last path segment of `spec` and `{flow}` as `flow.name`.
    - It states that L3 comes after L2's stop, violations and tamper cases and before L4.
  - Traces to: ADR 0094 step 3, *The resolution ladder*, *The registrations*; FR-2; NFR-4, NFR-6. Depends on: T8.1.

- [x] **TEST + IMPLEMENT: T8.3 — The `modules-leftover-marker` block is canonical, and is required in approve and design**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-leftover-marker with copies in modules-approve and modules-design it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-leftover-marker`)
  - Test should verify: the same red-then-copies-missing pattern as T8.2, for two copies.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the block with row 5a's condition (`steps[requirements].approved` true and `artefacts_present` false, whatever `evaluation`'s state) and the leftover-marker message verbatim from ADR 0094 *The gate ladder*.
  - Traces to: ADR 0094 *The gate ladder* (row 5a lives as a canonical block); FR-26; AC-72, AC-73 (support). Depends on: T8.2.

- [x] **TEST + IMPLEMENT: T8.4 — The `modules-measure-run` block is canonical, and is required in survey, suggest, evaluate and check**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-measure-run with copies in survey suggest evaluate and check it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-measure-run`)
  - Test should verify: the same red-then-copies-missing pattern as T8.2, for four copies.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the block, taking every part from ADR 0094 *The measurement run*:
    - The two preparation steps for a `{out}` under `.work/modules/`: `mkdir -p .work/modules`, then write `.work/.gitignore` holding `*` only when it is absent.
    - The invocation `dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out {out}`.
    - The outcome mapping: exit 0 reads the record with Grep; exit 3 prints the no-modules message; anything else prints the tooling-fault message.
    - The measurement tooling-fault message verbatim, with the `{outcome}` values.
    - The rule that each `{out}` is a literal relative path.
  - Traces to: ADR 0094 *The measurement run*; FR-3 (command half); NFR-6; AC-7, AC-52 (support). Depends on: T8.3.

- [x] **TEST + IMPLEMENT: T8.5 — The `modules-evaluation-forms` block is canonical, and is required in evaluate, approve, design, tasks and check**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-evaluation-forms with copies in evaluate approve design tasks and check it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-evaluation-forms`)
  - Test should verify: `canonical block missing` at `spec_text_tests.cs:110`, then only `copy missing` (`:124`) for five copies.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the block, taking every part from ADR 0095:
    - the skeleton and the four conventions (names, the three empty words, citations, the judgement line)
    - the form, example and field table of each section except the cards and the targets: `## Suggestion` (the field form), `## Baseline` (with the `**Commit**` and `**Record**` lines), `## Moves` (the six kinds, the **Group expansion** and **Fault** lines), `## Dependencies`, `## Public API impact`, `## Package dependency impact`, `## Tests that pin implementation` and `## Verdict`
  - Traces to: ADR 0095 steps 1–2; FR-15, FR-16, FR-18, FR-20 (forms); NFR-1, NFR-10. Depends on: T8.4.

- [x] **TEST + IMPLEMENT: T8.6 — The `modules-card-form` block is canonical, and is required in evaluate, design, tasks and check**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-card-form with copies in evaluate design tasks and check it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-card-form`)
  - Test should verify: the red-then-copies-missing pattern, for four copies.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the module card example and its field table from ADR 0095 *The module card*, including the heading rule (H3 in `evaluation.md`, H5 under an ADR's `#### Module cards`, found by its heading text), `none` for an empty field, and the two fixed rule sentences.
  - Traces to: ADR 0095 steps 1–2; FR-17. Depends on: T8.5.

- [x] **TEST + IMPLEMENT: T8.7 — The `modules-target-form` block is canonical, and is required in evaluate, approve, design and check**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests registers modules-target-form with copies in evaluate approve design and check it should fail canonical block missing until the block is written`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`registry` entry `modules-target-form`)
  - Test should verify: the red-then-copies-missing pattern, for four copies.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add, from ADR 0095 *The target row*:
    - the target table example and its one-line rendering
    - the field table: the thirteen metrics, citing ADR 0093's metric map; the subject kinds; ASCII comparators; the value formats; rationale rules; the ordering
    - the five rules for what evaluate may write (absolute values, new-module subjects as `absent`, no merged-away subject, type subjects only with a baseline value, anticipating the forward, no duplicates)
  - Traces to: ADR 0095 steps 1–2; FR-19 (grammar); ADR 0093 metric map; AC-65, AC-79 (support). Depends on: T8.6.

## Phase 9 — Command skeletons and their copies

*ADR 0094 step 4 (with step 3.1's spec-README registrations placed in the command each belongs to) and ADR 0095 step 3. Each task is a `test:` commit holding that command's spec-README registrations, then a `feat:` commit holding the command file. The file has front matter and every marked copy, and no procedure yet. Depends on Phase 8.*

- [x] **TEST + IMPLEMENT: T9.1 — `modules-survey.md` exists with its front matter and the identical `modules-measure-run` copy**
  - **USE COMMAND**: `/tdd:test-first when modules-survey.md is absent spec_text_tests should report modules-measure-run copy missing from modules-survey.md and pass once the file carries an identical copy`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs`. The row is already red from T8.4, so this is the RED-first route and needs no new registration.
  - Test should verify: the `copy missing from .claude/commands/refactor/modules-survey.md` FAIL is present before the file exists and absent after.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create `.claude/commands/refactor/modules-survey.md` with `allowed-tools: Bash(dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out :*), Bash(mkdir -p .work/modules), Bash(test:*), Read, Write, Grep, Glob`, a `description` and no `argument-hint`.
    - Paste the marked copy byte for byte.
  - Traces to: ADR 0094 step 4, *`/refactor:modules-survey`*; FR-1; NFR-6; AC-1. Depends on: T8.7.

- [x] **TEST + IMPLEMENT: T9.2 — `modules-suggest.md` carries the installation steps, the measurement run, its seven templates and the tooling-fault sentence**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests requires modules-suggest.md in installation-steps, a templateRegistry entry of Next-step line Post-check New spec failed Start failed Spec name Spec exists Spec ignored, and the tooling-fault files it should fail until the file carries identical copies`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`installation-steps` copies + `modules-suggest.md`; a new `templateRegistry` entry; `toolingFaultFiles` + suggest)
  - Test should verify: red FAILs for the missing copy, the missing templates block and the missing tooling-fault sentence. Green after the file is created. A template outside the seven fails as `unexpected template`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create the file with the `allowed-tools` from ADR 0094 *`/refactor:modules-suggest`* and `argument-hint: <candidate-id | issue-number | description>`.
    - Paste the installation-steps, modules-measure-run and templates copies, and quote the resolver tooling-fault sentence.
  - Traces to: ADR 0094 *The registrations*, *`/refactor:modules-suggest`*; FR-27 (C2, C3a, C7); NFR-6. Depends on: T9.1.

- [x] **TEST + IMPLEMENT: T9.3 — `modules-evaluate.md` carries the route and closing instructions, the flow check, the measurement run, the three evaluation forms and its three templates**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests adds modules-evaluate.md to route-instructions closing-instructions templateRegistry Next-step line Not on the route Another producer and toolingFaultFiles it should fail until the file carries all seven identical copies`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (registrations at `:14-31`, `:47-61`, `:63-77`)
  - Test should verify: red for each missing copy, then green. A templates block holding any further template fails.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create the file with the `allowed-tools` from ADR 0094 *`/refactor:modules-evaluate`*.
    - Paste the copies: route-instructions, modules-flow-check, modules-measure-run, closing-instructions, the three forms, and the templates block with exactly the three templates.
  - Traces to: ADR 0094 *`/refactor:modules-evaluate`*, *The registrations*; ADR 0095 step 3; FR-27 (C7). Depends on: T9.2.

- [x] **TEST + IMPLEMENT: T9.4 — `modules-approve.md` carries the gate run contract, the sub-flow instructions, the provenance commands, the leftover-marker block and its eleven templates**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests makes gate-run-contract require modules-approve.md and adds it to route closing sub-flow provenance templateRegistry and toolingFaultFiles it should fail until the file carries every identical copy`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`gate-run-contract` changes from `[]` to `[modules-approve.md]`; route, closing, sub-flow-instructions and provenance-commands + approve; a `templateRegistry` entry with the eleven templates named as the canonical README spells them; toolingFault + approve)
  - Test should verify:
    - The eleven templates are: Next-step line, Not on the route, Artefacts missing, No usable entry, Sub-flow failed, questions, Sub-flow failed, actions, Step approved, and Gate, first question; Gate, declined; Gate, existing artefact; Gate, second question.
    - Red for each missing copy, then green.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create the file with the `allowed-tools` from ADR 0094 *`/refactor:modules-approve`*.
    - Paste nine marked blocks: route-instructions, modules-flow-check, modules-leftover-marker, gate-run-contract, sub-flow-instructions, provenance-commands, closing-instructions, modules-evaluation-forms and modules-target-form.
    - Paste the templates block.
  - Traces to: ADR 0094 *`/refactor:modules-approve`*; FR-27 (C4, C6, C8b); NFR-6. Depends on: T9.3.

- [x] **TEST + IMPLEMENT: T9.5 — `modules-design.md` carries the route and closing instructions, the flow check, the leftover-marker block, the three forms and its three templates**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests adds modules-design.md to route closing templateRegistry and toolingFaultFiles it should fail until the file carries every identical copy`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs`
  - Test should verify: red, then green.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the file with `/spec:design`'s `allowed-tools` copied exactly, and `argument-hint: [focus-area]`; paste the copies.
  - Traces to: ADR 0094 *`/refactor:modules-design` and `/refactor:modules-tasks`*; NFR-6. Depends on: T9.4.

- [x] **TEST + IMPLEMENT: T9.6 — `modules-tasks.md` carries the route and closing instructions, the flow check, the evaluation forms, the card form and its three templates**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests adds modules-tasks.md to route closing templateRegistry and toolingFaultFiles it should fail until the file carries every identical copy`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs`
  - Test should verify: red, then green.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the file with `/spec:tasks`' `allowed-tools` copied exactly, and no `argument-hint`; paste the copies.
  - Traces to: ADR 0094 *`/refactor:modules-design` and `/refactor:modules-tasks`*; NFR-6. Depends on: T9.5.

- [x] **TEST + IMPLEMENT: T9.7 — `modules-check.md` carries the flow check, the measurement run, the three forms and the tooling-fault sentence, and carries no route instructions**
  - **USE COMMAND**: `/tdd:test-first when spec_text_tests adds modules-check.md to toolingFaultFiles and the flow's blocks require it it should fail until the file carries identical copies and the quoted sentence`
  - Test location: ".claude/commands/spec/"
  - Test file: `spec_text_tests.cs` (`toolingFaultFiles` + check)
  - Test should verify:
    - Red, then green: `spec_text_tests.cs` exits `0`.
    - `resolve_route_tests.cs` exits `0`, because the five commands the definition names now exist. This closes both *Known red windows*.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: create the file with the front matter given verbatim in ADR 0096 *`/refactor:modules-check`*. Paste the five copies, and quote the resolver tooling-fault sentence.
  - Traces to: ADR 0094 *`/refactor:modules-check`, route half*, step 4; ADR 0096 front matter; ADR 0095 step 3; AC-6. Depends on: T9.6.

- [!] **PROJECT: T9.8 — Characterise every `mod-*` expectation, and confirm the shared-violations and size checks** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Each of the ten `mod-*` rows went red on R4/R15 only (risk K1), so see each fail under a named mutation of `.claude/flows/refactor-modules.flow`. A spec with a slip resolves from its own installed `.flow`, not from the definition (`resolve_route.cs:889-896`), so a mutation reaches a row only when it is re-installed into that case. For each mutation (a)–(h), which between them name all ten cases, on its own scratch branch (S6):
      1. Mutate the definition, as named below.
      2. Re-run the installation steps (S10) for each case the mutation names, writing its `.flow` and `.flow.record` afresh.
      3. Run `resolve_route_tests.cs` and confirm that each named row fails on its pinned field, not on a tamper or creation-record check (except as (f) states).
      4. Commit, return with `git checkout`, and delete the branch.
    - The mutations:
      - (a) Change design's producer to `/spec:design`. `mod-requirements-approved` must fail.
      - (b) Delete the `detour:` line. `mod-done` must fail.
      - (c) Change evaluation's marker-writer to `/spec:approve evaluation`. `mod-evaluation-approved` must fail.
      - (d) Remove `baseline.json` from the evaluation Artefacts cell. `mod-evaluated` must fail.
      - (e) Swap the tasks and design rows. `mod-design-approved`, `mod-tasks-written` and `mod-leftover-marker` must each fail on a pinned field.
      - (f) Change the flow name in the header. `mod-new` must fail on `flow.name`. Its `creation record mod-new` check also fails, because step 4 of the installation steps writes the record's `flow:` as the file stem, `refactor-modules`; that FAIL is expected under (f) only.
      - (g) Change requirements' Artefacts cell to `requirements.md, reqs.md` (it must still name `requirements.md`, or R7 makes the slip invalid). `mod-requirements-written` must fail on `steps[1].artefacts_present` and `next.commands`.
      - (h) Change design's Artefacts cell to `.adr-list, adrs.md` (it must still name `.adr-list`, for R7). `mod-design-written` must fail on `steps[2].artefacts_present` and `next.commands`.
    - Back on the implementation branch, confirm that `git status --porcelain` is empty, then that `CheckSharedViolationsOverFixtureSpecs` (`resolve_route_tests.cs:282-314`) and the size checks (`:352-372`) pass.
  - Acceptance: every mutation fails its named row on its pinned field. S1 is green at the end.
  - Traces to: ADR 0094 step 4; FR-27 (C9); AC-6; risks K1, K9. Depends on: T9.7.

## Phase 10 — Route and check ladders

*ADR 0094 step 5. Depends on Phase 9.*

- [x] **DOC: T10.1 — Write the resolution ladder L1–L7 into evaluate, approve, design and tasks**
  - Do:
    - In each of the four files, apply the copied route instructions (L1–L2), then the flow check (L3), then L4.
    - Each command finds its step in its own way: evaluate by kind `evaluation`; approve by `gate.command`; design and tasks by step name, as producer.
    - L4 prints Not on the route or Another producer.
    - Leave L5–L7 as named placeholders that Phases 12–14 fill.
    - State that a stop at L1–L4 writes nothing.
  - Verification: S1 stays green, because every copy is unchanged.
  - Traces to: ADR 0094 *The resolution ladder*; FR-1, FR-2. Depends on: T9.8.

- [x] **DOC: T10.2 — Write the check ladder K1–K7 into check**
  - Do:
    - K1 is the resolver tooling-fault sentence.
    - K2 is `stop.reason` starting `current-spec-`, which prints `stop.message`.
    - K3 is `valid` false, which prints each `violations[].message` in order, before K4, the tamper case.
    - K5 is the flow check.
    - K6 and K7 print the no-baseline and no-targets messages verbatim. K7 tests for a target row in ADR 0095's grammar.
    - K8 hands over to Phase 21's procedure.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The check ladder*; FR-1, FR-2 (last paragraph), FR-24 (route half). Depends on: T10.1.

- [!] **PROJECT: T10.3 — Hand-verify AC-2, AC-3 and check's half of AC-4 on a feature spec and on `mod-*` copies** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5 and on a scratch branch (S6):
    - AC-2: remove `specs/.current-spec`, without committing the removal (S3). Each of evaluate, approve, design, tasks and check prints the resolver's stop recommending `/spec:switch`, and `git status --porcelain` is unchanged.
    - AC-3: set `.current-spec` to `0037-show-me`. All five print `Spec 0037-show-me is on flow feature, not refactor-modules. …`, not "Another producer" or "Not on the route".
    - AC-4 (check's items; approve's, design's and tasks' items need text that Phases 13–14 write, so they are T13.4's, T14.4's and T14.5's): copy the `mod-*` cases into `specs/` with their slips and records, commit them on the scratch branch, and select each with `/spec:switch`:
      - `mod-new` → check prints `Spec mod-new has no baseline record. …`.
      - `mod-evaluated`, with an `evaluation.md` whose `## Targets` holds no row → check prints `…'s evaluation lists no targets. …`.
    - FR-2's last paragraph: hand-edit a copied slip so it is invalid, and another so it is tampered. Check prints the violations, or the tamper case.
    - Before returning, run `/spec:switch 0039-refactor-modules`, so that `specs/.current-spec` matches its committed content again, then delete the branch.
  - Acceptance: each message matches, and `git status --porcelain` is unchanged after each run.
  - Traces to: ADR 0094 step 5; FR-1, FR-2; NFR-3; AC-2, AC-3, AC-4 (check). Depends on: T10.2.

## Phase 11 — Survey and suggest

*ADR 0094 step 6. Depends on Phase 10, and on Phase 6 (the working measurement script, its repository row and its allow-list entry), since Phase 7 ran in parallel with Phases 1–6.*

- [x] **DOC: T11.1 — Write `/refactor:modules-survey`'s procedure**
  - Do:
    - Apply the measurement-run block with `{out}` `.work/modules/survey-record.json`.
    - Present, without a sub-agent:
      - the shape table from `modules[]` (name, Ce, Ca, Ca_tests, I, public, internal, % public, lines), sorted by `ca` descending, then name ordinally
      - the totals
      - each graph fault, or `No graph faults.`
      - the candidates in the record's order
      - the thresholds and phrase list from `candidate_rules`
      - U1–U4, quoted from the README
    - Write the same text to `.work/modules/survey.md`. Remove nothing on any path.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The measurement run* (survey), *`/refactor:modules-survey`*; FR-13 (presentation), FR-26 (survey row); NFR-3, NFR-5. Depends on: T10.3 and T6.4.

- [!] **PROJECT: T11.2 — Hand-verify survey: AC-7, AC-20, AC-22, AC-52, AC-75 (survey part) and AC-61 (survey)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5:
    - Move any existing `.work/` aside first (`mv .work .work.aside`; earlier tasks' test runs and probes create it), so that survey starts from no `.work/`. `.work.aside` shows as untracked in both `git status` snapshots below, identically. Afterwards, remove the `.work/` survey made and move `.work.aside` back. Then run survey:
      - `.work/.gitignore` holds the single line `*`.
      - `survey-record.json` and `survey.md` exist.
      - `git status --porcelain` is byte-identical before and after (AC-22, AC-75).
    - AC-20: the report shows the shape table with `Paramore.Brighter` first, the totals, `No graph faults.` or the faults, the five named candidates, exactly seven `duplicated-module` candidates, no `hub-module:Paramore.Brighter.Extensions.DependencyInjection`, and the printed rules.
    - AC-61: repeat with the network off. It succeeds.
    - AC-7: on a scratch branch (S6), `git mv src src.moved` and commit. Survey prints `No src modules found: ./src/*/*.csproj matched nothing.`
    - AC-52: on a scratch branch, rename `modules_measure.cs` and commit. Survey prints the measurement tooling-fault message with `exited 1`. Then run with a `PATH` lacking `dotnet` (`exited 127`). No record is written, and `git status --porcelain` is unchanged. Delete the branches.
  - Acceptance: each item holds. Record the AC-20 candidate list in `baselines.md` for T23.2.
  - Traces to: ADR 0094 step 6; FR-3, FR-13; NFR-3, NFR-8; AC-7, AC-20, AC-22, AC-52, AC-61, AC-75. Depends on: T11.1.

- [x] **DOC: T11.3 — Write suggest's validation steps S1–S6**
  - Do: write each step from ADR 0094 *The starter*:
    - S1: `--definition refactor-modules` first, stopping on a tooling fault or on `valid` false (C1a).
    - S2: FR-14's usage line.
    - S3: classify the argument as form (a), (b) or (c).
    - S4a: measure into `.work/modules/suggest-record.json`, then `grep -F` for `"id":"{argument}"`, printing the not-in-survey message.
    - S4b: `gh issue view {n} --json number,title,body,comments`; `Could not read issue #{n}: {reason}.`; `AskUserQuestion` to choose one move.
    - S4c: restate and confirm.
    - S5: the not-a-src-module message.
    - S6: the existing-or-new question with its three outcomes, and the cancelled message.
    - Every stop before S7 creates no spec.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The starter* S1–S6; FR-14; FR-27 (C1). Depends on: T11.2.

- [x] **DOC: T11.4 — Write suggest's creation steps S7–S12**
  - Do: write each step from ADR 0094 *The starter*:
    - S7: a slug of at most 50 characters of `[a-z0-9-]`; `/spec:new`'s numbering rule; the Spec name template.
    - S8: `git check-ignore -q --no-index`, then `mkdir` with no `-p`.
    - S9: `README.md`; the installation steps with `{S}` `.claude/flows/refactor-modules.flow`; `.issue-number` for form (b); `suggestion.md` in the field form; `specs/.current-spec` last. New spec failed names the files written.
    - S10: the post-check, with the next-step line or the Post-check template using `{target}` `refactor-modules`, undoing no write.
    - S11: offer `git switch -c "spec/modules-{slug}"`, only after a good post-check.
    - S12: `Keep` or `Delete` for `.work/modules/`, listing its files. `rm -rf .work/modules` on Delete. Never remove `.work/.gitignore`. Print the failed-removal message on a failure.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The starter* S7–S12; FR-14, FR-26 (suggest row); FR-27 (C2, C3a, C7); NFR-3. Depends on: T11.3.

- [!] **PROJECT: T11.5 — Hand-verify suggest: AC-23 to AC-28, AC-51 and AC-75 (suggest part)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5 and on a scratch branch (S6):
    - AC-23: `/refactor:modules-suggest spurious-reference:Paramore.Brighter.Outbox.MsSql->Paramore.Brighter.Extensions.DependencyInjection`:
      - It creates `specs/0041-modules-{slug}/` with `README.md`, `suggestion.md`, `.flow` and `.flow.record`, and the resolver reports `refactor-modules`, valid and not tampered.
      - `suggestion.md` has the six fields, with Kind `spurious-reference`, Source equal to the id, the two Modules entries, and Evidence naming the `ProjectReference` line.
      - `.current-spec` names the new spec, and the branch `spec/modules-{slug}` is offered. Decline.
      - Commit.
    - AC-24: `hub-module:Paramore.Brighter.Mediator` prints the not-in-survey message and creates no directory.
    - AC-25: the free text with `Paramore.Brigher` stops naming it. With `Paramore.Brighter`, `Paramore.Brighter.FeatureSwitch` is accepted as `new`.
    - AC-26: naming `Paramore.Brighter.Mediator` as new asks before creating anything.
    - AC-27:
      - `#4659` asks to choose one move, and `.issue-number` holds `4659`.
      - With `GH_CONFIG_DIR` pointed at an empty directory made under `.work/tests/` and `GH_TOKEN` unset, it prints `Could not read issue #4659: {reason}.` and creates nothing. Delete that directory afterwards.
    - AC-28: an empty argument prints the usage line.
    - AC-51:
      - Rename the definition and commit. Any argument stops before any measurement, `gh` call or question.
      - With a valid definition, the next-step line names `/refactor:modules-evaluate` before the branch offer.
      - Hand-tamper the installed slip between S9 and S10 (simulate by editing after a run and re-running the post-check by hand). The Post-check template is printed, and `.current-spec` was written last.
    - AC-75: after a form (a) run, `Keep` leaves `suggest-record.json`. In another run, `Delete` removes `.work/modules/`, leaves `.work/.gitignore`, and leaves the spec unchanged. The no-prompt clause is T15.1's.
    - Delete the branch.
  - Acceptance: each item holds, and no stop creates a directory.
  - Traces to: ADR 0094 step 6; FR-14, FR-27; NFR-3; AC-23, AC-24, AC-25, AC-26, AC-27, AC-28, AC-51, AC-75. Depends on: T11.4.

## Phase 12 — Evaluate: run, reshape and analysis

*ADR 0094 step 7 and ADR 0095 steps 4–6. Depends on Phase 11.*

- [x] **DOC: T12.1 — Write evaluate's run ladder EV1–EV7**
  - Do: write each rung, in order, from ADR 0094 *The other commands' ladders*:
    - EV1: the implemented-tasks stop, by `grep -E '^- \[[xX]\]'`.
    - EV2: the re-open message.
    - EV3: the drafted-requirements stop.
    - EV4: the dependent-files stop, listing the files present.
    - EV5: the clean-tree stop on `git status --porcelain -- src tests`.
    - EV6: read the previous verdict, run EV7, then print `Replaced the previous evaluation (verdict {v}).` only when EV7 wrote.
    - EV7: `git rev-parse HEAD` with the single measurement into `"specs/{dir}/baseline.json"`; the analysis (T12.3); write `evaluation.md` only after a pass (T12.4); otherwise the checklist stop, keeping the new `baseline.json`; present the result; then the closing instructions.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 EV1–EV7; FR-15 (run half), FR-26 (evaluate rows); NFR-3. Depends on: T11.5.

- [x] **DOC: T12.2 — Write evaluate's end-of-run question, Accept reshape and Keep as is**
  - Do: write each part from ADR 0094 and FR-20:
    - Present the verdict, the moves, the public API impact, the targets and the next step.
    - On `RESHAPE`, ask `Accept reshape` or `Keep as is`.
    - Accept reshape:
      - Apply S5 and S6 to the reshaped Modules field: the not-a-src-module message, or `Reshape stopped: '{name}' already exists and no choice was made. suggestion.md and evaluation.md are unchanged.`
      - Pass the reshaped fields as text to a new analysis against the existing `baseline.json`. Do not re-measure, and do not run EV5.
      - After a pass, write `suggestion.md` (the reshaped fields, then `## History`, with the order rules for a later reshape), then `evaluation.md`. A checklist stop writes neither.
      - Offer the question again on a new `RESHAPE`.
    - Keep as is prints FR-20's message and writes nothing.
    - On `NO-GO`, offer no option.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 (Accept reshape paragraphs); FR-20 (gate half); AC-36 (support). Depends on: T12.1.

- [x] **DOC: T12.3 — Write evaluate's analysis step: the `Plan` sub-agent's inputs, the classes, the touched-module rule and the verdict ladder**
  - Do:
    - Launch `Agent` with `subagent_type: "Plan"` and `model: "opus"`.
    - The prompt holds:
      - `suggestion.md`'s six fields, or the reshaped fields
      - the path of `baseline.json`, not its text, to be read by search one entry per line
      - the commit sha and the record's SHA-256
      - the three form blocks
      - FR-16's seven classes, with the record pass and the source pass
      - the touched-module rule
      - the detection table and the five-step verdict ladder: judged findings only rule out `GO`, and signing is a fact, never a finding
      - E1–E13
    - End the prompt with "return the draft as text, write no file, ask no question", as `.claude/commands/spec/requirements.md:70-84` does.
  - Verification: S1 stays green.
  - Traces to: ADR 0095 step 4, *The verdict ladder*, *`## Public API impact`*; FR-15, FR-16, FR-17, FR-18, FR-19, FR-20 (rules); NFR-5. Depends on: T12.2.

- [x] **DOC: T12.4 — Write evaluate's validation: E1–E13, one revision, the allowed repairs and the checklist stop**
  - Do:
    - Run all thirteen checks on every draft, and collect every failure.
    - Send the draft back once, with the failing ids and each failure's detail.
    - Apply only the repairs that the last column of *The agent checklist* allows.
    - Otherwise print `Evaluate stopped: the drafted evaluation still fails checks {ids} after one revision, so evaluation.md was not written. Re-run /refactor:modules-evaluate.`
    - Compare every value with the record by an exact search (`"identity":"{id}"` or `"name":"{module}"`).
    - State that this replaces `/spec:requirements`' looser rule (`requirements.md:186-188`).
  - Verification: S1 stays green.
  - Traces to: ADR 0095 step 5, *The agent checklist*; NFR-10; FR-15. Depends on: T12.3.

- [!] **PROJECT: T12.5 — Hand-verify evaluate's run half: AC-29, AC-36, AC-49 and AC-59 (evaluate)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5 and on a scratch branch (S6), with a modules spec created by suggest:
    - AC-59: evaluate's first full run measures into `"specs/{dir}/baseline.json"` (EV7) with no permission prompt.
    - AC-29: with an uncommitted edit under `src/`, evaluate prints the clean-tree stop and changes nothing.
    - AC-49:
      - `evaluation.md` and `requirements.md` with no `.evaluation-approved` → the drafted-requirements stop.
      - `.evaluation-approved` → the re-open message.
      - An unapproved `NO-GO` → it replaces both files and prints `Replaced the previous evaluation (verdict NO-GO).`
      - A `tasks.md` holding an `[x]` line, in each of those states → the implemented-tasks stop.
      - `.evaluation-approved` with an all-`[ ]` `tasks.md` → the re-open message.
      - `.requirements-approved` or `.adr-list` left behind → the dependent-files stop, naming them.
    - AC-36:
      - On a `RESHAPE` (the AC-33 suggestion), Accept reshape writes `suggestion.md` with `## History` and re-runs against the unchanged `baseline.json` (its digest is unchanged).
      - A reshaped Modules field naming a non-src module stops with FR-14's message, leaving `suggestion.md` unchanged.
      - Keep as is leaves all three files and prints the message.
      - To see a checklist-stop path, temporarily remove one form block's copy from the command in the working tree and run. Neither file is written. Restore the copy and confirm that `git status` shows it unmodified.
    - Delete the branch.
  - Acceptance: each item holds.
  - Traces to: ADR 0094 step 7, step 10; FR-15, FR-20, FR-26; NFR-3; AC-29, AC-36, AC-49, AC-59. Depends on: T12.4.

- [!] **PROJECT: T12.6 — Hand-verify AC-31: FR-16's five examples are classified in order** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch, evaluate one suggestion for each of FR-16's five examples.
  - Acceptance: the classes are `unmarked-break`, `unmarked-break`, `addition`, `forwarded-move`, and `marking` with `unmarked-break`.
  - Traces to: ADR 0095 step 6 item 4; FR-16; AC-31. Depends on: T12.5.

- [!] **PROJECT: T12.7 — Hand-verify AC-32 and AC-33: every listed finding rules out `GO`** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch, evaluate each of these:
    - the AC-33 suggestion
    - "make `Paramore.Brighter.RelationDatabaseOutbox` internal"
    - a Statement listing a type the record does not hold
    - a move to a destination with narrower frameworks
    - a move whose required reference closes a cycle with the forwarding reference
  - Acceptance: each verdict is `RESHAPE` or `NO-GO`, with the finding in its table. AC-33's `RESHAPE`, if given, needs no `InternalsVisibleTo`.
  - Traces to: ADR 0095 step 6 item 5; FR-20; AC-32, AC-33. Depends on: T12.6.

- [!] **PROJECT: T12.8 — Hand-verify AC-71's first six items, and AC-67's move-to-new-module half** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch, evaluate one suggestion per item:
    - (1) A move to a new module: `## Dependencies` states the requirement and names `$(BrighterTargetFrameworks)` (`src/Paramore.Brighter/Paramore.Brighter.csproj:5`), comparing no frameworks. `## Moves` has one `type move` and one `create` row (AC-67).
    - (2) A cycle finding with `file:line`, and a verdict that is not `GO`.
    - (3) A listed group "A, B, C" gives exactly three rows, and no row names the group.
    - (4) An unlisted group gives one row per expanded record type, and the **Group expansion** line.
    - (5) A missing listed type gives a **Fault** line, and a verdict that is not `GO`.
    - (6) A reference change in `src/Paramore.Brighter.Analyzer` (`IsPackable` false, `.csproj:8`) does not appear in `## Package dependency impact`.
  - Acceptance: each item holds.
  - Traces to: ADR 0095 step 6 items 3 (second half) and 7; FR-13, FR-15, FR-22; AC-67, AC-71. Depends on: T12.7.

- [!] **PROJECT: T12.9 — Hand-verify AC-78: judged findings and signing** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch:
    - Evaluate a removal of a reference that the source shows is used. A judged finding cites the `file:line`, and the verdict is not `GO`.
    - Confirm that an evaluation with a listed finding keeps it.
    - Evaluate a move to a differently signed destination. The Signing cell states the fact, and no finding names it.
  - Acceptance: each item holds.
  - Traces to: ADR 0095 step 6 item 8; FR-20; AC-78. Depends on: T12.8.

- [!] **PROJECT: T12.10 — Hand-verify AC-79's evaluation half: target subjects and duplicates** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch:
    - Evaluate a merge of `M` into `N`. No target has `M` as its subject.
    - In every evaluation written in T12.6–T12.9, no two `## Targets` rows share metric, subject and comparator.
    - Accept the option C reshape. `Ca Paramore.Brighter.Outbox.Relational >= 1` is written, with an `absent` baseline value.
  - Acceptance: each item holds. Delete the branch.
  - Traces to: ADR 0095 step 6 item 9; FR-19; AC-79. Depends on: T12.9.

- [ ] **DOC: T12.11 — EV1 runs after L1 to L4, not "before every other rung"**
  - Do: in `modules-evaluate.md`'s L5 (line 30), replace "It runs before every other rung of this command" with wording that says EV1 runs before EV2 to EV7, after L1 to L4, keeping the reason (a re-open is for work not yet implemented).
  - Verification: S1 stays green; the L1→L4→L5 order reads without contradiction.
  - Traces to: ADR 0094 *The resolution ladder* and the evaluate ladder (EV1 after L1–L4); batch review of T12.1, 2026-12-03. Depends on: T12.2.

- [ ] **DOC: T12.12 — Evaluate states one order: present, then the closing instructions, then the RESHAPE question**
  - Do: reconcile `modules-evaluate.md:61` and `:146` so that the verdict and the rest are presented once, by EV7, followed by the closing instructions, and the end-of-run question on `RESHAPE` comes after both. `:146` refers back to EV7's presentation rather than presenting again.
  - Verification: S1 stays green; the file presents the verdict in one place.
  - Traces to: ADR 0094 evaluate ladder (present, closing instructions, then ask); FR-20; batch review of T12.2, 2026-12-03. Depends on: T12.11.

## Phase 13 — The gate: approve

*ADR 0094 step 8. Depends on Phase 12.*

- [x] **DOC: T13.1 — Write approve's step checks, rows 5a and 5b, and the gate run contract as it applies here**
  - Do:
    - After L1–L4, check C10: `steps[evaluation].marker_writer` and `steps[requirements].marker_writer` are both `/refactor:modules-approve`.
    - Row 5a: the copied leftover-marker block.
    - Row 5b: compute `shasum -a 256 "specs/{dir}/baseline.json"`, or `sha256sum`, and compare it with the `**Record**` digest. Print the stale-record message, with `{recorded}` as `none` when the line is absent. It passes when either file is absent.
    - Then the copied contract (`.claude/commands/spec/README.md:1083-1102`), mapped onto rows 1–5 of *The gate ladder*.
    - The `evaluation` provenance line names `evaluation.md,baseline.json,suggestion.md`.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The gate ladder*; FR-20 (gate half), FR-26 (approve rows); FR-27 (C6, C10). Depends on: T12.10.

- [x] **DOC: T13.2 — Write the gate's first question: the summary, the advisory warning and Cancel**
  - Do:
    - Print the summary before `AskUserQuestion`:
      - the verdict
      - the `## Moves` table
      - the non-`none` impact rows
      - the `## Targets` rows
      - the FR and NFR titles, derived without drafting: one per Moves row, one per retargeting group, FR-21's fixed NFRs, and the release-note NFR when packages change
    - Use the canonical "Gate, first question" template, with `Approve` and `Cancel`.
    - When the verdict is `NO-GO` or `RESHAPE`, open the question with the warning line verbatim, each finding rendered `{Finding}: {Subject} ({Section})`.
    - Offer no other option and accept no `--force`.
    - Cancel prints the declined template.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *The first question*; FR-20. Depends on: T13.1.

- [x] **DOC: T13.3 — Write the drafting of `requirements.md`: the `Plan` sub-agent, its inputs and V1–V9**
  - Do:
    - Launch `Plan` on `opus`. The prompt holds:
      - `evaluation.md` and `suggestion.md`, as text
      - the path of `baseline.json`
      - the issue number, or the candidate id
      - the verdict, its findings, and the date from `date +%Y-%m-%d`
      - the *Requirements Template* and *Declaration form* sections of `.claude/commands/spec/requirements.md`, read at run time
      - FR-21's rules
    - Run V1–V9, send the draft back once, then fix it. Never write a file that fails a check.
    - The bypass record is the `**Evaluation verdict**` line and the `Bypassed findings` list.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *Producing `requirements.md`*; FR-21; NFR-5. Depends on: T13.2.

- [x] **PROJECT: T13.4 — Hand-verify the gate: AC-4 (approve), AC-34, AC-35, AC-37 (gate part), AC-38, AC-39, AC-56, AC-72 and AC-77** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5 and on a scratch branch (S6). The Phase 12 branches are gone, so build the states here:
    - For the `GO` items, run suggest (declining its branch offer) with option F's suggestion, removing the six spurious outbox → `Paramore.Brighter.Extensions.DependencyInjection` references (the `GO` worked example), then evaluate. AC-37's `NO-GO` is built on its own branch, as its item says.
    - AC-4: copy `mod-new` into `specs/` with its slip and record, commit it on the scratch branch, select it with `/spec:switch`, and run approve. It prints the artefacts-missing template from the gate run contract (T13.1) and changes nothing.
    - AC-34: on the `GO`, Approve twice. The three files exist; each marker holds one provenance line; the evaluation line names the three artefacts; `requirements.md` reads `**Evaluation verdict**: GO`; design then passes its precondition. Commit, and keep this state as `scratch/0039-gate-go` (`git branch scratch/0039-gate-go`) for T14.4 and T14.5; record it in `baselines.md`.
    - AC-35: Cancel prints the declined message and writes nothing.
    - AC-37: on its own branch, `scratch/0039-gate-nogo`, cut from the implementation branch, run suggest (declining its branch offer) and evaluate with a suggestion that makes a public type internal: first the hide-``OutboxProducerMediator`2`` suggestion (T23.9's wording), then, if that verdict is not `NO-GO` with an `unmarked-break`, the AC-33 suggestion, choosing Keep as is at evaluate's end-of-run question. With a `NO-GO` whose findings include an `unmarked-break`, run approve: the warning names it. Approve writes the verdict line ending `— approved against this verdict on {date}`, and a `Bypassed findings` list. Commit, record the branch and its suggestion in `baselines.md`, and keep the branch: it is T21.7's spec A.
    - AC-38: test each of the four marker states.
    - AC-39:
      - The headings equal the template's.
      - Every declaration is a bold lead-in.
      - The five fixed NFRs are present, plus the release-note NFR when packages change.
      - Every FR and NFR is cited by an AC.
      - `dotnet run .claude/commands/spec/show_me_facts.cs -- specs/{dir}` counts at least one declared id. Delete its ledger afterwards.
    - AC-56: `## Additional Context` links `evaluation.md` and `baseline.json`, and incorporates the cards.
    - AC-72: in the `mod-leftover-marker` state, it prints the leftover message and asks nothing. After removing the marker, a re-run writes `requirements.md`.
    - AC-77: re-measure `baseline.json` by hand (re-run the measurement into it) and commit. Approve prints the stale-record message, asks nothing, and leaves `git status --porcelain` unchanged. After evaluate re-runs, approve asks its first question.
    - Delete the branch, but keep `scratch/0039-gate-go` for T14.4 and T14.5, and `scratch/0039-gate-nogo` for T21.7.
  - Acceptance: each item holds.
  - Traces to: ADR 0094 step 8; FR-1, FR-20, FR-21, FR-26; NFR-3, NFR-4; AC-4, AC-34, AC-35, AC-37, AC-38, AC-39, AC-56, AC-72, AC-77. Depends on: T13.3.

- [ ] **DOC: T13.5 — Evaluate's L4 finds the step in `steps[]` by kind, not in `known_kinds`** *(finding F1 of the T13.4 hand run)*
  - Do: in `modules-evaluate.md`'s L4 (line 29), replace "Find the step by kind: `known_kinds.evaluation`" with wording that finds the step whose `kind` is `evaluation` in the route report's `steps[]`, and keeps the two stops (not on the route, and another producer). The resolver's `known_kinds` holds only `requirements`, `design` and `tasks`, and the `evaluation` step has `known_kind: false`, so the text as written always stops with the Not on the route template. The `{step}` and `{producer}` of the Another producer template then read from that step's `name` and `producer`.
  - Before editing: check whether `spec_text_tests.cs` or `resolve_route_tests.cs` pins the L4 text, and change the pin with the text. The edit needs a session restart (S5).
  - Verification: S1 stays green. On a spec on flow `refactor-modules`, `/refactor:modules-evaluate` passes L4 and reaches L5. On a spec whose route lacks an `evaluation` step it prints the Not on the route template.
  - Traces to: ADR 0094 *The resolution ladder* (the step is "found by kind `evaluation`", that is in `steps[]`); FR-26; T13.4 hand run, 2026-12-09, finding F1 (`baselines.md`, "T13.4"). Depends on: T13.4.

- [ ] **DOC: T13.6 — Approve's L4 says which step is N and which is N+1, in the route report's terms** *(finding F2)*
  - Do: in `modules-approve.md`'s L4 (line 29), the sentence "`steps[N].marker_writer` and `steps[N+1].marker_writer` must both be `/refactor:modules-approve`, with N the gated step and N+1 the step that follows it" reads against the route report as `requirements` (the gated step, whose `gate.approves` is `evaluation`) and `design`, whose marker writer is `/spec:approve design`, so the check fails on the correct slip. Reword it so that N is the step the gate approves (`gate.approves`, here `evaluation`) and N+1 is the gated step itself (`requirements`), as *The gate's work* already uses them.
  - Before editing: check whether `spec_text_tests.cs` pins the L4 text. The edit needs a session restart (S5).
  - Verification: S1 stays green. On `refactor-modules` the C10 check passes without the reader having to reinterpret N. A slip whose gated step or approved step has another marker writer still prints the Not on the route template.
  - Traces to: ADR 0094 gate run contract (N and N+1); FR-20, FR-26; T13.4 hand run, 2026-12-09, finding F2 (AC-4 and the later runs). Depends on: T13.4.

- [ ] **DOC: T13.7 — The `mod-*` routing fixtures carry a Record line, or the hand tasks say they need real GO files** *(finding F3; owner decision)*
  - Context: `mod-evaluated`, `mod-evaluation-approved`, `mod-requirements-written`, `mod-requirements-approved` and `mod-leftover-marker` under `.claude/test-fixtures/routing/specs/` have a 3-line `evaluation.md` with no `**Record**` line and a one-line `baseline.json` (SHA-256 `ca3d163b…`). Approve's row 5b reads that line, so every one of them stops with "Record digest is none" before the gate can ask or write. AC-72's second half, and AC-38's four states, could not run on them as shipped. In T13.4 they were run by copying 0041's real GO `evaluation.md`, `baseline.json` and `suggestion.md` into a scratch copy (`baselines.md`, AC-72 and AC-38).
  - Do, one of (owner chooses):
    - (a) give each of the five fixtures an `evaluation.md` with a `## Baseline` section whose `**Record**` line holds the SHA-256 of its own `baseline.json`, so row 5b passes. Drafting still needs a real evaluation, so T13.4's AC-72 and AC-38 text says that the runs that draft `requirements.md` use real GO files; or
    - (b) leave the fixtures as stubs and change only the hand-task text of AC-72 and AC-38 to say so.
  - Verification: the resolver fixture tests stay green (`dotnet run .claude/commands/spec/resolve_route_tests.cs`). With (a), `/refactor:modules-approve` on `mod-evaluated` reaches the first question.
  - Traces to: ADR 0094 row 5b; FR-26; AC-38, AC-72; T13.4 hand run, 2026-12-09, finding F3. Depends on: T13.4.

- [ ] **DOC: T13.8 — The first question's options say that Approve proceeds against a NO-GO or RESHAPE verdict** *(finding F4; owner decision)*
  - Context: on a `NO-GO` verdict the first question warns, but its options are still `Approve` and `Cancel`. In T13.4's AC-37 run the owner asked whether `Approve` accepts the findings. It does not: it proceeds against the verdict and records the bypass (`**Evaluation verdict**: … — approved against this verdict on {date}` and `Bypassed findings`). Only the warning line says so.
  - Do: in `modules-approve.md` (the text after the registered "Gate, first question" template, lines 164 to 174), when the verdict is not `GO`, give the options labels and descriptions that say it, for example `Approve (proceed against {verdict})` with the description "Does not agree with the findings. Records them as bypassed in requirements.md", and `Cancel`. Keep the `GO` options and the registered "Gate, first question" template text as they are. State that the options are for the non-`GO` case only, and that the gate still accepts no other option and no `--force`. Owner to approve the label wording.
  - Before editing: check whether a test pins `Approve` as the only first-question option. The edit needs a session restart (S5).
  - Verification: S1 stays green. On a `GO` verdict the options are `Approve` and `Cancel`. On `NO-GO` and `RESHAPE` the first option's label names the verdict.
  - Traces to: ADR 0094 gate (the verdict is advisory and the bypass is recorded); FR-20, FR-21; AC-37; T13.4 hand run, 2026-12-10, finding F4. Depends on: T13.4.

## Phase 14 — Design and tasks producers

*ADR 0094 step 9. Depends on Phase 13.*

- [x] **DOC: T14.1 — Write design's ladder D1–D7, and the ADR content it adds to `/spec:design`'s procedure**
  - Do:
    - D1: the precondition.
    - D2: the leftover-marker block.
    - D3: Finish when pending (T14.2). When only the index is stale, regenerate it silently and go on.
    - D4: FR-22's already-has-ADRs stop.
    - D5: add one ADR for a distinct focus.
    - D6: replace all (T14.2).
    - D7: the first ADR.
    - D5 and D7 follow `/spec:design`'s Steps 3–7, read from `design.md` at run time (`design.md:56-422`). Name each step by its heading and its number together (K7).
    - Add the five H4 subsections under `### Key Components`, with cards in the card form under H5 headings.
    - Validate that `#### Type forwards` equals `## Moves`' forwarded set, that `#### Measurement targets` equals `## Targets`, and that each card's Allowed dependencies equal the evaluation card's. Find each card by its heading text.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 design ladder, *`/refactor:modules-design`* member table; FR-22, FR-26 (design rows); NFR-5. Depends on: T13.4.

- [x] **DOC: T14.2 — Write design's re-open "replace all" and its idempotent Finish procedure**
  - Do, from ADR 0094 *Re-open: replace all*:
    - The definitions: linked ADRs found by `Parent Requirement`; live; belongs to the re-open; draft and replacement, told apart by the first non-empty line; the predecessor set.
    - D6's three steps:
      - the question listing every predecessor, marking those already drafted
      - drafting by the named parts of Steps 3–7: the focus fixed, sibling inputs, `## Status` holding `Proposed` then `Supersedes [{p}]({p}.md).`, and `## References` naming no further ADR
      - Finish
    - Finish's items 1–7.
    - The three pending tests (map-row, list and index), verbatim.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 *Re-open: replace all*; FR-22, FR-26. Depends on: T14.1.

- [x] **DOC: T14.3 — Write tasks' ladder T1–T4 and FR-23's drafting rules**
  - Do:
    - T1: the precondition.
    - T2: the approved-tasks stop, verbatim.
    - T3: `Replace` or `Cancel`.
    - T4: draft by `/spec:tasks`' Steps 2–3, read at run time (`tasks.md:44-211`), plus FR-23's rules:
      - each pinned path in exactly one task
      - retargeting tasks before the task that narrows visibility, or in the same section as the move or an earlier one
      - the task kinds by move type
      - no test double for a type that is not another module's port, using the highest-numbered ADR card or the evaluation card, found by heading text
    - Validate the draft, then write it.
    - End with the closing instructions only, with no hand-written list of commands.
  - Verification: S1 stays green.
  - Traces to: ADR 0094 tasks ladder, *`/refactor:modules-tasks`* member table; FR-23, FR-26 (tasks rows); NFR-5. Depends on: T14.2.

- [!] **PROJECT: T14.4 — Hand-verify design: AC-4 (design), AC-42, AC-55 (design part), AC-70, AC-71 (last item), AC-73, AC-74 and AC-81** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5, on `scratch/0039-gate-go`, T13.4's `GO` spec with requirements approved. Never use spec A (`scratch/0039-gate-nogo`): T21.7 needs it with no ADRs. That branch was cut in Phase 13, so first merge the implementation branch into it (`git merge {implementation branch}`), so that it carries the Phase 14 commands, and select its spec with `/spec:switch`:
    - AC-4: copy `mod-evaluation-approved` into `specs/` with its slip and record, commit it on the scratch branch, select it with `/spec:switch`, and run design. It prints the design precondition message (D1) and changes nothing.
    - AC-42: one ADR is written. Its frontmatter passes `write_adr_metadata`'s checks; `.adr-list` names it; `docs/adr/index.md` is regenerated; it has the five H4 subsections; `#### Type forwards` equals the forwarded set. `/spec:approve design` then sets it to `Accepted`. Commit, and record the sha as `{design-approved}` in `baselines.md`; T14.5 branches from it. Run the remaining items on branches cut from `{design-approved}` (S6), so that `scratch/0039-gate-go` keeps that state.
    - AC-55 and AC-71's last item: a new focus adds one ADR and leaves the others untouched. No argument, or a used focus, prints the stop.
    - AC-73: in the `mod-leftover-marker` state, it prints the AC-72 message and writes no ADR.
    - AC-70, AC-74, AC-81:
      - Build a re-opened copy by hand, with two Accepted predecessors.
      - Interrupt Finish at each of the ADR's four points: after one replacement and before `.adr-list` (AC-74); after a draft and before its `init`; after `.adr-list` and before the supersessions (AC-81, also run with an unused focus); after the supersessions and before the back-fill.
      - After each interruption, re-run with no argument. Each re-run must end with both originals `Superseded`, `.adr-list` naming the two replacements, an unchanged regenerated index, and maps with a row for the other replacement and none for either original.
      - A further run prints the already-has-ADRs stop.
      - Then add a D5 ADR: the stop still prints, and the maps keep the new ADR's row.
      - Then make only the index stale: a run regenerates it and prints the stop.
      - Approving the replacements lets `/spec:implement`'s ADR-status check pass (AC-70).
    - Delete the branches cut for these items, and keep `scratch/0039-gate-go` for T14.5.
  - Acceptance: each item holds.
  - Traces to: ADR 0094 step 9; FR-1, FR-22, FR-26; AC-4, AC-42, AC-55, AC-70, AC-71, AC-73, AC-74, AC-81. Depends on: T14.3.

- [!] **PROJECT: T14.5 — Hand-verify tasks: AC-4 (tasks), AC-50, AC-53 and AC-55 (tasks part)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5, on a scratch branch (S6) cut from T14.4's `{design-approved}` commit, selecting its spec with `/spec:switch`:
    - AC-4: copy `mod-requirements-approved` into `specs/` with its slip and record, commit it on the scratch branch, select it with `/spec:switch`, and run tasks. It prints the tasks precondition message (T1) and changes nothing. Re-select the `{design-approved}` spec afterwards.
    - AC-53: tasks writes `tasks.md`. Its last printed line is the route report's next-step line, with no hand-written command list.
    - AC-55: a re-run with Cancel leaves `tasks.md` unchanged.
    - AC-50: after `/spec:approve tasks`, a run prints `Spec {dir}'s tasks.md is approved; it will not be regenerated.` and changes nothing.
    - AC-43 and AC-44 are T23.9's.
    - Delete the branch and `scratch/0039-gate-go`.
  - Acceptance: each item holds.
  - Traces to: ADR 0094 step 9; FR-1, FR-23, FR-26; AC-4, AC-50, AC-53, AC-55. Depends on: T14.4.

## Phase 15 — The `rm` allow-list entry

*ADR 0094 step 10. Depends on Phase 14, and on T6.3 (the measurement-script entry the `rm` rule follows).*

- [!] **STRUCTURAL: T15.1 — Add the exact `rm` rule for the working directory** <!-- RALPH-FAILED: adding the rm -rf .work/modules allow-list entry to .claude/settings.json was denied by the auto-mode permission classifier; the owner must add it by hand (directly after the measurement-script entry), then do the S5 verification -->
  - Do: add `"Bash(rm -rf .work/modules)",` to `.claude/settings.json` `permissions.allow`, directly after the measurement-script entry, with no `:*`.
  - Verify after (S5):
    - Run survey and then suggest in form (a), choosing `Delete` on a scratch branch.
    - No permission prompt appears for the script or for the removal (AC-59 for these two entries, and AC-75's no-prompt clause).
    - `git diff .claude/settings.json` against T0.1's snapshot shows exactly two added lines so far.
  - Traces to: ADR 0094 step 10, *The allow-list entries*, *Why … an exact `rm` rule*; NFR-6; AC-59, AC-75. Depends on: T14.5 and T6.3 (the measurement-script entry the rule follows).

## Phase 16 — API diff harness and command line

*ADR 0096 steps 1–2. Depends on T3.13 (the lexer, as ADR 0096 step 4 requires) and on T15.1, for the order of the settings entries.*

- [x] **STRUCTURAL: T16.1 — Add the three AC-47 fixture cases for the API diff script**
  - Do: under `.claude/test-fixtures/modules-api-diff/`, add `interface-member-removed`, `abstract-member-added` and `multiline-signature`. Each has `base/src/…`, `head/src/…`, a hand-written `baseline.json` holding only `schema`, `schema_version` and the needed `types[]` entries, and a `README.md` stating the expected candidates. Add no project file.
  - Acceptance: S7 and S8 hold, and `git ls-files -- '*.csproj'` lists no new path.
  - Traces to: ADR 0096 step 1, *The test script and its fixtures*. Depends on: T15.1.

- [x] **TEST + IMPLEMENT: T16.2 — The API diff test script builds a scratch repository from a case, and fails when the script does not run**
  - **USE COMMAND**: `/tdd:test-first when modules_api_diff_tests runs and the API diff script is missing it should print FAIL the API diff script did not run skip every row and exit 1, and a scratch repository should commit base and lay head over it`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (new; pre-check `api-diff-runs`, self-check `scratch-repository`)
  - Test should verify:
    - The pre-check status is in {0, 2, 70} with empty stdout, or there is one FAIL and exit `1`.
    - `ScratchRepository` has `base/` committed, `head/` laid over it with files absent from `head/` deleted, an optional head commit, and the root deleted in a `finally`. A `git` failure is a `FAIL`.
    - The scratch root lies under `{repository}/.work/tests/`, not under `Path.GetTempPath()`, and `.work/.gitignore` exists after the row; when it existed before, its content is unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Base `ScratchRepository` on `comment_census_tests.cs:149-190`, but build each repository in a fresh, uniquely named subdirectory `.work/tests/{random}`, resolved from the repository root (the script's own location), creating `.work/` and `.work/tests/` as needed and writing `.work/.gitignore` holding `*` only when it is absent.
    - Make `ApiDiffRun` run the script by absolute path from the scratch root, with `--` (`:133-134`).
    - Create `modules_api_diff.cs` with the constants `0`, `2` and `70`, returning `2` for no arguments (S9).
  - Traces to: ADR 0096 step 2, *The test script and its fixtures*; NFR-7 (pattern, and copies under `.work/tests/`); FR-25. Depends on: T16.1.

- [x] **TEST + IMPLEMENT: T16.3 — A missing, repeated, unknown or valueless option is a usage error that writes nothing**
  - **USE COMMAND**: `/tdd:test-first when the API diff script lacks --out --baseline or --base or repeats --out or gets an unknown option it should exit 2 print modules-api-diff usage and write nothing`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `usage-options-*`)
  - Test should verify: exit `2`; the stderr line `modules-api-diff: usage: {reason}`, then the usage line; no output file; empty stdout. `--path` may repeat, and `--head` at most once.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `Invocation.Parse`.
  - Traces to: ADR 0096 *The API diff script* member table; NFR-6 (the refusal that scopes the entry). Depends on: T16.2.

- [x] **TEST + IMPLEMENT: T16.4 — `--out` is confined to `.work/modules/`, and must be a `.json` file in an existing directory**
  - **USE COMMAND**: `/tdd:test-first when --out is outside cwd .work/modules, including in the OS temp directory, or does not end .json or its parent is missing or it names a directory the API diff script should exit 2`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `usage-out-*`)
  - Test should verify:
    - Each refusal exits `2` and writes nothing. The confinement refusals are `{cwd}/x.json`, `{cwd}/specs/x.json` (with `{cwd}/specs/` created first) and `{Path.GetTempPath()}/{unique}.json`. The scratch root lies under `.work/tests/`, not under the temporary directory, and each parent exists, so confinement is the only reason for each.
    - The other three refusals use paths under `{cwd}/.work/modules/`, which confinement accepts, so each fails only on its own check: `{cwd}/.work/modules/x.txt` (not `.json`); `{cwd}/.work/modules/missing/x.json`, with `missing/` absent (no parent); `{cwd}/.work/modules/d.json`, created first as a directory.
    - `{cwd}/.work/modules/x.json`, with its parent created first, passes the check.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the output check, confining `--out` to `{cwd}/.work/modules/` only, with no `Path.GetTempPath()` clause.
  - Traces to: ADR 0096 *output check*, *Why the allow-list entry fixes the output path*; AC-59 (support). Depends on: T16.3.

- [x] **TEST + IMPLEMENT: T16.5 — The script refuses to run from a directory that is not the repository's top level**
  - **USE COMMAND**: `/tdd:test-first when the API diff script runs from a subdirectory of the scratch repository it should exit 2 naming the root check`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `usage-root`)
  - Test should verify: run from `{scratch root}/src` with `--out {scratch root}/src/.work/modules/x.json`, its parent created first, so that the cwd-relative output check (T16.4) passes, and otherwise valid arguments. Exit `2`, a stderr line naming the root check, and nothing written. The output check runs first, so this setup makes the root check the only reason for the refusal.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: run `git rev-parse --show-toplevel` through `ArgumentList`.
  - Traces to: ADR 0096 *root check*. Depends on: T16.4.

- [x] **TEST + IMPLEMENT: T16.6 — `--baseline` must be a readable schema-1 measurement record**
  - **USE COMMAND**: `/tdd:test-first when --baseline is missing unparsable has another schema or has schema_version 2 the API diff script should exit 2`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `usage-baseline-*`)
  - Test should verify: exit `2` for each of the four cases.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the baseline check, reading only `schema`, `schema_version` and `types[]`.
  - Traces to: ADR 0096 *baseline check*. Depends on: T16.5.

- [x] **TEST + IMPLEMENT: T16.7 — An unknown `--base` or `--head` revision is a usage error**
  - **USE COMMAND**: `/tdd:test-first when --base or --head names no commit the API diff script should exit 2`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `usage-revision-*`)
  - Test should verify: exit `2`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: verify each revision with `git rev-parse --verify --quiet {rev}^{commit}`.
  - Traces to: ADR 0096 *revision check*. Depends on: T16.6.

- [x] **TEST + IMPLEMENT: T16.8 — `--path` accepts exactly the pathspecs that check's `src/` rule produces**
  - **USE COMMAND**: `/tdd:test-first when --path is tests/ docs/ or ../x the API diff script should exit 2, and src/ ./src/A/ and src/A/X.cs should pass`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `usage-path-*`)
  - Test should verify: refusals exit `2`, and the accepted forms pass.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: make each path relative to the root, remove a leading `./`, and require `src/` or a path inside it.
  - Traces to: ADR 0096 *path check*, *The scope*; FR-24 (`src/` rule). Depends on: T16.7.

- [x] **TEST + IMPLEMENT: T16.9 — A scope with no changed `src/` C# file succeeds with an empty candidate file in the fixed layout**
  - **USE COMMAND**: `/tdd:test-first when the scope has no changed src cs file the API diff script should exit 0 and write schema refactor-modules-api-candidates version 1 with scope base head null paths and empty files not_in_baseline and candidates arrays one entry per line`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `empty-scope`)
  - Test should verify:
    - Exit `0`, and empty stdout.
    - The keys in order: `schema`, `schema_version`, `scope`, `files`, `not_in_baseline`, `candidates`.
    - UTF-8 with no BOM, LF only, and a final LF.
    - An earlier file is replaced atomically.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `CandidateWriter`, after `show_me_facts.cs:356-375`, with `NewLine` LF and the relaxed encoder.
  - Traces to: ADR 0096 step 2, *The candidate file*; outcome table ("empty scope is a success"). Depends on: T16.8.
  - **Note**: T25.15 changes this row's expected `schema_version` to `2` (ADR 0097 *Why the candidate file moves to schema version 2*). This task stays ticked.

- [ ] **TEST + IMPLEMENT: T16.10 — Characterise the guard row `usage-options-repeated-path-accepted`**
  - **USE COMMAND**: `/tdd:test-first when --path is repeated alongside the required options and one --head the API diff script should not report a usage error`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `usage-options-repeated-path-accepted`, already present)
  - Test should verify: no `modules-api-diff: usage:` line on stderr for repeated `--path` with one `--head`.
  - **Characterise**: the row was green on arrival in T16.3 and no mutation was run. Named mutation: in `Invocation.Parse`, delete the `if (option == "--path")` branch so `--path` is treated as a single-valued option. The row must fail with `--path given more than once`. Revert, re-run green, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing, unless the row exposes a defect.
  - Traces to: ADR 0096 *The API diff script* member table; tasks.md *Characterisation*; batch review of T16.3, 2026-12-03. Depends on: T16.9.

## Phase 17 — API diff scope files

*ADR 0096 step 3. The rows assert `files[]` and `scope`. Their candidates are asserted in Phase 19. Depends on Phase 16.*

- [x] **TEST + IMPLEMENT: T17.1 — With no `--head`, `files[]` lists each modified, added and deleted `src/**/*.cs` file against the working tree, sorted**
  - **USE COMMAND**: `/tdd:test-first when the moves case changes files under src and outside it files should list only the src cs paths with modified added or deleted sorted`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `files-working-tree`); case `moves` (new)
  - Test should verify: the expected `files[]` and statuses. A changed `.md` file and a changed file under `tests/` are absent.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `ScopeFiles`, using `git diff --name-status -z --no-renames {base} -- {pathspecs}` through `ArgumentList`, as `comment_census.cs:189-215` does, with `src/` when no `--path` is given.
  - Traces to: ADR 0096 step 3, *The API diff script* (git commands). Depends on: T16.9.

- [x] **TEST + IMPLEMENT: T17.2 — With no `--head`, untracked `src/**/*.cs` files are read too**
  - **USE COMMAND**: `/tdd:test-first when the untracked case adds an untracked partial file under src and no --head is given files should include it as added`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `files-untracked`); case `untracked` (new)
  - Test should verify: the untracked path appears with `added`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add `git ls-files --others --exclude-standard -z -- {pathspecs}`.
  - Traces to: ADR 0096 *The scope* (working-tree head). Depends on: T17.1.

- [x] **TEST + IMPLEMENT: T17.3 — With `--head`, the scope is the head commit, not the working tree**
  - **USE COMMAND**: `/tdd:test-first when the range case's head commit removes a member and the working tree restores it with --head the scope head should be the sha and the file read at head, and without --head the working tree`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `files-range`); case `range` (new)
  - Test should verify: `scope.head` is the sha with `--head` and `null` without it; `files[]` reflects each side.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read the head side with `git show {head}:{path}` when `--head` is given.
  - Traces to: ADR 0096 *The scope* (range). Depends on: T17.2.

- [x] **TEST + IMPLEMENT: T17.4 — `--path` values narrow `files[]` to the named directories**
  - **USE COMMAND**: `/tdd:test-first when the paths case changes two src directories and --path names one files should hold only that directory's paths`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `files-paths`); case `paths` (new)
  - Test should verify: only the named directory's files are listed, and `scope.paths` echoes the given values.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: pass only the `--path` values as pathspecs, never `src/` beside them.
  - Traces to: ADR 0096 *The API diff script* (`{pathspecs}`). Depends on: T17.3.

- [x] **TEST + IMPLEMENT: T17.5 — Generated files under `bin`, `obj`, `.g.cs` names and `<auto-generated` headers are not read**
  - **USE COMMAND**: `/tdd:test-first when the scratch repository holds changed bin obj .g.cs and auto-generated files under src they should be absent from files`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `generated-files`, files part); the files are generated in the scratch repository
  - Test should verify: none of the four paths appears in `files[]`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: apply FR-7's exclusions in `ScopeFiles`.
  - Traces to: ADR 0096 *The lexical rules* (which files), *Generated files* row. Depends on: T17.4.

## Phase 18 — API diff surfaces and baseline filter

*ADR 0096 steps 4–5. The minimal baseline filter lands with the first candidate. Depends on Phase 17.*

- [x] **STRUCTURAL: T18.1 — Copy `CSharpLexer` from `modules_measure.cs` into `modules_api_diff.cs`, unchanged and not yet called**
  - Do: copy the type verbatim. `diff` of the two regions is empty.
  - Acceptance: S1 is green, and S11 applies from now on.
  - Traces to: ADR 0096 step 4, *The lexical rules*; *Negative* (copied lexer). Depends on: T17.5.

- [x] **TEST + IMPLEMENT: T18.2 — Removing an interface member with no access modifier is one `member-removed` candidate**
  - **USE COMMAND**: `/tdd:test-first when void Spin(int times); is removed from an unmarked public interface it should report one member-removed with member method Spin(int) normalised before text and the base location`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `interface-member-removed`); case `interface-member-removed`
  - Test should verify: exactly `{"kind":"member-removed","type":"Acme.IWidget","member":"method Spin(int)","before":"void Spin(int times);","after":null,"base":{…line 12…},"head":null}` (AC-47, MS-8 interface case).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `SurfaceScanner` and `TypeSurface`, using ADR 0093's declaration-start rule and type identity, merged across the files of one side.
    - Add member keys, and the public-API member rule, under which an interface member with no modifier is public.
    - Add `BaselineFilter`: a top-level type passes when it is public and unmarked in `types[]`.
    - Add the `member-removed` kind.
  - Traces to: ADR 0096 steps 4–5, *candidate kinds*, *The lexical rules*; FR-25 (MS-8); AC-47. Depends on: T18.1.

- [x] **TEST + IMPLEMENT: T18.3 — A changed line inside a three-line signature is one `member-signature-changed` candidate at the signature's first line**
  - **USE COMMAND**: `/tdd:test-first when the second line of a three-line public method signature changes a parameter type it should report one member-signature-changed at the first line of the signature`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `multiline-signature`); case `multiline-signature`
  - Test should verify: one candidate, with `base.line` and `head.line` on the first token after the attributes (AC-47, the multi-line case).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Read member headers up to `{`, `=>`, `;` or a field's `=` at depth 0, with line breaks as whitespace.
    - Read parameter types without attributes, names or defaults.
    - Add the pairing rule: exactly one unmatched base key and one head key of the same kind and name.
  - Traces to: ADR 0096 *Member headers*, `member-signature-changed`; AC-47. Depends on: T18.2.

- [x] **TEST + IMPLEMENT: T18.4 — Changes to comments, string literal text and line breaks give no candidate**
  - **USE COMMAND**: `/tdd:test-first when the noise case changes only comments string literal text and line breaks there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `noise`); case `noise` (new)
  - Test should verify: `"candidates":[]`, and the files are still listed.
  - **Characterise**: likely green on landing. Named mutation: in `modules_api_diff.cs`'s lexer copy, emit literal contents as tokens instead of one `Literal` token. The row must fail with a `member-signature-changed`. Revert, and confirm the lexer copy equals `modules_measure.cs`'s (S11).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: write literals as `"…"` in the normalised text.
  - Traces to: ADR 0096 `noise` case, *The lexical rules*. Depends on: T18.3.

- [x] **TEST + IMPLEMENT: T18.5 — A public nested type that loses a public method is a `member-removed` on `Outer+Inner`**
  - **USE COMMAND**: `/tdd:test-first when a public nested type of an unmarked public type loses a public method it should report one member-removed with type Outer+Inner`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `nested`); case `nested` (new)
  - Test should verify: one candidate whose `type` ends `+Inner`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: give nested identity as the outer identity, `+`, then the name and arity. A nested type passes the filter when its outermost type passes and it says `public` or `protected` at the base.
  - Traces to: ADR 0096 *Which types*, *The baseline filter*. Depends on: T18.4.

- [x] **TEST + IMPLEMENT: T18.6 — A member declared differently in two `#if` branches, with one branch changed, gives the candidates its README states**
  - **USE COMMAND**: `/tdd:test-first when a member differs between two if-directive branches and one branch changes the candidates should equal the if-directive README's list`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive`); case `if-directive` (new)
  - Test should verify: the exact candidate list in the README.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: apply ADR 0093's `#if` rule in `SurfaceScanner`.
  - Traces to: ADR 0096 *`#if` groups*; *Known limitations* (`#if` item). Depends on: T18.5.
  - **Note**: T25.16 rewrites the `if-directive` README to ADR 0097's per-symbol-set explanation, and its expected candidate gains `"conditions":["!NET8_0_OR_GREATER"]`. This task stays ticked.

- [x] **TEST + IMPLEMENT: T18.7 — Changes to a marked type, an internal type, a private member or an explicit interface implementation give no candidate**
  - **USE COMMAND**: `/tdd:test-first when the not-api case changes a baseline-marked type an internal type a private member and an explicit interface implementation there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `not-api`); case `not-api` (new)
  - Test should verify: `"candidates":[]`.
  - **Characterise**: likely green. Named mutation: make `BaselineFilter` ignore `marked`. The row must fail on the marked type. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: treat a qualified member name as an explicit implementation, which is never public API.
  - Traces to: ADR 0096 step 5, *The baseline filter*, *Which members*. Depends on: T18.6.

- [x] **TEST + IMPLEMENT: T18.8 — A changed public type that the baseline does not hold gives no candidate, and its identity is listed in `not_in_baseline`**
  - **USE COMMAND**: `/tdd:test-first when a changed public type is absent from the case's baseline.json there should be no candidate and not_in_baseline should list its identity`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `not-in-baseline`); case `not-in-baseline` (new)
  - Test should verify: `"not_in_baseline":["Acme.Gadget"]`, and `"candidates":[]`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: collect the types that are public at the scope base and absent from the baseline.
  - Traces to: ADR 0096 *The candidate file* (`not_in_baseline`), *Risks* (baseline filter). Depends on: T18.7.

- [x] **TEST + IMPLEMENT: T18.9 — Normalised declaration text has a space after each comma and before a name that follows `>`, `]` or `?`, and member keys stay compact**
  - **USE COMMAND**: `/tdd:test-first when a normalised declaration, type header or base-list entry holds a comma, or a word follows a closing >, ] or ?, it should have one space there while member key parameter types stay without spaces`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `multiline-signature`, `if-directive`, `type-header`); cases `multiline-signature`, `if-directive`, `type-header` (expected candidates in each README)
  - Test should verify: the `multiline-signature` case's third parameter becomes `IDictionary<string, int> labels` on both sides, so its `member` is `method Turn(int,IDictionary<string,int>)` and its texts are `public void Turn(int degrees, IDictionary<string, int> labels)` / `public void Turn(long degrees, IDictionary<string, int> labels)`; `if-directive`'s after reads `public void Turn(long speed, bool fast)`; `type-header`'s after reads `<T> where T:class, new()`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `SurfaceScanner.Join`, write one space after a comma and before a word-like token that follows `>`, `]` or `?`; join a member key's parameter types without those spaces.
  - Traces to: ADR 0096 *The candidate file* (normalised text, amended in the batch review of T18.3); AC-47. Depends on: T18.8.
  - **Note**: T25.3 re-pins these texts to Roslyn's `NormalizeWhitespace` output (ADR 0097 *Member text*, *Type-level texts*). For example, `type-header`'s after becomes `<T> where T : class, new()`. Member keys stay compact. T25.14 deletes `SurfaceScanner.Join`. This task stays ticked.

- [x] **TEST + IMPLEMENT: T18.10 — A stray `#endif`, `#else` or `#elif` with no open `#if` is skipped, and scanning continues after it — retired by ADR 0097**
  - **Retired**: ADR 0097 *Parse warnings* replaces this task's no-warning rule. A stray `#endif`, `#else` or `#elif` is a Roslyn error diagnostic that gives one warning line, and the members after it are still read from the recovered tree. `DirectiveBranches`, which this task would have changed, is deleted by T25.14. Replaced by T25.27 (case `stray-directive`, with a `warnings` block). Its command, test and gate lines are removed, so nothing reads it as a TDD task still to run; the box is ticked because the task list has no other closed state.
  - Traces to: ADR 0096 *Which files* (follows ADR 0093's directive rule); ADR 0093 (the scanner never throws); batch review of T18.6, 2026-12-03. Depends on: T18.9.

- [x] **TEST + IMPLEMENT: T18.11 — `not_in_baseline` lists every public type at the scope base that the baseline lacks, changed or not**
  - **USE COMMAND**: `/tdd:test-first when a public type the baseline lacks is only made sealed in a changed file it should still be listed in not_in_baseline`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `not-in-baseline`); case `not-in-baseline` (extended)
  - Test should verify: the case gains a public class `Acme.Doohickey`, absent from the baseline, whose file changes only by adding `sealed` (its member texts unchanged); `not_in_baseline` is exactly `Acme.Doohickey`, `Acme.Gadget` in ordinal order, and the candidates stay empty.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: remove the `IsChanged` clause from `SurfaceComparer.NotInBaseline` (`modules_api_diff.cs:884-889`), and delete `IsChanged` (`:891-892`), which then has no caller. Keep the top-level-only and public-at-base filters. If an existing row expected an unchanged non-baseline type to be left out, stop and ask.
  - Traces to: ADR 0096 *The candidate file* (`not_in_baseline[]`: "types public at the scope base whose identity the baseline record does not hold"); ADR 0097 *`SurfaceComparer`* (`NotInBaseline`: public at the scope base under any symbol set, which T25.16 adds); check's C9; batch review of T18.8, 2026-12-03. Depends on: T18.9.

## Phase 19 — API diff candidate kinds

*ADR 0096 steps 6–7. The `obsolete` and `narrowing` cases sit here because each needs both type-level and member-level kinds. Depends on Phase 18. T19.8–T19.9 are O-1's cases.*

- [x] **TEST + IMPLEMENT: T19.1 — Adding an abstract member to an unmarked public class is one `member-added-abstract`**
  - **USE COMMAND**: `/tdd:test-first when public abstract void Reset(); is added to an unmarked public class it should report one member-added-abstract`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `abstract-member-added`); case `abstract-member-added`
  - Test should verify: one candidate, with `before` null and a `head` location (AC-47, the abstract case).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the `member-added-abstract` kind. A non-abstract addition gives no candidate.
  - Traces to: ADR 0096 *candidate kinds*; FR-16 (adding an abstract member); AC-47. Depends on: T18.8.

- [x] **TEST + IMPLEMENT: T19.2 — An interface member added with no body is `member-added-abstract`, and one with a default body is not**
  - **USE COMMAND**: `/tdd:test-first when an interface gains one bodyless member and one with a default body it should report member-added-abstract for the first only`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `interface-member-added`); case `interface-member-added` (new)
  - Test should verify: exactly one candidate.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: test for a body (`{` or `=>`) on interface members.
  - Traces to: ADR 0096 `member-added-abstract`; FR-16. Depends on: T19.1.

- [x] **TEST + IMPLEMENT: T19.3 — Adding `sealed` or `static`, or changing `class` to `struct`, is `type-modifiers-changed`**
  - **USE COMMAND**: `/tdd:test-first when one class gains sealed another gains static and a third changes from class to struct it should report three type-modifiers-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `type-modifiers`); case `type-modifiers` (new)
  - Test should verify: three candidates, sorted by type.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: compare the modifier sets and kind of each surface, merged over every baseline declaration path of the type, so that an unchanged partial is read whole.
  - Traces to: ADR 0096 step 6, `type-modifiers-changed`, *Which files*. Depends on: T19.2.

- [x] **TEST + IMPLEMENT: T19.4 — Removing a base-list entry is `type-base-removed`, and adding one to an interface is `interface-base-added`**
  - **USE COMMAND**: `/tdd:test-first when a class drops IDisposable from its base list and an interface gains a base it should report one type-base-removed and one interface-base-added`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `base-list`); case `base-list` (new)
  - Test should verify: the two candidates.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: give one candidate per removed entry.
  - Traces to: ADR 0096 *candidate kinds*; FR-16 (base-list removal). Depends on: T19.3.

- [x] **TEST + IMPLEMENT: T19.5 — Narrowing a member's or a type's access gives `member-modifiers-changed` or `type-visibility-narrowed`**
  - **USE COMMAND**: `/tdd:test-first when a public method becomes internal a protected one becomes private protected and a public type becomes internal it should report two member-modifiers-changed and one type-visibility-narrowed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `narrowing`); case `narrowing` (new)
  - Test should verify: those three candidates.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add both kinds. Narrowing to an access that is not public API still matches the key.
  - Traces to: ADR 0096 *candidate kinds*; FR-16 (narrowing). Depends on: T19.4.

- [x] **TEST + IMPLEMENT: T19.6 — `[Obsolete(…, true)]` on a type or a public member is an `…-obsolete-error` candidate, and a plain `[Obsolete]` is not**
  - **USE COMMAND**: `/tdd:test-first when Obsolete x true is added to a type Obsolete x error true to a method and plain Obsolete to another method it should report one type-obsolete-error and one member-obsolete-error only`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `obsolete`); case `obsolete` (new)
  - Test should verify: exactly those two candidates.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: look for a `true` token in an `Obsolete` attribute's arguments, at the head and not at the base.
  - Traces to: ADR 0096 *candidate kinds*; FR-16 (`[Obsolete(…, true)]`). Depends on: T19.5.

- [x] **TEST + IMPLEMENT: T19.7 — A file move or a move between partial files is no change, and a move to another module's directory is `type-module-changed`**
  - **USE COMMAND**: `/tdd:test-first when one type moves to another file in its module one moves to another module's directory and a member moves between partial files it should report one type-module-changed and nothing else`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `moves`, candidates part); case `moves`
  - Test should verify: exactly one candidate.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: compare the sets of `src/{module}/` directories holding each identity.
  - Traces to: ADR 0096 `type-module-changed`, *Why the script compares type surfaces*. Depends on: T19.6.

- [x] **TEST + IMPLEMENT: T19.8 — Deleting an unmarked public type is `type-removed` (O-1)**
  - **USE COMMAND**: `/tdd:test-first when an unmarked public type's only file is deleted it should report one type-removed with a base location and no head`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `type-removed`); case `type-removed` (new, per O-1)
  - Test should verify: one candidate.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the `type-removed` kind.
  - Traces to: ADR 0096 `type-removed`; FR-25 (MS-7 duplicate rule input). Depends on: T19.7.

- [x] **TEST + IMPLEMENT: T19.9 — Changing a type-parameter constraint or a delegate's signature is `type-header-changed` (O-1)**
  - **USE COMMAND**: `/tdd:test-first when a generic class's constraint changes and a public delegate's parameter type changes it should report two type-header-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `type-header`); case `type-header` (new, per O-1)
  - Test should verify: two candidates.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add the `type-header-changed` kind.
  - Traces to: ADR 0096 `type-header-changed`. Depends on: T19.8.

- [x] **TEST + IMPLEMENT: T19.10 — The `range` case reports the head commit's removal with `--head`, and nothing without it**
  - **USE COMMAND**: `/tdd:test-first when the range case's head commit removes a member and the working tree restores it it should report one member-removed with --head and none without it`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `range`, candidates part); case `range`
  - Test should verify: one candidate with `--head`, and none without it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond the earlier kinds, unless the row exposes a defect.
  - Traces to: ADR 0096 `range` case; FR-24 (range scope). Depends on: T19.9.

- [x] **TEST + IMPLEMENT: T19.11 — An untracked partial file that adds an abstract member is reported with no `--head`**
  - **USE COMMAND**: `/tdd:test-first when an untracked partial file adds an abstract member and no --head is given it should report one member-added-abstract`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `untracked`, candidates part); case `untracked`
  - Test should verify: one candidate.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond the earlier kinds, unless the row exposes a defect.
  - Traces to: ADR 0096 `untracked` case. Depends on: T19.10.

- [x] **TEST + IMPLEMENT: T19.12 — With `--path` naming one directory, only that directory's changes give candidates**
  - **USE COMMAND**: `/tdd:test-first when two src directories change and --path names one only candidates from the named directory should appear`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `paths`, candidates part); case `paths`
  - Test should verify: the candidates' `type` and locations are only from the named directory.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T17.4, unless the row exposes a defect.
  - Traces to: ADR 0096 `paths` case; FR-24. Depends on: T19.11.

- [x] **TEST + IMPLEMENT: T19.13 — Generated files give no candidate**
  - **USE COMMAND**: `/tdd:test-first when generated bin obj .g.cs and auto-generated files under src remove public members there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `generated-files`, candidates part); the row builds on case `untracked`, whose four generated files are committed with `public abstract void Gone();` at base and rewritten without it at head
  - Test should verify: the candidates are exactly the `untracked` case's one `Reset` line (from the non-generated `Widget.Extra.cs`); none come from the generated files. Accepted at batch review in place of a literal `"candidates":[]`.
  - **Characterise**: green from T17.5. Named mutation: remove the FR-7 exclusion from `ScopeFiles`. The row must fail with candidates. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing, unless the row exposes a defect.
  - Traces to: ADR 0096 *Generated files* row. Depends on: T19.12.

- [x] **TEST + IMPLEMENT: T19.14 — Two scratch repositories built from the same case give byte-identical candidate files, whatever the creation order or the locale**
  - **USE COMMAND**: `/tdd:test-first when one case is built into two scratch repositories the second in reverse creation order and run under tr_TR.UTF-8 the two candidate files should be byte-identical`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `determinism`); case `narrowing`
  - Test should verify: both repositories lie under `{repository}/.work/tests/`; equal bytes, with the shas normalised by building both repositories with fixed author and committer dates, so that the shas match.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: fix any ordering or culture defect, sorting candidates by `type`, then `member`, then `kind`, ordinally.
  - Traces to: ADR 0096 *Determinism* row; NFR-1. Depends on: T19.13.
  - **Note**: T25.29 replaces the `determinism` row with four per-case rows that also compare standard error. In those rows the first run uses `en_US.UTF-8` and the second `tr_TR.UTF-8`. This task stays ticked.

- [x] **TEST + IMPLEMENT: T19.16 — An interface property added with only `get;`/`set;` accessors is `member-added-abstract`, and one with a default accessor body is not**
  - **USE COMMAND**: `/tdd:test-first when an interface gains a property with only bodyless accessors and one whose accessor has a body it should report member-added-abstract for the first only`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `interface-member-added`); case `interface-member-added` (extended)
  - Test should verify: the head also adds `int Count { get; }` and `string Label { get => Name; }`; the candidates are exactly `method Spin(int)` and `property Count`, both `member-added-abstract`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: record whether an interface member has a body when it is scanned; an accessor block has none when no accessor in it has a `{` or `=>` body.
  - Traces to: ADR 0096 `member-added-abstract` ("an interface member with no body"); FR-16; batch review of T19.2's GAP. Depends on: T19.14.

- [x] **TEST + IMPLEMENT: T19.17 — Adding a setter to an interface property is one `member-signature-changed`, and an accessor body change gives none**
  - **USE COMMAND**: `/tdd:test-first when an interface property gains a set accessor it should report one member-signature-changed whose texts carry the accessor lists while rewriting an expression-bodied property as a get accessor body gives no candidate`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `accessor-list`); case `accessor-list` (new)
  - Test should verify: exactly one candidate, `member-signature-changed` for `property Count` with before `int Count { get; }` and after `int Count { get; set; }`; `string Label => Name;` rewritten as `string Label { get => Name; }` gives none; `interface-member-added`'s `Count` candidate now reads after `int Count { get; }`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: append a property's or indexer's accessor list to its normalised text, bodies and attributes left out; write an expression-bodied property or indexer as `{ get; }`.
  - Traces to: ADR 0096 *The candidate file* (normalised text, amended in the batch review of T19.2), `member-signature-changed`; FR-16. Depends on: T19.16.

- [x] **TEST + IMPLEMENT: T19.18 — Changing a public method's return type or a property's type is one `member-signature-changed` each**
  - **USE COMMAND**: `/tdd:test-first when a public method's return type changes from int to long and a public property's type changes from int to long it should report one member-signature-changed for each`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `return-type`); case `return-type` (new)
  - Test should verify: exactly two candidates on the unmarked public class `Acme.Meter`, `member-signature-changed` for `method Read()` (`public int Read()` to `public long Read()`) and for `property Size` (`public int Size { get; }` to `public long Size { get; }`); a third member whose only change is `virtual` added gives `member-modifiers-changed` alone.
  - **Characterise**: green on arrival, since T19.17 added the same-key comparison. Named mutation, reverted: remove the loop in `MemberCandidates` that yields `member-signature-changed` when `head.Signature != member.Signature`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: add nothing to `modules_api_diff.cs`. Commit the row as a `test:` naming the mutation (S2).
  - Traces to: ADR 0096 `member-signature-changed` (first clause), `member-modifiers-changed`; FR-16; batch review of T19.2. Depends on: T19.17.

- [!] **PROJECT: T19.15 — Hand-verify the API diff test script (ADR 0096 step 11, item 1)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: S1; `modules_api_diff_tests.cs` exits `0`. Change one expected candidate: it prints that row's `FAIL` and exits `1`. Revert, and confirm the file is unmodified.
  - Traces to: ADR 0096 step 11 item 1; FR-25. Depends on: T19.18.

## Phase 20 — API diff allow-list entry

*ADR 0096 step 8. Depends on Phase 19.*

- [!] **STRUCTURAL: T20.1 — Add the API diff script's allow-list entry** <!-- RALPH-FAILED: adding the modules_api_diff.cs allow-list entry to .claude/settings.json was denied by the auto-mode permission classifier; the owner must add it by hand after the rm entry (T15.1), then do the S5 verification -->
  - Do: add `"Bash(dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json :*)",` directly after the `rm` entry.
  - Verify after (S5):
    - From the repository root, run `dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline .work/modules/survey-record.json --base HEAD`, after running survey first so that the record exists. No permission prompt appears.
    - `git diff` of `.claude/settings.json` against T0.1's snapshot shows exactly three added lines.
  - Traces to: ADR 0096 step 8; ADR 0094 *The allow-list entries*; NFR-6; AC-59. Depends on: T19.15.

## Phase 21 — Check procedure

*ADR 0096 step 9. Depends on Phase 20, and on Phase 10's K1–K7.*

- [x] **DOC: T21.1 — Write check's P1–P5: inputs, the digest and schema stops, scope resolution, and the interim and tree state**
  - Do:
    - P1 reads `## Targets`, the cards' Allowed dependencies, `## Moves`, `**Commit**`, `**Record**` and `**Verdict**`; tests whether `.evaluation-approved` exists; and reads the `requirements.md` date when the verdict is not `GO` and the file exists.
    - P2 compares the SHA-256 of `baseline.json` with `**Record**` first, and only then reads `schema_version`. Both stop messages are verbatim.
    - P3 resolves the scope with smells' table (`smells.md:41-46`), using `git merge-base` and `rev-parse --verify`, applies the `src/` rule, and prints the scope message verbatim.
    - P4 counts tasks with `grep -cE '^- \[[ xX!]\]'` and `'^- \[[ !]\]'`.
    - P5 records `git status --porcelain -- src tests` and `git rev-parse HEAD`.
    - No step writes.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 *The check procedure* P1–P5, *The scope*; FR-24. Depends on: T20.1.

- [x] **DOC: T21.2 — Write check's P6–P7: the API diff run, with its skip rule and caveat, and the measurement into `after.json`**
  - Do:
    - P6 prepares `.work/modules/` by the block's two steps, then runs the API diff script with `--out .work/modules/api-candidates.json --baseline "specs/{dir}/baseline.json" --base {sha} [--head {sha}]` and one `--path` per pathspec.
    - P6 is skipped for a paths scope with no path under `src/`, recording the MS-8 caveat.
    - P6 prints the API diff tooling-fault message verbatim, with the `{outcome}` mapping.
    - P7 runs the measurement-run block with `{out}` `"specs/{dir}/after.json"`, computes its SHA-256, then reads `schema_version`. On version ≠ 1, it keeps `after.json` and writes no `check.md`.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 P6–P7, *The API diff script*; FR-24, FR-25 (MS-8 input); NFR-3. Depends on: T21.1.

- [x] **DOC: T21.3 — Write check's comparison and its target judgement ladder J1–J8**
  - Do:
    - Read only the record diff (`diff "specs/{dir}/baseline.json" "specs/{dir}/after.json"`) and one entry at a time by Grep, through ADR 0093's metric map.
    - `## Comparison`:
      - one row per comparable metric and subject whose value differs, plus every target's metric and subject
      - `absent` rules, with `test-constructions` absent equal to 0
      - no row for a declaration that only moved
      - the Delta format, and the row ordering
    - J1–J8 verbatim, with the two interim lines.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 *Reading the records*, *The comparison*, *The target judgement ladder*; FR-19 (judgement half), FR-24; NFR-1, NFR-10. Depends on: T21.2.

- [x] **DOC: T21.4 — Write check's module smells MS-1–MS-8, and the main agent's FR-16 classification of API candidates**
  - Do:
    - Write the rule, location and Kind of each smell, from ADR 0096 *The module smells*.
    - MS-3 and MS-6 read `evaluation.md` whatever the ADRs say.
    - Add the three no-duplicate, no-drop rules:
      - a cycle new against every baseline cycle
      - MS-7 merged with a `type-removed` candidate into one finding
      - each candidate accounted for exactly once, with `not_in_baseline` in **Worth a look**
    - A planned break keeps its MS-8 finding, with Evidence naming the evaluation row.
    - There is no sub-agent.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 *The module smells*; FR-25; NFR-5. Depends on: T21.3.

- [x] **DOC: T21.5 — Write `check.md`'s forms, the checklist C1–C12, the single redraft and the checklist stop**
  - Do:
    - The skeleton is `# Check`, then the four H2s.
    - The section forms and field table, including **Fault** lines.
    - The judgement line on `## Module smells` only.
    - Findings use smells' finding format (`smells.md:133-139`).
    - `## Inputs` holds Commit, Working tree, Scope, the MS-8 caveat, the Range caveat, Baseline and After with their digests, and Verdict in its four bypass forms.
    - C1–C12, one redraft, then the checklist stop verbatim. After a stop, neither smells nor the scheduling question runs.
    - P11 writes `check.md`, replacing any previous one.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 *The document's forms*, *The check checklist*, P10–P11; FR-24; NFR-1, NFR-10. Depends on: T21.4.

- [x] **DOC: T21.6 — Write check's P12–P13: running `/refactor:smells` through the Skill tool, and scheduling the module smells**
  - Do:
    - P12 invokes `/refactor:smells` with check's argument exactly as given, after `check.md` is written.
    - P13 asks only when there are findings, after smells returns, with smells' four options (`smells.md:157-186`).
    - "Add to `tasks.md`" is offered only when the file exists.
    - The C-12 statement is made when `.tasks-approved` exists, and earlier findings are marked "already scheduled in Phase {k}".
    - Re-read `tasks.md`, then draft `## Phase {N}: Module refactoring` with the provenance line, task numbers continuing from the file's last, `DOC` for `public API change` and `STRUCTURAL` otherwise, and `Run with` lines.
    - Show the exact text, append it with one Edit on approval, and never commit.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 P12–P13, *Scheduling*; FR-24, FR-26 (check row); C-12; NFR-3. Depends on: T21.5.

- [!] **PROJECT: T21.7 — Hand-verify check on scratch states: AC-37 (Inputs), AC-46, AC-48, AC-59 (check), AC-55 (check part), AC-64 (check half), AC-65 (check part), AC-66, AC-69, AC-79 (check part) and AC-80 (baseline cases)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do, after S5, on two built specs, each on its own scratch branch (S6) and each taken to `tasks` approved by running the flow (`/refactor:modules-design`, `/spec:approve design`, `/refactor:modules-tasks`, `/spec:approve tasks`). Commit each built state and record its sha in `baselines.md`. `specs/.current-spec` is never committed (S3), so after every branch switch select that branch's spec with `/spec:switch` before running a command:
    - **Spec A**, `{built-nogo}`: on `scratch/0039-gate-nogo`, T13.4's `NO-GO` with an `unmarked-break`, approved against the verdict at the gate. That branch was cut in Phase 13, so first merge the implementation branch into it (`git merge {implementation branch}`), so that it carries the Phase 14–21 commands and Phase 25's API diff, before running design. T21.8 branches from it.
    - **Spec B**, `{built-reshape}`: on `scratch/0039-t21-7-reshape`, cut from the implementation branch: suggest (declining its branch offer) with "make `RelationDatabaseOutbox` internal" (requirements' option C example), then evaluate. On `RESHAPE`, choose Accept reshape; if the re-run asks again, choose Keep as is. Then approve, against the verdict if it is not `GO`. If `## Targets` then holds no `Ca Paramore.Brighter.Outbox.Relational >= 1` row (a `NO-GO`, or a reshape other than option C), add that row by hand, in *The target row*'s form with an `absent` baseline value, as a permitted hand edit, and commit before running design.
  - On spec A:
    - AC-59: check's first full run invokes the API diff script (P6) and measures into `after.json` (P7) with no permission prompt.
    - AC-46:
      - First add, as a permitted hand edit, the AC-69 `test-constructions` target on a type absent from both records to `evaluation.md`'s `## Targets` and commit, so that one target is a `FAULT`. Then edit `tasks.md` to 12 tasks with 3 unchecked. Every `MET` and `MISSED` becomes `INTERIM`, the `FAULT` stays, and the line reads `Interim check: 3 of 12 tasks not complete`.
      - Remove `tasks.md`. The line reads `Interim check: no tasks.md`.
    - AC-48:
      - First commit a change that gives check one structural and one `public API change` module-smell finding: a project reference from a carded module to one that its card's Allowed dependencies does not name (MS-3), and a deleted interface method with no modifier (MS-8).
      - With no `tasks.md`, the add option is not offered.
      - Commit a `tasks.md` ending at `## Phase 6` and task 41. Run check, decline `/refactor:smells`' own add option so it appends no phase, then adding one structural and one `public API change` finding shows the exact text first, then appends `## Phase 7: Module refactoring` with the provenance line, task 42 tagged `STRUCTURAL` and task 43 tagged `DOC`. Nothing is committed.
      - Branch again from the commit holding that `tasks.md` (S6). If smells reports nothing on that state, commit a change it reports first. Run check, accept smells' add option so it appends its phase (Phase 7), and add the same two findings. The module phase is appended after smells' phase, as `## Phase 8: Module refactoring`, with the provenance line, and its two tasks continue from smells' last task number, tagged `STRUCTURAL` and `DOC`. Nothing is committed.
    - AC-55: a re-run overwrites `check.md` and `after.json`.
    - AC-64: the judgement line is first in `## Module smells` and nowhere else, and each count matches a record field.
    - AC-65: `## Targets` has one row per evaluation target, whatever an edited ADR says.
    - AC-69 and AC-66: unless spec A's `## Moves` already has a `visibility/marker change` row making a type internal that tests construct, add one (the permitted hand edit), for ``OutboxProducerMediator`2``, and commit. Then make the type that row names (the existing row's type, or ``OutboxProducerMediator`2``) internal under `src/` while a test still constructs it, and commit → MS-6 and a count above 0. MS-3 and MS-6 read `evaluation.md`, with and without ADRs (AC-66). The `test-constructions` target on a type absent from both records → `FAULT`, also with `tasks.md` incomplete or absent.
    - AC-37: `## Inputs`' Verdict reads `NO-GO — bypassed at the gate on {date}`.
    - AC-80 (baseline cases):
      - Re-measure `baseline.json` → the stale-baseline stop, with no `after.json`, no `check.md`, and `git status --porcelain` unchanged.
      - Edit `schema_version` and set the `**Record**` digest to match → the schema stop naming `baseline.json`.
    - ADR 0097's check rules (T25.30). The AC-80 baseline cases above leave check stopping at P2, before P6, so start from `{built-nogo}`: cut `scratch/0039-t21-7-api` from it (`git switch -c scratch/0039-t21-7-api {built-nogo}`), select spec A with `/spec:switch`, then commit each change below in turn and re-run check after each:
      - FR-16, FR-25 (MS-8): choose a public member of an unmarked public type in the module that spec A's scope covers, none of whose files holds an `#if` directive, so that the type's symbol universe is `NETSTANDARD2_0` alone. Duplicate its declaration into `#if NETSTANDARD2_0`, with a copy narrowed to `internal`, then `#else`, with the original `public` declaration, then `#endif`. The `public API change` finding's Evidence quotes `"conditions":["NETSTANDARD2_0"]` verbatim and names the target frameworks of the type's project that the entry selects, or says that it selects none.
      - FR-25 (P6, **Worth a look**, C9): add a stray `#endif` before an unchanged public member in a file in scope. `check.md`'s **Worth a look** holds one item quoting the warning line's text after `modules-api-diff: warning `, and the draft passes C9.
  - On spec B:
    - AC-79: run check. `check.md`'s `## Targets` row for `Ca Paramore.Brighter.Outbox.Relational >= 1` shows `absent` as its baseline value.
  - Keep every branch this task cuts for T21.8, which deletes them.
  - Acceptance: each item holds.
  - Traces to: ADR 0096 step 11 items 3, 5 and 7; ADR 0097 step 7 (check's three rules); FR-16, FR-19, FR-24, FR-25 (MS-8 under `#if`, P6, **Worth a look**, C9), FR-26; C-12; AC-37, AC-46, AC-48, AC-55, AC-59, AC-64, AC-65, AC-66, AC-69, AC-79, AC-80. Depends on: T21.6, T25.31. It runs after Phase 25, so that it verifies check against the Roslyn-based API diff and T25.30's procedure.

- [!] **PROJECT: T21.8 — Hand-verify AC-80's after-record schema stop** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: on a scratch branch cut from T21.7's `{built-nogo}` commit (`git switch -c scratch/0039-t21-8 {built-nogo}`), select spec A with `/spec:switch`, change the measurement script's schema-version constant to 2 and commit, then run check. It prints the schema message naming `after.json`; `after.json` holds the new record; no `check.md` is written or changed. Then, on a second scratch branch cut from `{built-nogo}` (`git switch -c scratch/0039-t21-8-api {built-nogo}`), select spec A, set `CandidateWriter`'s `SCHEMA_VERSION` in `modules_api_diff.cs` to `1` and commit, then run check. It stops with the tooling fault whose outcome is `candidates are not schema version 2` (T25.30's P6), with no `check.md` written or changed. Delete both of this task's branches, `scratch/0039-gate-nogo`, `scratch/0039-t21-7-reshape`, `scratch/0039-t21-7-api` and any other branch T21.7 cut, so neither mutation is ever on the implementation branch.
  - Traces to: ADR 0096 step 11 item 6; ADR 0097 step 7 (P6's schema version 2); FR-24, FR-25; AC-80. Depends on: T21.7.

- [x] **DOC: T21.9 — DOC follow-ups carry a `Decision:` line, and a run with no argument is "the current branch"**
  - Do: in `modules-check.md`'s P13 (line 294), give a `DOC` follow-up task a `- Decision:` line naming the decision, as ADR 0096's example does, and keep `Run with` for `STRUCTURAL` tasks only; and make the provenance's `{scope}` "the current branch" when check ran with no argument.
  - Verification: S1 stays green; the field table of ADR 0096 *Scheduling* and the command file agree.
  - Traces to: ADR 0096 *Scheduling* (`Run with`: `STRUCTURAL` tasks only; provenance `{scope}`); FR-24; batch review of T21.6, 2026-12-03. Depends on: T21.6.

- [x] **DOC: T21.10 — Check tells a range, a ref and paths apart by ADR 0096's rule**
  - Do: in `modules-check.md`'s P3, state ADR 0096's order: an argument containing `..` is a range; otherwise a single argument that `git rev-parse --verify --quiet {arg}^{commit}` resolves and that is not an existing path is a ref; otherwise the arguments are paths; when a single argument is both, ask which is meant before running anything. Do not edit `smells.md` (NFR-4); its half is a follow-up outside this spec.
  - Verification: S1 stays green.
  - Traces to: ADR 0096 *The scope* (amended in the batch review of T21.1, 2026-12-03); FR-24. Depends on: T21.1.

## Phase 22 — Documentation

*ADR 0093 step 12, ADR 0094 step 11 and ADR 0096 step 10. Depends on Phase 21.*

- [x] **DOC: T22.1 — Fill the flow section: the diagram, the command table, the slip, U1–U4, the measurement script and its known limitations**
  - Do: in `## The modules flow`, add:
    - the flow diagram
    - a table of the seven commands with their roles
    - the slip as Proposed Solution shows it
    - U1–U4, word for word from ADR 0093
    - the measurement script: what it emits, how commands invoke it, that users do not invoke it directly, and its outcome table
    - ADR 0093's *Known limitations* list
  - Verification: S1 stays green, with the six canonical blocks unchanged, and no existing README line changes.
  - Traces to: ADR 0093 step 12; ADR 0094 *Where each type is touched* (README); NFR-2, NFR-6. Depends on: T21.8.

- [x] **DOC: T22.2 — Add the API diff script's paragraph and its known limitations**
  - Do: add what the script emits, how check invokes it, and that users do not run it. Add ADR 0096's six known-limitation items to the flow's list.
  - Traces to: ADR 0096 step 10, *The lexical rules* (README items); NFR-6. Depends on: T22.1.

- [x] **DOC: T22.3 — Add the model-policy table**
  - Do: add ADR 0094's seven-row table, in the form of `.claude/commands/spec/README.md`'s *Model policy* table, with the line that every `AskUserQuestion` is in the main agent.
  - Traces to: ADR 0094 step 11, *The model-policy table*; NFR-5. Depends on: T22.2.

- [!] **PROJECT: T22.4 — Hand-verify AC-58 against the policy table** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: read evaluate, approve, design and tasks. Each launches a read-only `Plan` sub-agent on `opus`, as the table names. Every `AskUserQuestion` sits in a main-agent step. Survey, suggest and check launch none, and check's `allowed-tools` holds no `Agent`.
  - Traces to: ADR 0094 step 11; NFR-5; AC-58. Depends on: T22.3.

- [x] **DOC: T22.5 — Add the maintenance and recovery notes**
  - Do: add these to the flow section:
    - the two recovery sentences, verbatim from ADR 0094 *Where each type is touched*: after an interrupted re-open, and after an interrupted first design run
    - re-run the installation steps for every `mod-*` case after editing the definition (K8)
    - design and tasks depend on named steps of `design.md` and `tasks.md` (K7)
    - the two lexer copies must change together (S11, K6)
  - **Note**: T25.30 removes the lexer-copies note from the README, because T25.14 deletes the API diff script's copy and K6 retires. This task stays ticked.
  - Traces to: ADR 0094 *Risks* (stale fixtures, renumbered steps, interrupted runs); ADR 0093 and ADR 0096 *Negative* (lexer copy). Depends on: T22.4.

- [x] **DOC: T22.6 — Add the catalogue entry to `.claude/commands/README.md`**
  - Do: add `### 5. Modules refactoring` under `## Available Skills`, listing the seven commands and the flow, and a line under *Development Workflow Skills*. Remove no existing line.
  - Traces to: ADR 0094 *Where each type is touched*; NFR-4, NFR-6; AC-1. Depends on: T22.5.

- [!] **PROJECT: T22.7 — Walk the starter contract C1–C10 for `refactor-modules`** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: for each item in `.claude/commands/spec/README.md:1131-1144`, record its evidence (the fixture row or the command-file statement) in the PR description draft (S3):
    - C1a: suggest S1.
    - C1b: T7.2.
    - C2: suggest S7–S9.
    - C3a: the installation-steps copy.
    - C3b: T7.3.
    - C4: approve's provenance commands.
    - C5a: evaluate writes only `baseline.json`, `evaluation.md` and, on reshape, `suggestion.md`; suggest writes the first `suggestion.md`; no producer writes outside its Artefacts cell.
    - C5b and C9: T7.3–T7.12.
    - C6: approve's contract copy.
    - C7: the route and closing copies, and suggest's post-check.
    - C8a: T7.1's row.
    - C8b: approve's sub-flow copy.
    - C10: T13.1.
  - Record the accepted deviation: `git diff --stat $(git merge-base HEAD master) -- .claude/commands/spec/` lists only `spec_text_tests.cs`.
  - Traces to: FR-27; ADR 0094 scope (FR-27). Depends on: T22.6.

## Phase 23 — End-to-end acceptance on a scratch branch

*Owner decision 3; ADR 0093 step 13 items 3 and 5; ADR 0094 step 12; ADR 0095 step 6 items 1–3 and 6; ADR 0096 step 11 items 2, 4, 5 (AC-54) and 7. S5 and S6 apply throughout. Depends on Phase 22 and Phase 25 (T25.31), so that every end-to-end run, including AC-47's three MS-8 changes in T23.8, exercises the Roslyn-based API diff, and T23.11's checks are final.*

- [!] **PROJECT: T23.1 — Measure the real tree, and check AC-9, AC-14, AC-16, AC-17, AC-18 and AC-62** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Run `modules_measure_tests.cs` once to compile. Its repository row writes `.work/modules/repository-row.json` (T6.2), so the file is present even when suggest's `Delete` removed an earlier one; if it is absent, re-run the test script before reading. Read the repository row's `INFO` lines, and Grep `.work/modules/repository-row.json` for each figure:
      - AC-9: `Paramore.Brighter` Ce 0, Ca 76, I `0.00`; `…Extensions.DependencyInjection` Ca 16; `Paramore.Brighter.Core.Tests` `src_modules` 8; CT equal to twice the edges.
      - AC-14: `CommandProcessor` once and public; ``OutboxProducerMediator`2`` public.
      - AC-16: `RelationDatabaseOutbox` hooks 73, with deriving modules including MsSql, MySql, PostgreSql and Sqlite.
      - AC-17: the counts 131 and 252.
      - AC-18: `InternalsVisibleTo` total 0.
    - AC-62: time one compiled run, which takes under 60 s. Record whether a `WARN` appeared.
  - Acceptance:
    - Every figure matches, or the drifted figure is recorded in `baselines.md` with its measured value, and T23.12 amends it.
    - Treat a drift as amendable only when the `tests` fixture proves the rule (ADR 0093 *Risks*). Otherwise stop and ask.
  - Traces to: ADR 0093 step 13 item 3; FR-4, FR-6, FR-8, FR-10, FR-11, FR-12; NFR-9; AC-9, AC-14, AC-16, AC-17, AC-18, AC-62. Depends on: T22.7, T25.31.

- [!] **PROJECT: T23.2 — Run survey, then suggest option F, on the end-to-end scratch branch** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - `git switch -c scratch/0039-e2e`.
    - Run survey: AC-20 against T11.2's record, AC-22, and AC-61 with the network off.
    - Run `/refactor:modules-suggest` with the free text "remove the six spurious outbox → DependencyInjection references", naming all six modules. Decline the branch offer, choose `Keep`, and commit the spec.
  - Acceptance: the spec is created and on `refactor-modules`, valid. Survey lists the six `spurious-reference` candidates of the option F worked example.
  - Traces to: FR-13, FR-14; NFR-8; AC-20, AC-22, AC-61. Depends on: T23.1.

- [!] **PROJECT: T23.3 — Evaluate option F: AC-30, AC-76, AC-64 (evaluation half), AC-65 (row form) and AC-67 (six rows)** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: run evaluate with the network off (AC-61, evaluate part). Commit. Then check:
    - AC-59: the measurement into `baseline.json` ran with no permission prompt.
    - AC-30:
      - `baseline.json` is written, and `evaluation.md` has the ten H2s in order.
      - `## Baseline` holds the `HEAD` sha and `…DependencyInjection` Ca 16.
      - Public API impact is `none`.
      - Six packages are listed, each `release note required`.
      - There are seven cards with all six fields, and no outbox card's Allowed dependencies names the DependencyInjection module.
      - The targets include `Ca … = 10` and the two invariants.
    - AC-76: the first line is `# Evaluation`; `shasum -a 256` of `baseline.json` equals the `**Record**` digest; `grep -c` finds neither the sha nor the digest in `baseline.json`.
    - AC-64: exactly five sections open with the judgement line; Grep each count in `## Baseline` and `## Tests that pin implementation` against its record field.
    - AC-65 and AC-67: the target rows follow *The target row*, ending with the invariants, and `## Moves` has six `reference change` rows.
  - Acceptance: each item holds, and the verdict is `GO`.
  - Traces to: ADR 0095 step 6 items 1–3; FR-15, FR-17, FR-19; NFR-1, NFR-8, NFR-10; AC-30, AC-59, AC-61, AC-64, AC-65, AC-67, AC-76. Depends on: T23.2.

- [!] **PROJECT: T23.4 — Pass the gate for option F, and check the `/spec:*` commands on a modules spec** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Run approve and Approve twice. Commit.
    - AC-34: the markers carry provenance lines, and the verdict line reads `GO`.
    - AC-39 and AC-67: six FRs, one per reference; the five fixed NFRs plus the release-note NFR; `show_me_facts.cs` counts the ids.
    - AC-56: the context links and the cards.
    - AC-5: `/spec:status` names `/refactor:modules-design`. `/spec:design` and `/spec:tasks` print "Another producer", naming the modules producers, and write nothing.
    - AC-40: `/spec:review requirements` completes with no error that a feature spec would not give.
  - Acceptance: each item holds.
  - Traces to: FR-20, FR-21, FR-27; NFR-4; AC-5, AC-34, AC-39, AC-40, AC-56, AC-67. Depends on: T23.3.

- [!] **PROJECT: T23.5 — Design option F, and review and approve it with the `/spec:*` commands** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Run `/refactor:modules-design`. Commit.
    - AC-42: the frontmatter checks pass, `.adr-list` names the ADR, the index is regenerated, the five H4s are present, and Type forwards is `none`, matching `## Moves`.
    - AC-65: `#### Measurement targets` restates `Ca … = 10` unchanged.
    - AC-40: `/spec:review design`, then `/spec:approve design` (the ADR becomes `Accepted`); `/spec:status` reports the ADR statuses.
    - Commit.
  - Acceptance: each item holds.
  - Traces to: FR-22; NFR-4; AC-40, AC-42, AC-65. Depends on: T23.4.

- [!] **PROJECT: T23.6 — Write option F's tasks, and review, approve, gear and show-me it** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Run `/refactor:modules-tasks`. Commit.
    - AC-53: its last line is the next-step line.
    - The file holds six `PROJECT` tasks and one `DOC` task, as the option F worked example states.
    - AC-40: `/spec:review tasks`, then `/spec:approve tasks`; `/spec:status` reports task progress and names the hand-off with the `/refactor:modules-check` detour.
    - `/spec:gear` reports `review-before`.
    - `/spec:show-me` runs with no error that a feature spec would not give (NFR-4), and `show_me_facts.cs`'s ledger counts the seven tasks by tag: six `PROJECT` and one `DOC`, none `untagged`. Delete the ledger afterwards.
    - `/spec:ralph-implement` (NFR-4, start-up and gear handshake only: its Step 1 stop comes before it resolves the route, and the full hand-off is shown by `/spec:implement` in T23.7): `touch RALPH_STOP`, then run it with a count of `1`. It sets the `review-after` gear in Step 0 (give a reason when asked), and stops at Step 1's STOP-file check with its summary, `Tasks completed this run: 0`, and no error that a feature spec would not give. Then remove `RALPH_STOP`, the spec's `.current-gear` and the gear pointer line it added to `PROMPT.md`, confirm that `/spec:gear` reports `review-before` again, and that `git status --porcelain` is the same as just before the ralph run.
    - Commit.
  - Acceptance: each item holds.
  - Traces to: FR-23; NFR-4; AC-40, AC-53. Depends on: T23.5.

- [!] **PROJECT: T23.7 — Implement option F in full (O-2), then check it: AC-45 and AC-54** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - Bring the database containers up with `/test-infra:run-tests` (it discovers the container runtime).
    - Run `/spec:implement` on the scratch spec until every task of its `tasks.md` is done (the six reference removals and the `DOC` task), each committed as `/spec:implement` commits it, with the affected outbox test projects passing against their databases. This shows NFR-4's hand-off by a full implementation run.
    - Run `/refactor:modules-check`. AC-59: the API diff run and the measurement into `after.json` ran with no permission prompt. AC-45:
      - `after.json` and `check.md` are written.
      - `## Comparison` shows `…DependencyInjection` Ca 16 → 10.
      - Every target is `MET`.
      - There is no MS-1…MS-8 finding.
      - `/refactor:smells` is invoked with the same argument.
    - AC-54:
      - With a range scope `{sha}..HEAD` (`{sha}` as in the NFR-4 item below), `## Inputs` has the range caveat.
      - With the paths scope `tests/`, `api-candidates.json` is not rewritten (check its mtime), `/refactor:smells` receives `tests/`, and `## Inputs` holds the MS-8 caveat line.
      - The ordering clause (in a run with findings, `check.md` first, smells second, the scheduling question last) needs findings, which option F does not give (AC-45), so it is T23.8's.
    - NFR-4: run `/spec:review code --base={sha}`, where `{sha}` is the implementation-branch commit that `scratch/0039-e2e` was cut from in T23.2, so the diff holds only option F's changes. It completes, and grades the diff against the modules spec's `requirements.md`, ADR and `tasks.md`, with no error that a feature spec would not give.
    - Commit the state.
  - Acceptance: each item holds.
  - Traces to: ADR 0096 step 11 items 2 and 5 (AC-54); FR-24, FR-25; NFR-4; AC-45, AC-54. Depends on: T23.6; Docker or another container runtime that `/test-infra:run-tests` can find.

- [!] **PROJECT: T23.8 — Check AC-47's ten synthetic changes, one at a time** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: for each change, branch from T23.7's last commit (`git switch -c scratch/0039-ac47-{n} {sha}`), commit the change, run check, confirm the named finding, return with `git checkout scratch/0039-e2e`, and delete the branch (S6). The changes:
    - MS-1: the attribute added.
    - MS-2: an internal type made public.
    - MS-3: a reference added from a carded module to one that its card's Allowed dependencies does not name. In this run, also confirm AC-54's ordering clause (if `/refactor:smells` reports nothing on this state, also commit a change it reports): `check.md` is written first, `/refactor:smells` runs second, and the scheduling question comes last.
    - MS-4: a cycle added.
    - MS-5: an edge where I(B) > I(A), with no card for A.
    - MS-6: a test still constructs a type made internal.
    - MS-7: a namespace changed, which reads as a namespace change of Kind `public API change`.
    - MS-8, three times: an interface method with no modifier deleted; an abstract member added; a multi-line signature changed.
  - Acceptance: each run produces at least its named finding.
  - Traces to: ADR 0096 step 11 items 4 and 5; FR-25; AC-47, AC-54. Depends on: T23.7.

- [!] **PROJECT: T23.9 — Run the hide-`OutboxProducerMediator`2` chain: AC-41, AC-43 and AC-44** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - On `scratch/0039-hide-opm`, branched from the implementation branch, run suggest with "hide ``OutboxProducerMediator`2`` behind the command processor facade", then evaluate.
    - AC-41: `## Tests that pin implementation` lists the record's count of files (131 expected) in one retargeting group, grouped by test project, with `CommandProcessorBuilder` as the facade or the design-gap line. With the gap, the verdict is not `GO`.
    - Approve. On `NO-GO` or `RESHAPE`, approve against the verdict.
    - Run design and `/spec:approve design`, then tasks.
    - AC-43: each pinned path appears in exactly one task; every such task precedes the task that narrows visibility; every task opens with a tag; every `TEST + IMPLEMENT` task carries `/tdd:test-first` and the ⛔ line.
    - AC-44: the cards' Ports list `IAmAnOutbox` and not ``OutboxProducerMediator`2``, and no task introduces a double of it.
    - AC-67: `requirements.md` declares exactly one FR for the retargeting group.
  - Acceptance: each item holds. A count other than 131 is recorded for T23.12 (ADR 0095 step 6 item 6).
  - Traces to: ADR 0095 step 6 item 6; FR-18, FR-23; AC-41, AC-43, AC-44, AC-67. Depends on: T23.8.

- [!] **PROJECT: T23.10 — Delete the scratch branches and restore the working state** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do: `git checkout {implementation branch}`; `git branch -D` every `scratch/0039-*` branch; confirm that `specs/.current-spec` names `0039-refactor-modules`, that no `specs/0041-*` directory exists, and that `git status --porcelain` is empty. Remove `.work/modules` with the allowed rule if you wish, and leave `.work/.gitignore`.
  - Traces to: S6; NFR-3, NFR-11. Depends on: T23.9.

- [!] **PROJECT: T23.11 — Run the final repository checks before the PR** <!-- RALPH-SKIPPED: unrecognised task shape (PROJECT hand verification), needs /spec:implement -->
  - Do:
    - S1: all seven scripts are green.
    - AC-57:
      - `git diff --name-status $(git merge-base HEAD master) -- .claude` shows `M` only for the five NFR-4 files: `approvals.md`, `spec_text_tests.cs`, the refactor README, `.claude/commands/README.md` and `settings.json`.
      - No `.md` command file in the five command directories shows `M` or `D`, except the refactor README.
      - Every `A` line is one of the seven commands, the four scripts, the flow definition, or a fixture.
      - No diff removes an existing registration, row or section.
      - `git diff --stat … -- .claude/commands/spec/` lists only `spec_text_tests.cs`, and `new.md` is unchanged.
    - AC-63: `git diff --stat $(git merge-base HEAD master) -- src tests Brighter.slnx` is empty.
    - AC-1: list `.claude/commands/refactor/`, check each command file's front matter, and check the `.claude/commands/README.md` entry.
    - AC-59: the `settings.json` diff is exactly three entries. The prompts were checked by hand in T6.3 and T20.1, and in the commands' real invocations in T12.5 (evaluate), T15.1 (survey, suggest and the `rm`), T21.7 (check), T23.3 and T23.7.
    - NFR-6 and S9:
      - `git ls-files -s` shows `100644` for the four scripts.
      - None starts with `#!`.
      - `grep -n '#:package'` over them prints exactly one line, `#:package Microsoft.CodeAnalysis.CSharp` with no `@` version, in `modules_api_diff.cs`. It prints nothing for `modules_measure.cs` or either test script (S9's exception, from T25.1 on).
    - S8: `git ls-files -- '*.csproj' '*.props'` equals T0.1's snapshot.
    - The root `.gitignore` and `.gitattributes` are unchanged.
  - **Note**: ADR 0097 amends S9, so the `#:package` check names the API diff script's one directive instead of expecting none.
  - Acceptance: all checks hold. No release-notes task is added, following the spec 0037 and 0040 precedent.
  - Traces to: ADR 0093 step 13 item 5; ADR 0094 step 12; ADR 0096 step 11 item 7; FR-3, FR-27; NFR-4, NFR-6, NFR-11; AC-1, AC-57, AC-59, AC-63. Depends on: T23.10.

- [!] **DOC: T23.12 — Amend the requirements' drifted current-tree figures to the measured values** <!-- RALPH-SKIPPED: depends on the drift measurements of T23.1 and T23.9, which are hand verifications not yet run -->
  - Do:
    - Only when T23.1 or T23.9 recorded a drift, edit `specs/0039-refactor-modules/requirements.md` on the implementation branch. Update every occurrence of the drifted figure consistently: the Problem Statement, FR-11's example, FR-18's example, AC-17, AC-41 and AC-43, as applicable.
    - Add a line under *Additional Context* → *Measured against #4659* citing the measuring commit.
    - Leave the ADRs unchanged.
    - When there is no drift, tick with no edit.
  - Traces to: owner decision 3; ADR 0093 *Risks* (drift); ADR 0095 step 6 item 6; AC-17, AC-41. Depends on: T23.11.

## Phase 25 — The API diff reads Roslyn syntax trees (ADR 0097)

*ADR 0097 steps 2–8. Step 1 is this phase together with the amendments to this list. Depends on T18.11. Runs before every open `PROJECT` hand verification of check (T21.7 and T21.8, and Phase 23, which depend on T25.31). T19.15 and T20.1, which run the API diff's test script and the script itself, hold whichever script runs, so they may run either side of Phase 25. Phase 25 comes first so that no hand verification of check verifies the lexer-based script or the old P6; T25.32, which changes no script, may run after those verifications. Runs before Phase 24: of Phase 24's tasks, those that touch `modules_api_diff.cs` depend on T25.28, those that touch `modules_api_diff_tests.cs` depend on T25.29, and each of those also depends on T25.32, so that its overlap check comes first. S11 stops applying to the API diff script at T25.14. Each task's red rows turn green in its own commit, so the phase adds no Known red window. Every new case directory has `base/src/…`, `head/src/…`, a hand-written `baseline.json` that lists each type the case changes as public and unmarked, and a `README.md` with the expected candidates in a ```` ```json ```` block, plus a ```` ```warnings ```` block from T25.25 on. S7 and S8 apply to every fixture commit.*

- [x] **STRUCTURAL: T25.1 — Reference `Microsoft.CodeAnalysis.CSharp` through a version-less `#:package` directive, with no caller**
  - Do:
    - At the very top of `.claude/commands/refactor/modules_api_diff.cs`, before `#nullable enable`, add `#:package Microsoft.CodeAnalysis.CSharp` with no version. Add `using Microsoft.CodeAnalysis;` and `using Microsoft.CodeAnalysis.CSharp;` beside the existing usings (`:3-7`). Nothing calls Roslyn yet.
    - Cold restore (K15, K17): run `NUGET_PACKAGES={session scratchpad}/nuget-cold dotnet run .claude/commands/refactor/modules_api_diff_tests.cs` once, with the network on, from an empty `nuget-cold` directory. The `api-diff-runs` pre-check (`modules_api_diff_tests.cs:23-27`, `PreCheckFailures` at `:849-860`) must not report `standard output is not empty`. `{scratchpad}/nuget-cold/microsoft.codeanalysis.csharp/` must hold exactly one version, the one `Directory.Packages.props` pins.
    - The cold run must restore. `dotnet run` reuses a file-based app's cached build when its inputs are unchanged, so make it the first run after the edit to the directive, before any S1 run. If `{scratchpad}/nuget-cold/microsoft.codeanalysis.csharp/` is absent after it, the API diff script's restore was skipped: run `dotnet clean .claude/commands/refactor/modules_api_diff.cs`, empty `nuget-cold`, and repeat.
    - If the cold restore writes to standard output, make the pre-check run `dotnet build {apiDiffPath}` through `ArgumentList` before its `dotnet run`, so that every later row starts warm, and repeat the cold run. Make no other change to the test script.
  - Acceptance:
    - S1 is green, and `modules_api_diff_tests.cs` passes its 72 rows: the pre-check and 71 `Row` calls.
    - Before the `refactor:` commit, `git diff HEAD -- .claude/settings.json Directory.Packages.props src/Paramore.Brighter.Analyzer/` is empty (NFR-6, AC-59).
    - `modules_measure.cs` and both test scripts still have no `#:package` (S9).
    - One `refactor:` commit.
  - Traces to: ADR 0097 step 2, *Why a version-less `#:package` directive*, *Where each type is touched* (directives row), *Risks and Mitigations* (restore output, central package management); C-8 (API diff half: the package at the pinned version, and no other); NFR-8 (one restore); NFR-6, AC-59 (the entry at `.claude/settings.json:45` is unchanged). Depends on: T18.11.

- [x] **STRUCTURAL: T25.2 — `MemberSurface` stores its kind and name, signature and abstractness, and `SurfaceComparer` reads them**
  - Do:
    - Give `MemberSurface` (`:760-771`) the fields `KindAndName`, `Signature` (stored, replacing the computed property at `:765`) and `IsAbstract`.
    - Make `SurfaceScanner` fill them from today's values: `KindAndName` from `SurfaceComparer.KindAndName(key)` (`:991-996`), made `internal` so that the scanner can call it (T25.14 deletes it), `Signature` from what the computed property returns today, and `IsAbstract` from `IsAbstractIn(owner.IsInterface)` (`:767-768`), with the owning type's `IsInterface` as `SurfaceComparer` passes it today (`:983`). Every value is therefore unchanged.
    - Make `SurfaceComparer` read `member.KindAndName` instead of `KindAndName(key)`, and `member.IsAbstract` instead of `IsAbstractIn` (`:983`).
  - Acceptance:
    - S1 is green, with every row unchanged.
    - `git diff HEAD -- .claude/commands/refactor/modules_api_diff_tests.cs .claude/test-fixtures/` is empty.
    - One `refactor:` commit.
  - Traces to: ADR 0097 step 3 (`MemberSurface`'s new fields, which `SurfaceScanner` fills until T25.14 deletes it), *Key Components* (`MemberSurface`, `SurfaceComparer`); FR-25 (MS-8). Depends on: T25.1.

- [x] **TEST + IMPLEMENT: T25.3 — The API diff reads every file as a Roslyn syntax tree under the empty symbol set, and every existing case keeps its keys with texts re-pinned to the printer's form**
  - **USE COMMAND**: `/tdd:test-first when every existing API diff case README is re-pinned to ADR 0097's normalised texts the script should read each file with Roslyn syntax trees under the empty symbol set and every existing row should pass with its keys unchanged`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (every existing case row; no new row); the README of every existing case under `.claude/test-fixtures/modules-api-diff/` (re-pinned)
  - Test should verify:
    - Every key that an existing README pins is unchanged. AC-47's three cases keep `method Spin(int)`, `method Reset()` and `method Turn(int,IDictionary<string,int>)`. `primary-constructor` keeps its kinds, because a primary constructor's modifiers are `public` in a type that is not abstract.
    - Every `before` and `after` member text, and every type-level text, is re-pinned to ADR 0097 *Member text* (steps 1–6 and its table) and *Type-level texts*. No text ends with `;`. Examples: `void Spin(int times);` → `void Spin(int times)`; `public abstract void Reset();` → `public abstract void Reset()`; `public event System.EventHandler Changed;` → `public event System.EventHandler Changed`; `Red=1` → `Red = 1`; `public(int a, int b)Pair(int x)` → `public (int a, int b) Pair(int x)`; `public static Money operator>>>(Money a, int b)` → `public static Money operator >>>(Money a, int b)`; `public void Open(bool on=1<2, int limit=0)` → `public void Open(bool on = 1 < 2, int limit = 0)`; `<T> where T:class, new()` → `<T> where T : class, new()`.
    - The rows ADR 0097 *The acceptance suite* names as most affected are re-pinned: `interface-member-removed`, `interface-member-added`, `abstract-member-added`, `untracked`, `range`, `paths`, `property-field-event-removed`, `default-value-comparison`, `enum-members`, `tuple-return`, `tuple-parameter`, `tuple-in-generic`, `delegate-tuple-return`, `conversion-target-pairing`, `operator-keys`, `operator-greater-than` and `type-header`. Any other README whose text differs from the form is re-pinned too.
    - `noise` still gives `"candidates":[]`. The string default value `"old, default"` → `"new default"` stays blanked to `"…"`.
    - `if-directive` keeps its expected line. Under the empty symbol set the `#else` branch is read, so `method Turn(long)` and `method Turn(long,bool)` still pair. Its README prose is rewritten in T25.16.
  - **Expected red**: write the re-pinned texts by hand from the rules, then run the test script against today's lexer before writing any code. Each re-pinned row FAILs with `expected candidates … got …`, and the old lexer text, such as `void Spin(int times);`, appears on the `got` side. Rows whose README needed no change stay green. The hand-derived texts stay in the READMEs while the code is written; they are not edited to match the printer.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `DeclarationText`: `MemberText` and `Signature` by steps 1–6, with every field and property initialiser removed (T25.4 adds the `const` exception) and the body, expression body, constructor initialiser and trailing `;` removed. Add `HeaderParts` (type-parameter list, constraint clauses, delegate signature), `BaseEntry` (the base type alone, without primary-constructor arguments) and `ParameterType`: compact, with attributes, names and defaults dropped; `ref`/`out`/`in`/`params`/`this`/`scoped`/`ref readonly` kept; tuple element names dropped at every depth; array ranks and pointer and nullable markers kept; one space only between two words. `Signature` prints the declaration without its own modifier list. Accessor modifiers and `ref readonly` on a return type stay.
    - Convert `MemberKey` (`:1811-2049`) to a record in place, with `Key`, `KindAndName`, `IsQualified` and `Of(declaration)`. Build every row of ADR 0097 *Member keys* except the static constructor (T25.11) and extension blocks (T25.28). Keep its token-based static members for `SurfaceScanner` until T25.14.
    - Add `SurfaceReader.ReadWholeTypes(files, readBase, readHead, filter)`. It reads ADR 0096's files (the changed and untracked files, plus every baseline declaration path of each touched type, on both sides, with generated files skipped) through `ScopeFiles.BaseText`/`HeadText`. It parses each file once per side with no preprocessor symbols, which is one empty symbol set. It walks block and file-scoped namespaces, types (with `record class` read as `record` and `record struct` as itself) and nested types (`Outer+Inner`, with arity). It reads members: methods, constructors, the finaliser (`method Finalize()`), primary-constructor parameter lists, properties, indexers, fields (one member per declarator), field-like events (one per declarator; accessor events are T25.6's), operators, conversions and enum members. It merges a type's declarations by P2, keeps the earliest of two members with one key by P3, and places the type by P4. Locations follow ADR 0097 *Locations*. Obsolete-as-error follows *Abstractness, public API and obsolete-as-error*. Extension blocks are skipped until T25.28.
    - Make `SurfaceReader` fill `MemberSurface`'s stored `KindAndName`, `Signature` and `IsAbstract` (T25.2) from syntax. A member is abstract when it carries `abstract`, or when it is an interface method, property, indexer or event with no body that is not `static`. A primary constructor's modifiers are `public` (T25.13 adds `protected`). A qualified declaration is never public API. `SurfaceScanner` keeps filling them from its own values until T25.14.
    - Switch the entry point (`:25-26`) from `SurfaceScanner.ScanWholeTypes` to `SurfaceReader.ReadWholeTypes`.
    - Add no process call. If one were needed, it would follow `comment_census.cs`'s `ArgumentList` pattern.
  - **⛔ OWNER REVIEW OF THE RE-PINNED TEXTS — STOP HERE whatever the gear, after implementing and before the `feat:` commit** (K18; CLAUDE.md's stop-and-ask rule, which holds in `review-after` too):
    - Run the test script. List every README line where the printer's text differs from the hand-derived text, as pairs of hand text and printer text, with the case and the ADR 0097 rule each one falls under. List also every row that is green, to show which hand texts the printer matched.
    - Wait for the owner's ruling on each difference. A difference that is a `NormalizeWhitespace` quirk ADR 0097 accepts, such as `string? )`, is re-pinned to the printer's text. A printer output that breaks a rule is fixed in the code, never in the README. A hand text that misapplies the rules is corrected to the rule's form, as the owner rules.
    - Commit only when every row is green and every difference has been ruled.
  - Traces to: ADR 0097 step 3, *Member keys*, *Member text*, *Type-level texts*, *Abstractness, public API and obsolete-as-error*, *Locations*, *String and character literals*, *What one symbol set yields* (P2–P4 under one set), *The acceptance suite* (keys stay; texts are re-pinned), *Key Components* (`SurfaceReader`, `MemberKey`, `DeclarationText`, `MemberSurface`, `SurfaceComparer`); C-8 (keys and texts come from the syntax tree, with no compilation, semantic model or project evaluation); FR-25 (MS-8); AC-47 (three cases keep their keys). Depends on: T25.2.

- [x] **TEST + IMPLEMENT: T25.4 — A `const` field's value is part of its text, and no other field initialiser is**
  - **USE COMMAND**: `/tdd:test-first when a public const int changes from 5 to 6 a plain field gains an initialiser a string const changes and a static readonly value changes it should report one member-signature-changed for field Max and nothing else`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `const-field-values`); case `const-field-values` (new)
  - Test should verify: in one unmarked public class, `public const int Max = 5` → `6`; `public int Plain;` gains `= 1`; `public const string Name = "a"` → `"b"`; `public static readonly int Ro = 1` → `2`. The result is exactly one `member-signature-changed` for `field Max`, from `public const int Max = 5` to `public const int Max = 6`, and nothing else (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL const-field-values: expected candidates {…"member":"field Max"…}, got ` with nothing after `got`, because T25.3 removes every field initialiser.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `DeclarationText` step 2, keep a field's `= value` when the field carries `const`. Every other field and property initialiser stays removed, and step 4 still blanks the string constant to `"…"`.
  - Traces to: ADR 0097 *Member text* (step 2; field row), *String and character literals*, *The acceptance suite* (`const-field-values`); bugfix 0068 *Evidence*; FR-25 (MS-8). Depends on: T25.3.

- [x] **TEST + IMPLEMENT: T25.5 — Each declarator of a multi-declarator field is its own member**
  - **USE COMMAND**: `/tdd:test-first when public const int A = 1, B = 2; becomes public const int A = 1; and public int C, D; becomes public int D; it should report member-removed for field B and field C`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `field-declarators`); case `field-declarators` (new)
  - Test should verify: exactly two `member-removed` candidates, in this order: `field B` with text `public const int B = 2`, and `field C` with text `public int C`. Each has the base line of its declaration, which every declarator shares (ADR 0097 *Locations*).
  - **Expected red**: none on arrival. T25.3 reads one member per declarator, and T25.4 keeps the `const` value. See Characterise.
  - **Characterise**: named mutation: in `SurfaceReader`, read only the first declarator of each field declaration. The row must fail, because `field B` is missing. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3 and T25.4, unless the row exposes a defect.
  - Traces to: ADR 0097 *Member keys* (field row), *Member text* (field row), *Locations*, *The acceptance suite* (`field-declarators`); bugfix 0068; FR-25 (MS-8). Depends on: T25.4.

- [x] **TEST + IMPLEMENT: T25.6 — Each declarator of a field-like event is its own member, and an accessor event reads as the field-like form**
  - **USE COMMAND**: `/tdd:test-first when public event Action A, B; becomes public event Action B; and field-like event E is rewritten with add and remove accessors it should report one member-removed for event A and nothing for E`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `event-declarators`); case `event-declarators` (new)
  - Test should verify: exactly one `member-removed`, for `event A`, with text `public event Action A`, and no candidate for `event E` (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL event-declarators: expected candidates {event A}, got {event A|event E}`, because T25.3 reads field-like events only, so the head's accessor event `E` is missing.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read an accessor event as one member `event Name`. Its text is modifiers, `event`, type and name, with the accessor list removed, so it equals the field-like form.
  - Traces to: ADR 0097 *Member keys* (event row), *Member text* (event row), *The acceptance suite* (`event-declarators`); bugfix 0068 *Scope Notes*; FR-25 (MS-8). Depends on: T25.5.

- [x] **TEST + IMPLEMENT: T25.7 — A static field added to an interface is not an abstract addition**
  - **USE COMMAND**: `/tdd:test-first when public static int X; is added to an unmarked public interface there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `interface-static-field`); case `interface-static-field` (new)
  - Test should verify: `"candidates":[]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival. T25.3's abstract rule covers only bodiless interface methods, properties, indexers and events that are not `static`. See Characterise.
  - **Characterise**: named mutation: in `SurfaceReader`'s abstract rule, where it fills `MemberSurface.IsAbstract`, treat every bodiless interface member as abstract, whatever its kind and whether it is `static` (the lexer-era `IsAbstractIn`). The row must fail with a `member-added-abstract` for `field X`. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3, unless the row exposes a defect.
  - Traces to: ADR 0097 *Abstractness, public API and obsolete-as-error* (an interface field or constant is never abstract), *The acceptance suite* (`interface-static-field`); bugfix 0068 *Scope Notes*; FR-25 (MS-8). Depends on: T25.6.

- [x] **TEST + IMPLEMENT: T25.8 — Giving an interface method a default implementation gives no candidate**
  - **USE COMMAND**: `/tdd:test-first when int M(); becomes int M() => 5; in an unmarked public interface there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `default-interface-implementation`); case `default-interface-implementation` (new)
  - Test should verify: `"candidates":[]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival. T25.3 removes the body and the trailing `;`, so both texts read `int M()`. See Characterise.
  - **Characterise**: named mutation: in `DeclarationText` step 2, keep the expression body. The row must fail with a `member-signature-changed` for `method M()`. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3, unless the row exposes a defect.
  - Traces to: ADR 0097 *Member text* (step 2; interface method row), *Why no member text ends with `;`*, *The acceptance suite* (`default-interface-implementation`); bugfix 0068 *Scope Notes*; FR-25 (MS-8). Depends on: T25.7.

- [x] **TEST + IMPLEMENT: T25.9 — An array parameter keeps its `[]` in the key, so overloads that differ only by an array do not collide**
  - **USE COMMAND**: `/tdd:test-first when a class declares Fill(string items) and Fill(string[] items) and the head removes the array overload it should report one member-removed for method Fill(string[])`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `array-parameter`); case `array-parameter` (new)
  - Test should verify: exactly one `member-removed`, for `method Fill(string[])` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival. T25.3's compact parameter type keeps array ranks. See Characterise.
  - **Characterise**: named mutation: in `DeclarationText.ParameterType`, write an array type as its element type alone. Both overloads then key as `method Fill(string)`, and the row must fail. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3, unless the row exposes a defect.
  - Traces to: ADR 0097 *Member keys* (`Types`: array ranks kept), *The acceptance suite* (`array-parameter`); bugfix 0067 *Fix*, older defect 1; FR-25 (MS-8). Depends on: T25.8.

- [x] **TEST + IMPLEMENT: T25.10 — Narrowing a method that returns a tuple is only a modifier change**
  - **USE COMMAND**: `/tdd:test-first when public (int, int) Pair() becomes internal (int, int) Pair() it should report one member-modifiers-changed and no member-signature-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `tuple-first-narrowing`); case `tuple-first-narrowing` (new)
  - Test should verify: exactly one `member-modifiers-changed` for `method Pair()`, from `public (int, int) Pair()` to `internal (int, int) Pair()`, and no `member-signature-changed` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival. T25.3 builds the signature from syntax without the modifier list. See Characterise.
  - **Characterise**: named mutation: build `MemberSurface.Signature` from `DeclarationText.MemberText`, so that the modifier list is kept. The row must fail with an extra `member-signature-changed`. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3, unless the row exposes a defect.
  - Traces to: ADR 0097 *Member text* (modifiers and signature paragraph), *The acceptance suite* (`tuple-first-narrowing`); bugfix 0067 *Fix*, older defect 2; FR-25 (MS-8). Depends on: T25.9.

- [x] **TEST + IMPLEMENT: T25.11 — A static constructor has its own key and is never public API**
  - **USE COMMAND**: `/tdd:test-first when a public class declares static Widget() before public Widget() and the head removes public Widget() and a public interface removes static IWidget() it should report one member-removed for ctor .ctor() of the class and nothing for ctor .cctor()`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `static-constructor`); case `static-constructor` (new)
  - Test should verify: exactly one `member-removed`, for `ctor .ctor()` of the class, with text `public Widget()`. Nothing is reported for `ctor .cctor()` of either type (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL static-constructor: expected candidates {…Widget…"ctor .ctor()"…}, got {…IWidget…"ctor .ctor()"…}`. T25.3 keys both constructors `ctor .ctor()`, so P3 keeps the class's earlier `static Widget()` and the removal is hidden. The interface's `static IWidget()`, which has no access modifier, is public by the interface rule.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: key a static constructor `ctor .cctor()`, with kind and name `ctor .cctor`. Make a static constructor and a finaliser never public API, in a class or in an interface.
  - Traces to: ADR 0097 *Member keys* (static constructor and finaliser rows; the paragraph on keys of their own under P3), *Abstractness, public API and obsolete-as-error* (public API additions), *The acceptance suite* (`static-constructor`); FR-25 (MS-8). Depends on: T25.10.

- [x] **TEST + IMPLEMENT: T25.12 — Narrowing an accessor or removing `ref readonly` changes the signature, not the modifiers**
  - **USE COMMAND**: `/tdd:test-first when public int Count { get; set; } becomes public int Count { get; private set; } and public ref readonly int P becomes public int P it should report one member-signature-changed for each and no member-modifiers-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `accessor-narrowing`); case `accessor-narrowing` (new)
  - Test should verify: exactly two candidates, both `member-signature-changed`: `property Count`, from `public int Count { get; set; }` to `public int Count { get; private set; }`, and `property P`, whose `before` carries `ref readonly` and whose `after` does not. Each property's accessor list is written as *Member text* states. There is no `member-modifiers-changed` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival. T25.3's signature keeps accessor modifiers and the `ref readonly` of a return type. See Characterise.
  - **Characterise**: named mutation: in `DeclarationText.Signature`, also remove accessor modifiers and the `ref`/`readonly` of a ref return type. The row must fail with no candidate for either property. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.3, unless the row exposes a defect.
  - Traces to: ADR 0097 *Member text* (property row; modifiers and signature paragraph), *The acceptance suite* (`accessor-narrowing`); FR-25 (MS-8). Depends on: T25.11.

- [x] **TEST + IMPLEMENT: T25.13 — Making a type with a primary constructor abstract also changes the constructor's modifiers**
  - **USE COMMAND**: `/tdd:test-first when public class Account(int id) gains abstract it should report type-modifiers-changed from class Account to abstract class Account and member-modifiers-changed for ctor .ctor(int) whose before and after are both (int id)`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `abstract-primary-constructor`); case `abstract-primary-constructor` (new)
  - Test should verify: exactly two candidates on `Acme.Account`: one `type-modifiers-changed`, from `class Account` to `abstract class Account`, and one `member-modifiers-changed` for `ctor .ctor(int)`, whose `before` and `after` are both `(int id)`, located at the line of the `(` (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL abstract-primary-constructor: expected candidates {type-modifiers-changed|member-modifiers-changed}, got {type-modifiers-changed}`, because T25.3 always gives a primary constructor `public`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: give a primary constructor the modifiers `protected` when the type's modifiers, merged over its declarations by P2 under the same symbol set, include `abstract`, and `public` otherwise.
  - Traces to: ADR 0097 *Member text* (primary constructor modifiers), *Abstractness, public API and obsolete-as-error* (primary constructor), *How the two sides are compared* (the primary-constructor exception to "never merge"), *The acceptance suite* (`abstract-primary-constructor`); FR-25 (MS-8). Depends on: T25.12.

- [x] **STRUCTURAL: T25.14 — Delete the lexer copy and the token scanner, which nothing calls now**
  - Do: from `modules_api_diff.cs`, delete `Token`, `DocBlock`, `LexedFile`, `CSharpLexer`, `SurfaceScanner`, `DirectiveBranches`, `MemberName` and `MemberKey`'s token-based static members. Also delete each member that only those types called: `MemberSurface.IsAbstractIn` and `HasBody`, and `SurfaceComparer.KindAndName(string)` and `ParameterListStart`. Keep `Warning`, which T25.25 changes.
  - Acceptance:
    - S1 is green, with every row unchanged.
    - `grep -nE 'CSharpLexer|SurfaceScanner|DirectiveBranches|MemberName|LexedFile|DocBlock|record Token' .claude/commands/refactor/modules_api_diff.cs` prints nothing.
    - `git diff HEAD -- .claude/commands/refactor/modules_measure.cs` is empty.
    - One `refactor:` commit. S11 no longer applies to `modules_api_diff.cs` from this commit on.
  - Traces to: ADR 0097 step 4, *Where each type is touched* (removed row), *Positive* (the 1,100-odd lines leave; S11 retires for this script); C-8 (no hand-written parsing rules). Depends on: T25.13.

- [x] **TEST + IMPLEMENT: T25.15 — The candidate file is schema version 2, and every candidate ends with `conditions`**
  - **USE COMMAND**: `/tdd:test-first when the API diff script writes its candidate file schema_version should be 2 and every candidate line should end with conditions after head, null for code without if directives`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `empty-scope`, whose expected header becomes `"schema_version": 2` at `:539`; every case row; row `range`); every case README
  - Test should verify:
    - `empty-scope`'s file reads `"schema_version": 2`, with the layout otherwise unchanged.
    - Every expected candidate line in every README gains `"conditions":null` as its last field, after `head`. That covers the thirty-three existing cases, including `if-directive` for now, and T25.4–T25.13's ten cases.
  - **Expected red**: `FAIL empty-scope: expected the candidate file …"schema_version": 2…`, `FAIL range: with --head: expected candidates …`, and `FAIL {case}: expected candidates …,"conditions":null}…` for every case row whose README holds a candidate. Cases with `"candidates":[]` stay green.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Give `ApiCandidate` (`:758`) a `Conditions` field (`IReadOnlyList<string>?`), which is `null` everywhere until T25.16.
    - In `CandidateWriter` (`:293-359`), set `SCHEMA_VERSION` (`:296`) to `2` and write `conditions` last: `null`, or a JSON array of strings.
    - Move the candidate sort from `SurfaceComparer.Compare` (`:879-881`) into `CandidateWriter`: by `type`, `member` and `kind`, then by `conditions` (`null` first, then the entries joined with `,`, ordinally), then `before`, then `after` (each ordinal, `null` first). No row distinguishes these tie-breaks; ADR 0097 *The acceptance suite* rests them on the ordinal sort rule.
  - Traces to: ADR 0097 step 5 (schema version, `conditions`, tie-breaks), *How the two sides are compared* (C3 for code without `#if`; the field's place and the sort), *Why the candidate file moves to schema version 2*, *The acceptance suite* (conditions are pinned), *Key Components* (`ApiCandidate`, `CandidateWriter`); FR-25 (MS-8); FR-16 (the field check classifies with). Depends on: T25.14.

- [x] **TEST + IMPLEMENT: T25.16 — Each type is compared once per `#if` symbol set, and a candidate names the symbol sets it holds under**
  - **USE COMMAND**: `/tdd:test-first when the if-directive case's member differs between the NET8_0_OR_GREATER branch and the else branch and only the else branch changes it should report one member-signature-changed with conditions ["!NET8_0_OR_GREATER"]`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive`); case `if-directive` (README prose and expected line re-pinned)
  - Test should verify:
    - The README's prose explains per symbol set: the file names `NET8_0_OR_GREATER`. Under that symbol set both sides read `Turn(int speed)`, so there is no candidate. Under the empty set, `method Turn(long)` and `method Turn(long,bool)` pair by ADR 0096's rule.
    - The expected line is exactly `{"kind":"member-signature-changed","type":"Acme.Sprocket","member":"method Turn(long)","before":"public void Turn(long speed)","after":"public void Turn(long speed, bool fast)","base":{"path":"src/Acme/Sprocket.cs","line":11},"head":{"path":"src/Acme/Sprocket.cs","line":11},"conditions":["!NET8_0_OR_GREATER"]}`.
    - Every other row still has `"conditions":null` (C3).
  - **Expected red**: `FAIL if-directive: expected candidates …"conditions":["!NET8_0_OR_GREATER"]}, got …"conditions":null}`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Implement what the `if-directive` row needs, plus the two of K19's decisions that fall to this task (`NotInBaseline` under any symbol set, and `#define`/`#undef`, which needs no code). Three rules are held back so that later rows start red: symbols named only in inactive directives (T25.23), a type absent under a symbol set (P1, T25.22), and merging equal candidates across symbol sets (C2, T25.24).
    - Add `SymbolSets.ForFile(path, baseText, headText)`. S1: parse each side with no symbols, and collect every identifier in the condition of every active `#if` and `#elif` directive (`DirectiveTriviaSyntax.IsActive` true), excluding `true` and `false`. T25.23 adds inactive directives. A file present on one side only takes its symbols from that side. S2: parse under every subset of the file's `S`.
    - Add `SymbolSets.ForType(universe)`: U1 is the union over the type's files on both sides; S4 uses every subset; S6 orders the sets by size, then by their symbols joined ordinally, with the empty set first. S5's bound is T25.25's. Until then, every subset is used at any size.
    - In `SurfaceReader`, build each type's surface per side and per symbol set from each file's tree under the set's intersection with that file's `S`, by P2, P3 and P4. Flags and modifiers are read per declaration under each set, because each set's tree holds only that set's declarations. A primary constructor reads the P2-merged type modifiers under the same set. A type with no declaration at all on one side is compared as absent there, as today (`type-removed` and the other existing rows). Until T25.22, a symbol set under which the type has no declaration on a side that declares it under another of its sets is left out of that type's comparison.
    - A `#define` or `#undef` in a file applies in every parse of it. Roslyn's parser does this, so nothing is added (K19).
    - In the entry point (`:21-29`), compare per type and per symbol set by ADR 0096's unchanged rules (C1).
    - Add `ConditionMerger.Merge(perSetCandidates, symbolSets)`. C3 gives `null` when the type has a single symbol set. Otherwise C4 gives the candidate the one entry of the set it arises under, naming every symbol of `U` in ordinal order, joined with `+`, with `!` before undefined symbols. Until T25.24, a candidate that arises under several sets is written once per set.
    - Make `SurfaceComparer.NotInBaseline` list a type that is public at the scope base under any of its symbol sets. No row tells this apart from the empty set alone (K19).
  - Traces to: ADR 0097 step 5, *Which `#if` branches are read* (S1, S2 up to four symbols, U1, S4, S6), *What one symbol set yields* (P2–P4), *How the two sides are compared* (C1, C3, C4; flags per declaration; `not_in_baseline`), *The acceptance suite* (`if-directive` gives one candidate under the empty symbol set), *Key Components* (`SymbolSets`, `SurfaceReader`, `ConditionMerger`, `TypeSurface`, `SurfaceComparer`); C-8 (the `#if` question); FR-25 (MS-8). Depends on: T25.15.

- [x] **TEST + IMPLEMENT: T25.17 — A member moved under `#if NET8_0_OR_GREATER` is removed under the other symbol set**
  - **USE COMMAND**: `/tdd:test-first when a public method M() with no if at the base is wrapped in if NET8_0_OR_GREATER at the head it should report one member-removed for method M() with conditions ["!NET8_0_OR_GREATER"]`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-branch-removal`); case `if-directive-branch-removal` (new)
  - Test should verify: exactly one `member-removed` for `method M()`, with `"conditions":["!NET8_0_OR_GREATER"]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.16. See Characterise.
  - **Characterise**: named mutation: in the entry point, compare each type under its last (full) symbol set only. The row must fail with no candidate. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.16, unless the row exposes a defect.
  - Traces to: ADR 0097 C1, C4, *The acceptance suite* (`if-directive-branch-removal`), *Why compare per symbol set rather than over the union*; FR-25 (MS-8). Depends on: T25.16.

- [x] **TEST + IMPLEMENT: T25.18 — Narrowing a member in one branch is a modifier change under that branch's symbol set**
  - **USE COMMAND**: `/tdd:test-first when public M() with no if at the base is internal under if NETSTANDARD2_0 and public under else at the head it should report one member-modifiers-changed with conditions ["NETSTANDARD2_0"] and no member-signature-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-branch-narrowing`); case `if-directive-branch-narrowing` (new)
  - Test should verify: exactly one `member-modifiers-changed` for `method M()`, with `"conditions":["NETSTANDARD2_0"]`, and no `member-signature-changed` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.16. See Characterise.
  - **Characterise**: named mutation: in `SurfaceReader`, read every file under the empty symbol set only. The row must fail with no candidate. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.16, unless the row exposes a defect.
  - Traces to: ADR 0097 C1, C4, *The acceptance suite* (`if-directive-branch-narrowing`); FR-25 (MS-8). Depends on: T25.17.

- [x] **TEST + IMPLEMENT: T25.19 — A member declared differently per branch and left unchanged gives no candidate**
  - **USE COMMAND**: `/tdd:test-first when DisposeAsync is public ValueTask under if NETSTANDARD2_0 and public async ValueTask under else, unchanged, and only a comment elsewhere in the file changes there should be no candidates`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-unchanged-branches`); case `if-directive-unchanged-branches` (new)
  - Test should verify: `"candidates":[]`, with the file listed in `files[]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.16. See Characterise.
  - **Characterise**: named mutation: in the entry point, compare the scope base under each symbol set with the scope head under the type's empty symbol set. The row must fail with a `member-modifiers-changed` for `method DisposeAsync()`. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.16, unless the row exposes a defect.
  - Traces to: ADR 0097 C1, C2, *The acceptance suite* (`if-directive-unchanged-branches`), *What one symbol set yields* (the `MySqlLockingProvider` example); FR-25 (MS-8). Depends on: T25.18.

- [x] **TEST + IMPLEMENT: T25.20 — An interface member that is bodiless in one branch only is an abstract addition under that branch**
  - **USE COMMAND**: `/tdd:test-first when a public interface gains void M() with a default body under if NET and no body under else it should report one member-added-abstract for method M() with conditions ["!NET"]`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-abstract-branch`); case `if-directive-abstract-branch` (new)
  - Test should verify: exactly one `member-added-abstract` for `method M()`, with `"conditions":["!NET"]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.16. See Characterise.
  - **Characterise**: named mutation: in the entry point, skip C1 for the empty symbol set. The row must fail with no candidate. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.16, unless the row exposes a defect.
  - Traces to: ADR 0097 C1, *Abstractness, public API and obsolete-as-error* (per declaration, per symbol set), *The acceptance suite* (`if-directive-abstract-branch`); FR-25 (MS-8). Depends on: T25.19.

- [x] **TEST + IMPLEMENT: T25.21 — An obsolete-as-error attribute inside one branch is an obsolete error under that branch only, and no signature change**
  - **USE COMMAND**: `/tdd:test-first when a public method gains [Obsolete("x", true)] inside if NETSTANDARD2_0 it should report one member-obsolete-error with conditions ["NETSTANDARD2_0"] and no member-signature-changed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-obsolete-branch`); case `if-directive-obsolete-branch` (new)
  - Test should verify: exactly one `member-obsolete-error`, with `"conditions":["NETSTANDARD2_0"]`, and no `member-signature-changed` (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.16. See Characterise.
  - **Characterise**: named mutation: in `SurfaceReader`, read obsolete-as-error from each declaration's tree under the empty symbol set only, and use that value under every set. The `[Obsolete("x", true)]` inside `#if NETSTANDARD2_0` is then never seen, and the row must fail with no candidate. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.16, unless the row exposes a defect.
  - Traces to: ADR 0097 C1, *Member text* (steps 1 and 3), *Abstractness, public API and obsolete-as-error* (obsolete as error), *The acceptance suite* (`if-directive-obsolete-branch`); FR-25 (MS-8). Depends on: T25.20.

- [x] **TEST + IMPLEMENT: T25.22 — A base-list entry or a whole type moved under `#if` is removed under the other symbol set**
  - **USE COMMAND**: `/tdd:test-first when class Widget's base-list entry IDisposable moves inside if NET8_0_OR_GREATER and class Gadget is wrapped in if NET8_0_OR_GREATER it should report type-base-removed for Widget and type-removed for Gadget each with conditions ["!NET8_0_OR_GREATER"]`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-type-branch`); case `if-directive-type-branch` (new)
  - Test should verify: exactly two candidates, in this order: `type-removed` for `Acme.Gadget`, and `type-base-removed` for `Acme.Widget` with `before` `IDisposable`. Each has `"conditions":["!NET8_0_OR_GREATER"]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL if-directive-type-branch: expected candidates {type-removed Acme.Gadget|type-base-removed Acme.Widget}, got {type-base-removed Acme.Widget}`. `Acme.Gadget` is declared at the scope head under `NET8_0_OR_GREATER` only, so T25.16 leaves the empty set out of its comparison, and its removal under that set is not seen.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: apply P1, and remove T25.16's rule that leaves such a set out. A type with no declaration under a symbol set on one side is absent on that side under that set, and is compared as absent by ADR 0096's rules, so a type present at the scope base and absent at the scope head under a set gives `type-removed` under that set.
  - Traces to: ADR 0097 C1, P1, P2 (base-list union per set), *The acceptance suite* (`if-directive-type-branch`); FR-25 (MS-8). Depends on: T25.21.

- [x] **TEST + IMPLEMENT: T25.23 — A symbol named only inside an inactive nested `#if` still enters the type's universe**
  - **USE COMMAND**: `/tdd:test-first when an if !NETSTANDARD group's else holds a nested if NET8_0_OR_GREATER and the head removes a member from the nested branch it should report one member-removed with conditions ["NET8_0_OR_GREATER+NETSTANDARD"]`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-nested`); case `if-directive-nested` (new)
  - Test should verify: exactly one `member-removed`, with `"conditions":["NET8_0_OR_GREATER+NETSTANDARD"]` (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL if-directive-nested: expected candidates {…"conditions":["NET8_0_OR_GREATER+NETSTANDARD"]}, got ` with nothing after `got`. Under no symbols the nested `#if NET8_0_OR_GREATER` sits in the inactive `#else` of `#if !NETSTANDARD`, so T25.16's active-only collection misses `NET8_0_OR_GREATER`, and no symbol set reads the nested branch.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `SymbolSets.ForFile`, collect the identifiers of every `#if` and `#elif` condition, active or inactive (`DirectiveTriviaSyntax.IsActive` false included), as S1 states.
  - Traces to: ADR 0097 S1 (inactive directives), S4, C4 (ordinal symbol order, `+`), *The acceptance suite* (`if-directive-nested`); FR-25 (MS-8). Depends on: T25.22.

- [x] **TEST + IMPLEMENT: T25.24 — A candidate that holds under every symbol set of its type is written once, with `conditions` null**
  - **USE COMMAND**: `/tdd:test-first when public class Acme.Widget's file names five conditional symbols A to E and the head removes a member outside every if it should report exactly one member-removed with conditions null`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `if-directive-many-symbols`); case `if-directive-many-symbols` (new, with no ```` ```warnings ```` block yet)
  - Test should verify: exactly one `member-removed` for the removed member, with `"conditions":null` (ADR 0097 *The acceptance suite*). The harness does not compare warnings until T25.25, so the row passes whatever this task writes to standard error.
  - **Expected red**: `FAIL if-directive-many-symbols: expected candidates {…"conditions":null}, got …`, where `got` holds 32 `member-removed` lines, each with a one-entry `conditions`. The removed member arises under each of the type's 32 symbol sets, and T25.16 writes it once per set.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `ConditionMerger`, apply C2. Merge the candidates of one type that are equal in kind, type, member, `before`, `after`, `base` and `head` across its symbol sets. C3 gives `null` when the merged candidate holds under every set of its type, and C4 otherwise gives one entry per set it holds under. The array is sorted ordinally and not simplified.
  - Traces to: ADR 0097 step 5, C2, C3 (a candidate under every set of several), C4, *The acceptance suite* (`if-directive-many-symbols`), *Key Components* (`ConditionMerger`); FR-25 (MS-8). Depends on: T25.23.

- [x] **TEST + IMPLEMENT: T25.25 — A type with more than four conditional symbols is compared under a bounded set of symbol sets, with a warning, and case rows compare a README's `warnings` block**
  - **USE COMMAND**: `/tdd:test-first when if-directive-many-symbols gains a warnings block the API diff script should write one warning at the class's declaration Acme.Widget: 5 conditional symbols; compared under 12 symbol sets, not every combination, and every case row should compare its README's warnings block with the script's warning lines`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (`CaseCandidatesFailures`, all case rows; row `if-directive-many-symbols`); case `if-directive-many-symbols` (gains a ```` ```warnings ```` block)
  - Test should verify:
    - `CaseCandidatesFailures` (`:276-322`) compares the standard-error lines that begin `modules-api-diff: warning ` with the README's ```` ```warnings ```` block, line for line and in order, each line being the whole text after that prefix. A README with no `warnings` block expects no warning line. Every existing case row stays green.
    - `if-directive-many-symbols` keeps its one `member-removed` with `"conditions":null`, and expects the single warning line `src/Acme/Widget.cs:{n}: Acme.Widget: 5 conditional symbols; compared under 12 symbol sets, not every combination`, where `{n}` is the line of the class declaration at the scope head (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL if-directive-many-symbols: expected warnings src/Acme/Widget.cs:{n}: Acme.Widget: 5 conditional symbols; …, got ` with nothing after `got`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add S5 to `SymbolSets`. When the type's universe `U` holds more than four symbols (and, for S2, when a file's `S` does), S5's sets are the empty set, the full set, each single symbol alone, and each set with one symbol left out (`2 × |U| + 2`). `ForType` returns whether it bounded the sets, and `ForFile` applies S2 with S5's sets taken from `S`.
    - Give `Warning` (`:753`) its path: `Warning(Path, Line, Text)`.
    - In `SurfaceReader`, write S5's warning when the type passes the baseline filter and is public at the scope base or the scope head under any of its symbol sets. Place it at the type's earliest declaration over its symbol sets at the scope head, or at the scope base when the head has none.
    - In the entry point, write the warning lines `modules-api-diff: warning {path}:{line}: {text}` to standard error after `CandidateWriter.Write`, deduplicated by path, line and text, and ordered by path ordinally, then line, then text ordinally. The exit status stays `0`.
  - Traces to: ADR 0097 step 5 (warnings), S2 (more than four symbols), S5, *Parse warnings and the language version* (deduplication, order, written after the candidate file), *The acceptance suite* (warnings are pinned; `if-directive-many-symbols`), *Key Components* (`Warning`, `SymbolSets.ForType`); C-8; FR-25 (MS-8). Depends on: T25.24.

- [x] **TEST + IMPLEMENT: T25.26 — A syntax error becomes a warning line, and candidates still come from the recovered tree**
  - **USE COMMAND**: `/tdd:test-first when the head holds a syntax error in one method body and removes another public method the API diff script should exit 0 write one warning line naming the path and line and report one member-removed`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `parse-diagnostics`); case `parse-diagnostics` (new, with a ```` ```warnings ```` block)
  - Test should verify: exit `0`; exactly one `member-removed` for the removed method; and one warning line `{path}:{line}: {id}: {message}`, naming the path and line of the error, with Roslyn's diagnostic id and its invariant-culture message (ADR 0097 *The acceptance suite*). Choose an error whose id and English message are fixed before the test runs, such as a statement missing its `;`.
  - **Expected red**: `FAIL parse-diagnostics: expected warnings {path}:{line}: {id}: {message}, got ` with nothing after `got`. If any other row FAILs with an unexpected warning, stop and ask: that fixture holds a syntax error that ADR 0097 says must be a warning.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Parse with `CSharpParseOptions` set to `LanguageVersion.Preview`, `DocumentationMode.None` and `SourceCodeKind.Regular`, with the symbol set's preprocessor symbols. No row tells these settings from the defaults (ADR 0097 *Why `LanguageVersion.Preview`*).
    - Turn each error-severity diagnostic of each parse into a `Warning`: the 1-based line from the tree's line map, and the text `{id}: {message}`, with the message from `GetMessage(CultureInfo.InvariantCulture)`. It is then deduplicated and ordered as T25.25 does.
    - Skip a member that `MemberKey.Of` cannot name, such as an incomplete member created by error recovery.
  - Traces to: ADR 0097 step 6, *Parse warnings and the language version*, *Why `LanguageVersion.Preview`*, *Key Components* (`MemberKey.Of` returns nothing for an incomplete member), *The acceptance suite* (`parse-diagnostics`), *Risks and Mitigations* (the package lags the SDK, K16); FR-25 (MS-8); FR-16 (the warning that check lists). Depends on: T25.25.

- [x] **TEST + IMPLEMENT: T25.27 — A stray `#endif` gives one warning, and the members after it are still read**
  - **USE COMMAND**: `/tdd:test-first when the head holds a stray endif before unchanged public method N() and removes public method M() the API diff script should exit 0 write one warning at the endif's line report member-removed for method M() and nothing for method N()`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `stray-directive`); case `stray-directive` (new, with a ```` ```warnings ```` block; it replaces T18.10's planned case of the same name)
  - Test should verify: exit `0`; one warning line naming the path and the line of the `#endif`, with Roslyn's diagnostic id and invariant message; exactly one `member-removed`, for `method M()`; and no candidate for `method N()`. That last point shows that the member after the stray directive is still read (ADR 0097 *The acceptance suite*).
  - **Expected red**: none on arrival, from T25.26. See Characterise. If the row is red because recovery loses `N()`, stop and ask before implementing, whatever the gear.
  - **Characterise**: named mutation: in `SurfaceReader`, drop each diagnostic whose location falls inside a directive trivia's span. The row must fail with no warning line. Revert, confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming the mutation (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: nothing beyond T25.26, unless the row exposes a defect.
  - Traces to: ADR 0097 *Parse warnings and the language version* (stray `#endif`, `#else` or `#elif`), *The acceptance suite* (`stray-directive`), step 1 (T18.10 retires); FR-25 (MS-8). Depends on: T25.26.

- [x] **TEST + IMPLEMENT: T25.28 — A member of an extension block is keyed with the block's receiver, and no warning is written**
  - **USE COMMAND**: `/tdd:test-first when a public static class's extension(string text) block loses public int Words() it should report one member-removed for extension(string) method Words() and write no warning`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (row `extension-block`); case `extension-block` (new; no `warnings` block)
  - Test should verify: exactly one `member-removed`, for `extension(string) method Words()`, with text `public int Words()`, and no warning line (ADR 0097 *The acceptance suite*).
  - **Expected red**: `FAIL extension-block: expected candidates {…"extension(string) method Words()"…}, got ` with nothing after `got`, because T25.3 skips extension blocks.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: walk extension blocks inside a type. Key each member `extension`, then `` `n `` for a block with `n` type parameters, then the receiver parameter's compact type (`DeclarationText.ParameterType`, without its name) in parentheses, then one space, then the member's own key. Its `KindAndName` is that prefix followed by the member's kind and name. The member belongs to the enclosing type, and its text is its own declaration's text.
  - Traces to: ADR 0097 step 6, *Member keys* (extension block row; the receiver's name is not in the key), *Parse warnings and the language version* (C# 14 parses without a diagnostic), *The acceptance suite* (`extension-block`); FR-25 (MS-8). Depends on: T25.27.

- [x] **TEST + IMPLEMENT: T25.29 — Four per-case determinism rows compare both candidate files and both standard errors across creation order and locale**
  - **USE COMMAND**: `/tdd:test-first when each of narrowing if-directive-nested if-directive-many-symbols and stray-directive is built into two scratch repositories the second in reverse creation order and run under tr_TR.UTF-8 the candidate files and the standard errors should be identical`
  - Test location: ".claude/commands/refactor/"
  - Test file: `modules_api_diff_tests.cs` (rows `determinism-narrowing`, `determinism-if-directive-nested`, `determinism-if-directive-many-symbols`, `determinism-stray-directive`, replacing row `determinism` at `:117`; `DeterminismFailures` and `CandidateFileBytes`, `:232-274`)
  - Test should verify:
    - For each of the four cases, both repositories lie under `{repository}/.work/tests/`, the two candidate files are byte-identical, and the two runs' standard error is identical.
    - The first run uses `LANG`/`LC_ALL` `en_US.UTF-8` and the second `tr_TR.UTF-8`. Today both runs set `tr_TR.UTF-8` (`:264-270`), so a defect that depends on the current culture gives identical bytes in both runs and no determinism row can fail on it. ADR 0096's determinism row sets only the second run's locale. Pinning the first to `en_US.UTF-8` makes that row's intent testable, and is what lets the mutations below fail.
    - The test script now has 95 `Row` calls and the pre-check.
  - **Expected red**: none on arrival, because T25.15, T25.24, T25.25 and T25.26 already sort ordinally and format invariantly. See Characterise.
  - **Characterise**: two named mutations, each reverted after use.
    - (1) In `CandidateWriter`, write the `schema` value through `ToUpper()` in the current culture. All four rows must fail on candidate bytes, because under `tr_TR` the `i` becomes `İ`.
    - (2) In the entry point, write each warning line's text through `ToUpper()` in the current culture. `determinism-if-directive-many-symbols` and `determinism-stray-directive` must fail on standard error.
    - Confirm that `git status` shows `modules_api_diff.cs` unmodified, and commit `test:` naming both mutations (S2).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: change only the test script. Make `CandidateFileBytes` take the run's locale and also return standard error, and register the four rows. Add nothing to `modules_api_diff.cs` unless a row exposes a defect.
  - Traces to: ADR 0097 step 6 (the determinism rows), *The acceptance suite* (one determinism row per case for four cases, each comparing standard error), *The forces* (output must be deterministic; the second run under `tr_TR.UTF-8`); ADR 0096 *Determinism* row; NFR-1 (as T19.14). Depends on: T25.28.

- [x] **DOC: T25.30 — Document the Roslyn-based API diff in the refactor README and check's procedure**
  - Do:
    - In `.claude/commands/refactor/README.md`, *The API diff script* (`:816-835`):
      - Rewrite the paragraph's first two sentences (`:818`), which call the script "a second dependency-free C# file-based app" and say "It lexes … with a copy of the measurement script's lexer". The new text says that the script is a C# file-based app that reads the changed and untracked `src/**/*.cs` files of the check's scope with Roslyn's syntax API, through a version-less `#:package Microsoft.CodeAnalysis.CSharp`, which `Directory.Packages.props` pins, and compares each public type's surface at the scope base with its surface at the scope head.
      - Add NFR-8's offline sentence: the script runs offline once the package is in the local NuGet cache, which any machine that has restored the solution has; on an empty cache the first run restores it and needs the network once.
      - Add one sentence on `conditions`: each candidate names the `#if` symbol sets it holds under, and the value is `null` when it holds under all of them.
    - In *Known limitations of the two scripts* (`:837-856`):
      - Replace the API diff items (`:850-856`) with ADR 0097 *Known limitations of the API diff script*, all eleven items.
      - Change the opening count (`:839`) to "The first nine are the measurement script's. The last eleven are the API diff script's."
    - Remove the maintainers' note "The two lexer copies must change together" (`:882`).
    - In `.claude/commands/refactor/modules-check.md`:
      - P6 (`:78-89`): verify that the candidate file's `schema` is `refactor-modules-api-candidates` and its `schema_version` is `2`. Any other value is a tooling fault with the outcome `candidates are not schema version 2`. Hold every output line that begins `modules-api-diff: warning `.
      - Classification step (`:156`) and finding form: quote a non-null `conditions` in the Evidence, and name the target frameworks of the type's project that its entries select, or say that they select none. The type's project is the `.csproj` in the declaration's `src/{module}/` directory, read through its `<TargetFrameworks>`, `src/Directory.Build.props` and the SDK's implicit symbols.
      - Duplicates and silent-drops rule (`:160`) and **Worth a look** form (`:232`): add one **Worth a look** item per held warning line, quoting the text after the prefix.
      - C9 (`:255`): fail a draft that leaves a held warning line out.
      - Finding example (`:212-218`): `void Spin(int times);` loses its `;`.
    - Restart the session after the edits (S5).
  - Verification:
    - S1 stays green. Every edited line lies outside the `routing-text` blocks (README `:406-781`; check `:13-19`, `:302-646`), so `spec_text_tests.cs` is unchanged.
    - `grep -n "copy of the measurement script's lexer\|lexer copies must change together\|It lexes\|dependency-free C# file-based app" .claude/commands/refactor/README.md` prints nothing.
    - `grep -c 'void Spin(int times);' .claude/commands/refactor/modules-check.md` = 0.
    - `grep -n 'candidates are not schema version 2' .claude/commands/refactor/modules-check.md` finds P6.
  - Traces to: ADR 0097 step 7, *Known limitations of the API diff script*, *Where each type is touched* (README and `modules-check.md` rows), In scope (three check rules); C-8 (the known limitations are documented); NFR-8 (the README says so); FR-16 (Evidence quotes `conditions` and names target frameworks); FR-25 (MS-8: P6, **Worth a look**, C9). Depends on: T25.29, T21.9, T21.10.

- [x] **PROJECT: T25.31 — Hand-verify ADR 0097 step 8: the suite, the offline run, the smoke run and the `#if` example**
  - Do (S5, S6; notes in the untracked `baselines.md`, S3):
    1. Run every S1 script; each exits `0`.
    2. With the network off and the package cached, run `dotnet run .claude/commands/refactor/modules_api_diff_tests.cs`; it exits `0` (NFR-8).
    3. Cut `scratch/0039-t25-31` from the implementation `HEAD` (S6), and repeat bugfix 0067's smoke run on it:
       - Before changing anything, run `mkdir -p .work/modules` (the measurement script refuses an `--out` whose parent directory does not exist), then measure the implementation `HEAD`: `dotnet run .claude/commands/refactor/modules_measure.cs -- --root . --out .work/modules/t25-31-baseline.json`. This record is the baseline for items 3 and 4.
       - Commit a head that narrows every public member of every `.cs` file under `src/` to `internal`.
       - Run `dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline .work/modules/t25-31-baseline.json --base {implementation HEAD} --head {scratch commit}`.
       - Confirm exit `0`; no `[]` lost from any key that has an array parameter; no modifier glued to a tuple (no text with a modifier keyword directly followed by `(`); no warning except those that name real syntax errors; and no warning line that appears twice (K19).
       - Record the wall time.
    4. Return to the implementation branch and cut a second branch, `scratch/0039-t25-31-mysql`, from the implementation `HEAD` (S6):
       - Confirm that `.work/modules/t25-31-baseline.json` lists `Paramore.Brighter.Locking.MySql.MySqlLockingProvider` as public and unmarked. If it does not, stop and ask, because the no-candidate check below would then pass vacuously.
       - Give `src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs` a comment-only change and commit it, so that the file is in scope while its declarations are unchanged. Run the script as in item 3, with `--head` that commit and `--path src/Paramore.Brighter.Locking.MySql`, and confirm that `method DisposeAsync()` gives no candidate.
       - Then make its `NETSTANDARD2_0` branch of `DisposeAsync()` `async`, commit, and run again with `--head` the new commit. Confirm one `member-modifiers-changed` with `"conditions":["NETSTANDARD2_0"]`.
    5. Return to the implementation branch (`git checkout {implementation branch}`). Then confirm that Phase 25 changed nothing under `src/` or `tests/`, in `Brighter.slnx`, `Directory.Packages.props`, `src/Paramore.Brighter.Analyzer/`, `.claude/settings.json` or `modules_measure.cs`: `git diff --stat {T25.1's parent}..HEAD` over those paths is empty (NFR-11, NFR-6, AC-59).
    6. Delete both scratch branches (S6).
  - Verification: each fact and the wall time are recorded in `baselines.md`. Only the tick is committed.
  - Traces to: ADR 0097 step 8 items 1–4, *Negative* (start-up cost not yet measured); C-8; NFR-8; NFR-6, AC-59; NFR-11; FR-25 (MS-8). Depends on: T25.30.

- [x] **PROJECT: T25.32 — Offer the owner a `/refactor:smells` run over Phase 25's range, and schedule its findings into Phase 24**
  - Do:
    - Ask the owner whether to run `/refactor:smells {T25.1's parent}..HEAD` now. The run is opt-in, so it never runs unasked (CLAUDE.md).
    - If the owner agrees, run it and accept its add option. Then move the phase it appends into Phase 24, as tasks numbered from T24.21, each depending on T25.31. Re-check every open Phase 24 task that touches `modules_api_diff.cs` or `modules_api_diff_tests.cs` (T24.2, T24.3, T24.4, T24.10, T24.19) against the findings, and give any overlap one task, not two.
    - If the owner agrees and tasks are added, commit the edit to this file as one `docs:` commit, then run `/spec:approve tasks` before any added task starts, because ADR 0097 step 1 changes an approved `tasks.md` only with a new approval.
    - If the owner declines, tick with no edit.
  - Verification: if the owner accepts, Phase 24 holds one task per accepted finding, each tagged `STRUCTURAL` with its `Run with` command, and the tasks step is re-approved. If the owner declines, only the tick is committed.
  - Traces to: T24.16 and T24.17 (retired in favour of this run); ADR 0097 step 1 (Phase 24 tasks that name rewritten code). Depends on: T25.31.

## Phase 24 — Refactoring

*Scheduled by `/refactor:smells` against 9eb9c465a..HEAD on 2026-12-03. T24.21–T24.31 were added on 2026-12-09 by `/refactor:smells d304852f9..HEAD` (T25.32). Each task is one `refactor:` commit with S1 green and no change to either script's command line or output. Phase 24 runs after Phase 25, and since T25.14 deletes the API diff script's copy of `CSharpLexer`, S11 no longer applies to `modules_api_diff.cs`: a change to `CSharpLexer` is a change to `modules_measure.cs` alone. Ordered small before large.*

- [ ] **STRUCTURAL: T24.1 — Extract the README and command paths into constants to remove Duplicated Code in `spec_text_tests.cs`**
  - Smell: Duplicated Code — `.claude/commands/spec/spec_text_tests.cs:24-119` (about 11 literal README paths beside the unused-there `SpecReadme`)
  - Refactoring: Extract Variable
  - Run with: `/refactor:tidy-first use SpecReadme and add RefactorReadme and per-command path constants in spec_text_tests.cs registrations`

- [x] **STRUCTURAL: T24.2 — Rename `ApiDiffRun` to `ProcessRun` to remove a Mysterious Name in `modules_api_diff_tests.cs`**
  - Smell: Mysterious Name — `.claude/commands/refactor/modules_api_diff_tests.cs:1029, 1099-1130`
  - Refactoring: Rename Class
  - Run with: `/refactor:tidy-first rename ApiDiffRun to ProcessRun in modules_api_diff_tests.cs since it also runs git`
  - Depends on: T25.29, the last Phase 25 task that edits `modules_api_diff_tests.cs`, and T25.32, whose overlap check runs first. The cited lines have already moved (`ApiDiffRun` is now at `:1151`) and Phase 25 moves them again, so find the code by its content (S4).

- [x] **STRUCTURAL: T24.3 — Extract `Git.Run` to remove Duplicated Code in `modules_api_diff.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:80-92, 162-176, 262-285` (the git process sequence three times)
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract a Git.Run helper returning exit code and stdout from RootCheck, RevisionCheck and ScopeFiles.Git`
  - Depends on: T25.28, the last Phase 25 task that edits `modules_api_diff.cs`, and T25.32, whose overlap check runs first. Phase 25 keeps `RootCheck`, `RevisionCheck` and `ScopeFiles.Git`, but T25.1's directive and usings move their lines, so find the code by its content (S4).

- [x] **STRUCTURAL: T24.4 — Substitute `ContentOf`'s reading with `BaseText`/`HeadText` to remove Duplicated Code in `modules_api_diff.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:205-208, 234-242`
  - Refactoring: Substitute Algorithm
  - Run with: `/refactor:tidy-first make ContentOf choose BaseText or HeadText by status instead of re-reading without ShowOrEmpty`
  - Depends on: T25.28, the last Phase 25 task that edits `modules_api_diff.cs`, and T25.32, whose overlap check runs first. `ScopeFiles.ContentOf`, `BaseText` and `HeadText` survive Phase 25 unchanged, but their lines move, so find the code by its content (S4).

- [x] **STRUCTURAL: T24.5 — Introduce `DeclarationHead` to remove a Data Clump in `SurfaceScanner.FileScan` — retired by ADR 0097**
  - **Retired**: ADR 0097 replaces `SurfaceScanner` with `SurfaceReader`, which reads modifiers, lines and obsolete-as-error from syntax nodes, and T25.14 deletes `SurfaceScanner.FileScan` with its 8-parameter `Declare`; replaced by T25.3 and T25.14.
  - Smell: Long Parameter List / Data Clumps — `.claude/commands/refactor/modules_api_diff.cs:1069-1073, 1099, 1137, 1175` (8-parameter `Declare`)
  - Refactoring: Introduce Parameter Object

- [x] **STRUCTURAL: T24.6 — Replace `DirectiveBranches`' `List<object>` nodes with a `Node` hierarchy to remove Primitive Obsession — retired by ADR 0097**
  - **Retired**: ADR 0097 reads `#if` branches by parsing each file under each symbol set (`SymbolSets`), and T25.14 deletes `DirectiveBranches`; replaced by T25.14 and T25.16.
  - Smell: Primitive Obsession — `.claude/commands/refactor/modules_api_diff.cs:1619-1697` (`is Token` tests and `List<List<object>>` casts)
  - Refactoring: Replace Primitive with Object
  - Depends on: T18.10.

- [ ] **STRUCTURAL: T24.7 — Name the occurrence forms and candidate kinds to remove Primitive Obsession in `modules_measure.cs`**
  - Smell: Primitive Obsession — `.claude/commands/refactor/modules_measure.cs:243, 607, 635` (`"module"` beside `MODULE`; `"msbuild-item"`, `"attribute"` and the candidate kinds as bare literals)
  - Refactoring: Replace Primitive with Object (named constants); use `ProjectCatalogue.ModuleTargets` in `SpuriousReferences`
  - Run with: `/refactor:tidy-first add constants for the occurrence forms and candidate kinds in modules_measure.cs and use ModuleTargets in SpuriousReferences`

- [ ] **STRUCTURAL: T24.8 — Extract `DirectoryOf` and `EnterNamespace` to remove Duplicated Code in `modules_measure.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_measure.cs:325` vs `722`; `1491-1501`
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first share SourceFileFilter.DirectoryOf with DifferingLines and extract EnterNamespace in DeclarationScanner.Scan`

- [ ] **STRUCTURAL: T24.9 — Share the declaration generator to remove Duplicated Code in `modules_measure_tests.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_measure_tests.cs:2834-2839` vs `2950-2953`; `2908-2926`
  - Refactoring: Extract Function, Move Function
  - Run with: `/refactor:tidy-first share one public/internal declaration generator between CandidatesGenerator and FixtureMaterialiser and move types generation into its own generator`

- [x] **STRUCTURAL: T24.10 — Extract section, sequence, refusal and repository helpers to remove Duplicated Code in `modules_api_diff_tests.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff_tests.cs:137-447` (section slicing ×10), `514-744` (refusal assertion ×6), `109-417`, `507-752` (repository arrange ×13)
  - Refactoring: Extract Function (`Section`, `SequenceFailures`, `RefusedFailures`, `FixtureRepository`, `SyntheticRepository`)
  - Run with: `/refactor:tidy-first extract Section, SequenceFailures, RefusedFailures, FixtureRepository and SyntheticRepository helpers in modules_api_diff_tests.cs`
  - Note: every row must still fail under its recorded mutation; spot-check two.
  - Depends on: T25.29, the last Phase 25 task that edits `modules_api_diff_tests.cs`, and T25.32, whose overlap check runs first. Phase 25 adds twenty-one case rows, the `warnings` block comparison in `CaseCandidatesFailures`, and four determinism rows, so the cited lines move and the helpers have new callers. Find the code by its content (S4).

- [ ] **STRUCTURAL: T24.11 — Extract `RunMeasured` and `EvidenceFailures` to remove Duplicated Code in `modules_measure_tests.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_measure_tests.cs:1269-1819` (about 25 lines of run-and-parse per row; the parse failure text 41 times; `CandidatesUsingAndQualifiedFailures` has lost its empty-stdout check)
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract RunMeasured and EvidenceFailures helpers in modules_measure_tests.cs so every row gets the same exit, stdout and parse checks`
  - Note: restoring the empty-stdout check on `CandidatesUsingAndQualifiedFailures` adds an assertion; it must pass unchanged.

- [ ] **STRUCTURAL: T24.12 — Extract `ProjectCatalogue.TypeGroups()` to remove Duplicated Code in `modules_measure.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_measure.cs:79-82, 247-250, 275-278, 407-412, 523-526` (one grouping query five times)
  - Refactoring: Extract Function, Move Function
  - Run with: `/refactor:tidy-first move the module-and-identity type grouping into ProjectCatalogue.TypeGroups and use it in TypeElements, SeamFinder, ConstructionIndex, TestPinning and PublicByNecessity`

- [ ] **STRUCTURAL: T24.13 — Introduce a modifiers parameter object and attach `EndLine` and `Docs` in one step to remove a Long Parameter List in `DeclaredType`**
  - Smell: Long Parameter List / Temporary Field — `.claude/commands/refactor/modules_measure.cs:565, 1450, 1520, 371-372, 685-691`
  - Refactoring: Introduce Parameter Object, Split Phase
  - Run with: `/refactor:tidy-first introduce a TypeModifiers record in DeclaredType and attach EndLine and Docs in one finishing step instead of provisional values`
  - Depends on: T24.12.

- [ ] **STRUCTURAL: T24.14 — Split deciding from serialising in the candidate rules to remove Divergent Change in `modules_measure.cs`**
  - Smell: Divergent Change / Primitive Obsession — `.claude/commands/refactor/modules_measure.cs:191-308` (hand-built evidence JSON inside each rule; line 243; seam evidence duplicates `SeamElements`)
  - Refactoring: Split Phase, Extract Function
  - Run with: `/refactor:tidy-first make the candidate rules return typed evidence serialised only by MeasuredRecord.CandidateElements, sharing the seam fields with SeamElements`
  - Note: the record must stay byte-identical (`candidates-*` and determinism rows). Depends on: T24.12.

- [x] **STRUCTURAL: T24.15 — Extract `Depth.Step` and reuse `PastBalanced` to remove Duplicated Code in `SurfaceScanner` — retired by ADR 0097**
  - **Retired**: the bracket-depth ternaries and `PastBalanced`/`SkipAttributeLists` exist only in `SurfaceScanner` and `DirectiveBranches`, which T25.14 deletes. Roslyn's tree replaces the depth tracking; replaced by T25.3 and T25.14.
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:1165, 1232, 1266, 1282, 1394, 1436, 1476, 1488, 1515, 1549, 1768, 1807`; `1388-1400` vs `1512-1518`
  - Refactoring: Extract Function

- [x] **STRUCTURAL: T24.16 — Extract matched-member pairs to remove Long Function in `SurfaceComparer.MemberCandidates` — retired by owner ruling (2026-12-07), deferred to T25.32**
  - **Retired** (owner ruling, 2026-12-07): this departs from ADR 0097 step 1, which retires a task only when none of its code remains; `MemberCandidates` remains. The re-scope could only predict the shape of code Phase 25 has not written. T25.2 makes pairing read `MemberSurface`'s stored fields, T25.16 runs the comparison once per symbol set, and T25.24 adds `ConditionMerger`'s C2 around it. T25.32 offers a `/refactor:smells` re-run over Phase 25's range. If the owner accepts, any finding on `MemberCandidates` or `TypeCandidates` is scheduled then; if not, this finding is dropped by the owner's choice.
  - Smell: Long Function / Duplicated Code — `SurfaceComparer.MemberCandidates` in `.claude/commands/refactor/modules_api_diff.cs`. Three loops each walk the base side's public-API members and look up the head member by key: one for the signature, one for the modifiers and one for obsolete-as-error. `TypeCandidates` builds each type-level candidate by hand.

- [x] **STRUCTURAL: T24.17 — Encapsulate `TypeSurface`'s state to remove Mutable Data and Feature Envy — retired by owner ruling (2026-12-07), deferred to T25.32**
  - **Retired** (owner ruling, 2026-12-07): this departs from ADR 0097 step 1, which retires a task only when none of its code remains; `TypeSurface` remains. The original finding cited `SurfaceScanner`'s merging code, which T25.14 deletes. The re-scope described how `SurfaceReader` would fill `TypeSurface` before T25.3 and T25.16 write that code, and it moved P2's and P3's merging into `TypeSurface`, which ADR 0097 *Key Components* gives to `SurfaceReader` while `TypeSurface` only knows. T25.32 offers a `/refactor:smells` re-run over Phase 25's range. If the owner accepts, any finding on `TypeSurface` is scheduled then, within ADR 0097's split of roles; if not, this finding is dropped by the owner's choice.
  - Smell: Mutable Data / Feature Envy — `TypeSurface` in `.claude/commands/refactor/modules_api_diff.cs`: the `Location` and `IsObsoleteError` setters and the mutable `Members`, `Modifiers`, `BaseList`, `HeaderParts` and `Modules` collections, filled from outside; `TrackedText` and `AccessText` repeat one describing pattern.

- [x] **STRUCTURAL: T24.18 — Replace the member key string with a `MemberName` object to remove Primitive Obsession — retired by ADR 0097**
  - **Retired**: ADR 0097 makes `MemberKey` a record that holds the key, its kind and name, and whether it is qualified (T25.3). Pairing reads `KindAndName` and never searches a key string (T25.2), and T25.14 deletes `MemberName`, `SurfaceComparer.KindAndName(string)` and `ParameterListStart`; replaced by T25.2, T25.3 and T25.14.
  - Smell: Primitive Obsession — `.claude/commands/refactor/modules_api_diff.cs:989, 1334-1338, 1700-1757`
  - Refactoring: Replace Primitive with Object
  - Depends on: the D1 bugfix (removed property crashes `KindAndName`), which must land first as a behaviour change.

- [x] **STRUCTURAL: T24.19 — Extract the inner blocks of the deeply nested methods to remove Long Function**
  - Smell: Long Function (more than one level of indentation) — two methods remain. One is `Invocation.Parse` in `.claude/commands/refactor/modules_api_diff.cs` (the option loop's nested checks); re-measure its lines when the task starts (S4). The other is `NameScanner.InterpolationHoles` at `.claude/commands/refactor/modules_measure.cs:1269-1304`, which Phase 25 does not change. The other methods the original finding named (`SurfaceScanner.ScanSide`, `ReadHeader`, `ReadMember`, `FindTerminator`, `DirectiveBranches.OtherBranches`) are deleted by T25.14.
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract the inner blocks of Invocation.Parse and InterpolationHoles`
  - Depends on: T25.28, and T25.32, whose overlap check runs first.

- [x] **STRUCTURAL: T24.20 — Extract `TokenCursor`, `AttributeReader`, `AccessorReader` and `TokenText` to remove Large Class in `SurfaceScanner.FileScan` — retired by ADR 0097**
  - **Retired**: `SurfaceScanner.FileScan`, with its `Join` and `JoinCompact`, is deleted by T25.14. Its jobs pass to `SurfaceReader`, `MemberKey` and `DeclarationText`, which read syntax nodes; replaced by T25.3 and T25.14.
  - Smell: Large Class — `.claude/commands/refactor/modules_api_diff.cs:1021-1603`
  - Refactoring: Extract Class, Move Function
  - Depends on: T24.15, T24.17, T24.18, T24.19.

- [x] **STRUCTURAL: T24.21 — Extract one `OutermostIdentity` rule to remove Duplicated Code in `modules_api_diff.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:494` (`TypeSurface.OutermostIdentity`) and `:941` (`SurfaceReader.OutermostIdentity`) hold the same rule
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract one OutermostIdentity rule shared by TypeSurface and SurfaceReader in modules_api_diff.cs`
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.22 — Extract the bodyless-callable shaping in `DeclarationText.Shape` to remove Duplicated Code**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:768-772` (five arms repeat `WithAttributeLists(default).WithBody(null).WithExpressionBody(null).WithSemicolonToken(default)`)
  - Refactoring: Extract Function (over `BaseMethodDeclarationSyntax`)
  - Run with: `/refactor:tidy-first extract the shared bodyless-callable shaping from the Shape arms in modules_api_diff.cs`
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.23 — Extract a `GetOrCompute` helper to remove Duplicated Code in `SourceFiles`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:1025-1064` (`SymbolsOf`, `Fragment` and `TextOf` each do `TryGetValue`, compute, store)
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract a GetOrCompute helper for SymbolsOf, Fragment and TextOf in modules_api_diff.cs`
  - Note: `Fragment` also appends to `parseWarnings` while it computes; keep that, so warnings are still deduplicated and ordered as today.
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.24 — Move `Warnings` and `BoundWarning` onto `TypeSurfaceSets` to remove Feature Envy**
  - Smell: Feature Envy — `.claude/commands/refactor/modules_api_diff.cs:929-939` (both read only `TypeSurfaceSets` data)
  - Refactoring: Move Function
  - Run with: `/refactor:tidy-first move Warnings and BoundWarning from SurfaceReader onto TypeSurfaceSets in modules_api_diff.cs`
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.25 — Extract the top-level candidate and warning statements to remove Long Function**
  - Smell: Long Function — `.claude/commands/refactor/modules_api_diff.cs:33-41` (a tuple-building lambda inside `SelectMany`, and a five-call warning sort and print chain)
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract CandidatesOf(type, filter) and the warning printing from the top-level statements of modules_api_diff.cs`
  - Depends on: T25.31, and T24.19, which also edits the entry of this file. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.26 — Replace the `bool head` flag with a `Side` to remove a Flag Argument**
  - Smell: Long Parameter List (flag argument) — `.claude/commands/refactor/modules_api_diff.cs:944-1064, 977` (`TextOf(file, head)`, `Fragment(file, head, set)`, `SurfacesUnder(..., head: true)` and the cache key `(Path, bool Head, string Set)`)
  - Refactoring: Remove Flag Argument
  - Run with: `/refactor:tidy-first replace the bool head flag with a Side in SourceFiles in modules_api_diff.cs`
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.27 — Extract matched pairs from `SurfaceComparer.MemberCandidates` to remove Long Function**
  - Smell: Long Function / Duplicated Code — `.claude/commands/refactor/modules_api_diff.cs:604-653` (three loops walk the base side's public-API members and look up the head member by key)
  - Refactoring: Extract Function, then Replace Loop with Pipeline
  - Run with: `/refactor:tidy-first extract the matched base and head member pairs from MemberCandidates in modules_api_diff.cs`
  - Note: replaces the retired T24.16. `candidates-order-rules` and every `modules_api_diff_tests.cs` row must stay green with the same output.
  - Depends on: T25.31. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.28 — Extract a `CaseRow` helper to remove Duplicated Code in `modules_api_diff_tests.cs`**
  - Smell: Duplicated Code — `.claude/commands/refactor/modules_api_diff_tests.cs` (twenty-two rows write the case name twice, such as `Row("parse-diagnostics", () => CaseCandidatesFailures("parse-diagnostics"))`)
  - Refactoring: Extract Function
  - Run with: `/refactor:tidy-first extract a CaseRow(name) helper for the CaseCandidatesFailures rows in modules_api_diff_tests.cs`
  - Note: This task takes only the row registration; T24.10 owns the section, sequence, refusal and repository helpers.
  - Depends on: T25.31, and T24.10, which also extracts helpers in this file. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.29 — Introduce parameter objects for `Declare` and `MemberSurface` to remove Long Parameter List**
  - Smell: Long Parameter List — `.claude/commands/refactor/modules_api_diff.cs:1151` (`Declare` takes 8 parameters) and `:430, 1184, 1230` (`MemberSurface` has 10, and callers pass `false, false, false` positionally)
  - Refactoring: Introduce Parameter Object (or Preserve Whole Object)
  - Run with: `/refactor:tidy-first introduce parameter objects for Declare and MemberSurface in modules_api_diff.cs`
  - Depends on: T25.31, and T24.26. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.30 — Introduce `Scope` and declaration-context objects to remove Data Clumps**
  - Smell: Data Clumps — `.claude/commands/refactor/modules_api_diff.cs` (`scopeBase`/`scopeHead` through `ScopeFiles.Changed`, `TrackedChanges`, `IsGenerated`, `ContentOf` and `Serialise`; `namespaceName`/`outer` through `ReadMembers`, `ReadMember`, `ReadType`, `ReadEnum`, `ReadDelegate` and `Declare`)
  - Refactoring: Introduce Parameter Object
  - Run with: `/refactor:tidy-first introduce a Scope record for scopeBase and scopeHead and a context record for namespaceName and outer in modules_api_diff.cs`
  - Depends on: T25.31, and T24.3, T24.4 and T24.26; all edit the same methods, and T24.4 changes `ContentOf` first. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).

- [x] **STRUCTURAL: T24.31 — Encapsulate `TypeSurface`'s state to remove Mutable Data and Feature Envy**
  - Smell: Mutable Data / Feature Envy — `.claude/commands/refactor/modules_api_diff.cs:440-502, 997-1023, 1160-1163` (public setters on `Location` and `IsObsoleteError`; public mutable `Members`, `Modifiers`, `BaseList`, `HeaderParts` and `Modules`; `Declare`, `Merged` and `GiveAccessOfPrimaryConstructor` fill them from outside)
  - Refactoring: Encapsulate Collection, Remove Setting Method, Move Function
  - Run with: `/refactor:tidy-first encapsulate TypeSurface state and move declaration merging into TypeSurface in modules_api_diff.cs`
  - Note: replaces the retired T24.17.
  - Depends on: T25.31, and T24.27 and T24.29. The cited lines are as at `a81bfc600`; re-measure them when the task starts (S4).
