---
id: 0097-modules-api-diff-roslyn-syntax
title: "The API Diff Script Reads C# with Roslyn Syntax Trees"
status: Proposed
author:
  - "Ian Cooper"
created: 2026-12-05
summary: "modules_api_diff.cs reads C# with Roslyn syntax trees instead of a copied lexer: a version-less #:package Microsoft.CodeAnalysis.CSharp pinned by Directory.Packages.props, one parse per symbol set its own #if directives can select (capped at four symbols) merged into per-key variants, and every member key and normalised text (NormalizeWhitespace, no trailing ;, const values only, literals blanked) taken from the syntax tree. ADR 0096's CLI, candidate contract and comparison stay."
tags:
  - "meta"
  - "workflow"
  - "testing"
---

# 0097. The API Diff Script Reads C# with Roslyn Syntax Trees

Date: 2026-12-05

## Status

Proposed

## Context

`/refactor:modules-check` finds public-API changes with `modules_api_diff.cs`. The script reads C# with a copy of the measurement script's lexer, and then applies hand-written rules to decide where a member ends, what its parameters are and what its text is. Each rule handles only part of the language, so changes that break callers can go unreported, and changes that break nothing can be reported. Every fix so far has added another hand-written rule, which then needs its own fix.

### Terms

- **API candidate**, **scope base**, **scope head**: [0096 § Terms](0096-modules-check.md#terms).
- **Member key** and **normalised text**: *Member keys* and *Member text* below state them. They replace ADR 0096's statement of both.
- **Symbol set**: the set of conditional-compilation symbols that the script treats as defined for one parse of a file. *Which `#if` branches are read* states how the script chooses a file's symbol sets.
- **Variant**: one distinct normalised text of a member key on one side. *How parses merge* states when one key has several variants.

### Scope

**Parent requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**In scope**:

- C-8, API diff half: the script references `Microsoft.CodeAnalysis.CSharp` through a `#:package` directive with no version, and central package management supplies the pinned version. It builds syntax trees only, and takes every member key and text from them.
- C-8, the `#if` question: the script parses each file once per symbol set that its directives can select, and merges the results.
- NFR-8, API diff half: the script runs offline once the package is in the local NuGet cache. The refactor README says so.
- FR-25, MS-8, contributing: a syntax tree replaces the hand-written reading rules, so the detection that ADR 0096 owns sees const values, every declarator, array parameter types and every `#if` branch.
- NFR-2 and C-9, contributing: the API diff script's known limitations change, and the refactor README documents the new list.
- NFR-6 and AC-59, contributing: the existing allow-list entry for the script covers the new reading. No entry is added.
- NFR-11: nothing under `src/` or `tests/` changes, and no project is added to `Brighter.slnx`.
- AC-47: the three AC-47 fixture cases keep their keys. Only their texts are re-pinned.
- Untagged: the acceptance suite's re-pinned texts and new cases, and the retirement of the lexer copy and of `tasks.md`'s rule S11 for this script.

**Out of scope**:

- The script's CLI, `--out` confinement, exit statuses `0`, `2` and `70`, the candidate file's shape, the candidate kinds, the comparison and pairing rules, the baseline filter, `not_in_baseline`, and which files are read. ADR 0096 decides them, and this ADR keeps them.
- Check's procedure P1 to P13, MS-1 to MS-8, `check.md`, checklist C1 to C12, and the baseline SHA-256. ADR 0096 decides them.
- The measurement script, its lexer and its record. ADR 0093 decides them, and this ADR changes nothing in them.
- The flow's commands, `.work/modules/` and the README's flow blocks. ADR 0094 decides them.
- `evaluation.md`'s forms. ADR 0095 decides them.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0093 | `modules_measure.cs` and its JSON record: CLI, exit statuses, lexical rules, the metric-to-field map, and the lexer this ADR stops copying |
| 0094 | the `refactor-modules` flow definition, seven command files, ladders, the approve gate, `requirements.md` generation, `.work/modules/`, README blocks |
| 0095 | `evaluation.md`'s forms, the module card, the target row, the verdict ladder, E1 to E13, `suggestion.md` |
| 0096 | check: the API diff script's CLI, candidate file and candidate kinds, comparison and pairing, MS-1 to MS-8, `check.md`'s checklist C1 to C12, baseline SHA-256. This ADR replaces its scanning sections |
| **0097** *(this one)* | how the API diff script reads source: Roslyn syntax trees, `#if` symbol sets, member keys and normalised text |

Every number the flow states comes from the measurement record; the commands judge, the script counts.

### The API diff misreads declarations that a parser reads correctly

| Declaration change | What the hand-written rules read | What goes wrong | Recorded in |
| --- | --- | --- | --- |
| `public const int Max = 5;` → `6` | the text stops at `=`: `public const int Max` | a value change that breaks callers gives no candidate | `bugfixes/0068-api-diff-const-field-values/bugfix.md` |
| `public int Plain;` → `public int Plain = 1;` | `public int Plain;` → `public int Plain` | a spurious `member-signature-changed` | bugfix 0068 |
| `public int C, D;` → `public int D;` | one member, keyed by the last name, `field D` | the removal of `C` reads as a change to `D` | bugfix 0068 |
| `Fill(string[] items)` beside `Fill(string items)` | both keyed `method Fill(string)` | two overloads collide, and a change pairs with the wrong one | bugfix 0067, *Fix*, older defect 1 |
| `public (int, int) Pair()` → `internal (int, int) Pair()` | text `public(int, int)Pair()`, with the modifier glued to the tuple | a spurious `member-signature-changed` beside the narrowing | bugfix 0067, *Fix*, older defect 2 |
| `int M();` → `int M() => 5;` in an interface | the `;` leaves the text | adding a default implementation reads as a signature change | bugfix 0068, *Scope Notes* |
| `static int X;` added to an interface | no body, so abstract | a false `member-added-abstract` | bugfix 0068, *Scope Notes* |
| a member declared differently in two `#if` branches | each branch as a separate token stream | the member shows as one key removed and one added | ADR 0096's known limitations |
| syntax newer than the lexer | tokens that no rule recognises | the warning that ADR 0096 promises is never written, because the scanner discards the lexer's warnings | `modules_api_diff.cs:1034` |

These consequences follow:

- Recall fails silently. A missed candidate is a missed break, and check C9 accounts only for candidates that exist.
- Precision fails loudly. Every spurious candidate costs the main agent a classification and the reviewer a read.
- The defects keep coming. Bugfixes 0063, 0065, 0066, 0067 and 0068 each corrected a reading rule, and the smoke test that closed 0067 found two more.

The mechanism is the gap between tokens and structure. The lexer knows where a comment or a literal ends. Everything above that is a hand-written rule, and each rule covers only the forms someone thought of. Examples are where a member ends, where a type-argument list closes, which `(` starts a parameter list, and which `#if` branch owns a brace. C# already has a parser that knows all of these.

### The forces

- **C-8 lets the API diff script use Roslyn's syntax API.** It allows only `Microsoft.CodeAnalysis.CSharp`, at the version that `Directory.Packages.props:83` pins. It forbids a compilation, a semantic model and project evaluation.
- **FR-3 still binds the measurement script.** That script stays lexical and keeps its lexer (ADR 0093).
- **NFR-8 allows one restore.** The script must run offline once the package is cached. A first run on an empty cache may use the network once.
- **The allow-list is fixed.** NFR-6 and AC-59 allow exactly three entries. The API diff script's entry, at `.claude/settings.json:45`, must cover the new reading unchanged.
- **Check consumes ADR 0096's candidate contract.** The candidate file's shape, kinds and pairing must not move, because C9 accounts for every candidate by them.
- **`#if` is common and narrow.** 44 files under `src/` use `#if`. The symbols are mostly target frameworks, such as `NETSTANDARD2_0`, `NET8_0_OR_GREATER`, `NETSTANDARD` and `NET`. No file names more than two distinct symbols, and no file uses `#elif`.
- **Roslyn reads an inactive branch as disabled text.** With no symbols defined, a member under `#if DEBUG` is not a member of the tree.
- **Output must be deterministic.** ADR 0096's determinism row compares two runs byte for byte, the second under `tr_TR.UTF-8`.
- **Standard output must stay empty.** ADR 0072 found that a recompile writes there, and the test script's pre-check asserts it (`modules_api_diff_tests.cs:849-860`).
- **File-based apps cannot share code** without a project file (ADR 0092). This is why the lexer was copied, and it is why nothing should be copied now.

## Decision

**The API diff script reads each C# file with Roslyn's syntax parser, referenced through a version-less `#:package` directive that central package management pins, parses the file once per symbol set its `#if` directives can select, and takes every member key and normalised text from the syntax trees.**

The script keeps everything that ADR 0096 decides about what a change is. Only the reading changes. A syntax tree replaces the lexer copy, the declaration scanner, the key builder and the token joiner. Roslyn's `NormalizeWhitespace` writes each declaration's text after the script removes attributes, comments, bodies and initialisers. String and character literal contents stay blanked, as before. No text ends with `;`. Members from different parses of one file merge by key and text. A key with several texts on one side is compared as a set of variants.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant EP as entry point
    participant SF as ScopeFiles
    participant SR as SurfaceReader
    participant SS as SymbolSets
    participant RP as Roslyn parser
    participant MK as MemberKey and DeclarationText
    participant SC as SurfaceComparer
    participant CW as CandidateWriter
    EP->>SF: changed src files, base and head text readers
    EP->>SR: read the scope base side, then the scope head side
    loop each file on one side, in ordinal path order
        SR->>SS: which symbol sets does this file need
        SS->>RP: parse with no symbols, collect conditional symbols
        SS-->>SR: ordered symbol sets, and a bound warning when capped
        loop each symbol set
            SR->>RP: parse text with these symbols, language version Preview
            RP-->>SR: syntax tree and its diagnostics
            SR->>MK: key, text, signature and flags for each member
            SR->>SR: merge members by key and text into the type surface
        end
    end
    SR-->>EP: type surfaces per side, and warnings
    EP->>SC: compare base and head surfaces, ADR 0096 rules plus the variant rule
    SC-->>EP: candidates
    EP->>CW: write the candidate file atomically
    EP->>EP: write each warning line to standard error, then exit 0
```

These invariants follow from the sequence:

- The script never builds a compilation or a semantic model, and never reads a project file. Each tree depends only on one file's text and one symbol set.
- Every key, text, signature, location and flag comes from a syntax node. No string is re-parsed after it is built. The pairing rule reads the kind and name that the key holds, and never searches the key string.
- A file without `#if` is parsed once per side. A file with `#if` is parsed under each of its symbol sets, and its members merge by the rules in *How parses merge*.
- A diagnostic never stops the run. Roslyn recovers, the script reads members from the recovered tree, and the diagnostic becomes a warning.
- A key with one variant on each side is compared exactly as ADR 0096 says. The variant rule changes nothing for code without `#if`.

#### Which `#if` branches are read

The script reads the union of branches. `SymbolSets` chooses a file's symbol sets from the file's own directives.

| # | Step | Result |
| --- | --- | --- |
| S1 | Parse the file with no symbols defined | the first tree, which is also the first symbol set's tree |
| S2 | Collect every identifier in the condition of every `#if` and `#elif` directive in the tree. `true` and `false` are literals, not symbols | the symbol set `S` |
| S3 | Parse again with every symbol in `S` defined, and collect again. Repeat until no new symbol appears | `S` is complete even when an `#if` sits inside a disabled branch |
| S4 | When `S` holds four symbols or fewer, use every subset of `S` | at most 16 parses |
| S5 | When `S` holds more than four symbols, use the empty set, the full set, each single symbol alone, and each set with one symbol left out. Write one warning at the line of the file's first conditional directive: `{n} conditional symbols; parsed under {m} symbol sets, not every combination` | `2 × |S| + 2` parses |
| S6 | Order the sets by size, then by their symbols joined in ordinal order | a deterministic order |

S4's subsets select every branch that any condition over `S` can select. That covers `#if !X`, `#else`, `#elif` and nested groups. The bound in S5 never applies to today's `src/`, where no file names more than two symbols. A `#define` or `#undef` in the file applies in every parse, because Roslyn honours it after the parse options.

#### How parses merge

Every parse of every file on one side adds to the same set of type surfaces, keyed by type identity, as ADR 0096's declaration merge does across files.

| # | Situation on one side | Result |
| --- | --- | --- |
| M1 | Two parses, or two declarations, give the same member key and the same normalised text | one variant. Its location is the earliest, by path ordinally and then by line |
| M2 | They give the same key with different texts, for example a member whose signature differs per framework | one key with several variants. Each variant keeps its own location, modifiers and flags |
| M3 | They give different keys | different members, as today |
| M4 | A type's modifiers, base-list entries and header parts differ between parses | the union over all parses, as ADR 0096 already takes over partial declarations |
| M5 | A type's location | the earliest declaration, by path ordinally and then by line, over all parses |

A line number never depends on the symbol set, because Roslyn keeps disabled text in the tree as trivia. A declaration therefore has one line in every parse that reads it.

`src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs:104-125` is the M2 case. `DisposeAsync()` reads `public ValueTask DisposeAsync()` under `NETSTANDARD2_0` and `public async ValueTask DisposeAsync()` otherwise. One key, `method DisposeAsync()`, has two variants on each side.

#### How a key with several variants is compared

This rule extends ADR 0096's comparison to variant sets. It changes nothing when each side has one variant.

| # | Situation for one key | Candidates |
| --- | --- | --- |
| V1 | the key is on both sides with the same set of variant texts | no `member-signature-changed` and no `member-modifiers-changed` |
| V2 | the key is on both sides; exactly one variant is base-only and exactly one is head-only | ADR 0096's rules on that pair: `member-signature-changed` when the signatures differ, and `member-modifiers-changed` when the modifier sets differ. Texts and locations are the pair's |
| V3 | the key is on both sides with any other difference | one `member-signature-changed`. `before` is every base variant and `after` is every head variant, each sorted ordinally and joined with LF. The base location is the earliest base-only variant, or the earliest base variant when none is base-only. The head location follows the same rule |
| V4 | the key is on one side only | ADR 0096's removal, pairing and abstract-addition rules. The member's text is its variants joined as in V3, and its location is its earliest variant. It is abstract when any variant is abstract |
| V5 | some head variant is obsolete as an error, and no base variant is | one `member-obsolete-error` |

A key is public API on a side when any of its variants is public API. A variant that is public in one branch and `internal` in another therefore keeps the key public, and a narrowing in one branch reaches V2. JSON writes the LF as `\n`, so each candidate stays on one line of the candidate file.

#### Member keys

The key keeps every form that ADR 0096 and the current fixtures pin. The kind and the name, which pairing compares, are held as their own field.

| Declaration | Key | Kind and name |
| --- | --- | --- |
| method | `method Name(Types)`, with `` `n `` after the name for `n` type parameters: ``method TryCallAsync`1(Func<T>)`` | `method Name`, with its arity |
| constructor | `ctor .ctor(Types)` | `ctor .ctor` |
| primary constructor parameter list | `ctor .ctor(Types)` | `ctor .ctor` |
| property | `property Name` | the same |
| indexer | `indexer this[Types]` | `indexer this` |
| field | `field Name`, one per declarator | the same |
| event | `event Name`, one per declarator for a field-like event | the same |
| operator | `operator`, then `checked` for a checked form, then the symbol, then `(Types)`: `operator checked +(Money,Money)`, `operator >>>(Money,int)`, `operator +=(Money)` | the key without `(Types)` |
| conversion | `operator implicit` or `operator explicit`, then `checked` for a checked form, then the target type, then `(Types)`: `operator implicit (int,int)(Money)` | the key without `(Types)`, so the target is part of the name |
| enum member | `enum-member Name` | the same |
| member of an extension block | the member's key, prefixed by `extension(Receiver) ` | the prefix and the member's kind and name |

`Types` is each parameter's type, comma-joined. A parameter's type is built from its syntax in this way:

- The attributes, the name and the default value are dropped.
- `ref`, `out`, `in`, `params`, `this`, `scoped` and `ref readonly` are kept.
- Tuple element names are dropped at every depth: `(int a, int b)` gives `(int,int)`, and `List<(int x, int y)>` gives `List<(int,int)>`.
- Array ranks, pointer markers and nullable markers are kept: `string[]`, `int[,]`, `string?`.
- The tokens are joined with no space, except one space between two words: `this IServiceCollection`, `Dictionary<string,int>`.

The same compact form writes a conversion's target type.

A declaration with an explicit interface specifier, such as `IDisposable.Dispose`, is qualified and is never public API. A static constructor and a finaliser carry no access modifier, so ADR 0096's public-API rule already excludes them.

#### Member text

A member's normalised text is built from its declaration node in these steps, in order:

1. Remove every attribute list: on the declaration, on accessors, on parameters, on type parameters and on the return type.
2. Remove the body, the expression body, the constructor initialiser and the trailing `;`. For a property, remove the initialiser. For a field, keep the initialiser only when the field is `const`.
3. Remove every trivia: comments, doc comments, directives and disabled text.
4. Replace every string, verbatim, raw, interpolated, UTF-8 and character literal with `"…"`.
5. Apply Roslyn's `NormalizeWhitespace`.
6. Replace each whitespace run that holds a line break with one space, and trim the result. Every text is one line.

| Declaration | Text | Example |
| --- | --- | --- |
| method | modifiers, return type, name, type parameters, parameters with default values, constraints | `public void Turn(int degrees, IDictionary<string, int> labels)` |
| interface method | the same, with or without a default body | `void Spin(int times)` |
| constructor | modifiers, name, parameters | `public Widget(int size)` |
| primary constructor | the parameter list alone, at the line of its `(` | `(int id, string owner)` |
| property or indexer | modifiers, type, name or `this[…]`, then the accessor list as `{ … }`. Each accessor is written as its modifiers and keyword followed by `;`. An expression-bodied property reads `{ get; }` | `public int Count { get; private set; }` |
| field | modifiers, type and one declarator. Only a `const` field keeps `= value` | `public const int Max = 5`, `public int C` |
| event | modifiers, `event`, type and one declarator. An accessor list is removed, so a field-like event and an accessor event read the same | `public event EventHandler Changed` |
| operator or conversion | modifiers, return type, `operator`, symbol or target, parameters | `public static Money operator >>>(Money a, int b)` |
| enum member | name and any `= value` | `Red = 1` |

A member's signature is the same text built without step 1's modifiers. ADR 0096 compares signatures for `member-signature-changed`. Building the signature from syntax, rather than by removing leading words from the text, means a modifier can never stay glued to a tuple return type.

`NormalizeWhitespace` has quirks, and they are accepted. For example, it writes `public Task<(bool, string? )> V(string q, int c = 1 < 2 ? 1 : 0)`, with a space before the `)`. The scope base and the scope head go through the same normaliser at the same package version, so a quirk never makes a difference between the two sides.

#### Type-level texts

| Part | Built from | Example |
| --- | --- | --- |
| kind | the declaration keyword: `class`, `struct`, `interface`, `enum`, `delegate`, `record`, or `record struct` | `record struct` |
| header part: type-parameter list | the list, normalised by steps 1, 3 and 5 | `<T>` |
| header part: constraint clause | each clause, normalised | `where T : class, new()` |
| header part: delegate signature | return type, name, type-parameter list and parameter list, normalised | `(int, int) Pairer(int x)` |
| base-list entry | the base type alone, normalised. Arguments that a primary constructor passes to a base constructor are not part of the entry | `IDisposable` |

The access and tracked-modifier texts of `type-visibility-narrowed`, `type-modifiers-changed` and `type-obsolete-error` are built from modifier keywords, as ADR 0096 states. They do not change.

#### Abstractness, public API and obsolete-as-error

The script decides each flag from syntax when it reads the member, and stores it on the variant.

- **Abstract.** A member is abstract when it carries `abstract`. An interface member is also abstract when it is a method, property, indexer or event with no body, and is not `static`. A property or indexer has a body when any accessor has a block or an expression body, or when the property has an expression body. An interface field or constant is never abstract.
- **Public API.** ADR 0096's rule applies unchanged: `public` or `protected` without `private`, an interface member with no access modifier, and every enum member. A qualified declaration is never public API.
- **Obsolete as error.** An attribute named `Obsolete` or `ObsoleteAttribute`, with any qualifier, whose arguments include the literal `true`, whether positional or named `error`.

#### Locations

A location's line is the 1-based line of the declaration's first token after its attribute lists. A primary constructor's line is the line of its `(`. An enum member's line is the line of its name. Every declarator of a multi-declarator field or event takes the declaration's line. Roslyn computes the line from the tree's line map.

#### Parse warnings and the language version

Every parse uses `LanguageVersion.Preview`, `DocumentationMode.None` and regular source. C# 14 syntax, such as extension blocks and compound assignment operators, therefore parses without a diagnostic.

Each error-severity diagnostic of a parse becomes one standard-error line in ADR 0096's form, `modules-api-diff: warning {path}:{line}: {id}: {message}`. The message is formatted in the invariant culture. Warnings are deduplicated by path, line and text across parses and sides, and are written in that order after the candidate file. The exit status stays `0`, and candidates still come from the recovered tree. ADR 0096's risk mitigation already lists these warnings under **Worth a look**.

#### String and character literals

String and character literal contents stay blanked to `"…"`, as ADR 0096 decided. A numeric `const` value, a numeric default value and an enum member's value are visible in the text. A string constant's value, a string default value and a character literal are not. The `noise` fixture keeps its meaning. A string default value that changes from `"old, default"` to `"new default"` still gives no candidate.

#### The acceptance suite

`modules_api_diff_tests.cs` has 72 rows: the `api-diff-runs` pre-check and 71 `Row` calls. The case rows read their expected candidates from each fixture README's JSON block under `.claude/test-fixtures/modules-api-diff/`. There are 33 case directories.

- **Keys stay.** Every key that an existing README pins is unchanged.
- **Texts are re-pinned.** Every `before` and `after` text and type-level text is re-pinned to the form above. The cases most affected are those whose texts held a trailing `;`, a default value, an enum value, a tuple, an operator or a constraint: `interface-member-removed`, `interface-member-added`, `abstract-member-added`, `untracked`, `range`, `paths`, `property-field-event-removed`, `default-value-comparison`, `enum-members`, `tuple-return`, `tuple-parameter`, `tuple-in-generic`, `delegate-tuple-return`, `conversion-target-pairing`, `operator-keys`, `operator-greater-than` and `type-header`.
- **`if-directive` keeps its expectation.** It still expects one `member-signature-changed` for `method Turn(long)` at line 11. The symbol sets now produce that result, where the token-stream branches did before.

New cases:

| Case | Change | Expected candidates | Source |
| --- | --- | --- | --- |
| `const-field-values` | `public const int Max = 5` → `6`; `public int Plain;` gains `= 1`; `public const string Name = "a"` → `"b"`; `public static readonly int Ro = 1` → `2` | one `member-signature-changed` for `field Max`, from `public const int Max = 5` to `public const int Max = 6`, and nothing else | bugfix 0068, *Evidence* |
| `field-declarators` | `public const int A = 1, B = 2;` → `public const int A = 1;`; `public int C, D;` → `public int D;` | `member-removed` for `field B`, text `public const int B = 2`, and for `field C`, text `public int C` | bugfix 0068 |
| `event-declarators` | `public event Action A, B;` → `public event Action B;`; a field-like event `E` rewritten with `add` and `remove` accessors | one `member-removed` for `event A`, and none for `E` | bugfix 0068, *Scope Notes* |
| `interface-static-field` | `public static int X;` added to a public interface | none | bugfix 0068, *Scope Notes* |
| `default-interface-implementation` | `int M();` → `int M() => 5;` in a public interface | none | bugfix 0068, *Scope Notes* |
| `array-parameter` | a class declares `Fill(string items)` and `Fill(string[] items)`, and the head removes the array overload | one `member-removed` for `method Fill(string[])` | bugfix 0067, *Fix*, older defect 1 |
| `tuple-first-narrowing` | `public (int, int) Pair()` → `internal (int, int) Pair()` | one `member-modifiers-changed`, and no `member-signature-changed` | bugfix 0067, *Fix*, older defect 2 |
| `if-directive-variants` | one key with two framework variants; the head changes the return type in the `#else` branch; a second type's variants are unchanged | one `member-signature-changed` from V2, and none for the second type | V1, V2 |
| `if-directive-nested` | an `#if !NETSTANDARD` group whose `#else` holds a nested `#if NET8_0_OR_GREATER`; the head removes a member from the nested branch | one `member-removed` | S1 to S4 |
| `parse-diagnostics` | the head holds a syntax error in one method body and removes another public method | exit `0`, one warning line naming the path and line, and one `member-removed` | *Parse warnings* |
| `extension-block` | a public static class's extension block loses a member | one `member-removed` keyed with the `extension(…)` prefix, and no warning | *Member keys* |

The determinism row runs unchanged. It now also covers the invariant-culture diagnostic text.

#### Known limitations of the API diff script

These lines replace the API diff items of the refactor README's known-limitations list. NFR-2 makes them documentation, not defects.

- A change inside a string or character literal is not seen. This includes a string constant's value, a string default value and an attribute message.
- Members that a source generator adds are not in any tracked file, so the script does not see them.
- A file that names more than four conditional symbols is parsed under a bounded number of symbol sets, and a warning says so. A member found only under a combination the bound skips is not seen.
- A symbol combination that no build uses is still parsed, and can produce a warning.
- Two overloads that change together cannot be paired, so they show as removals.
- Removing or reordering enum members can shift the implicit value of a later member. That shift is not seen: only the removal is reported.
- A type whose declarations the baseline record does not list, and whose unchanged partial declaration holds a modifier, can report that modifier as added.
- Positional record parameters are read as the primary constructor only. The properties that C# generates from them have no key of their own.
- Roslyn counts a lone CR, U+2028 and U+2029 as line breaks. In a file that uses them, a reported line can differ from `git`'s line.
- On a machine whose NuGet cache does not hold `Microsoft.CodeAnalysis.CSharp` at the pinned version, the first run restores it and needs the network.

### Where the pieces live

```mermaid
flowchart LR
    subgraph REF[".claude/commands/refactor/"]
        AD["modules_api_diff.cs<br/>changed: Roslyn syntax reader, no lexer"]
        ADT["modules_api_diff_tests.cs<br/>changed: new rows"]
        MS["modules_measure.cs<br/>unchanged, keeps its lexer"]
    end
    subgraph FIX[".claude/test-fixtures/modules-api-diff/"]
        FX["case trees and READMEs<br/>texts re-pinned, eleven new cases"]
    end
    subgraph ROOT["repository root"]
        DPP["Directory.Packages.props<br/>unchanged, pins 5.9.0"]
    end
    subgraph NUGET["local NuGet package cache"]
        PKG["Microsoft.CodeAnalysis.CSharp 5.9.0"]
    end
    subgraph ANA["src/Paramore.Brighter.Analyzer/"]
        AN["Paramore.Brighter.Analyzer.csproj<br/>unchanged, same package"]
    end
    subgraph CONF[".claude/"]
        SET["settings.json<br/>unchanged entry"]
    end
    AD -->|"package directive, no version"| PKG
    AD -->|"version from"| DPP
    AN -->|"package reference"| PKG
    AN -->|"version from"| DPP
    ADT -->|runs| AD
    ADT -->|copies| FX
    SET -->|permits| AD
```

The API diff script now depends on one package, and nothing else in the repository depends on the script. The analyzer project restores the same package at the same version, so any machine that has restored `Brighter.slnx` already holds it in its cache. The measurement script is not on this diagram's dependency path: it keeps its lexer, and no code passes between the two scripts.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Chooses symbol sets | `SymbolSets` (new) | Collects a file's conditional symbols; decides the ordered symbol sets; warns when it caps them | deciding | Roslyn's parser |
| Reads surfaces from syntax | `SurfaceReader` (new, replaces `SurfaceScanner`) | Parses each file under its symbol sets; walks namespaces, types and members; merges parses by M1 to M5; reads the baseline declaration paths of touched types; turns diagnostics into warnings | doing | `SymbolSets`, `MemberKey`, `DeclarationText`, `TypeSurface`, `BaselineFilter` |
| Names a member | `MemberKey` (rewritten, now a record) | Knows a member's key and its kind and name; builds both from a declaration node | knowing, doing | `DeclarationText`, for compact parameter types |
| Writes a declaration's text | `DeclarationText` (new) | Builds a member's normalised text and signature, a type's header parts and base entries, and compact parameter types | doing | Roslyn's `NormalizeWhitespace` |
| Holds one type's surface | `TypeSurface` (changed) | Knows a type's kind, modifiers, base list, header parts, location and member variants on one side | knowing | `MemberSurface` |
| Holds one member variant | `MemberSurface` (changed) | Knows one variant's key, kind and name, modifiers, text, signature, location and flags; decides whether it is public API in its owner | knowing, deciding | `TypeSurface` |
| Compares surfaces | `SurfaceComparer` (changed) | Decides the candidates by ADR 0096's rules and the variant rule V1 to V5 | deciding | `TypeSurface`, `MemberSurface` |
| Holds a warning | `Warning` (changed: gains its path) | Knows one warning's path, line and text | knowing | — |

`Invocation`, `OutputCheck`, `RootCheck`, `PathCheck`, `BaselineCheck`, `RevisionCheck`, `ScopeFiles`, `BaselineFilter`, `CandidateWriter`, `ApiCandidate` and `SourceLocation` keep ADR 0096's roles unchanged.

```mermaid
classDiagram
    class SurfaceReader {
        +ReadWholeTypes(files, read, readOtherSide, filter) SideSurfaces
    }
    class SymbolSets {
        +For(path, text) SymbolSetChoice
    }
    class MemberKey {
        +Key string
        +KindAndName string
        +Of(declaration) MemberKey
    }
    class DeclarationText {
        +MemberText(declaration) string
        +Signature(declaration) string
        +HeaderParts(type) strings
        +BaseEntry(baseType) string
        +ParameterType(parameter) string
    }
    class TypeSurface
    class MemberSurface
    class SurfaceComparer
    SurfaceReader --> SymbolSets : asks for symbol sets
    SurfaceReader --> MemberKey : names members with
    SurfaceReader --> DeclarationText : writes texts with
    SurfaceReader --> TypeSurface : fills
    TypeSurface --> MemberSurface : holds variants
    SurfaceComparer --> TypeSurface : compares
```

#### `SymbolSets`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `For(path, text)` | a file's repository-relative path and decoded text | the ordered symbol sets, the first always empty, and an optional bound warning at the first conditional directive's line | never throws. A file with no conditional directive gives one empty set |

#### `SurfaceReader`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `ReadWholeTypes(files, read, readOtherSide, filter)` | the changed files, a text reader for this side and one for the other side, and the baseline filter | this side's type surfaces by identity, and its warnings | never throws on malformed C#: a diagnostic becomes a warning. A `git` failure inside a reader propagates to the entry point's internal fault, status `70` |

The files that it reads are ADR 0096's: the changed and untracked files, plus every baseline declaration path of each touched type, read on both sides. Generated files are skipped by ADR 0096's rule.

#### `MemberKey`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Of(declaration)` | a member declaration node, a variable declarator of a field or event, an enum member, or a primary constructor's parameter list | the key, its kind and name, and whether it is qualified | returns nothing for an incomplete member that Roslyn's error recovery creates |

#### `DeclarationText`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `MemberText(declaration)` | a member node, or one declarator with its shared modifiers and type | the normalised text by steps 1 to 6 | none |
| `Signature(declaration)` | the same | the text without the modifiers | none |
| `HeaderParts(type)` | a type or delegate declaration | its type-parameter list, its constraint clauses and, for a delegate, its signature | none |
| `BaseEntry(baseType)` | one base-list entry | the base type's normalised text | none |
| `ParameterType(parameter)` | one parameter | the compact type with its modifiers | none |

#### `SurfaceComparer`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Compare(before, after, filter)` | both sides' surfaces and the baseline filter | the candidates, sorted as ADR 0096 states | none. Pairing reads `KindAndName` from the member and never searches a key string |
| `NotInBaseline(before, after, filter)` | the same | the identities, unchanged from ADR 0096 | none |

#### Where each type is touched

| File | Type or section | Change |
| --- | --- | --- |
| `.claude/commands/refactor/modules_api_diff.cs` | directives at the top | **new**: `#:package Microsoft.CodeAnalysis.CSharp`, with no version, and the `Microsoft.CodeAnalysis` usings |
| `.claude/commands/refactor/modules_api_diff.cs` | `SymbolSets`, `SurfaceReader`, `DeclarationText` | **new** |
| `.claude/commands/refactor/modules_api_diff.cs` | `MemberKey` (`:1811-2049`), `MemberSurface` (`:760-771`), `TypeSurface` (`:773-835`), `SurfaceComparer` (`:873-1012`), `Warning` (`:753`) | **changed** as the roles table states |
| `.claude/commands/refactor/modules_api_diff.cs` | the entry point (`:11-42`) | **changed**: it calls `SurfaceReader` and writes warnings after the candidate file |
| `.claude/commands/refactor/modules_api_diff.cs` | `Token`, `DocBlock`, `LexedFile`, `CSharpLexer` (`:398-751`), `SurfaceScanner` (`:1014-1713`), `DirectiveBranches` (`:1715-1807`), `MemberName` (`:1809`) | **removed** |
| `.claude/commands/refactor/modules_api_diff_tests.cs` | `RunRows` | **eleven new** case rows |
| `.claude/test-fixtures/modules-api-diff/` | case READMEs | texts **re-pinned**, eleven **new** cases |
| `.claude/commands/refactor/README.md` | *The API diff script* (`:816-835`) and *Known limitations of the two scripts* (`:837-856`) | **changed**: the script is no longer dependency-free, the offline sentence is added, and the limitations follow this ADR |

These are deliberately unchanged:

- `modules_measure.cs`, its `CSharpLexer` (`modules_measure.cs:805`), its CLI, its record and its allow-list entry (ADR 0093).
- `.claude/settings.json`. The entry at `:45` already permits `dotnet run` of the script with any arguments after `--out .work/modules/api-candidates.json`.
- `Directory.Packages.props` and `src/Paramore.Brighter.Analyzer/Paramore.Brighter.Analyzer.csproj`.
- The candidate file's schema, `refactor-modules-api-candidates`, and its `schema_version` of `1`.
- ADR 0096's CLI, outcomes, kinds, pairing rule, baseline filter, check procedure and checklist.
- Every file under `src/` and `tests/`, and `Brighter.slnx` (NFR-11).

### Technology Choices

#### Why Roslyn here, when ADR 0093 keeps a lexer

ADR 0093's reasons still hold for the measurement script. FR-3 forbids that script any package. Its quantities, such as lines, references and type declarations, need only token-level precision, and a lexer gives that.

The API diff script needs more. It compares declarations, so it must know where each declaration ends, what each parameter's type is, and which branch of an `#if` a member is in. Those are grammar questions, and the five bugfix records show that the hand-written answers stay partial. C-8 now allows the syntax API for this script alone. A syntax tree needs no references and no build, so the script keeps ADR 0096's model: read two texts, compare two surfaces.

#### Why a version-less `#:package` directive

C-8 asks for the version that `Directory.Packages.props` pins. A file-based app under the repository is evaluated with the repository's central package management, so a directive with no version takes the pinned version. A probe file under the repository with that directive restored the package and loaded assembly version 5.9.0.0. The pin then has one home. When the analyzer project moves to a new Roslyn, the script moves with it in the same edit, and no second version string can drift.

The package brings its own dependencies, such as `Microsoft.CodeAnalysis.Common`. The script names no other package and no `#:project`.

#### Why the union of branches, parsed per symbol set

A member that exists only under `NETSTANDARD2_0` is still shipped API in the `netstandard2.0` assembly, so the script must read every branch. Roslyn reads only the active branch of each group. Parsing once per symbol set gives one well-formed tree per combination. Each tree has its own correct brace structure, which the lexer's single structure could not give.

The symbols come from the file itself, because C-8 forbids project evaluation. A target-framework list such as `$(BrighterTargetFrameworks)` lives in `src/Directory.Build.props:42`, and reading it would mean evaluating MSBuild. Every subset of a file's own symbols selects every branch that any build could select, plus combinations that no build uses. Reading extra combinations costs a few parses. Missing a real combination would cost a missed break.

#### Why `NormalizeWhitespace` rather than a hand-written joiner

C-8 requires the text to come from the syntax tree, not from hand-written rules. `NormalizeWhitespace` is Roslyn's own canonical printer, and it is deterministic for a given package version. The script decides only what to remove before printing. The printer has quirks, but both sides of a comparison go through the same printer, so a quirk never makes a difference between them. Every fixture text is re-pinned once, to the printer's output.

#### Why no member text ends with `;`

A `;` carries no contract. In the old texts, it marked only whether a declaration happened to have a body or an initialiser. That gave false `member-signature-changed` candidates when a field gained an initialiser, when an interface method gained a default body, and when a field-like event became an accessor event. Without the `;`, those changes leave the text unchanged. Whether a member is abstract is a separate fact, and the script reads it from the syntax.

#### Why string and character literal contents stay blanked

Two things count against showing them. First, the rewrite should change how the script reads source, not what counts as a change. ADR 0096 and its `noise` fixture decide that literal text is not seen, and both stay true. Second, string literals in declarations are where wording edits happen, such as messages, descriptions and default labels. Seeing them would put a candidate in front of the main agent for every such edit.

The cost is real. A public string constant's value is copied into callers when they compile, so changing it is a binary-relevant change that check does not see. The known-limitations list states it. Making it visible later needs only a change to step 4 and one fixture, with no change to how files are read.

#### Why `LanguageVersion.Preview`

The repository compiles with `<LangVersion>latest</LangVersion>` (`Directory.Build.props:3`). A parse at `Preview` accepts everything that the pinned compiler knows, including C# 14's extension blocks and compound assignment operators. A parse at an older version would report newer syntax as diagnostics and could mis-shape the tree. The pinned package fixes what `Preview` means, so the parse is reproducible.

#### Why the candidate file keeps schema version 1

The file is transient. Check reads it in the same run that writes it, and a re-run overwrites it. Its fields and their meanings do not change. Only the text form changes, and check uses the texts as evidence, not as keys. A version bump would protect no reader.

### Implementation Approach

Numbered in commit order. Each behavioural step is test-first: its rows and fixtures land red, then the code makes them green. Run `tasks.md`'s S1 before each commit.

1. **Documentation.** Amend ADR 0096's scanning sections to point here, and amend `specs/0039-refactor-modules/tasks.md`: S9 (`:68`) no longer forbids `#:package` for `modules_api_diff.cs`, and S11 (`:72`) no longer applies to it.
2. **Structural.** Add `#:package Microsoft.CodeAnalysis.CSharp` and the `Microsoft.CodeAnalysis` and `Microsoft.CodeAnalysis.CSharp` usings at the top of `modules_api_diff.cs`, with no caller. Confirm that all 72 rows stay green, and that the pre-check row (`modules_api_diff_tests.cs:849-860`) still sees empty standard output after a cold restore. If a restore writes to standard output, make the pre-check run `dotnet build` on the script first, so that every later row starts warm.
3. **Behavioural.** Land the new cases `const-field-values`, `field-declarators`, `event-declarators`, `interface-static-field`, `default-interface-implementation`, `array-parameter` and `tuple-first-narrowing`, and re-pin every existing README's texts, all red. Add `DeclarationText`, `MemberKey` as a record, the new `MemberSurface` fields (`KindAndName`, `Signature`, `IsAbstract`), and `SurfaceReader`, with a single empty symbol set for now. Switch the entry point from `SurfaceScanner.ScanWholeTypes` (`:1016`) to `SurfaceReader.ReadWholeTypes`. `SurfaceComparer` reads `KindAndName` and `IsAbstract` instead of `KindAndName(key)` (`:996`) and `IsAbstractIn` (`:767`). Use `comment_census.cs`'s `ArgumentList` pattern for any new process call, and none should be needed.
4. **Structural.** Delete `Token`, `DocBlock`, `LexedFile`, `CSharpLexer`, `SurfaceScanner`, `MemberName` and the old `MemberKey` body, which step 3 left with no caller. All rows stay green.
5. **Behavioural.** Land `if-directive-variants` and `if-directive-nested`, red. Add `SymbolSets`, the merge rules M1 to M5 in `SurfaceReader`, and the variant rule V1 to V5 in `SurfaceComparer`, through a `TypeSurface.Variants(key)` that replaces `Member(key)` (`:834`). Delete `DirectiveBranches`. Confirm that `if-directive` keeps its expectation.
6. **Behavioural.** Land `parse-diagnostics` and `extension-block`, red. Set `LanguageVersion.Preview` and `DocumentationMode.None`, give `Warning` its path, collect error diagnostics with the invariant culture, and write the warning lines after `CandidateWriter.Write`.
7. **Documentation.** Update the refactor README. Replace "a second dependency-free C# file-based app" and "with a copy of the measurement script's lexer" (`:818`). Add NFR-8's offline sentence. Replace the API diff items of the known-limitations list (`:839`, `:850-856`) with this ADR's list.
8. **Verification, by hand.**
    1. Run every S1 script; each exits `0`.
    2. With the network off and the package cached, run the test script; it exits `0`.
    3. Repeat bugfix 0067's smoke run over all 907 files under `src/`, with every public member narrowed to `internal` at the head. Confirm exit `0`, no `[]` lost from any key, no modifier glued to a tuple, and no warning other than ones that name real syntax errors. Record the wall time beside the lexer run's measured 88 seconds, which included `git`.
    4. Run the script against `MySqlLockingProvider.cs` unchanged on both sides, and confirm that `DisposeAsync()`'s two variants give no candidate.

## Consequences

### Positive

- Every bugfix 0068 ruling holds: const values are seen, each declarator is its own member, and initialisers, default interface bodies and event forms give no spurious candidate (FR-25, MS-8).
- Array parameter types keep `[]`, so overloads no longer collide, and narrowing a tuple-first method gives only `member-modifiers-changed`.
- Every `#if` branch is read with a correct brace structure, and a member that differs per framework is compared as variants, not as a removal and an addition (C-8).
- The 1,100-odd lines of hand-written lexing and scanning leave the script, and so does the duty to keep two lexer copies in step. S11 retires for this script.
- New C# syntax parses when the pinned package knows it, and malformed or unknown syntax now produces the warning that ADR 0096 promised.
- The allow-list, the CLI, the candidate file and check's procedure are unchanged (NFR-6, AC-59).
- The measurement script and its record are untouched (FR-3, ADR 0093).

### Negative

- The script now needs a NuGet restore. A machine with an empty cache needs the network once, and an offline first run fails with `dotnet run`'s status `1`, which check reports as a tooling fault (NFR-8).
- The script's first build after an edit is slower, because it restores and compiles against the package. Roslyn's assemblies also add start-up time to every run. Neither cost is measured yet.
- Every fixture text is re-pinned. A reviewer must check the new texts against the rules once, because the printer's output is pinned and not derived by hand.
- `NormalizeWhitespace` quirks, such as `string? )`, appear in `check.md`'s evidence.
- A string constant's value change is not seen, although it is binary-relevant.
- A key with several variants that changes in more than one branch gives one candidate with LF-joined texts, which is harder to read than a pair.
- Symbol combinations that no build uses are parsed too, and can produce warnings that describe no real build.
- Bumping Roslyn in `Directory.Packages.props` for the analyzer also changes the script's printer. A printer change would alter texts on both sides alike, but it can break the fixture expectations.

### Risks and Mitigations

- **Risk: a restore writes to standard output**, which ADR 0096 and the test script forbid. Mitigation: step 2 checks a cold restore. The pre-check row warms the build before any other row, and check reads the candidates from a file, never from standard output.
- **Risk: the pinned package lags the SDK's compiler**, so syntax that builds gives a parse diagnostic. Mitigation: the diagnostic becomes a warning, candidates still come from the recovered tree, and the fix is a version bump in `Directory.Packages.props`.
- **Risk: central package management stops supplying the version**, for example if `ManagePackageVersionsCentrally` is turned off or the script is copied out of the repository. Mitigation: the restore then fails with a NuGet error, and check reports `exited 1` as a tooling fault. Nothing runs at an unpinned version.
- **Risk: a nested `#if` inside disabled text is not reported as a directive.** Mitigation: S3 re-parses with every symbol defined until no new symbol appears, and `if-directive-nested` pins the behaviour.
- **Risk: Roslyn's text output changes between package versions.** Mitigation: the version is pinned, both sides use one version in one run, and a bump runs the fixture suite under S1.

## Alternatives Considered

### Alternative 1: Keep the lexer and fix each defect

This is the do-nothing option. Each of bugfix 0068's rulings, and both of 0067's older defects, would get its own rule and fixture. No package and no restore would be needed. But each rule would again cover only the forms someone thought of, as the five bugfix records show. The `#if` brace-structure problem has no lexical fix at all. C-8 now requires keys and texts to come from a syntax tree.

### Alternative 2: `Microsoft.CodeAnalysis.PublicApiAnalyzers`

The analyzer tracks the public API exactly, through `PublicAPI.Shipped.txt` files. The requirements' Out of Scope list excludes adopting it, and it would change every project under `src/`, which NFR-11 forbids.

### Alternative 3: Roslyn with a compilation and a semantic model

A semantic model would resolve type names, so `List<int>` and `System.Collections.Generic.List<int>` would compare equal. It needs references for every target framework and project evaluation to find them. C-8 forbids both, and the build would be slow and network-bound.

### Alternative 4: Reference the SDK's own Roslyn assemblies

The .NET SDK ships `Microsoft.CodeAnalysis.CSharp.dll`, so no restore would be needed. Its version follows whichever SDK is installed, not the version that `Directory.Packages.props` pins, which C-8 requires. Its path differs per machine and per SDK. A file-based app also has no directive that references a loose assembly.

### Alternative 5: A `#:package` directive with an explicit version

`#:package Microsoft.CodeAnalysis.CSharp@5.9.0` states the version in the file. It duplicates the pin, so the analyzer and the script can drift apart. Under central package management, a version on a reference is either refused or treated as an override, and neither is the pinned version that C-8 asks for.

### Alternative 6: `#:project` on the analyzer project

Referencing `src/Paramore.Brighter.Analyzer` would bring Roslyn transitively. It evaluates and builds a project, which C-8 forbids, and it couples a tooling script to a shipped package.

### Alternative 7: Parse with no symbols defined

One parse per file would be simplest. Every member under `#if NETSTANDARD2_0` or `#if NET8_0_OR_GREATER` would disappear from the surface, and a break in that code would never be a candidate.

### Alternative 8: Parse with each project's target-framework symbols

The symbols that a build defines would select exactly the real branches. They come from `<TargetFrameworks>` values such as `$(BrighterTargetFrameworks)`, which need MSBuild evaluation, and C-8 forbids it. A file can also be compiled into several projects.

### Alternative 9: A hand-written joiner over Roslyn's tokens

Joining the tree's tokens with ADR 0096's spacing rule would keep every existing fixture text. It would also keep a second printer to maintain beside Roslyn's own. `NormalizeWhitespace` already gives one canonical text, and re-pinning the fixtures is a one-time cost.

### Alternative 10: Every member text ends with `;`

A uniform `;` would also remove the field-initialiser noise. A default interface body and an accessor event have no `;`, so those changes would still read as signature changes. Removing the `;` from every text handles all three cases with one rule.

### Alternative 11: Show string and character literal contents

A string constant's value change would become visible. Every wording edit in a string default value would become a candidate as well, and the `noise` fixture's meaning would change. *Why string and character literal contents stay blanked* gives the trade-off.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
  - C-8, the API diff script's mechanism
  - NFR-8, offline once the package is cached
  - FR-25, MS-8's detection
  - FR-16, the classes that the candidates feed
  - NFR-2 and C-9, documented limitations
  - NFR-6 and AC-59, the three allow-list entries
  - AC-47, the three MS-8 fixture cases
  - NFR-11, no product change
- Related ADRs (this ADR supersedes none of them):
  - [0096-modules-check](0096-modules-check.md): the API diff script's CLI, candidate file, kinds, comparison and pairing, and check. This ADR replaces its scanning sections and leaves it Accepted
  - [0093-modules-measurement-script](0093-modules-measurement-script.md): the measurement script, whose lexer stays, and whose reasons for a lexer still hold there
  - [0037-provide-roslyn-analyzers-for-brighter](0037-provide-roslyn-analyzers-for-brighter.md) and [0054-roslyn-analyzer-extensions-for-pipeline-validation](0054-roslyn-analyzer-extensions-for-pipeline-validation.md): the analyzer that already restores `Microsoft.CodeAnalysis.CSharp` at the pinned version
  - [0094-refactor-modules-flow-commands-and-gate](0094-refactor-modules-flow-commands-and-gate.md): the working directory `.work/modules/` and the README's flow section
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): why a script's contract never uses standard output
  - [0092-routing-fixtures-and-test-scripts](0092-routing-fixtures-and-test-scripts.md): file-based apps cannot share code
- Bugfix records: `bugfixes/0068-api-diff-const-field-values/bugfix.md`; `bugfixes/0067-api-diff-tuple-in-generic-keys/bugfix.md`, *Fix*; `bugfixes/0063-api-diff-removed-property-crash/`, `bugfixes/0065-api-diff-enum-members-unscanned/`, `bugfixes/0066-api-diff-operator-keys/`
- Code and configuration: `.claude/commands/refactor/modules_api_diff.cs`, `.claude/commands/refactor/modules_api_diff_tests.cs`, `.claude/test-fixtures/modules-api-diff/`, `.claude/commands/refactor/modules_measure.cs`, `.claude/commands/refactor/README.md`, `.claude/settings.json`, `Directory.Packages.props`, `Directory.Build.props`, `src/Directory.Build.props`, `src/Paramore.Brighter.Analyzer/Paramore.Brighter.Analyzer.csproj`, `specs/0039-refactor-modules/tasks.md`
- External references: [Roslyn syntax API overview](https://learn.microsoft.com/dotnet/csharp/roslyn-sdk/work-with-syntax); [`SyntaxNode.NormalizeWhitespace`](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.syntaxnodeextensions.normalizewhitespace); [`CSharpParseOptions`](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.csharp.csharpparseoptions); [C# preprocessor directives](https://learn.microsoft.com/dotnet/csharp/language-reference/preprocessor-directives); [file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps); [central package management](https://learn.microsoft.com/nuget/consume-packages/central-package-management); [Breaking change rules for .NET](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules)
