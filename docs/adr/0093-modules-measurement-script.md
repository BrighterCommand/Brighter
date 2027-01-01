---
id: 0093-modules-measurement-script
title: "The Modules Measurement Script and Its Record"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-11-23
summary: "Every number in the refactor-modules flow comes from one dependency-free C# file-based app, .agents/crave/scripts/refactor/modules_measure.cs (--root, --out; exit 0 success, 2 usage error, 3 no modules, 70 internal fault), which lexes each counted source file once, computes FR-4 to FR-13's quantities and candidates by stated lexical rules, and atomically writes one deterministic, line-per-entry JSON record into a spec directory or the flow's working directory .work/modules/. Its sibling test script modules_measure_tests.cs materialises tracked fixture trees from .agents/crave/test-fixtures/modules/ under the repository's .work/tests/ before measuring them, and one path-scoped allow-list entry covers the commands' calls of the script."
tags:
  - "meta"
  - "testing"
  - "workflow"
---

# 0093. The Modules Measurement Script and Its Record

Date: 2026-11-23

## Status

Accepted

## Context

Issue #4659 described Brighter's module shape with numbers produced once, by hand-run `grep` and `diff` over project files and source text. Those numbers cannot be reproduced exactly. A line regex cannot tell a declaration from a comment, a nested type from a top-level one, or one partial type from three. So a "before" and an "after" taken that way cannot be compared, and a refactoring flow that sets targets and checks them has nothing to stand on. The `/refactor:modules-*` flow therefore needs one program that counts the same way every time, and one record that every command reads instead of counting for itself.

**Parent Requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**Scope**: This ADR decides one thing — **the measurement script, a dependency-free C# file-based app beside the `/refactor:modules-*` commands, and the measurement record it emits**. It discharges these requirements:

- FR-3 — the command line, the three outcomes and their exit statuses, files-only reading, the atomic write, and the confinement of the output path (*The command line and its outcomes*).
- FR-4 — the project entries and the line-count rule.
- FR-5 — `ProjectReference` resolution, the four fault kinds, and cycles as strongly connected components.
- FR-6 — Ce, Ca, Ca_tests, I with its rounding, the edge list and the totals.
- FR-7 — counted source files, attribution to the nearest project directory, and the exclusions.
- FR-8 — the lexer and the declaration scanner, type identity, partial merging and the type entries.
- FR-9 — the marker forms and non-forms.
- FR-10 — seams, hook counts and deriving modules.
- FR-11 — the construction pattern, arity attribution, and an entry for every concrete class.
- FR-12 — `InternalsVisibleTo` as an attribute and as an MSBuild item.
- FR-13, measurement half — the six candidate computations, their thresholds, the phrase list, the use rules U1–U4 that the requirements leave to "the ADR", and the differing-line count. The survey's presentation of them belongs to ADR 0094.
- FR-19, record half — the map from each target metric name onto a record field. The target grammar belongs to ADR 0095, and judging targets to ADR 0096.
- NFR-1 — determinism of the record: ordering, number formats, LF, invariant culture, and no absolute path, time or sha.
- NFR-2 — the precision the fixtures exercise, and the text of the known limitations for the README.
- NFR-6 — the script's one allow-list entry, and the file mode of both scripts. ADR 0094 and ADR 0096 add the flow's other entries: an exact `rm` rule for the working directory, and the API diff script's entry.
- NFR-7 — the sibling test script and the named fixtures.
- NFR-8 and NFR-9 — offline by construction, and the run-time bound.
- NFR-11 — the script and its fixtures live under `.claude/` and touch nothing under `src/` or `tests/`. AC-63, the empty `src tests Brighter.slnx` diff, verifies it for the whole branch, and ADR 0094 and ADR 0096 each re-run it in their own verification.
- Acceptance criteria AC-7 to AC-19, AC-21, AC-59 (the entry), AC-60, AC-62, AC-63, AC-68, and AC-71's `duplicated-module` item.

This ADR deliberately does not decide these things:

- How each command invokes the script, chooses its output path, prepares and cleans up the working directory `.work/modules/`, maps outcomes to messages, and presents the survey. ADR 0094 decides them, and it owns the README section that NFR-6 requires. This ADR supplies the text of that section's measurement-script and known-limitations parts.
- How the evaluation reads the baseline record, and the target grammar that FR-19 states. ADR 0095 decides them.
- How check compares two records, judges targets, and detects MS-1 to MS-8. ADR 0096 decides them, including MS-8's public-API change detection. FR-3 limits the record to what FR-4 to FR-13 define, so MS-8's detection is not in the record.
- The flow's resolver fixtures under `.agents/crave/test-fixtures/routing/`. NFR-7 keeps them separate, and ADR 0094 adds them.

### Terms

These words have the meanings that [requirements § Definitions](../../specs/0039-refactor-modules/requirements.md#definitions) gives them: **module**, **test project**, **edge**, **Ce**, **Ca**, **Ca_tests**, **I**, **CT**, **counted source file**, **top-level type**, **type identity**, **public type**, **marked type**, **inheritance seam**, **hook count**, **graph fault**, **measurement record**, **baseline record**, **after record**, **candidate suggestion** and **duplicated modules**. This ADR adds these words:

- **Code token**: a token the lexer emits after it has removed comments and the text of string and character literals. *The lexer* in Key Components states what it emits.
- **Declaration start**: a token position where a type or member declaration may begin. *The declaration scanner* states the rule.
- **File facts**: what the scanner extracts from one counted source file. Every measured quantity is computed from file facts and project files, never from raw text, except FR-4's line count and FR-13's differing-line count.
- **Use rules U1–U4**: the lexical rule for `spurious-reference` evidence. *The candidate rules* states it.
- **Materialised fixture**: a copy of a tracked fixture tree, made by the test script in a fresh, uniquely named directory under `.work/tests/` at the repository root, that the measurement script runs over. *The test script and its fixtures* states why.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| **0093** *(this one)* | the measurement script and the record it emits: CLI, outcomes and exit statuses, the lexical rules for every measured quantity and candidate, the JSON record schema, its test script and fixtures |
| 0094 | the `refactor-modules` flow, its seven command files and the gate: the slip, how each command resolves the route, `/refactor:modules-approve`'s run contract, re-run effects, and the generation of `requirements.md` |
| 0095 | the evaluation document: `evaluation.md`'s section set, module cards, the target grammar and the verdict rules |
| 0096 | `/refactor:modules-check`: comparing the after record with the baseline and targets, module smells MS-1…MS-8 (including MS-8's public-API change detection) and follow-up scheduling |
| 0097 | how the API diff script reads source and compares it per `#if` symbol set: Roslyn syntax trees, symbol sets, member keys, normalised text and the candidates' `conditions` |

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### The numbers cannot be reproduced, so they cannot be compared

| Quantity | How a line search answers, on today's tree | What goes wrong | What the record does |
| --- | --- | --- | --- |
| `InternalsVisibleTo` occurrences | `grep -l InternalsVisibleTo` finds 2 files | both hits are doc comments (`AmbientScopeSuppression.cs:41`, `ScopeConfigurationValidator.cs:47`) | counts attributes and MSBuild items only: 0 |
| Public top-level types in core | a `^\s*public … class` regex matches 458 lines | it counts nested public types and every partial declaration, and #4659's own regex said 450 | one entry per type identity, nested types never counted |
| Test files constructing `CommandProcessor` | `new CommandProcessor\s*[(<]` matches 254 files | the regex cannot see whether a match sits in a comment or a string, so its answer cannot be trusted either way | counts code tokens only, per FR-11 |
| Spurious references | no search answers "does A use anything from B" | #4659's six were found by reading | U1–U4 decide it from code tokens |
| Before and after | two hand runs, possibly with two different patterns | a change in the number may be a change in the pattern | byte-identical output for byte-identical trees |

Three consequences follow from the table:

- A target such as `Ca Paramore.Brighter.Extensions.DependencyInjection = 10` cannot be judged unless the baseline and the after value come from the same rule.
- A rule that lives in a command's prose is a description of code that nobody runs. ADR 0072 recorded four such defects in `/spec:show-me`.
- A rule that a fixture does not exercise is a guess. NFR-2 accepts a lexical method only on condition that it meets stated precision.

The mechanism that produces these failures is the line: a line search sees characters, not tokens, so it has no idea of comment, literal, nesting or identity.

### The forces

- **No package and no build.** FR-3 forbids project files, package references, MSBuild evaluation, restore, `git` and the network. C-8 therefore rules out Roslyn.
- **Lexical, but precise.** NFR-2 lists the C# forms the fixtures must exercise: comments, four kinds of string literal, both namespace forms, attributes, generics, primary constructors, records and modifiers in any order.
- **Determinism is byte-level.** NFR-1 requires the same bytes whatever the directory, clone path, machine, time, locale or file-enumeration order.
- **`#if` branches are both read** (C-9). Core has branches that each close one brace, so reading both closes two (`src/Paramore.Brighter/Observability/DbMeter.cs:72-76`).
- **Fixture project files cannot be tracked as `.csproj`.** CI's *Check Solution Projects* step fails on any tracked `*.csproj` that `Brighter.slnx` does not list (`check_solution_projects.sh:35`). The only way round it in place is a sixth edited file, which NFR-4 forbids.
- **Fixture `bin/` and `obj/` directories cannot be tracked.** `.gitignore:23-24` ignores them, and `.gitattributes` normalises `.cs` files to LF, so a tracked CRLF case would not survive.
- **`dotnet run` owns exit status 1.** It returns 1 for a missing script or a compile error (ADR 0092), so a script status of 1 cannot mean anything specific.
- **An allow-list entry must not grant more than the script.** A path-scoped entry that lets the script write its record anywhere would let it overwrite any file without a prompt (NFR-6, AC-59).
- **Stray carriage returns break naive parsers.** A `.flow` slip with a lone `\r` throws a `NullReferenceException` in the resolver's `SlipSyntax.StepMarkers` (`resolve_route.cs:230`). Every real source file this script reads may carry CRLF, a lone CR or a BOM.
- **Agents read the record.** The record will be megabytes. A record that is one line, or one value per line, cannot be searched with `Grep` for one type.
- **One file.** A file-based app cannot share code with another without a project file (ADR 0092), so the lexer, scanner and rules live in one script.

## Decision

**One dependency-free C# file-based app lexes every counted source file once into code tokens, derives every quantity FR-4 to FR-13 define from those tokens and from the project files' XML by the rules stated here, and writes one deterministic JSON record, one entry per line, atomically to a confined output path.**

The script is a pipeline with no state between runs: arguments, discovery, project files, lexing, scanning, aggregation, candidate rules, serialisation, write. The lexer knows C# literals and comments but nothing about declarations. The scanner knows declarations but applies no threshold. Only the rule-holding roles decide anything, and they decide from recorded, rounded values. A sibling test script materialises tracked fixture trees under `.work/tests/` and asserts on record fields. One allow-list entry permits the commands' invocations, and the script itself refuses to write anywhere except a spec directory or the working directory `.work/modules/`.

### The mechanism, end to end

```mermaid
flowchart TD
    A["dotnet run modules_measure.cs -- --root R --out F"] --> B{"arguments, root and output path valid?"}
    B -->|no| U["exit 2, usage error<br/>nothing written"]
    B -->|yes| C{"R/src/*/*.csproj matches a file?"}
    C -->|no| N["exit 3, no modules<br/>nothing written"]
    C -->|yes| P["read each project file as XML<br/>references, faults, MSBuild items"]
    P --> S["enumerate counted source files<br/>bin and obj pruned"]
    S --> L["lex each file once<br/>code tokens, doc blocks, directives"]
    L --> D["scan declarations<br/>one file-facts value per file"]
    D --> G["aggregate<br/>graph, types, seams, constructions"]
    G --> K["apply the six candidate rules"]
    K --> W["serialise in memory<br/>sorted, invariant, LF"]
    W --> T["write F.tmp, then move it over F"]
    T --> OK["exit 0, success"]
```

Four invariants read off the diagram:

- Nothing is written before the record is complete. Both refusal outcomes happen before any file is read past the glob. An exception at any later step exits 70 with no record, and a previous record at the output path is unchanged.
- Each counted source file is read and lexed once. Every later stage works on file facts, so one lexing rule serves every quantity.
- Thresholds are applied last, to the values exactly as they will be recorded, after FR-6's and FR-8's rounding (FR-13).
- Order is imposed at serialisation. No stage depends on file-system enumeration order, and the writer sorts every list by a stated key.

### Where the pieces live

```mermaid
flowchart LR
    subgraph REF[".claude/commands/refactor/"]
        MS["modules_measure.cs<br/>new"]
        MT["modules_measure_tests.cs<br/>new"]
        CMD["modules-*.md commands<br/>new, ADR 0094"]
        RD["README.md<br/>flow section, ADR 0094"]
    end
    subgraph FIX[".agents/crave/test-fixtures/modules/"]
        FX["fixture trees<br/>new"]
    end
    subgraph TESTS[".work/tests/, ignored"]
        MAT["materialised fixtures<br/>and their records"]
    end
    subgraph WORK[".work/modules/, ignored"]
        TR["working records<br/>survey, suggest"]
    end
    subgraph SPEC["specs/NNNN-modules-slug/"]
        BJ["baseline.json, after.json"]
    end
    subgraph REPO["repository root"]
        SRC["src/ and tests/<br/>read only"]
        SET[".claude/settings.json<br/>the script's entry"]
    end
    CMD -->|invokes| MS
    SET -->|permits| MS
    MS -->|reads| SRC
    MS -->|writes| BJ
    MS -->|writes| TR
    MT -->|copies| FX
    MT -->|writes| MAT
    MT -->|invokes| MS
    MS -->|"reads, writes records"| MAT
```

Dependencies point from the caller to what it reads or runs. The measurement script reads no command file and no fixture definition. The test script reads the fixtures and runs the measurement script as a child process, and it never reads the script's source.

### Key Components

#### The roles, and what each is responsible for

All the roles below except the last three are types inside `modules_measure.cs`. The last three are inside `modules_measure_tests.cs`.

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Reads the command line | `Invocation` | Parses `--root` and `--out`; checks the root exists; confines the output path | deciding | — |
| Finds the projects | `ProjectCatalogue` | Knows every module and test project, its directory, and its counted source files | knowing, doing | `SourceFileFilter` |
| Filters source files | `SourceFileFilter` | Decides whether a `.cs` file is counted (FR-7) | deciding | — |
| Reads project files | `ProjectFileReader` | Parses a project or props file as XML; yields references with lines, `InternalsVisibleTo` items, or an unparseable fault | doing | `ReferenceResolver` |
| Resolves references | `ReferenceResolver` | Decides what an `Include` names: a module, an external project, nothing, or an unevaluated property | deciding | `ProjectCatalogue` |
| Tokenises C# | `CSharpLexer` | Turns text into code tokens, doc-comment blocks and directive tokens; never throws on any input | doing | — |
| Scans declarations | `DeclarationScanner` | Reads one file's tokens into file facts | doing | `CSharpLexer`, `FileFacts` |
| Holds one file's facts | `FileFacts` | Knows a file's type declarations, namespaces, using directives, names, constructions, attributes, hooks and doc blocks | knowing | — |
| Holds the graph | `DependencyGraph` | Knows the edges; computes Ce, Ca, Ca_tests, I, CT and cycles | knowing, doing | `ProjectCatalogue` |
| Holds the types | `TypeCatalogue` | Merges declarations into one type per identity per module; knows visibility, marker and state | knowing | `FileFacts` |
| Finds seams | `SeamFinder` | Decides which classes are seams, their hook counts and their deriving modules | deciding | `TypeCatalogue` |
| Counts constructions | `ConstructionIndex` | Counts the test files that construct each concrete class | doing | `TypeCatalogue`, `FileFacts` |
| Judges use | `UseEvidence` | Decides whether module A uses module B, by U1–U4 | deciding | `FileFacts`, `TypeCatalogue` |
| Applies the candidate rules | `CandidateRules` | Applies FR-13's six rules to recorded values | deciding | `DependencyGraph`, `TypeCatalogue`, `SeamFinder`, `ConstructionIndex`, `UseEvidence` |
| Writes the record | `RecordWriter` | Builds the record in fixed field order, sorts every list, writes it atomically | doing | — |
| Builds a fixture root | `FixtureMaterialiser` | Copies a tracked fixture into a fresh root under `.work/tests/`, strips `.fixture` suffixes, generates the files git cannot keep | doing | — |
| Runs the script | `MeasureRun` | Runs the measurement script as a child; captures exit status, standard error and the record | doing | — |
| Checks a record | `Check` rows | Decide each assertion; print a `FAIL` line for each failure | deciding | `MeasureRun` |

The split that matters most is between the knowing roles and the deciding roles. `TypeCatalogue` and `DependencyGraph` hold facts and never apply a threshold. `CandidateRules`, `SeamFinder` and `UseEvidence` hold the rules and never read text. A change to a threshold therefore touches one role, and a change to the lexer cannot silently change a rule.

#### The command line and its outcomes

```
dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root {directory} --out {file}
```

The `--` after the script's path is load-bearing. ADR 0072 measured that, without it, `dotnet run` reads later options such as `--file` as its own. With it, every later token reaches the script as an argument.

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Invocation.Parse(args)` | the script's arguments: `--root {dir}` and `--out {file}`, each exactly once, in either order | an `Invocation` with both paths made absolute against the current directory | usage error when an option is missing, repeated or unknown, or has no value |
| root check | `--root` | — | usage error when the root is not an existing directory |
| output check | `--out` | — | usage error when the path does not end in `.json`, its parent directory does not exist, it names an existing directory, or it is outside both `{root}/specs/` and `{root}/.work/modules/` |
| module glob | `{root}/src/*/*.csproj` | the module list | no modules when the glob matches nothing |

| Outcome | Exit status | Writes | Standard error |
| --- | --- | --- | --- |
| success | `0` | the record at `--out`, replaced atomically | zero or more `modules-measure: warning {path}:{line}: {text}` lines, in path and line order |
| usage error | `2` | nothing | one line, `modules-measure: usage: {reason}`, then the usage line |
| no modules | `3` | nothing | one line, `modules-measure: no modules: {root as given}/src/*/*.csproj matched nothing.` |
| internal fault | `70` | nothing; a previous record at `--out` is unchanged | one line, `modules-measure: fault: {exception type}: {message}` |
| any other status | `1` from `dotnet run`, `127` from a missing `dotnet`, or a runtime abort | nothing | whatever the toolchain wrote |

The script writes nothing to standard output, because the toolchain writes compiler warnings there on a recompile (ADR 0072). ADR 0094 maps the outcomes onto FR-3's messages: `3` is the no-modules message, and every status other than `0` and `3` is the tooling-fault message, naming `usage error` for `2`, `internal fault` for `70`, and `exited {n}` otherwise.

Two of FR-3's usage errors exist to scope the allow-list entry. A repeated option is a usage error, so `--root . --out x.json --root /elsewhere` cannot widen what the entry permits. An output path outside both a spec directory and the working directory is a usage error, so the entry cannot overwrite a source file. The operating system's temporary directory is not a permitted place: the test script writes each materialised fixture's record under that fixture's own `{root}/.work/modules/`, which the check already accepts. The output check's other three refusals go beyond FR-3's list: a path that does not end in `.json`, a path whose parent directory does not exist, and a path that names an existing directory.

#### The record

The record is one JSON object, UTF-8 without a BOM, with LF line endings and a final LF. The top-level object is indented. Each top-level object value is written compact on one line. Each top-level array has one element per line, and each element is written compact. A search for `"identity":"Paramore.Brighter.CommandProcessor"` therefore returns the one line that holds everything the record knows about that type.

```json
{
  "schema": "refactor-modules-record",
  "schema_version": 1,
  "totals": {"modules":4,"test_projects":1,"edges":3,"ct":6,"cycles":0,"internals_visible_to":0,"graph_faults":0},
  "candidate_rules": {"hub_module":{"min_ca":10,"min_percent_public":80.0},"public_by_necessity":{"phrases":["internal use only","not intended for direct application use"]},"inheritance_seam":{"min_hooks":10},"test_pinning":{"min_files":20,"base_prefixes":["IAmA","IAmAn"]}},
  "modules": [
    {"name":"A","path":"src/A/A.csproj","source_files":2,"lines":31,"ce":2,"ca":0,"ca_tests":1,"i":1.00,"public":1,"internal":1,"percent_public":50.0,"references":[{"line":4,"include":"..\\B\\B.csproj","kind":"module","target":"B"},{"line":5,"include":"../C/C.csproj","kind":"module","target":"C"}]},
    {"name":"B","path":"src/B/B.csproj","source_files":1,"lines":12,"ce":1,"ca":1,"ca_tests":0,"i":0.50,"public":1,"internal":0,"percent_public":100.0,"references":[{"line":4,"include":"..\\C\\C.csproj","kind":"module","target":"C"}]},
    {"name":"D","path":"src/D/D.csproj","source_files":0,"lines":0,"ce":0,"ca":0,"ca_tests":0,"i":null,"public":0,"internal":0,"percent_public":null,"references":[]}
  ],
  "test_projects": [
    {"name":"A.Tests","path":"tests/A.Tests/A.Tests.csproj","source_files":1,"lines":20,"src_modules":1,"references":[{"line":6,"include":"..\\..\\src\\A\\A.csproj","kind":"module","target":"A"}]}
  ],
  "edges": [
    {"from":"A","to":"B"},
    {"from":"A","to":"C"},
    {"from":"B","to":"C"}
  ],
  "graph_faults": [],
  "types": [
    {"identity":"Acme.Widget`1","module":"A","namespace":"Acme","name":"Widget","arity":1,"kind":"class","visibility":"public","marked":false,"abstract":false,"sealed":false,"static":false,"base_list":["IAmAWidget"],"declarations":[{"path":"src/A/Widget.cs","line":7}]}
  ],
  "seams": [
    {"identity":"Acme.Base","module":"B","hooks":12,"deriving_modules":["A"]}
  ],
  "test_constructions": [
    {"identity":"Acme.Widget`1","modules":["A"],"count":1,"files":["tests/A.Tests/WidgetTests.cs"]}
  ],
  "internals_visible_to": [],
  "candidates": [
    {"id":"inheritance-seam:Acme.Base","kind":"inheritance-seam","subject":"Acme.Base","evidence":{"module":"B","hooks":12,"deriving_modules":["A"]}}
  ]
}
```

The example is abridged: it omits module C and some types. Field order inside every object is the order shown, and the writer never reorders it.

| Field | Holds | Sorted by | From |
| --- | --- | --- | --- |
| `schema`, `schema_version` | the constant `refactor-modules-record` and the integer `1`, so that ADR 0096 can refuse to compare records of different shapes | — | this ADR |
| `totals` | `modules`, `test_projects`, `edges`, `ct`; `cycles`, the number of cycle faults; `internals_visible_to`, the number of occurrences; `graph_faults`, the number of faults | — | FR-5, FR-6, FR-12 |
| `candidate_rules` | the thresholds, the phrase list and the base-list prefixes the run applied, so a report prints what was used | — | FR-13 |
| `modules[]` | `name`, `path`, `source_files`, `lines`, `ce`, `ca`, `ca_tests`, `i`, `public`, `internal`, `percent_public`, `references[]` | `name`, then `path` | FR-4, FR-6, FR-8 |
| `test_projects[]` | `name`, `path`, `source_files`, `lines`, `src_modules` (distinct src modules referenced), `references[]` | `name`, then `path` | FR-4 |
| `references[]` | `line`, `include` as written, `kind` (`module` or `external`), `target` (a module name, or the root-relative path of an external project file) | `line`, then `include` | FR-5 |
| `edges[]` | `from`, `to` | `from`, then `to` | FR-5, FR-6 |
| `graph_faults[]` | `kind` (`cycle`, `unresolved`, `unevaluated-property`, `unparseable`); a cycle holds `modules`, sorted; the others hold `project`, `line` and, except `unparseable`, `include` | kind in that order, then `modules[0]` or `project`, then `line`, then `include` | FR-5 |
| `types[]` | `identity`, `module`, `namespace`, `name`, `arity`, `kind` (`class`, `record`, `record struct`, `struct`, `interface`, `enum`, `delegate`), `visibility` (`public` or `internal`), `marked`, `abstract`, `sealed`, `static`, `base_list`, `declarations[]` of `{path, line}` | `identity`, then `module`; declarations by `path`, then `line` | FR-8, FR-9 |
| `seams[]` | `identity`, `module`, `hooks`, `deriving_modules` | `identity`, then `module` | FR-10 |
| `test_constructions[]` | `identity`, `modules` (every module declaring a concrete class of that identity), `count`, `files` | `identity` | FR-11 |
| `internals_visible_to[]` | `path`, `line`, `form` (`attribute` or `msbuild-item`) | `path`, then `line` | FR-12 |
| `candidates[]` | `id`, which is `{kind}:{subject}`; `kind`; `subject`, in the form the next table gives for its kind; `evidence` | kind in FR-13's order, then `subject` | FR-13 |

Every sort is ordinal (`StringComparer.Ordinal`). Every path is root-relative with `/` separators. Numbers are integers except two. `i` is written with exactly two decimals and `percent_public` with exactly one, from `decimal` values rounded with `MidpointRounding.AwayFromZero` and formatted with the invariant culture. Both are `null` when FR-6 or FR-8 says so. `450` public and `33` internal therefore write `93.2` (AC-13).

The record contains no timestamp, no absolute path, no root path, no machine or user name and no sha (NFR-1). It holds no `IsPackable` value, which the Definitions keep out of the record.

Each candidate kind has FR-13's subject form and carries this evidence. The id is the kind, a colon and the subject, so a person can type it and suggest can find its line by an exact, fixed-string search (`grep -F`):

| Kind | `subject` | Example `id` | `evidence` |
| --- | --- | --- | --- |
| `hub-module` | the module name | `hub-module:Paramore.Brighter` | `ca`, `ce`, `percent_public`, `lines` |
| `public-by-necessity` | the type identity | `public-by-necessity:Paramore.Brighter.AmbientScopeSuppression` | `module`, `comments[]` of `{path, line, phrase}` |
| `inheritance-seam` | the type identity | `inheritance-seam:Paramore.Brighter.RelationDatabaseOutbox` | `module`, `hooks`, `deriving_modules` |
| `test-pinning` | the type identity | ``test-pinning:Paramore.Brighter.OutboxProducerMediator`2`` | `module`, `count`, `test_projects` (the distinct test projects of the files) |
| `spurious-reference` | `{A}->{B}`, the two module names joined by `->` with no spaces | `spurious-reference:Paramore.Brighter.Outbox.MsSql->Paramore.Brighter.Extensions.DependencyInjection` | `from`, `to`, `references[]` of `{path, line}` for each `ProjectReference` that makes the edge |
| `duplicated-module` | `{N}+{N}.V{digits}`, the two module names joined by `+` with no spaces | `duplicated-module:Paramore.Brighter.MessagingGateway.AWSSQS+Paramore.Brighter.MessagingGateway.AWSSQS.V4` | `modules` (`N`, then `N.V{digits}`), `lines` (each module's line count, in the same order), `differing_lines` |

FR-19 leaves the map from target metric names onto record fields to the ADR that fixes the record. ADR 0095's target grammar and ADR 0096's judgement both cite this table:

| Metric | Subject | Record field |
| --- | --- | --- |
| `Ce`, `Ca`, `Ca_tests`, `I`, `public`, `internal`, `% public` | a module name | `modules[name].ce`, `.ca`, `.ca_tests`, `.i`, `.public`, `.internal`, `.percent_public` |
| `hooks` | a type identity | `seams[identity].hooks` |
| `test-constructions` | a type identity | `test_constructions[identity].count` |
| `edges`, `CT`, `cycles`, `InternalsVisibleTo` | `total` | `totals.edges`, `totals.ct`, `totals.cycles`, `totals.internals_visible_to` |

#### The lexer

```csharp
static class CSharpLexer
{
    public static LexedFile Lex(string text);
}
sealed record LexedFile(IReadOnlyList<Token> Tokens, IReadOnlyList<DocBlock> DocBlocks, IReadOnlyList<Warning> Warnings);
```

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Lex(text)` | the decoded file text | code tokens, each with its 1-based line; doc-comment blocks with their first line and their text; directive tokens; warnings | never throws. An unterminated comment or literal at end of file ends the file and adds a warning |

The lexer recognises these forms:

- Comments: `//`, `/* */`, and doc comments `///` and `/** */`. A line of four or more slashes is an ordinary comment. Consecutive `///` lines form one doc block.
- Regular strings with escapes, and verbatim strings with doubled quotes. Raw strings open with three or more quotes and close with the same count, on any later line.
- Interpolated strings in every combination of `$`, `@` and raw quotes, including `$$"""`. Holes are code: the lexer pushes a hole on the opening brace run whose length the dollar count sets, and lexes nested strings, braces and parentheses inside it.
- Character literals, including `'{'`, `'"'` and escapes.
- Identifiers, with a verbatim `@` prefix removed, and keywords. Contextual keywords such as `record`, `file`, `partial` and `global` are identifiers that the scanner reads in context.
- Punctuation as single characters. `>>` is two `>` tokens, so nested generic lists close correctly.
- A literal's content never reaches the token stream. Each literal becomes one `Literal` token, so adjacency such as `new Foo(` survives and text inside a literal cannot form a token.
- Preprocessor lines: a `#` that is the first non-blank character of a line in code mode starts a directive. `#if`, `#elif`, `#else` and `#endif` become directive tokens. Every other directive line, such as `#region Licence`, is skipped to the end of the line.

Text handling is defensive, after the resolver's lesson:

- The file is decoded as UTF-8 with a BOM removed. An invalid byte becomes U+FFFD instead of an exception.
- A line comment ends at any C# new-line character: LF, a lone CR, CRLF, U+0085, U+2028 or U+2029. Line numbers count LF only, so they agree with `git`, editors and FR-4's line count.
- The lexer reads one character at a time against the text length. It never splits on a separator and indexes the parts.

#### The declaration scanner

```csharp
static class DeclarationScanner
{
    public static FileFacts Scan(string path, LexedFile lexed);
}
```

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Scan(path, lexed)` | one file's lexed tokens | file facts: type declarations with modifiers, attributes, base list, arity, line and hook count; declared namespaces; using directives; identifier set; dotted-name prefixes; constructions; attribute names; doc blocks attributed to types | never throws. A `}` with no open scope is ignored and adds a warning |

The scanner keeps a stack of scopes: file, namespace, type, and *other*, which is every brace that opens neither a namespace nor a type.

- A **declaration start** is the first token of a file, or the token after `{` or `;` at file, namespace or type scope, after a `}` that returns to such a scope, or after the `]` of an attribute list at a declaration start.
- From a declaration start the scanner reads attribute lists, then a run of modifiers: `public`, `internal`, `private`, `protected`, `file`, `static`, `sealed`, `abstract`, `partial`, `readonly`, `ref`, `unsafe`, `new`, `extern`, `virtual`, `override`, `async`, `volatile`, `required`, `const` and `fixed`, in any order.
- If the next token is `class`, `struct`, `interface`, `enum`, `delegate` or `record` (optionally followed by `class` or `struct`), the declaration is a type. It is top-level when the scope is file or namespace, and nested when the scope is type. A type keyword anywhere else, such as `where T : class` or an anonymous `delegate`, declares nothing.
- A type header is read to its `{` or `;`. It holds the name, a type-parameter list whose top-level comma count plus one is the arity, an optional primary-constructor parameter list, an optional base list after `:`, and optional `where` constraints. A delegate's name is the last identifier before its parameter list.
- Base-list entries are split on top-level commas, and a base-constructor argument list is dropped. Each entry is recorded with whitespace removed, for example `IAmAnOutboxProducerMediator<TMessage,TTransaction>`. Its simple name and arity are derived for matching.
- `namespace X.Y {` pushes a namespace scope, and nested blocks join their names with `.`. `namespace X.Y;` sets the namespace for the rest of the file.
- At type scope directly inside a top-level class body, a member whose modifier run holds `protected` without `private`, and holds `virtual` or `abstract`, adds one hook to that class.
- `using` directives are read at file and namespace scope only, including `global using`, `using static` and aliases. A `using (…)` statement sits in an *other* scope and is not a directive.
- Constructions are read everywhere: `new`, then an identifier, then `(` for arity 0, or `<` and a balanced list for arity n.
- Attribute lists at file or namespace scope with an `assembly:` or `module:` target are file attributes, read for FR-12.
- Each doc block is attributed to the top-level type whose declaration it immediately precedes, or whose body contains it.

`#if` groups keep their tokens and lose only their brace effect:

- At `#if` the scanner saves its whole state.
- At the first `#elif` or `#else` of the group, it saves the state reached at the end of the first branch and restores the state from `#if`.
- At `#endif` it restores the end-of-first-branch state.

Every branch is therefore read, as C-9 requires, and the nesting that follows the group is the first branch's. `DbMeter.cs`'s two closing braces become one. Groups nest, so the saved states form a stack.

#### The detection rules, quantity by quantity

| Quantity | Rule | Fixture |
| --- | --- | --- |
| Modules and test projects (FR-4) | the ordinal `.csproj` files directly inside each directory of `{root}/src` and `{root}/tests`; name is the file name without `.csproj` | `graph` |
| Lines (FR-4) | the count of LF bytes, plus one when the file is non-empty and its last byte is not LF, summed over counted source files | `types` |
| References (FR-5) | every `ProjectReference` element with an `Include`, matched by local name in the project file itself, under any `Condition`; its line is the element's start line from `XDocument` line information | `graph` |
| Resolution (FR-5) | `\` read as `/`; joined to the project's directory; `.` and `..` removed lexically; then matched ordinally against the module and test-project paths. Any other existing project file is external, where "existing" is checked segment by segment against ordinal directory listings, so a case mismatch is unresolved on every file system. A path that leaves the root is unresolved. An `Include` holding `$(` is an unevaluated property and is never resolved. A wildcard `Include` is read as a literal path | `graph`, `faults` |
| Unparseable (FR-5) | an `XmlException` from `XDocument.Load`; the fault records the exception's line number, never its localised message | `faults` |
| Coupling (FR-6) | edges are distinct ordered pairs of distinct modules; a self-reference makes no edge; Ce, Ca and Ca_tests by the Definitions; I as `decimal`; CT as twice the edge count | `graph` |
| Cycles (FR-5) | Tarjan's strongly connected components over the edges; each component of two or more modules is one fault | `faults` |
| Counted source files (FR-7) | every `.cs` file under `src/` and `tests/`, attributed to the nearest ancestor directory that holds a matched project file; a directory named exactly `bin` or `obj` is pruned and never entered; the name suffixes are compared ignoring case; the first five LF-separated lines are searched for `<auto-generated` ignoring case; reparse points are skipped; when one directory holds two matched project files, its files go to the ordinally first | `types` |
| Top-level types (FR-8) | the scanner's top-level declarations, merged by identity within a module whether or not each says `partial`; `public` on any declaration makes the type public; abstract, sealed and static are true when any declaration says so; the kind and the namespace come from the first declaration by path and line; `base_list` joins every declaration's entries in path-then-line order, keeping each entry once, so the first declaration's first entry stays first | `types` |
| Marker (FR-9) | an attribute in a type declaration's attribute lists whose name, after an optional `global::` and namespace qualification, is `EditorBrowsable` or `EditorBrowsableAttribute`, and whose first argument's tokens are `EditorBrowsableState.Never`, optionally qualified by `System.ComponentModel` | `marker` |
| Seams (FR-10) | a public, non-sealed top-level class with hooks summed over its declarations at one or more; deriving modules are the other modules holding a top-level class whose first base-list entry has the seam's simple name and arity | `seams` |
| Constructions (FR-11) | for each test-project counted source file, the set of `(simple name, arity)` pairs it constructs; a class counts that file when its name and arity are in the set; concrete means kind `class` or `record`, not abstract and not static, public or internal; every concrete class gets an entry, with count 0 when no file constructs it | `tests` |
| `InternalsVisibleTo` (FR-12) | an attribute named `InternalsVisibleTo` or `InternalsVisibleToAttribute`, with any qualification, in any attribute list of a counted source file; or an XML element of that local name in a module or test-project file, or in `src/Directory.Build.props`, `tests/Directory.Build.props` or `{root}/Directory.Build.props`; XML comments are not elements, and doc comments are not code | `ivt`, `ivt-props` |

An unparseable props file contributes no occurrence and is recorded as an `unparseable` fault with its path, so a broken props file can never hide an occurrence silently.

#### The candidate rules

| Kind | Rule, on recorded values |
| --- | --- |
| `hub-module` | `ca >= 10` and `percent_public >= 80.0`; a null `percent_public` never qualifies |
| `public-by-necessity` | a public type with a doc block, attributed to it, whose text contains a phrase from the list. The block's `///` or `*` prefixes are removed, then every `<…>` tag, then whitespace runs collapse to one space, and the text is lower-cased with the invariant culture before an ordinal search. The list is exactly `internal use only` and `not intended for direct application use` |
| `inheritance-seam` | a seam with one or more deriving modules and `hooks >= 10` |
| `test-pinning` | a public concrete class with `count >= 20`, one of whose base-list entries has a simple name beginning `IAmA` or `IAmAn` |
| `spurious-reference` | an edge (A, B) for which none of U1–U4 holds |
| `duplicated-module` | a module `N` and a module whose name is `N.V` followed by one or more ASCII digits; each such pair is one candidate |

The use rules decide whether A uses B. The rules read A's counted source files' code tokens only, never comments or literal text. Interpolation holes are code.

- **U1, using directive.** A `using`, `global using` or `using static` directive, or an alias target, whose name equals a namespace declared in B.
- **U2, qualified name.** A dotted name in A's code, after an optional `global::`, that is not a namespace declaration or a using directive, and that has a proper prefix at a dot boundary equal to a namespace declared in B.
- **U3, simple name.** An identifier token in A, outside A's own namespace declarations, equal to the simple name of a public top-level type of B. For a type whose name ends `Attribute`, the name without the suffix also matches.
- **U4, shared namespace.** A declares a namespace whose full name equals one that B declares.

A namespace declared in B is the full name of a namespace declaration in B's counted source files, not each of its prefixes. Every rule errs towards "used". A false "used" only hides a candidate, while a false "unused" would suggest removing a reference that the build needs. On today's tree a rough check over the rules finds no use of `Paramore.Brighter.Extensions.DependencyInjection` in exactly the six outbox modules that #4659 named.

The differing-line count reads raw text, not tokens. Counted source files of `N` and `N.V{digits}` are paired by path relative to each module's directory. For a paired path, each file's lines are split on LF, trailing whitespace is trimmed and blank lines are dropped. The count is the size of the multiset symmetric difference of the two line lists. For an unpaired path, every non-blank line counts. The pair's `differing_lines` is the sum.

#### Known limitations

The README's known-limitations list, which ADR 0094 places, carries these items. NFR-2 makes them documentation, not defects.

- `#if` branches are not evaluated. Every branch is read, and the nesting after a group follows its first branch.
- `<Compile Include>` links are not attributed to the linking project, and `<Using Include>` items in a project file are not evidence of use.
- FR-11 does not count target-typed `new(…)`, a qualified `new N.Foo(…)`, or an initializer-only `new Foo { … }`. It does count `public new Foo<T> Bar()`, which hides a member and constructs nothing.
- Name-based matching can match a same-named type in another namespace. This affects FR-10's deriving modules, FR-11's counts, `test-pinning`'s prefix test, and U3.
- A use that appears only in a doc comment's `cref`, or a reference that exists only for the build (an analyzer, or `ReferenceOutputAssembly="false"`), has no code token, so its edge can be a `spurious-reference` candidate.
- The script reads the file system, not `git`. Any file present is measured, apart from `bin`, `obj` and FR-7's generated forms.
- In a file whose only line breaks are lone CRs, every declaration reports line 1.
- Two project files with the same name make every name-keyed field ambiguous. The script writes a warning and does not refuse.
- Nothing under `samples/` is measured.

#### The test script and its fixtures

```
dotnet run .agents/crave/scripts/refactor/modules_measure_tests.cs
```

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| the test script | none; the current directory is the repository root | one `FAIL {row}: {message}` line per failed assertion, `INFO` and `WARN` lines, then a summary | exits `1` on any failed assertion, on a missing fixture root, or when the measurement script does not run at all; otherwise `0` |
| `FixtureMaterialiser` | a fixture name | a fresh, uniquely named root `.work/tests/{random}` under the repository root, which it locates from the script's own location, creating `.work/` and `.work/tests/` as needed and `.work/.gitignore` holding `*` when it is absent; the root is deleted in a `finally` | a missing fixture directory is a `FAIL` |
| `MeasureRun` | a root, an output path and an optional working directory and culture | exit status, standard error, and the record's raw text and `JsonDocument` | a record that does not parse as one JSON object is a `FAIL` |

The fixtures are tracked under `.agents/crave/test-fixtures/modules/`, one directory per tree, each with a `README.md` stating its purpose. A tracked file whose name ends in `.fixture` is copied with that suffix removed. Every `.csproj` and `Directory.Build.props` in a fixture is therefore tracked as `{name}.csproj.fixture` or `Directory.Build.props.fixture`. No tracked file under `.claude/` is an MSBuild file, so `Brighter.slnx`, CI's build and CI's solution check cannot reach a fixture. The script never runs against the tracked tree itself, only against a materialised copy.

The test script does not use the operating system's temporary directory, and ADR 0096's API diff test script follows the same rule. Every copy lives under `.work/tests/`, which `.work/.gitignore` ignores, following ADR 0094's rule for creating that file: write it holding `*` when it is absent, and never rewrite an existing one. `.work/tests/` is deliberately not `.work/modules/`, so suggest's `rm -rf .work/modules` cannot remove a materialised copy or a scratch repository in progress; only the repository row's kept record, `{repository}/.work/modules/repository-row.json`, lies where that removal reaches. Each row writes its record to `{root}/.work/modules/` inside its own materialised root, creating that directory first. The module glob and the test-project glob never reach `.work/`, so a record there is never measured.

| Fixture tree | Holds | Asserted |
| --- | --- | --- |
| `graph` | modules A, B, C and isolated D; A references B with `\` and with `/`; a `Condition`ed reference; a reference to a test project | edges (A,B), (B,C), (A,C) once each; Ce, Ca, Ca_tests; I `1.00`, `0.50`, `0.00`, `null` as raw text; edge count 3, CT 6; the test-project reference `external` |
| `faults` | A and B referencing each other; B referencing `..\Gone\Gone.csproj`; an `$(…)` include; one malformed project file | outcome `0`; cycle `[A, B]`; the unresolved fault with its line; the unevaluated-property fault; the unparseable module still listed with no references |
| `no-src` | a `README.md` and a test project only | outcome `3`; no file at the output path |
| `types` | every NFR-2 form, plus the `DbMeter` `#if` shape followed by a top-level type, and literals holding braces and type keywords | exact public and internal counts and identities; `Foo` and ``Foo`1``; the two-file partial once; nested, commented and raw-string types absent; `file` and no-modifier types internal; `percent_public` `null` for a module with no types |
| `marker` | each accepted form, including the second-partial form, and `Advanced`, a commented marker and a member-level marker | `marked` true and false as stated |
| `seams` | hooks in every modifier order; `private protected virtual`; `protected internal virtual`; `protected override`; derivation by the first and by the second base-list entry | hook counts; deriving modules from the first entry only |
| `tests` | FR-11's cases, an internal concrete class, two same-named classes in two modules, and the three uncounted forms | counts and file lists; equal counts for the same-named pair |
| `ivt` | `[assembly: InternalsVisibleTo("X")]`, `<InternalsVisibleTo Include="X" />` in a project file, and a doc-comment mention | exactly 2 occurrences with paths and lines (AC-18) |
| `ivt-props` | an item in the root props file, an XML-commented item in `tests/Directory.Build.props`, and the word in a string literal | exactly 1 occurrence |
| `candidates` | one positive and one near-miss per kind, at each boundary | each positive listed and each near-miss absent (AC-21, AC-68); the `N` and `N.V2` pair's `differing_lines` equal to its README's hand count |

The test script generates the files that git cannot keep, and the files too regular to read:

| Generated into | Files | Why |
| --- | --- | --- |
| `types` | `src/A/bin/Debug/Hidden.cs` and `src/A/obj/Debug/A.AssemblyInfo.cs`, each declaring a public type | `.gitignore:23-24` |
| `types` | a CRLF copy of a tracked file, a BOM-prefixed copy, and a file whose line comment ends in a lone CR followed by a declaration | `.gitattributes` normalises `.cs` files to LF |
| `candidates` | the hub modules' types: H1 with 323 public and 81 internal (79.95 raw, recorded `80.0`), H2 with 318 public and 80 internal (79.90 raw, recorded `79.9`), both with Ca 10, and H3 with Ca 9 and 100% public | 404 and 398 one-line declarations are arithmetic, not reading matter; the README states it |
| `candidates` | 20 and 19 test files constructing the positive and near-miss `test-pinning` classes | the same |

The script also runs these rows, which use no tree of their own. NFR-7's table names a `determinism` fixture. The Determinism row below discharges it, over the `candidates` tree, because a determinism check needs only a tree to re-measure, not a tree of its own, and `candidates` exercises every candidate kind as well as the graph and type counts they rest on. There is therefore no `determinism` directory, and NFR-7 stands as written.

- **Usage.** Each FR-3 usage error, including a repeated `--root` and an output outside every permitted place, and each of the output check's three further refusals, gives `2` and writes nothing (AC-8).
- **Determinism.** The `candidates` fixture is materialised twice, the second time with its files created in reverse order. The second run starts from another working directory, itself under `.work/tests/`, with `LANG` and `LC_ALL` set to `tr_TR.UTF-8`. Both records must be byte-identical, and neither may contain its materialised root's path (AC-19). The run also asserts that the raw text holds a literal backtick identity and a literal `->`, which would fail if the writer fell back to the default encoder.
- **Repository.** The script runs over the repository root and writes its record to `{repository}/.work/modules/repository-row.json`, creating `.work/modules/` and, when absent, `.work/.gitignore` first. The file is kept after the row, so that acceptance can search it, and each run overwrites it. The row asserts only what holds for any tree: outcome `0`, CT equal to twice the edge count, every edge endpoint a module, and a byte-identical second run. It prints AC-9's, AC-14's, AC-16's, AC-17's and AC-18's figures as `INFO` lines and the run time as a `WARN` line when it exceeds 60 seconds (NFR-9). The figures themselves are checked by hand at acceptance, because asserting them would fail on every unrelated change to the tree.

#### Where each type is touched

| File | Type or section | Change |
| --- | --- | --- |
| `.agents/crave/scripts/refactor/modules_measure.cs` | every role in the first table except the last three | **new**, mode `100644`, no first-line marker |
| `.agents/crave/scripts/refactor/modules_measure_tests.cs` | `FixtureMaterialiser`, `MeasureRun`, `Check` rows | **new**, mode `100644` |
| `.agents/crave/test-fixtures/modules/` | ten fixture trees and their READMEs | **new** |
| `.claude/settings.json` | `permissions.allow` | **one entry** for the script: `Bash(dotnet run .agents/crave/scripts/refactor/modules_measure.cs -- --root . --out :*)`. ADR 0094 adds the flow's `rm` entry, and ADR 0096 the API diff script's entry |
| `.claude/commands/refactor/README.md` | the flow's section | the measurement-script and known-limitations text, placed by ADR 0094 |

These are deliberately unchanged:

- every file under `src/` and `tests/`, and `Brighter.slnx` (NFR-11)
- `.github/solution-project-exclusions.txt`, `.gitignore` and `.gitattributes`
- `resolve_route.cs`, `show_me_facts.cs` and their test scripts, whose patterns this script copies and does not share
- the `deny` list and every existing entry in `.claude/settings.json`

### Technology Choices

#### Why a hand-written lexer rather than Roslyn or a regular expression

FR-3 forbids package references and C-8 forbids Roslyn. A file-based app could name Roslyn with a `#:package` directive, but that needs a restore and the network (NFR-8). A regular expression sees lines, which is the defect the problem table shows. A lexer is the smallest thing that knows where a comment or a literal ends. C# literals are the only part of the language whose extent cannot be found by matching braces, so the lexer is where the precision NFR-2 asks for lives.

#### Why fixtures are materialised rather than measured in place

A tracked fixture `.csproj` fails CI's solution check, and a tracked `bin/`, `obj/` or CRLF file does not survive git. The two ways round it are a materialised copy and an exclusions-file edit for every fixture project. The edit is a sixth existing file, which NFR-4 and AC-57 forbid. Materialisation also gives every row a fresh tree, so no run can leave residue that another run reads.

#### Why the exit statuses are 0, 2, 3 and 70

`dotnet run` uses 1 itself, and a missing `dotnet` gives 127. Status 2 is the conventional usage status. Status 3 is the next unused small number, and it is not one the toolchain produces. Status 70 is `EX_SOFTWARE` from `sysexits.h`, which names an internal fault. Each outcome is therefore distinguishable by status alone, as FR-3 requires, and a status the script never chose always reads as a tooling fault.

#### Why one allow-list entry, and why the script confines its output

The commands' four invocations differ only in the output path: `.work/modules/survey-record.json` for survey, `.work/modules/suggest-record.json` for suggest, `baseline.json` for evaluate and `after.json` for check. One entry, fixed up to `--out`, covers all four, so the script needs no second entry. The script's own refusals do the scoping instead: an output outside both a spec directory and the working directory `.work/modules/`, or a repeated option, is a usage error. The flow's other entries do not run this script: an exact `rm` rule for `.work/modules`, which removes working files and which ADR 0094 decides, and the API diff script's entry, which ADR 0096 decides. The test script needs no entry, because a person runs it, as with `show_me_facts_tests.cs` (ADR 0072).

#### Why one entry per line

An indented record puts each value on its own line, so a type's facts span twenty lines that a search cannot gather. A compact record is one line of megabytes. One entry per line makes each module, type, seam and construction list one searchable line, and the JSON is still one parseable object. Each element is serialised compact with the relaxed encoder and written into the indented array as a raw value. The writer sets its new-line string to LF explicitly, because .NET's default is the platform's.

#### Why the brace structure follows the first `#if` branch

C-9 requires both branches to be read, so a declaration in either branch is measured. Reading both branches' braces would misplace every declaration after a group whose branches each close a scope, as `DbMeter.cs` and `MessagingMeter.cs` do. Restoring the scanner's state at each branch keeps every token and one structure. When the branches differ in structure, the first branch is the one whose nesting the file keeps, and the limitation says so.

#### Why the record carries `schema_version` and `candidate_rules`

A baseline record is committed and may be compared with an after record from a later version of the script. The version lets ADR 0096 refuse a comparison it cannot make. The thresholds and phrase list are part of what FR-13's candidates are, and recording them lets the survey print the rules that produced its list rather than a copy that may have drifted.

#### Why the expectations are code in the test script

ADR 0092 put expectations in JSON files because each new flow adds cases without editing a script. No such growth applies here: NFR-7 fixes the fixture set, and a new measured quantity is a change to both scripts anyway. Assertions in code are type-checked and can compare raw text where a decoded value would hide a formatting defect.

### Implementation Approach

Numbered in commit order. Each behavioural step is test-first: the fixture and its row land first and fail, and then the script code makes them pass.

1. **Structural.** Add `.agents/crave/test-fixtures/modules/` with `graph`, `faults` and `no-src`, each project file suffixed `.fixture`. `git ls-files -- '*.csproj'` must still list only the paths it listed before, so `check_solution_projects.sh:35` stays green.
2. **Behavioural.** Add the test script's harness: `FixtureMaterialiser`, `MeasureRun` with `ArgumentList` and the `--` separator as in `show_me_facts_tests.cs:522-524`, the `FAIL` reporter and the pre-check that the script runs at all. Add the usage rows and the `no-src` row. Then add the script's skeleton: `Invocation`, the outcomes with the constants `0`, `2`, `3` and `70` (not `resolve_route.cs:9-11`'s shared `1`), the module glob, and `RecordWriter`'s atomic write as in `show_me_facts.cs:356-375`, with `NewLine` set to LF.
3. **Behavioural.** Add the `graph` and `faults` rows, then `ProjectFileReader`, `ReferenceResolver` and `DependencyGraph` with Tarjan's algorithm.
4. **Behavioural.** Add the `types` fixture, its generated files and its rows. Then add `SourceFileFilter`, `CSharpLexer`, `DeclarationScanner`, `FileFacts` and `TypeCatalogue`. Include the `DbMeter.cs:72-76` shape and the lone-CR case, which is the resolver's `resolve_route.cs:230` failure turned into a fixture.
5. **Behavioural.** Add the `marker` fixture and rows, then the marker rule.
6. **Behavioural.** Add the `seams` fixture and rows, then `SeamFinder`. `RelationDatabaseOutbox.cs:17`'s primary constructor is the shape the header parse must pass.
7. **Behavioural.** Add the `tests` fixture and rows, then `ConstructionIndex`.
8. **Behavioural.** Add the `ivt` and `ivt-props` fixtures and rows, then the FR-12 rules.
9. **Behavioural.** Add the `candidates` fixture, its generated hub and test files, and its rows, then `UseEvidence` and `CandidateRules`.
10. **Behavioural.** Add the determinism and repository rows. Fix any ordering, culture or encoder defect they expose.
11. **Structural.** Add the one entry to `.claude/settings.json`, after `:42`'s `show_me_facts.cs` entry.
12. **Documentation.** Hand ADR 0094 the README text: what the script emits, how it is invoked, that users do not invoke it directly, the outcome table, and *Known limitations*.
13. **Verification, by hand.**
    1. Run the test script; it exits `0` (AC-60).
    2. Change one expected value in a row; the script prints that row's `FAIL` and exits `1`; revert (AC-60).
    3. Read the repository row's `INFO` lines against AC-9, AC-14, AC-16, AC-17 and AC-18, and the timing against AC-62.
    4. Run the test script on a checkout made with `core.autocrlf=true`.
    5. Confirm `git diff --stat $(git merge-base HEAD master) -- src tests Brighter.slnx` is empty (AC-63).

## Consequences

### Positive

- Every number the flow states has one source, a tested rule in one file (FR-3, NFR-10).
- Baseline and after records are comparable byte for byte, so a change in a value is a change in the tree (NFR-1).
- Each FR's rule is in one table, with the fixture that proves it beside it (NFR-2, NFR-7).
- The use rules make `spurious-reference` a mechanical finding, and they err in the safe direction (FR-13).
- A lone CR, a BOM, invalid UTF-8 or an unterminated literal produces a warning, never a crash.
- The record is searchable one entry at a time, which suits an agent's `Grep`.
- No fixture can reach `Brighter.slnx` or a CI build, and the solution check stays green (NFR-7, NFR-11).
- One allow-list entry for the script, which permits nothing but this script writing a record into a spec directory or the working directory (NFR-6, AC-59).
- No test run writes outside the repository, and suggest's `rm -rf .work/modules` cannot remove a materialised copy or a scratch repository.

### Negative

- The script is one large file, estimated at 2,000 lines, because a file-based app cannot be split without a project file.
- The record is large and tracked. `test_constructions` holds a file list for every class that tests construct. A rough estimate from 5,489 test files is one to three megabytes per record, and each modules spec commits two records. The first repository run will measure it.
- The lexical limitations are real. In particular, the FR-11 pattern misses qualified and initializer-only constructions, and U3 can hide a spurious reference behind a same-named identifier.
- A person cannot point the script at a tracked fixture directory. The test script, or a hand copy that strips the `.fixture` suffixes, is the only way to run a fixture.
- The `candidates` fixture's hub modules and pinning test files are generated, so a reader sees their arithmetic in a README, not their files.
- The acceptance figures are not a regression test. After acceptance, nothing fails when the lexer drifts on the real tree in a way no fixture covers.
- The output-path refusals mean a person who wants a record elsewhere must write it to the working directory and copy it.
- Behaviour on Windows is untested. In particular, whether the confinement check accepts `{root}/specs/` and `{root}/.work/modules/` with `\` separators has not been checked there.

### Risks and Mitigations

- **Risk: new C# syntax confuses the scanner**, for example C# 14 extension blocks or a structure split across `#if` branches. Mitigation: a `}` with no open scope and an unterminated construct each produce a warning with path and line, and the repository row prints the warnings, so a regression is visible on the first run. A new form gets a `types` case before the fix.
- **Risk: the requirements' current-tree figures have drifted.** Today a line regex finds 254 files for `CommandProcessor` and 136 for ``OutboxProducerMediator`2``, against AC-17's 252 and 131, and no matching file has only commented matches. Mitigation: step 13 re-measures at acceptance and records the measured figures. The lexical rule, proven by the `tests` fixture, is authoritative.
- **Risk: the record outgrows what an agent can read.** Mitigation: one entry per line keeps each entry readable on its own, and ADR 0094 and ADR 0095 read by search, never whole.
- **Risk: the permission matcher prompts on a command's output path.** Mitigation: the entry's fixed part ends before the path, and every command passes a literal relative path, under `.work/modules/` or `specs/`, so no variable is expanded.
- **Risk: two modules share a type identity**, so a `hooks` or `test-constructions` target names two entries. Mitigation: `seams` keys by identity and module, and `test_constructions` lists every declaring module. ADR 0096 decides how a target treats more than one.

## Alternatives Considered

### Alternative 1: Roslyn through a `#:package` directive

A file-based app can reference `Microsoft.CodeAnalysis.CSharp` and get a real syntax tree. FR-3 forbids package references, C-8 rules out Roslyn, and the restore needs the network, which NFR-8 forbids. It would also still be lexical with respect to `#if`, unless the script chose preprocessor symbols, which no rule here can choose.

### Alternative 2: Line regular expressions, as #4659 used

They are short and fast. The problem table shows what they return: they cannot exclude comments or literals, tell nesting, or merge partials. NFR-2's fixtures would fail.

### Alternative 3: MSBuild evaluation of project files

Evaluation would resolve `$(…)` properties, imports and conditions. FR-3 forbids it, it needs a restore, and it would make the record depend on the installed SDK's evaluation.

### Alternative 4: Track fixture `.csproj` files and list them as solution exclusions

The fixtures could then be measured in place. Every fixture project needs its own exact line in `.github/solution-project-exclusions.txt`, which is a sixth edited file (NFR-4, AC-57). It also leaves `bin/`, `obj/` and CRLF cases untrackable, so materialisation would still be needed for those.

### Alternative 5: Write the record to standard output

The command would capture output instead of reading a file. ADR 0072 measured that a recompile writes compiler warnings to standard output, so a contract there passes every warm test and fails on a fresh clone.

### Alternative 6: A record nested by module

Each module would hold its own types and seams. Check compares types by identity across modules (MS-2, MS-7), and a type that moves module would change position in the record. A flat `types` list keyed by identity and module makes those comparisons direct.

### Alternative 7: Read only the first branch of each `#if` group

This is simpler and keeps braces balanced. It contradicts C-9, which states that both branches are read, and it would drop declarations that exist only under another framework's symbol.

### Alternative 8: Expectations as JSON files, after ADR 0092

Expectation files keep a growing set of cases out of a script. This fixture set does not grow without script changes, and code rows can assert raw text, which the determinism and number-format checks need.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
- Related ADRs (this ADR supersedes none of them):
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): the counting and judging seam, the file-based app, the `--` separator, the relaxed encoder, the atomic write, and the one path-scoped allow-list entry
  - [0092-routing-fixtures-and-test-scripts](0092-routing-fixtures-and-test-scripts.md): framework-free test scripts, fixtures under `.agents/crave/test-fixtures/`, cases generated where git cannot keep them, and `dotnet run`'s exit status 1
  - [0089-slips-resolver-and-routing](0089-slips-resolver-and-routing.md): strictly parsed inputs in a read-only file-based app
  - [0078-spec-family-machine-readable-forms](0078-spec-family-machine-readable-forms.md): machine-readable forms in the `/spec` family
  - [0065-add-frontmatter-to-adrs](0065-add-frontmatter-to-adrs.md): the frontmatter this ADR will carry
  - [0094-refactor-modules-flow-commands-and-gate](0094-refactor-modules-flow-commands-and-gate.md), [0095-modules-evaluation-document](0095-modules-evaluation-document.md), [0096-modules-check](0096-modules-check.md) and [0097-modules-api-diff-roslyn-syntax](0097-modules-api-diff-roslyn-syntax.md): the sibling ADRs in *Where this ADR sits*
- Code and configuration: `.agents/crave/scripts/spec/show_me_facts.cs`, `.agents/crave/scripts/spec/show_me_facts_tests.cs`, `.agents/crave/scripts/spec/resolve_route.cs`, `.agents/crave/scripts/refactor/comment_census.cs`, `.claude/settings.json`, `check_solution_projects.sh`, `.github/workflows/ci.yml`, `.gitignore`, `.gitattributes`
- External references: [C# lexical structure](https://learn.microsoft.com/dotnet/csharp/language-reference/language-specification/lexical-structure); [raw string literals](https://learn.microsoft.com/dotnet/csharp/language-reference/tokens/raw-string); [file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps); Tarjan, R. E., "Depth-first search and linear graph algorithms", *SIAM Journal on Computing* 1(2), 1972; `sysexits.h` (`EX_SOFTWARE`)
