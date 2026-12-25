---
id: 0097-modules-api-diff-roslyn-syntax
title: "The API Diff Script Reads C# with Roslyn Syntax Trees"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-12-05
summary: "modules_api_diff.cs reads C# with Roslyn syntax trees instead of a copied lexer, through a version-less #:package Microsoft.CodeAnalysis.CSharp that Directory.Packages.props pins. Every member key and normalised text comes from the tree (NormalizeWhitespace, no trailing ;, const values only, literals blanked). ADR 0096's comparison runs once per #if symbol set chosen from both sides' directives: every combination up to four symbols, and a bounded set beyond. Each candidate gains a conditions field naming the symbol sets it holds under, and the candidate file moves to schema version 2."
tags:
  - "meta"
  - "workflow"
  - "testing"
---

# 0097. The API Diff Script Reads C# with Roslyn Syntax Trees

Date: 2026-12-05

## Status

Accepted

## Context

`/refactor:modules-check` finds public-API changes with `modules_api_diff.cs`. The script reads C# with a copy of the measurement script's lexer, and then applies hand-written rules to decide where a member ends, what its parameters are and what its text is. Each rule handles only part of the language, so changes that break callers can go unreported, and changes that break nothing can be reported. Every fix so far has added another hand-written rule, which then needs its own fix.

### Terms

- **API candidate**, **scope base**, **scope head**: [0096 § Terms](0096-modules-check.md#terms).
- **Member key** and **normalised text**: *Member keys* and *Member text* below state them. They replace ADR 0096's statement of both.
- **Symbol set**: the set of conditional-compilation symbols that the script treats as defined for one parse or one comparison. *Which `#if` branches are read* states how the script chooses them.
- **Symbol universe**: the conditional symbols that a type's files name in their `#if` and `#elif` directives, on either side. *Which `#if` branches are read* states it.
- **Conditions**: the candidate field that names the symbol sets a candidate holds under. Each entry names every symbol of the type's symbol universe, marking the undefined ones with `!`, so an entry reads without the source. The main agent maps the entries to the target frameworks of the type's project when it classifies the candidate. *How the two sides are compared* states the field.

### Scope

**Parent requirement**: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)

**In scope**:

- C-8, API diff half: the script references `Microsoft.CodeAnalysis.CSharp` through a `#:package` directive with no version, and central package management supplies the pinned version. It builds syntax trees only, and takes every member key and text from them.
- C-8, the `#if` question: the script parses each file under every symbol set that its directives can select, and compares the scope base with the scope head under each symbol set.
- C-8, known limitations: the API diff script's known limitations change, and the refactor README documents the new list.
- NFR-8, API diff half: the script runs offline once the package is in the local NuGet cache. The refactor README says so.
- FR-25, MS-8, contributing: a syntax tree replaces the hand-written reading rules, so the detection that ADR 0096 owns sees const values, every declarator, array parameter types, and a change confined to one `#if` branch.
- FR-25, MS-8, contributing: the comparison per symbol set, the candidate file's `conditions` field and its schema version 2, and the abstractness, public-API and obsolete-as-error flags read from syntax.
- FR-16 and MS-8, contributing: three rules in check, which this ADR requires and ADR 0096 records. P6 verifies the candidate file's schema version and holds the API diff's warning lines, an Evidence quotes a candidate's `conditions` and names the target frameworks it selects, and **Worth a look** lists every warning line, which C9 verifies.
- NFR-6 and AC-59, contributing: the existing allow-list entry for the script covers the new reading. No entry is added.
- NFR-11: nothing under `src/` or `tests/` changes, and no project is added to `Brighter.slnx`.
- AC-47: the three AC-47 fixture cases keep their keys. Only their texts are re-pinned.
- Untagged: the acceptance suite's re-pinned texts and new cases. This ADR replaces ADR 0096's scanning sections, and retires the lexer copy and `tasks.md`'s rule S11 for this script.

**Out of scope**:

- The script's CLI, `--out` confinement and exit statuses `0`, `2` and `70`. The meaning of every candidate-file field other than `conditions`. The candidate kinds, and the comparison and pairing rules for one declaration per key. The baseline filter, and which files are read. ADR 0096 decides all of these, and this ADR applies them under each symbol set. This ADR decides `conditions` and the value of `schema_version`, which is `2`.
- The order of check's steps P1 to P13, MS-1 to MS-8, `check.md`'s sections, checklist C1 to C12, and the baseline SHA-256. ADR 0096 decides them. The three check rules under In scope change P6, the Evidence, **Worth a look** and C9, and change none of that order, the sections or the checklist's numbering.
- The measurement script, its lexer and its record. ADR 0093 decides them, and this ADR changes none of them. This ADR removes one sentence from ADR 0093's consequences: the API diff script carries no copy of the measurement script's lexer.
- The flow's commands, `.work/modules/` and the README's flow blocks. ADR 0094 decides them.
- `evaluation.md`'s forms. ADR 0095 decides them.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0093 | the measurement script and the record it emits: CLI, outcomes and exit statuses, the lexical rules for every measured quantity and candidate, the JSON record schema, its test script and fixtures |
| 0094 | the `refactor-modules` flow, its seven command files and the gate: the slip, how each command resolves the route, `/refactor:modules-approve`'s run contract, re-run effects, and the generation of `requirements.md` |
| 0095 | the evaluation document: `evaluation.md`'s section set, module cards, the target grammar and the verdict rules |
| 0096 | `/refactor:modules-check`: comparing the after record with the baseline and targets, module smells MS-1…MS-8 (including MS-8's public-API change detection) and follow-up scheduling |
| **0097** *(this one)* | how the API diff script reads source and compares it per `#if` symbol set: Roslyn syntax trees, symbol sets, member keys, normalised text and the candidates' `conditions` |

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
| a member declared differently in two `#if` branches | each branch as a separate token stream | the member shows as one key removed and one added | `.claude/commands/refactor/README.md`, *Known limitations of the two scripts* |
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
- **Check consumes ADR 0096's candidate contract.** The candidate kinds and the pairing rule must not move, because C9 accounts for every candidate by them.
- **Brighter ships one assembly per target framework.** Most projects build `$(BrighterTargetFrameworks)`: `netstandard2.0`, `net8.0`, `net9.0` and `net10.0` (`src/Directory.Build.props:42`). Others build one of the other sets in the same file, such as `net462` or `net472` beside the `net8.0` line, or the `net8.0` line alone. A caller binds to one of them, so a member that leaves one framework's branch is a break for that framework's callers.
- **`#if` is common and narrow.** 46 tracked files under `src/` use `#if`. The symbols are mostly target frameworks, such as `NETSTANDARD2_0`, `NET8_0_OR_GREATER`, `NETSTANDARD` and `NET`. No file names more than two distinct symbols, and no file uses `#elif`.
- **Roslyn reads an inactive branch as disabled text.** With no symbols defined, a member under `#if DEBUG` is not a member of the tree.
- **Output must be deterministic.** ADR 0096's determinism row compares two runs byte for byte, the second under `tr_TR.UTF-8`.
- **Standard output must stay empty.** ADR 0072 found that a recompile writes there, and the test script's pre-check asserts it (`modules_api_diff_tests.cs:849-860`).
- **File-based apps cannot share code** without a project file (ADR 0092). This is why the lexer was copied, and it is why nothing should be copied.

## Decision

**The API diff script parses each C# file with Roslyn's syntax API, takes every member key and normalised text from the syntax trees, and compares the two sides once per `#if` symbol set.**

The script references Roslyn through a version-less `#:package` directive that central package management pins. Its symbol sets are those that the files' `#if` directives can select. The script keeps everything that ADR 0096 decides about what a change is, and applies it under each symbol set. A syntax tree replaces the lexer copy, the declaration scanner, the key builder and the token joiner. Roslyn's `NormalizeWhitespace` writes each declaration's text after the script removes attributes, comments, bodies, and every field and property initialiser except a `const` field's value. String and character literal contents stay blanked. No text ends with `;`. Each candidate names the symbol sets it holds under in its `conditions` field, one entry per symbol set, each naming every symbol of the type's symbol universe as defined or undefined. The field is `null` when the candidate holds under every symbol set, which is always the case for code without `#if`.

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
    participant CM as ConditionMerger
    participant CW as CandidateWriter
    EP->>SF: changed src files, base and head text readers
    EP->>SR: read the scope base and the scope head
    loop each file, in ordinal path order
        SR->>SS: which symbols does this file name
        SS->>RP: parse each side with no symbols, collect every if and elif condition
        SS-->>SR: the file's symbols, from both sides
        loop each side, and each symbol set the file needs
            SR->>RP: parse text with these symbols, language version Preview
            RP-->>SR: syntax tree and its diagnostics
            SR->>MK: key, text, signature, modifiers and flags for each member
        end
    end
    SR->>SS: symbol sets for each type, from its symbol universe
    SS-->>SR: ordered symbol sets, and whether they were bounded
    SR-->>EP: each type's surface per side and symbol set, and warnings
    loop each type, and each of its symbol sets
        EP->>SC: compare base and head surfaces by ADR 0096's rules
        SC-->>EP: candidates under that symbol set
    end
    EP->>CM: merge equal candidates across symbol sets
    CM-->>EP: candidates with conditions
    EP->>CW: write the candidate file atomically
    EP->>EP: write each warning line to standard error, then exit 0
```

These invariants follow from the sequence:

- The script never builds a compilation or a semantic model, and never reads a project file. Each tree depends only on one file's text and one symbol set.
- Every key, text, signature, location and flag comes from a syntax node. No string is parsed again after it is built. The pairing rule reads the kind and name that the key holds, and never searches the key string.
- Both sides of a type are compared under the same symbol sets, chosen from both sides' directives.
- Each comparison under one symbol set is ADR 0096's comparison, unchanged. Code without `#if` has one symbol set, the empty one, so it gives ADR 0096's candidates with `conditions` set to `null`.
- A diagnostic never stops the run. Roslyn recovers, the script reads members from the recovered tree, and the diagnostic becomes a warning.

#### Which `#if` branches are read

The script reads every branch, and compares each combination of branches separately. `SymbolSets` chooses the symbol sets from the files' own directives.

| # | Step | Result |
| --- | --- | --- |
| S1 | Parse the file's text on each side with no symbols defined. Collect every identifier in the condition of every `#if` and `#elif` directive, active or inactive. `true` and `false` are literals, not symbols | the file's symbols, `S`, from both sides |
| S2 | Parse the file's text on each side under every subset of `S` when `S` holds four symbols or fewer, and otherwise under the sets that S5 chooses from `S` | the file's trees |
| U1 | Take the union of `S` over every file whose trees declare the type, on either side | the type's symbol universe, `U` |
| S4 | When `U` holds four symbols or fewer, use every subset of `U` | at most 16 symbol sets |
| S5 | When `U` holds more than four symbols, use the empty set, the full set, each single symbol alone, and each set with one symbol left out. When the type passes the baseline filter and is public at the scope base or the scope head under any of its symbol sets, `SurfaceReader` writes one warning at the type's earliest declaration over its symbol sets at the scope head, or at the scope base when the head has none: `{type}: {n} conditional symbols; compared under {m} symbol sets, not every combination` | `2 × \|U\| + 2` symbol sets |
| S6 | Order the sets by size, then by their symbols joined in ordinal order | a deterministic order |

S1 finds every symbol in one parse, because Roslyn keeps a directive inside disabled text as directive trivia whose `IsActive` is false. A file that is present on one side only takes its symbols from that side.

A file's tree under a symbol set is the same as its tree under that set's intersection with the file's own `S`. Only the symbols that the file's directives name can change which of its branches are active. The type's surface under a symbol set of `U` therefore takes each file's tree under the intersection. S2 has already parsed every intersection that S4 or S5 can need, because S5's sets for `U`, cut down to `S`, are among S5's sets for `S`. A file is parsed at most 16 times per side when `S` holds four symbols or fewer.

S4's subsets select every branch that any condition over `U` can select. That covers `#if !X`, `#else`, `#elif` and nested groups. The bound in S5 never applies to today's `src/`, where no type's files name more than two symbols. No file names more than two, and each of the six `#if` files that holds a partial type is that type's only file. A `#define` or `#undef` in the file applies in every parse, because Roslyn honours it after the parse options.

#### What one symbol set yields

For each type, each side and each symbol set, `SurfaceReader` builds one surface from the trees of the type's files under that symbol set. The surface holds what ADR 0096's surface holds: the type's kind, modifiers, base list, header parts and location, and its members. Each member carries its key, kind and name, text, signature, modifiers, flags and location.

| # | Situation under one symbol set, on one side | Result |
| --- | --- | --- |
| P1 | No tree declares the type | the type is absent under that symbol set |
| P2 | Several declarations of the type, in one file or several | they merge by identity as ADR 0096 states. The type's modifiers, base-list entries and header parts are the union over the declarations |
| P3 | Two declarations give the same member key | the earliest, by path ordinally and then by line, is the member. The others are not compared |
| P4 | The type's location | its earliest declaration, by path ordinally and then by line |

`src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs:104-125` shows the result. Under `NETSTANDARD2_0`, `method DisposeAsync()` reads `public ValueTask DisposeAsync()`. Under the empty symbol set it reads `public async ValueTask DisposeAsync()`. Each surface holds one declaration for the key. The project builds `$(BrighterCoreTargetFrameworks)`, so no shipped build compiles the `NETSTANDARD2_0` branch. The example shows the mechanism, and check's Evidence for a candidate from that branch says that its entries select no target framework of the project.

#### How the two sides are compared

| # | Step | Result |
| --- | --- | --- |
| C1 | For each type and each of its symbol sets, compare the scope base surface with the scope head surface by ADR 0096's rules, unchanged: the baseline filter, the type-level kinds, removal, signature and modifier changes, pairing, abstract addition and obsolete-as-error. A type that is absent on one side is absent as ADR 0096 means it | the candidates under that symbol set |
| C2 | Merge candidates from different symbol sets that are equal in kind, type, member, `before`, `after`, `base` and `head` | one candidate, holding the symbol sets it came from |
| C3 | The candidate holds under every symbol set of its type | `conditions` is `null` |
| C4 | The candidate holds under some of its type's symbol sets | `conditions` is an array with one string per symbol set. The string names every symbol of the type's symbol universe `U`, in the ordinal order of the symbol names, joined with `+`: a symbol in the set as it is, and a symbol not in the set with `!` before it. The array is sorted ordinally, and its entries are not simplified |

A line number never depends on the symbol set, because Roslyn keeps disabled text in the tree as trivia. One declaration therefore has the same location under every symbol set that reads it. Two per-set candidates with equal texts and different locations come from different declarations, and C2 keeps them apart.

A member's flags and modifiers are read per declaration, under each symbol set, so they never merge. The one exception is a primary constructor's modifiers, which read the type's modifiers merged by P2 (*Member text*). A member is abstract, obsolete as an error or public API under a symbol set when its declaration under that set is. `not_in_baseline` lists a type when it is public at the scope base under any of its symbol sets.

These examples show the result:

- `DisposeAsync()` unchanged on both sides gives no candidate, because each symbol set compares one declaration with an equal one.
- Making the `NETSTANDARD2_0` branch of `DisposeAsync()` `async` gives one `member-modifiers-changed` with `conditions` `["NETSTANDARD2_0"]`. The signature is unchanged, and `async` is a modifier.
- Moving a member under `#if NET8_0_OR_GREATER` gives one `member-removed` with `conditions` `["!NET8_0_OR_GREATER"]`. The `netstandard2.0` assembly has lost the member.

The candidate file carries `conditions` as the last field of each candidate, after `head`. Candidates that tie on ADR 0096's sort keys, `type`, `member` and `kind`, are ordered by `conditions`: `null` first, then the entries joined with `,`, ordinally. Candidates that still tie, such as two `type-base-removed` under the same symbol sets, are ordered by `before`, then by `after`, ordinally, with `null` first.

```json
{"kind":"member-modifiers-changed","type":"Paramore.Brighter.Locking.MySql.MySqlLockingProvider","member":"method DisposeAsync()","before":"public ValueTask DisposeAsync()","after":"public async ValueTask DisposeAsync()","base":{"path":"src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs","line":105},"head":{"path":"src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs","line":105},"conditions":["NETSTANDARD2_0"]}
```

#### Member keys

The key keeps every form that ADR 0096 and the current fixtures pin. The kind and the name, which pairing compares, are held as their own field.

| Declaration | Key | Kind and name |
| --- | --- | --- |
| method | `method Name(Types)`, with `` `n `` after the name for `n` type parameters: ``method TryCallAsync`1(Func<T>)`` | `method Name`, with its arity |
| constructor | `ctor .ctor(Types)` | `ctor .ctor` |
| static constructor | `ctor .cctor()` | `ctor .cctor` |
| finaliser | `method Finalize()` | `method Finalize` |
| primary constructor parameter list | `ctor .ctor(Types)` | `ctor .ctor` |
| property | `property Name` | the same |
| indexer | `indexer this[Types]` | `indexer this` |
| field | `field Name`, one per declarator | the same |
| event | `event Name`, one per declarator for a field-like event | the same |
| operator | `operator`, then `checked` for a checked form, then the symbol, then `(Types)`: `operator checked +(Money,Money)`, `operator >>>(Money,int)`, `operator +=(Money)` | the key without `(Types)` |
| conversion | `operator implicit` or `operator explicit`, then `checked` for a checked form, then the target type, then `(Types)`: `operator implicit (int,int)(Money)` | the key without `(Types)`, so the target is part of the name |
| enum member | `enum-member Name` | the same |
| member of an extension block | `extension`, then `` `n `` for a block with `n` type parameters, then the receiver parameter's compact type in parentheses, then one space and the member's key: `extension(string) method Foo(int)`, ``extension`1(IEnumerable<T>) method Bar()`` | the prefix, then the member's kind and name |

`Types` is each parameter's type, comma-joined. A parameter's type is built from its syntax in this way:

- The attributes, the name and the default value are dropped.
- `ref`, `out`, `in`, `params`, `this`, `scoped` and `ref readonly` are kept.
- Tuple element names are dropped at every depth: `(int a, int b)` gives `(int,int)`, and `List<(int x, int y)>` gives `List<(int,int)>`.
- Array ranks, pointer markers and nullable markers are kept: `string[]`, `int[,]`, `string?`.
- The tokens are joined with no space, except one space between two words: `this IServiceCollection`, `Dictionary<string,int>`.

The same compact form writes a conversion's target type and an extension block's receiver. The receiver's parameter name is not part of the key, so renaming it changes no key.

A declaration with an explicit interface specifier, such as `IDisposable.Dispose`, is qualified and is never public API. A static constructor and a finaliser have keys of their own, so neither can share a key with a public constructor or method under P3. Neither is public API, in a class or in an interface.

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

A member's modifiers are the tokens of its declaration's modifier list. A primary constructor has no modifier list. Its modifiers are `public`, or `protected` in an abstract type, as C# gives it. Whether the type is abstract is read from the type's modifiers merged over its declarations by P2 under the same symbol set, so `abstract` on any partial declaration makes the primary constructor `protected`. The tracked modifier tokens are `public`, `protected`, `internal`, `private`, `file`, `static`, `abstract`, `virtual`, `override`, `sealed`, `new`, `async`, `extern`, `unsafe`, `readonly`, `ref`, `const`, `volatile`, `required`, `fixed` and `partial`. These are the modifiers whose set ADR 0096's `member-modifiers-changed` compares. A member's signature is its declaration printed by the same steps with the declaration's own modifier list left out. Every other token stays, including an accessor's modifiers, `ref` and `readonly` on a return type, and parameter modifiers, so `{ get; set; }` → `{ get; private set; }` and `ref readonly int P` → `int P` each change the signature. ADR 0096 compares signatures for `member-signature-changed`. Building the signature from syntax, rather than by removing leading words from the text, means a modifier can never stay glued to a tuple return type.

`NormalizeWhitespace` has quirks, and they are accepted. For example, it writes `public Task<(bool, string? )> V(string q, int c = 1 < 2 ? 1 : 0)`, with a space before the `)`. The scope base and the scope head go through the same normaliser at the same package version, so a quirk never makes a difference between the two sides.

#### Type-level texts

| Part | Built from | Example |
| --- | --- | --- |
| kind | the declaration keyword: `class`, `struct`, `interface`, `enum`, `delegate`, `record`, or `record struct`. `record class` reads as `record` | `record struct` |
| header part: type-parameter list | the list, normalised by steps 1, 3 and 5 | `<T>` |
| header part: constraint clause | each clause, normalised | `where T : class, new()` |
| header part: delegate signature | return type, name, type-parameter list and parameter list, normalised | `(int, int) Pairer(int x)` |
| base-list entry | the base type alone, normalised. Arguments that a primary constructor passes to a base constructor are not part of the entry | `IDisposable` |

The access and tracked-modifier texts of `type-visibility-narrowed`, `type-modifiers-changed` and `type-obsolete-error` are built from modifier keywords, as ADR 0096 states. They do not change.

#### Abstractness, public API and obsolete-as-error

The script decides each flag from syntax for each declaration it reads, under each symbol set.

- **Abstract.** A member is abstract when it carries `abstract`. An interface member is also abstract when it is a method, property, indexer or event with no body, and is not `static`. A property or indexer has a body when any accessor has a block or an expression body, or when the property has an expression body. An interface field or constant is never abstract.
- **Public API.** ADR 0096's rule applies (`public` or `protected` without `private`, an interface member with no access modifier, and every enum member), with these additions. A static constructor and a finaliser are never public API. A primary constructor's modifiers are `public`, or `protected` in an abstract type, so it is public API in a type that is public API. Making such a type `abstract` therefore also gives a `member-modifiers-changed` for its `ctor .ctor(…)`, whose `before` and `after` texts are equal, because the change is in the modifiers alone. A qualified declaration is never public API.
- **Obsolete as error.** An attribute named `Obsolete` or `ObsoleteAttribute`, with any qualifier, whose arguments include the literal `true`, whether positional or named `error`.

#### Locations

A location's line is the 1-based line of the declaration's first token after its attribute lists. A primary constructor's line is the line of its `(`. An enum member's line is the line of its name. Every declarator of a multi-declarator field or event takes the declaration's line. Roslyn computes the line from the tree's line map.

#### Parse warnings and the language version

Every parse uses `LanguageVersion.Preview`, `DocumentationMode.None` and regular source. C# 14 syntax, such as extension blocks and compound assignment operators, parses without a diagnostic, as it does at the package's default.

Each error-severity diagnostic of a parse becomes one standard-error line in ADR 0096's form, `modules-api-diff: warning {path}:{line}: {id}: {message}`. The message is formatted in the invariant culture. Every warning, from the bound in S5 or from a parse, is deduplicated by path, line and text across parses and sides. The warnings are written after the candidate file, ordered by path ordinally, then by line, then by text ordinally. The exit status stays `0`, and candidates still come from the recovered tree. Check's P6 holds every line of the run's output that begins `modules-api-diff: warning `, and `check.md`'s **Worth a look** lists each one, quoted after that prefix. Check's C9 fails a draft that leaves one out.

A stray `#endif`, `#else` or `#elif` with no open `#if` is a Roslyn error diagnostic, so it gives one warning line. Members after it are still read from the recovered tree.

#### String and character literals

String and character literal contents stay blanked to `"…"`, as ADR 0096 decided. A numeric `const` value, a numeric default value and an enum member's value are visible in the text. A string constant's value, a string default value and a character literal are not. The `noise` fixture keeps its meaning. A string default value that changes from `"old, default"` to `"new default"` still gives no candidate.

#### The acceptance suite

`modules_api_diff_tests.cs` has 72 rows: the `api-diff-runs` pre-check and 71 `Row` calls. The case rows read their expected candidates from each fixture README's JSON block under `.agents/crave/test-fixtures/modules-api-diff/`. There are 33 case directories.

- **Keys stay.** Every key that an existing README pins is unchanged. The `primary-constructor` case keeps its candidates' kinds as well, because a primary constructor's modifiers are `public` in a type that is not abstract.
- **Texts are re-pinned.** Every `before` and `after` text and type-level text is re-pinned to the form above. The cases most affected are those whose texts held a trailing `;`, a default value, an enum value, a tuple, an operator or a constraint: `interface-member-removed`, `interface-member-added`, `abstract-member-added`, `untracked`, `range`, `paths`, `property-field-event-removed`, `default-value-comparison`, `enum-members`, `tuple-return`, `tuple-parameter`, `tuple-in-generic`, `delegate-tuple-return`, `conversion-target-pairing`, `operator-keys`, `operator-greater-than` and `type-header`.
- **Warnings are pinned.** A case README may hold a fenced `warnings` block with one line per expected warning: the whole text after `modules-api-diff: warning `, starting with `{path}:{line}: `. `CaseCandidatesFailures` compares the standard-error lines that begin with that prefix with the block, line for line and in order. A README with no `warnings` block expects no warning.
- **Conditions are pinned.** Every expected candidate line gains `"conditions":null`, except a line whose candidate holds under only some of its type's symbol sets. Only `if-directive` cases have such lines.
- **`if-directive` gives one candidate under the empty symbol set.** Its file names `NET8_0_OR_GREATER`. Under that symbol set both sides read `Turn(int speed)`, so there is no candidate. Under the empty set, `method Turn(long)` and `method Turn(long,bool)` pair by ADR 0096's pairing rule. The case expects one `member-signature-changed` for `method Turn(long)` at line 11 on both sides, from `public void Turn(long speed)` to `public void Turn(long speed, bool fast)`, with `conditions` `["!NET8_0_OR_GREATER"]`.

New cases:

| Case | Change | Expected candidates | Source |
| --- | --- | --- | --- |
| `const-field-values` | `public const int Max = 5` → `6`; `public int Plain;` gains `= 1`; `public const string Name = "a"` → `"b"`; `public static readonly int Ro = 1` → `2` | one `member-signature-changed` for `field Max`, from `public const int Max = 5` to `public const int Max = 6`, and nothing else | bugfix 0068, *Evidence* |
| `field-declarators` | `public const int A = 1, B = 2;` → `public const int A = 1;`; `public int C, D;` → `public int D;` | `member-removed` for `field B`, text `public const int B = 2`, and for `field C`, text `public int C` | bugfix 0068 |
| `event-declarators` | `public event Action A, B;` → `public event Action B;`; a field-like event `E` rewritten with `add` and `remove` accessors | one `member-removed` for `event A`, and none for `E` | bugfix 0068, *Scope Notes* |
| `interface-static-field` | `public static int X;` added to a public interface | none | bugfix 0068, *Scope Notes* |
| `default-interface-implementation` | `int M();` → `int M() => 5;` in a public interface | none | bugfix 0068, *Scope Notes* |
| `static-constructor` | a public class declares `static Widget()` before `public Widget()`, and the head removes `public Widget()`; a public interface `IWidget` removes `static IWidget()` | one `member-removed` for `ctor .ctor()` of the class, and nothing for `ctor .cctor()` of either type | *Member keys*, *Abstractness* |
| `abstract-primary-constructor` | a public class `Account(int id)` gains `abstract` | one `type-modifiers-changed` for `Account`, from `class Account` to `abstract class Account`, and one `member-modifiers-changed` for `ctor .ctor(int)`, whose `before` and `after` are both `(int id)` | *Member text*, *Abstractness* |
| `array-parameter` | a class declares `Fill(string items)` and `Fill(string[] items)`, and the head removes the array overload | one `member-removed` for `method Fill(string[])` | bugfix 0067, *Fix*, older defect 1 |
| `tuple-first-narrowing` | `public (int, int) Pair()` → `internal (int, int) Pair()` | one `member-modifiers-changed`, and no `member-signature-changed` | bugfix 0067, *Fix*, older defect 2 |
| `if-directive-branch-removal` | a public method `M()` with no `#if` at the base is wrapped in `#if NET8_0_OR_GREATER` at the head | one `member-removed` for `method M()`, `conditions` `["!NET8_0_OR_GREATER"]` | C1, C4 |
| `if-directive-branch-narrowing` | a public method `M()` with no `#if` at the base is `internal` under `#if NETSTANDARD2_0` and `public` under `#else` at the head | one `member-modifiers-changed` for `method M()`, `conditions` `["NETSTANDARD2_0"]`, and no `member-signature-changed` | C1, C4 |
| `if-directive-unchanged-branches` | a `DisposeAsync()` declared as `public ValueTask DisposeAsync()` under `#if NETSTANDARD2_0` and `public async ValueTask DisposeAsync()` under `#else`, unchanged; a comment elsewhere in the file changes | none | C1, C2 |
| `if-directive-abstract-branch` | a public interface gains `void M()`, with a default body under `#if NET` and no body under `#else` | one `member-added-abstract` for `method M()`, `conditions` `["!NET"]` | C1, *Abstractness* |
| `if-directive-obsolete-branch` | a public method gains `[Obsolete("x", true)]` inside `#if NETSTANDARD2_0` | one `member-obsolete-error`, `conditions` `["NETSTANDARD2_0"]`, and no `member-signature-changed` | C1, *Abstractness* |
| `if-directive-type-branch` | class `Widget`'s base-list entry `IDisposable` moves inside `#if NET8_0_OR_GREATER`; class `Gadget` is wrapped in `#if NET8_0_OR_GREATER` | one `type-base-removed` for `Widget`, `before` `IDisposable`, and one `type-removed` for `Gadget`, each with `conditions` `["!NET8_0_OR_GREATER"]` | C1, P1 |
| `if-directive-many-symbols` | the file of public class `Acme.Widget` names five symbols, `A` to `E`, and the head removes a member that has no `#if` | one `member-removed` with `conditions` `null`, and one warning at the class's declaration whose text after `{path}:{line}: ` is `Acme.Widget: 5 conditional symbols; compared under 12 symbol sets, not every combination` | S5 |
| `if-directive-nested` | an `#if !NETSTANDARD` group whose `#else` holds a nested `#if NET8_0_OR_GREATER`; the head removes a member from the nested branch | one `member-removed`, `conditions` `["NET8_0_OR_GREATER+NETSTANDARD"]` | S1, S4, C4 |
| `parse-diagnostics` | the head holds a syntax error in one method body and removes another public method | exit `0`, one warning line naming the path and line, and one `member-removed` | *Parse warnings* |
| `stray-directive` | the head holds a stray `#endif` before public method `N()`, unchanged, and removes public method `M()` | exit `0`, one warning line naming the path and line of the `#endif`, one `member-removed` for `method M()`, and no candidate for `method N()`, which shows that the member after the stray directive is still read | *Parse warnings* |
| `accessor-narrowing` | a public class's `public int Count { get; set; }` → `public int Count { get; private set; }`, and `public ref readonly int P` → `public int P` | one `member-signature-changed` each for `property Count` and `property P`, and no `member-modifiers-changed` | *Member text* |
| `extension-block` | a public static class's `extension(string text)` block loses `public int Words()` | one `member-removed` for `extension(string) method Words()`, and no warning | *Member keys* |

There is one determinism row per case for `narrowing`, `if-directive-nested`, `if-directive-many-symbols` and `stray-directive`, four in all. Each compares the two runs' standard error as well as their candidate files. Together they cover the invariant-culture diagnostic text and the bound warning's text. No case yields two warnings or a `conditions` array of two entries, so the order of several warnings, of several entries and of the symbols within an entry rests on the ordinal sort rules and the README expectations, not on the determinism rows.

#### Known limitations of the API diff script

These lines replace the API diff items of the refactor README's known-limitations list. C-8 makes them documentation, not defects.

- A change inside a string or character literal is not seen. This includes a string constant's value, a string default value and an attribute message.
- Members that a source generator adds are not in any tracked file, so the script does not see them.
- A type whose symbol universe holds more than four symbols is compared under a bounded number of symbol sets. A warning says so when the type passes the baseline filter and is public at either side. A change that holds only under a combination the bound skips is not seen.
- A symbol combination that no build uses is still compared. It can produce a warning, and a candidate whose `conditions` describe no shipped build.
- Two overloads that change together cannot be paired, so they show as removals.
- Removing or reordering enum members can shift the implicit value of a later member. That shift is not seen: only the removal is reported.
- A type whose declarations the baseline record does not list, and whose unchanged partial declaration holds a modifier, can report that modifier as added, and, for `abstract`, a change to its primary constructor's modifiers.
- Positional record parameters are read as the primary constructor only. The properties that C# generates from them have no key of their own.
- Converting a classic extension method, such as `Foo(this string s, int n)`, into an extension-block member keeps the compiled method, so callers do not break. The script reads it as `member-removed` of `method Foo(this string,int)`.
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
    subgraph FIX[".agents/crave/test-fixtures/modules-api-diff/"]
        FX["case trees and READMEs<br/>texts re-pinned, twenty-one new cases"]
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

The API diff script depends on one package, and nothing else in the repository depends on the script. The analyzer project restores the same package at the same version, so any machine that has restored `Brighter.slnx` already holds it in its cache. The measurement script is not on this diagram's dependency path: it keeps its lexer, and no code passes between the two scripts.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Chooses symbol sets | `SymbolSets` (new) | Collects a file's conditional symbols from both sides; decides a type's ordered symbol sets from its symbol universe, and whether S5 bounded them | deciding | Roslyn's parser |
| Reads surfaces from syntax | `SurfaceReader` (new, replaces `SurfaceScanner`) | Parses each file on each side under the symbol sets it needs; walks namespaces, types and members; builds each type's surface per symbol set by P1 to P4; reads the baseline declaration paths of touched types; turns diagnostics, and S5's bound for a type that passes the baseline filter and is public at the scope base or the scope head under any of its symbol sets, into warnings | doing | `SymbolSets`, `MemberKey`, `DeclarationText`, `TypeSurface`, `BaselineFilter` |
| Names a member | `MemberKey` (rewritten as a record) | Knows a member's key and its kind and name; builds both from a declaration node | knowing, doing | `DeclarationText`, for compact parameter types |
| Writes a declaration's text | `DeclarationText` (new) | Builds a member's normalised text and signature, a type's header parts and base entries, and compact parameter types | doing | Roslyn's `NormalizeWhitespace` |
| Holds one type's surface | `TypeSurface` (changed) | Knows a type's kind, modifiers, base list, header parts, location and members on one side under one symbol set | knowing | `MemberSurface` |
| Holds one member | `MemberSurface` (changed) | Knows one declaration's key, kind and name, modifiers, text, signature, location and flags; decides whether it is public API in its owner | knowing, deciding | `TypeSurface` |
| Compares surfaces | `SurfaceComparer` (changed) | Decides the candidates under each symbol set by ADR 0096's rules | deciding | `TypeSurface`, `MemberSurface` |
| Merges candidates by conditions | `ConditionMerger` (new) | Merges equal candidates from different symbol sets by C2; decides each candidate's `conditions` by C3 and C4 | doing, deciding | `ApiCandidate` |
| Holds one candidate | `ApiCandidate` (changed: gains `Conditions`) | Knows one candidate's kind, type, member, texts, locations and conditions | knowing | `SourceLocation` |
| Writes the candidates | `CandidateWriter` (changed) | Sorts the merged candidates after `ConditionMerger`, and writes them atomically, with `conditions` and schema version 2 | doing | — |
| Holds a warning | `Warning` (changed: gains its path) | Knows one warning's path, line and text | knowing | — |

`Invocation`, `OutputCheck`, `RootCheck`, `PathCheck`, `BaselineCheck`, `RevisionCheck`, `ScopeFiles`, `BaselineFilter` and `SourceLocation` keep ADR 0096's roles unchanged.

```mermaid
classDiagram
    class SurfaceReader {
        +ReadWholeTypes(files, readBase, readHead, filter) TypeSurfaces
    }
    class SymbolSets {
        +ForFile(path, baseText, headText) FileSymbols
        +ForType(universe) SymbolSetChoice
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
    class ConditionMerger {
        +Merge(perSetCandidates, symbolSets) candidates
    }
    SurfaceReader --> SymbolSets : asks for symbol sets
    SurfaceReader --> MemberKey : names members with
    SurfaceReader --> DeclarationText : writes texts with
    SurfaceReader --> TypeSurface : fills, one per side and symbol set
    TypeSurface --> MemberSurface : holds
    SurfaceComparer --> TypeSurface : compares
    ConditionMerger --> SurfaceComparer : merges the candidates of
```

#### `SymbolSets`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `ForFile(path, baseText, headText)` | a file's repository-relative path, and its decoded text on each side, or nothing on a side where the file is absent | the file's symbols `S`, and the symbol sets under which S2 parses it | never throws. A file with no conditional directive gives one empty set |
| `ForType(universe)` | a type's symbol universe `U` | the ordered symbol sets by S4 to S6, the first always empty, and whether S5 bounded them | never throws |

#### `SurfaceReader`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `ReadWholeTypes(files, readBase, readHead, filter)` | the changed files, a text reader for each side, and the baseline filter | each type's surface per side and symbol set, each type's symbol sets, and the warnings | never throws on malformed C#: a diagnostic becomes a warning. A `git` failure inside a reader propagates to the entry point's internal fault, status `70` |

The files that it reads are ADR 0096's: the changed and untracked files, plus every baseline declaration path of each touched type, read on both sides. Generated files are skipped by ADR 0096's rule.

#### `MemberKey`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Of(declaration)` | a member declaration node, including a static constructor and a finaliser, a variable declarator of a field or event, an enum member, or a primary constructor's parameter list | the key, its kind and name, and whether it is qualified | returns nothing for an incomplete member that Roslyn's error recovery creates |

#### `DeclarationText`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `MemberText(declaration)` | a member node, or one declarator with its shared modifiers and type | the normalised text by steps 1 to 6 | none |
| `Signature(declaration)` | the same | the text printed without the declaration's own modifier list | none |
| `HeaderParts(type)` | a type or delegate declaration | its type-parameter list, its constraint clauses and, for a delegate, its signature | none |
| `BaseEntry(baseType)` | one base-list entry | the base type's normalised text | none |
| `ParameterType(parameter)` | one parameter | the compact type with its modifiers | none |

#### `SurfaceComparer`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Compare(before, after, filter)` | both sides' surfaces of one type under one symbol set, and the baseline filter | the candidates under that symbol set, by ADR 0096's rules | none. Pairing reads `KindAndName` from the member and never searches a key string |
| `NotInBaseline(before, after, filter)` | every type's surfaces | the identities that are public at the scope base under any symbol set | none |

#### `ConditionMerger`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `Merge(perSetCandidates, symbolSets)` | each type's candidates, keyed by symbol set, and each type's symbol sets | the candidates with `conditions`, by C2 to C4 | none |

#### Where each type is touched

| File | Type or section | Change |
| --- | --- | --- |
| `.agents/crave/scripts/refactor/modules_api_diff.cs` | directives at the top | **new**: `#:package Microsoft.CodeAnalysis.CSharp`, with no version, and the `Microsoft.CodeAnalysis` usings |
| `.agents/crave/scripts/refactor/modules_api_diff.cs` | `SymbolSets`, `SurfaceReader`, `DeclarationText`, `ConditionMerger` | **new** |
| `.agents/crave/scripts/refactor/modules_api_diff.cs` | `MemberKey` (`:1811-2049`), `MemberSurface` (`:760-771`), `TypeSurface` (`:773-835`), `SurfaceComparer` (`:873-1012`), `Warning` (`:753`), `ApiCandidate` (`:758`), `CandidateWriter` (`:293-359`, `SCHEMA_VERSION` at `:296`) | **changed** as the roles table states |
| `.agents/crave/scripts/refactor/modules_api_diff.cs` | the entry point (`:11-42`) | **changed**: it compares per symbol set, calls `ConditionMerger`, passes the merged candidates to `CandidateWriter`, which sorts them, and writes warnings after the candidate file |
| `.agents/crave/scripts/refactor/modules_api_diff.cs` | `Token`, `DocBlock`, `LexedFile`, `CSharpLexer` (`:398-751`), `SurfaceScanner` (`:1014-1713`), `DirectiveBranches` (`:1715-1807`), `MemberName` (`:1809`) | **removed** |
| `.agents/crave/scripts/refactor/modules_api_diff_tests.cs` | `RunRows`, `CaseCandidatesFailures`, `DeterminismFailures` (`:232-258`), the determinism row (`:117`), replaced by four, and the expected header's `schema_version` (`:539`) | **twenty-one new** case rows; the header expects `2`; case rows compare a README's `warnings` block with standard error; one determinism row per case for four cases, each comparing standard error too |
| `.agents/crave/test-fixtures/modules-api-diff/` | case READMEs | texts **re-pinned**, `conditions` added, twenty-one **new** cases, `warnings` blocks where a case expects a warning |
| `.claude/commands/refactor/README.md` | *The API diff script* (`:816-835`), *Known limitations of the two scripts* (`:837-856`), and the maintainers' note on the two lexer copies (`:882`) | **changed**: the script depends on one package, the offline sentence is added, the limitations follow this ADR, and the note is removed |
| `.claude/commands/refactor/modules-check.md` | P6 (`:78-89`), the classification step (`:156`), the finding example (`:212-218`), the duplicates and silent-drops rule (`:160`), the **Worth a look** form (`:232`) and C9 (`:255`) | **changed**: P6 verifies that the candidate file's `schema` is `refactor-modules-api-candidates` and its `schema_version` is `2`, and treats any other value as a tooling fault, with the outcome `candidates are not schema version 2`. P6 also holds every output line that begins `modules-api-diff: warning `. The classification step and the finding form quote a non-null `conditions` in the Evidence and name the target frameworks of the type's project that its entries select, or say that they select none. The type's project is the `.csproj` in the declaration's `src/{module}/` directory, read through its `<TargetFrameworks>`, `src/Directory.Build.props` and the SDK's implicit symbols, and the mapping is judgement that no checklist rule verifies. **Worth a look** gains one item per held warning line, quoting the text after the prefix. C9 fails a draft that leaves a held warning line out. The example's text `void Spin(int times);` loses its `;` |
| `docs/adr/0096-modules-check.md` | the candidate file's shape and example, `member-added-abstract`, the `TypeSurface` and `SurfaceComparer` roles, P6 and its outcomes, the candidate sort order, the finding's evidence, the duplicates and silent-drops rules, the **Worth a look** form, C9, Implementation Approach step 4, the map row, References and Alternative 8 | **changed**: `conditions`, the `before` and `after` tie-breaks, schema version 2 and its check at P6, the warning lines in **Worth a look** and C9, and pointers to this ADR |
| `docs/adr/0093-modules-measurement-script.md` | the Negative consequences | **changed**: the sentence that the API diff script carries a copy of `CSharpLexer` is removed |

These are deliberately unchanged:

- `modules_measure.cs`, its `CSharpLexer` (`modules_measure.cs:805`), its CLI, its record and its allow-list entry (ADR 0093).
- `.claude/settings.json`. The entry at `:45` already permits `dotnet run` of the script with any arguments after `--out .work/modules/api-candidates.json`.
- `Directory.Packages.props` and `src/Paramore.Brighter.Analyzer/Paramore.Brighter.Analyzer.csproj`.
- The candidate file's schema name, `refactor-modules-api-candidates`, and the meaning of every field other than `conditions`. The value of `schema_version` is `2`, which this ADR decides.
- ADR 0096's CLI, the script's outcomes, the kinds, the pairing rule, the baseline filter, the order of check's steps, and check's checklist apart from C9's warning clause.
- Every file under `src/` and `tests/`, and `Brighter.slnx` (NFR-11).

### Technology Choices

#### Why Roslyn here, when ADR 0093 keeps a lexer

ADR 0093's reasons still hold for the measurement script. FR-3 forbids that script any package. Its quantities, such as lines, references and type declarations, need only token-level precision, and a lexer gives that.

The API diff script needs more. It compares declarations, so it must know where each declaration ends, what each parameter's type is, and which branch of an `#if` a member is in. Those are grammar questions, and the five bugfix records show that the hand-written answers stay partial. C-8 allows the syntax API for this script alone. A syntax tree needs no references and no build, so the script keeps ADR 0096's model: read two texts, compare two surfaces.

#### Why a version-less `#:package` directive

C-8 asks for the version that `Directory.Packages.props` pins. A file-based app under the repository is evaluated with the repository's central package management, so a directive with no version takes the pinned version. A probe file under the repository with that directive restored the package and loaded assembly version 5.9.0.0. The pin then has one home. When the analyzer project moves to a new Roslyn, the script moves with it in the same edit, and no second version string can drift.

The package brings its own dependencies, such as `Microsoft.CodeAnalysis.Common`. The script names no other package and no `#:project`.

#### Why every branch is parsed, per symbol set

A member that exists only under `NETSTANDARD2_0` is still shipped API in the `netstandard2.0` assembly, so the script must read every branch. Roslyn reads only the active branch of each group. Parsing once per symbol set gives one well-formed tree per combination. Each tree has its own correct brace structure, which the lexer's single structure could not give.

The symbols come from the files themselves, because C-8 forbids project evaluation. A target-framework list such as `$(BrighterTargetFrameworks)` lives in `src/Directory.Build.props:42`, and reading it would mean evaluating MSBuild. Every subset of a type's symbol universe selects every branch that any build could select, plus combinations that no build uses. Reading extra combinations costs a few parses. Missing a real combination would cost a missed break.

#### Why compare per symbol set rather than over the union

ADR 0093's measurement reads every branch together, because a reference in any branch is coupling that some build has. An API break is different. Each target framework ships its own assembly, and a caller binds to one of them. A member that leaves the `netstandard2.0` branch is a break for `netstandard2.0` callers, even though the `net8.0` assembly still has it.

A union of branches hides that break. The member is still present in the union at the head, so nothing seems removed. Comparing under each symbol set compares one possible assembly with the same assembly at the head. The `conditions` field names the symbol sets that a candidate holds under, each as every symbol of the type's universe, defined or undefined. The main agent maps the entries to the target frameworks of the type's project, the `.csproj` in the declaration's `src/{module}/` directory, from its `<TargetFrameworks>` as `src/Directory.Build.props` defines them and the SDK's implicit symbols for each target framework, when it classifies the candidate under FR-16, and names them in the Evidence. The mapping is the main agent's judgement, and no checklist rule verifies it. An entry needs no source read to map: in a project that builds `$(BrighterTargetFrameworks)`, `["!NET8_0_OR_GREATER"]` is `netstandard2.0`.

#### Why `NormalizeWhitespace` rather than a hand-written joiner

C-8 requires the text to come from the syntax tree, not from hand-written rules. `NormalizeWhitespace` is Roslyn's own canonical printer, and it is deterministic for a given package version. The script decides only what to remove before printing. The printer has quirks, but both sides of a comparison go through the same printer, so a quirk never makes a difference between them. Every fixture text is re-pinned once, to the printer's output.

#### Why no member text ends with `;`

A `;` carries no contract. In the lexer's texts, it marked only whether a declaration happened to have a body or an initialiser. That gave false `member-signature-changed` candidates when a field gained an initialiser, when an interface method gained a default body, and when a field-like event became an accessor event. Without the `;`, those changes leave the text unchanged. Whether a member is abstract is a separate fact, and the script reads it from the syntax.

#### Why string and character literal contents stay blanked

Two things count against showing them. First, the rewrite should change how the script reads source, not what counts as a change. ADR 0096 and its `noise` fixture decide that literal text is not seen, and both stay true. Second, string literals in declarations are where wording edits happen, such as messages, descriptions and default labels. Seeing them would put a candidate in front of the main agent for every such edit.

The cost is real. A public string constant's value is copied into callers when they compile, so changing it is a binary-relevant change that check does not see. The known-limitations list states it. Making it visible later needs only a change to step 4 and one fixture, with no change to how files are read.

#### Why `LanguageVersion.Preview`

The repository compiles with `<LangVersion>latest</LangVersion>` (`Directory.Build.props:3`). A parse at `Preview` accepts everything that the pinned compiler knows, including C# 14's extension blocks and compound assignment operators. The pinned package's default, C# 14, already parses today's syntax, so no case tells `Preview` from the default. `Preview` keeps the script reading syntax that the pinned compiler knows but has not yet made default, which would otherwise give diagnostics and a mis-shaped tree. The pinned package fixes what `Preview` means, so the parse is reproducible.

#### Why the candidate file moves to schema version 2

The new field changes what a candidate means. One type, member and kind can appear more than once, each under different conditions, and a candidate with conditions holds under some symbol sets only. A reader that ignores `conditions` would read such candidates as duplicates, or as changes under every symbol set. Check must read the field, so the version is `2`. Check's P6 verifies that the candidate file's `schema` is `refactor-modules-api-candidates` and its `schema_version` is `2`, and treats any other value as a tooling fault. The file is transient, and check reads it in the run that writes it, so no stored file needs migrating.

### Implementation Approach

Numbered in commit order. Each behavioural step is test-first: its rows and fixtures land red, then the code makes them green. Run `tasks.md`'s S1 before each commit.

1. **Documentation.** Implementing this ADR needs a new phase in `specs/0039-refactor-modules/tasks.md`, holding steps 2 to 8, and a fresh tasks approval. `.tasks-approved` freezes `tasks.md`'s content, and the spec workflow changes an approved `tasks.md` only through `/spec:tasks` and a new `/spec:approve tasks`. The same approval covers these amendments:
    - S9 (`:68`) gains an exception for `modules_api_diff.cs`: it may carry the version-less `#:package` directive, and it uses `Microsoft.CodeAnalysis.CSharp` beside the base class library.
    - S11 (`:72`) applies to `modules_measure.cs` only, and risk K6 (`:97`) retires with it.
    - T18.10 retires. *Parse warnings* replaces its no-warning rule: a stray `#endif`, `#else` or `#elif` gives one warning line, and the `stray-directive` case pins it. T18.11 keeps its behaviour and loses its dependency on T18.10.
    - T24.5, T24.6, T24.15, T24.18 and T24.20 retire, because the code they refactor is deleted.
    - T24.16, T24.17 and T24.19 name code that this ADR rewrites or deletes. Each is re-scoped to the code that remains, or retired when nothing remains. A re-scoped task drops its dependencies on retired tasks, such as T24.19's on T24.6 and T24.15. By owner ruling (2026-12-07), T24.16 and T24.17 are exceptions: they retire even though `SurfaceComparer.MemberCandidates` and `TypeSurface` remain, because re-scoping them now would mean guessing the shape of code this ADR has not yet written. Instead, once step 8 is done, the owner is offered a `/refactor:smells` run over the new phase's range, and any finding on that code is scheduled from it.
    - T16.9 (`:1633`) expects schema version `2`.
    - T22.5's note that the two lexer copies must change together is removed from the README in step 7.
2. **Structural.** Add `#:package Microsoft.CodeAnalysis.CSharp` and the `Microsoft.CodeAnalysis` and `Microsoft.CodeAnalysis.CSharp` usings at the top of `modules_api_diff.cs`, with no caller. Confirm that all 72 rows stay green, and that the pre-check row (`modules_api_diff_tests.cs:849-860`) still sees empty standard output after a cold restore. If a restore writes to standard output, make the pre-check run `dotnet build` on the script first, so that every later row starts warm.
3. **Behavioural.** Land the new cases `const-field-values`, `field-declarators`, `event-declarators`, `interface-static-field`, `default-interface-implementation`, `array-parameter`, `tuple-first-narrowing`, `static-constructor`, `accessor-narrowing` and `abstract-primary-constructor`, and re-pin every existing README's texts, all red. Add `DeclarationText` and `SurfaceReader`. Convert `MemberKey` to a record in place, keeping its token-based static members for `SurfaceScanner` until step 4, and add the new `MemberSurface` fields (`KindAndName`, `Signature`, `IsAbstract`), which `SurfaceScanner` fills from its own values until step 4. `SurfaceReader` starts with a single empty symbol set for now, and skips extension blocks until step 6. Switch the entry point from `SurfaceScanner.ScanWholeTypes` (`:1016`) to `SurfaceReader.ReadWholeTypes`. `SurfaceComparer` reads `KindAndName` and `IsAbstract` instead of `KindAndName(key)` (`:996`) and `IsAbstractIn` (`:767`). Use `comment_census.cs`'s `ArgumentList` pattern for any new process call, and none should be needed.
4. **Structural.** Delete `Token`, `DocBlock`, `LexedFile`, `CSharpLexer`, `SurfaceScanner`, `DirectiveBranches`, `MemberName` and the old `MemberKey` members, which step 3 left with no caller. All rows stay green.
5. **Behavioural.** Land the eight `if-directive-*` cases, add `"conditions":null` to every other README's expected lines, and set the test script's expected `schema_version` to `2`, all red. Add the `warnings` block comparison to `CaseCandidatesFailures`, and the `warnings` block of `if-directive-many-symbols`. `SurfaceReader` writes S5's bound warning. Give `Warning` its path, and write the warning lines after `CandidateWriter.Write`, ordered and deduplicated by *Parse warnings*. Rewrite the `if-directive` README's prose to the per-set explanation that *The acceptance suite* gives, and give its expected line `conditions` `["!NET8_0_OR_GREATER"]`. Add `SymbolSets` with S1, S2, U1 and S4 to S6, and the per-symbol-set surfaces P1 to P4 in `SurfaceReader`. Add the per-symbol-set comparison C1 in the entry point, and `ConditionMerger` with C2 to C4. Add `ApiCandidate.Conditions`, and `CandidateWriter`'s `conditions` field, tie-breaks and schema version 2.
6. **Behavioural.** Land `parse-diagnostics` and `stray-directive` with their `warnings` blocks, and `extension-block`, all red. Walk extension blocks and build the `extension…` key prefix, which turns `extension-block` green. Set `LanguageVersion.Preview` and `DocumentationMode.None` as parse settings that no row distinguishes, and collect each parse's error diagnostics, formatted in the invariant culture, as warnings. Replace the determinism row with one row per case for `narrowing`, `if-directive-nested`, `if-directive-many-symbols` and `stray-directive`, each comparing standard error as well.
7. **Documentation.** Update the refactor README. Replace "a second dependency-free C# file-based app" and "with a copy of the measurement script's lexer" (`:818`). Add NFR-8's offline sentence and one sentence on `conditions`. Replace the API diff items of the known-limitations list (`:839`, `:850-856`) with this ADR's list. Remove the note that the two lexer copies must change together (`:882`). In `modules-check.md`, make P6 verify the candidate file's `schema` and `schema_version` `2`, with the tooling-fault outcome `candidates are not schema version 2`. Make the classification step and the finding form quote a non-null `conditions` in the Evidence and name the target frameworks of the type's project, the `.csproj` in the declaration's `src/{module}/` directory, that its entries select, or say that they select none. Make P6 hold the `modules-api-diff: warning` lines, add one **Worth a look** item per line to the duplicates and silent-drops rule (`:160`) and the **Worth a look** form, and add C9's clause for them. Remove the `;` from the example's `void Spin(int times);`.
8. **Verification, by hand.**
    1. Run every S1 script; each exits `0`.
    2. With the network off and the package cached, run the test script; it exits `0`.
    3. Repeat bugfix 0067's smoke run over every `.cs` file under `src/`, with every public member narrowed to `internal` at the head. Confirm exit `0`, no `[]` lost from any key, no modifier glued to a tuple, and no warning other than ones that name real syntax errors. Record the wall time.
    4. Run the script against `MySqlLockingProvider.cs` unchanged on both sides, and confirm that `DisposeAsync()` gives no candidate. Make its `NETSTANDARD2_0` branch `async` on a scratch branch, and confirm one `member-modifiers-changed` with `conditions` `["NETSTANDARD2_0"]`.

## Consequences

### Positive

- Bugfix 0068's rulings keep their intent: const values are seen, each declarator is its own member, and initialisers, default interface bodies and event forms give no spurious candidate (FR-25, MS-8). *Why no member text ends with `;`* replaces the rulings' trailing-`;` text form.
- Array parameter types keep `[]`, so two overloads that differ only in an array parameter have different keys, and narrowing a tuple-first method gives only `member-modifiers-changed`.
- Every `#if` branch is read with a correct brace structure (C-8).
- A change confined to one target framework's branch is seen: a removal, a narrowing, an abstract addition, an obsolete error, a type removal or a base-list removal. Its `conditions` names the symbol sets that select the branch (FR-25, MS-8).
- A member that differs per framework and is unchanged gives no candidate.
- The 1,100-odd lines of hand-written lexing and scanning leave the script, and so does the duty to keep two lexer copies in step. S11 retires for this script.
- New C# syntax parses when the pinned package knows it, and malformed or unknown syntax produces the warning that ADR 0096 promised. Check lists every warning under **Worth a look**, so a bounded or partly read type is never reviewed silently.
- The allow-list and the CLI are unchanged (NFR-6, AC-59). Check's P6 verifies the candidate file's schema version `2`, check's Evidence quotes a candidate's `conditions` and names its target frameworks, and C9 also accounts for the warning lines. The order of check's steps is unchanged.
- The measurement script and its record are untouched (FR-3, ADR 0093).

### Negative

- The script needs a NuGet restore. A machine with an empty cache needs the network once, and an offline first run fails with `dotnet run`'s status `1`, which check reports as a tooling fault (NFR-8).
- The script's first build after an edit is slower, because it restores and compiles against the package. Roslyn's assemblies also add start-up time to every run. Neither cost is measured yet.
- Every fixture text is re-pinned. A reviewer must check the new texts against the rules once, because the printer's output is pinned and not derived by hand.
- `NormalizeWhitespace` quirks, such as `string? )`, appear in `check.md`'s evidence.
- A string constant's value change is not seen, although it is binary-relevant.
- One change can give several candidates when it differs per symbol set, so the candidate count can grow with the number of branches.
- The candidate file moves to schema version 2, and every expected candidate line in the fixtures gains `conditions`.
- Symbol combinations that no build uses are compared too. They can produce warnings, and candidates whose `conditions` describe no shipped build. For example, a member under `#if DEBUG_CONTEXT` that is removed gives a candidate whose `conditions` name `DEBUG_CONTEXT`, although no shipped build defines it.
- Converting a classic extension method into an extension-block member reads as a removal, although callers do not break.
- Bumping Roslyn in `Directory.Packages.props` for the analyzer also changes the script's printer. A printer change would alter texts on both sides alike, but it can break the fixture expectations.

### Risks and Mitigations

- **Risk: a restore writes to standard output**, which ADR 0096 and the test script forbid. Mitigation: step 2 checks a cold restore. The pre-check row warms the build before any other row, and check reads the candidates from a file, never from standard output.
- **Risk: the pinned package lags the SDK's compiler**, so syntax that builds gives a parse diagnostic. Mitigation: the diagnostic becomes a warning, candidates still come from the recovered tree, and the fix is a version bump in `Directory.Packages.props`.
- **Risk: central package management stops supplying the version**, for example if `ManagePackageVersionsCentrally` is turned off or the script is copied out of the repository. Mitigation: the restore then fails with a NuGet error, and check reports `exited 1` as a tooling fault. Nothing runs at an unpinned version.
- **Risk: Roslyn's text output changes between package versions.** Mitigation: the version is pinned, both sides use one version in one run, and a bump runs the fixture suite under S1.

## Alternatives Considered

### Alternative 1: Keep the lexer and fix each defect

This is the do-nothing option. Each of bugfix 0068's rulings, and both of 0067's older defects, would get its own rule and fixture. No package and no restore would be needed. But each rule would again cover only the forms someone thought of, as the five bugfix records show. The `#if` brace-structure problem has no lexical fix at all. C-8 requires keys and texts to come from a syntax tree.

### Alternative 2: `Microsoft.CodeAnalysis.PublicApiAnalyzers`

The analyzer tracks the public API exactly, through `PublicAPI.Shipped.txt` files. The requirements' Out of Scope list excludes adopting it, and it would change every project under `src/`, which NFR-11 forbids.

### Alternative 3: Roslyn with a compilation and a semantic model

A semantic model would resolve type names, so `List<int>` and `System.Collections.Generic.List<int>` would compare equal. It needs references for every target framework and project evaluation to find them. C-8 forbids both, and the build would be slow and network-bound.

### Alternative 4: Reference the SDK's own Roslyn assemblies

The .NET SDK ships `Microsoft.CodeAnalysis.CSharp.dll`, so no restore would be needed. Its version follows whichever SDK is installed, not the version that `Directory.Packages.props` pins, which C-8 requires. Its path differs per machine and per SDK. A file-based app also has no directive that references a loose assembly.

### Alternative 5: A `#:package` directive with an explicit version

`#:package Microsoft.CodeAnalysis.CSharp@5.9.0` states the version in the file. It duplicates the pin, so the analyzer and the script can drift apart. Under central package management, NuGet refuses it with NU1008.

### Alternative 6: `#:project` on the analyzer project

Referencing `src/Paramore.Brighter.Analyzer` would bring Roslyn transitively. It evaluates and builds a project, which C-8 forbids, and it couples a tooling script to a shipped package.

### Alternative 7: Parse with no symbols defined

One parse per file would be simplest. Every member under `#if NETSTANDARD2_0` or `#if NET8_0_OR_GREATER` would disappear from the surface, and a break in that code would never be a candidate.

### Alternative 8: Parse with each project's target-framework symbols

The symbols that a build defines would select exactly the real branches. They come from `<TargetFrameworks>` values such as `$(BrighterTargetFrameworks)`, which need MSBuild evaluation, and C-8 forbids it. A file can also be compiled into several projects.

### Alternative 9: Compare the union of branches

Each side's surface would be the union of every symbol set's surface, and a key with several texts would be compared as a set of texts. This gives one candidate per change and no `conditions` field. But a member that leaves the `netstandard2.0` branch and stays in the others is still in the union at the head, so its removal is never a candidate. The same holds for a narrowing, an abstract addition or a base-list entry in one branch. Brighter ships a `netstandard2.0` assembly, so the union would miss the breaks that `#if` makes likely.

### Alternative 10: A hand-written joiner over Roslyn's tokens

Joining the tree's tokens with ADR 0096's spacing rule would keep every existing fixture text. It would also keep a second printer to maintain beside Roslyn's own. `NormalizeWhitespace` already gives one canonical text, and re-pinning the fixtures is a one-time cost.

### Alternative 11: Every member text ends with `;`

A uniform `;` would also remove the field-initialiser noise. A default interface body and an accessor event have no `;`, so those changes would still read as signature changes. Removing the `;` from every text handles all three cases with one rule.

### Alternative 12: Show string and character literal contents

A string constant's value change would become visible. Every wording edit in a string default value would become a candidate as well, and the `noise` fixture's meaning would change. *Why string and character literal contents stay blanked* gives the trade-off.

## References

- Parent: [specs/0039-refactor-modules/requirements.md](../../specs/0039-refactor-modules/requirements.md)
  - C-8, the API diff script's mechanism and its documented limitations
  - NFR-8, offline once the package is cached
  - FR-25, MS-8's detection
  - FR-16, the classes that the candidates feed
  - NFR-6 and AC-59, the three allow-list entries
  - AC-47, the three MS-8 fixture cases
  - NFR-11, no product change
- Related ADRs (this ADR supersedes none of them):
  - [0096-modules-check](0096-modules-check.md): the API diff script's CLI, candidate file, kinds, comparison and pairing, and check. This ADR replaces its scanning sections and leaves it Accepted
  - [0093-modules-measurement-script](0093-modules-measurement-script.md): the measurement script, whose lexer stays, and which reads every `#if` branch together
  - [0037-provide-roslyn-analyzers-for-brighter](0037-provide-roslyn-analyzers-for-brighter.md) and [0054-roslyn-analyzer-extensions-for-pipeline-validation](0054-roslyn-analyzer-extensions-for-pipeline-validation.md): the analyzer that already restores `Microsoft.CodeAnalysis.CSharp` at the pinned version
  - [0094-refactor-modules-flow-commands-and-gate](0094-refactor-modules-flow-commands-and-gate.md): the working directory `.work/modules/` and the README's flow section
  - [0095-modules-evaluation-document](0095-modules-evaluation-document.md): the evaluation document, the sibling that this ADR does not touch
  - [0072-show-me-command-resolution-and-output](0072-show-me-command-resolution-and-output.md): why a script's contract never uses standard output
  - [0092-routing-fixtures-and-test-scripts](0092-routing-fixtures-and-test-scripts.md): file-based apps cannot share code
- Bugfix records: `bugfixes/0068-api-diff-const-field-values/bugfix.md`; `bugfixes/0067-api-diff-tuple-in-generic-keys/bugfix.md`, *Fix*; `bugfixes/0063-api-diff-removed-property-crash/`, `bugfixes/0065-api-diff-enum-members-unscanned/`, `bugfixes/0066-api-diff-operator-keys/`
- Code and configuration: `.agents/crave/scripts/refactor/modules_api_diff.cs`, `.agents/crave/scripts/refactor/modules_api_diff_tests.cs`, `.agents/crave/test-fixtures/modules-api-diff/`, `.agents/crave/scripts/refactor/modules_measure.cs`, `.claude/commands/refactor/README.md`, `.claude/settings.json`, `Directory.Packages.props`, `Directory.Build.props`, `src/Directory.Build.props`, `src/Paramore.Brighter.Locking.MySql/MySqlLockingProvider.cs`, `src/Paramore.Brighter.Analyzer/Paramore.Brighter.Analyzer.csproj`, `specs/0039-refactor-modules/tasks.md`
- External references: [Roslyn syntax API overview](https://learn.microsoft.com/dotnet/csharp/roslyn-sdk/work-with-syntax); [`SyntaxNode.NormalizeWhitespace`](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.syntaxnodeextensions.normalizewhitespace); [`CSharpParseOptions`](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.csharp.csharpparseoptions); [`DirectiveTriviaSyntax.IsActive`](https://learn.microsoft.com/dotnet/api/microsoft.codeanalysis.csharp.syntax.directivetriviasyntax.isactive); [C# preprocessor directives](https://learn.microsoft.com/dotnet/csharp/language-reference/preprocessor-directives); [file-based apps](https://learn.microsoft.com/dotnet/core/sdk/file-based-apps); [central package management](https://learn.microsoft.com/nuget/consume-packages/central-package-management); [Breaking change rules for .NET](https://learn.microsoft.com/dotnet/core/compatibility/library-change-rules)
