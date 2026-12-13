# Bugfix: API diff never compares enum members, so removing one gives no candidate

**Status**: Verified

## Symptom

- **Observed:** remove a member from a public, unmarked enum (for example `Red` from `public enum Colour { Red, Green }`). `modules_api_diff.cs` emits no `member-removed` candidate. The enum's surface has no members on either side, so nothing is compared.
- **Expected:** ADR 0096 lists `enum-member Red` as a member key (`docs/adr/0096-modules-check.md:472`). It also says "Every enum member is public" (`docs/adr/0096-modules-check.md:518`). So a removed enum member is a public-API member key that is present at the scope base and missing at the scope head. That is a `member-removed` candidate (`docs/adr/0096-modules-check.md:488`).
- **Probably also missed:**
  - **A changed value.** `Red = 1` → `Red = 2` should give `member-signature-changed` under `docs/adr/0096-modules-check.md:489`, which fires when "a key matches but the normalised text differs". The ADR does not say whether an enum member's text includes its `= value`:
    - Numeric literals keep their text (`:513`), so a literal value would show up as a text difference.
    - A field's header stops at the `=` of its initialiser (`:519`), and the code drops the initialiser from field text (`.claude/commands/refactor/modules_api_diff.cs:1315-1316`). If enum members follow the field rule, a value change would not be visible.
    - /bugfix:confirm must settle this.
  - **An added member.** Adding a member gives no candidate by design. Non-abstract additions are permitted (`docs/adr/0096-modules-check.md:494`), so this part is not a bug.
- **Reproduction (expected):**
  1. Make a fixture case with `base/src/Acme/Colour.cs` holding `public enum Colour { Red, Green }`.
  2. Make `head/src/Acme/Colour.cs` hold `public enum Colour { Green }`.
  3. Add a `baseline.json` that lists `Acme.Colour` as public and unmarked.
  4. Run the script. Expected: one `member-removed` with type `Acme.Colour` and member `enum-member Red`. Actual: no candidates.

## Suspected Location

- `.claude/commands/refactor/modules_api_diff.cs:1104-1140` (`FileScan.ReadType`). After the header, an enum body is skipped and never scanned (`:1132-1139`):
  ```csharp
  if (kind == "enum")
  {
      SkipBlock();
  }
  else
  {
      ScanScope(namespaceName, surface);
  }
  ```
  Classes, structs, interfaces and records go to `ScanScope` (`:1041-1058`). That calls `ReadDeclaration` (`:1060-1088`), and then `ReadMember` (`:1307-1330`) for each member.
- `.claude/commands/refactor/modules_api_diff.cs:1476-1484` (`SkipBlock`). It counts `{`/`}` depth until the body closes and records nothing.
- `.claude/commands/refactor/modules_api_diff.cs:1307-1330` (`ReadMember`). This is where members are collected for other kinds. It builds a key with `MemberKey.Of` (`:1312`) and a normalised text, which is the tokens from the declaration start to the terminator, plus `;` or the accessor list (`:1315-1320`). It then adds a `MemberSurface` to `type.Members` (`:1321-1325`).
- `.claude/commands/refactor/modules_api_diff.cs:760-771` (`MemberSurface`).
  - `IsPublicApi` (`:762-763`) accepts only `public`, `protected` without `private`, or an interface member with no access modifier. It has no enum rule.
  - `Signature` (`:765`) is the text without its leading modifiers.
- `.claude/commands/refactor/modules_api_diff.cs:773-833` (`TypeSurface`). `Members` (`:781`) stays empty for an enum. `IsInterface` (`:783`) is the only kind-based flag. There is no `IsEnum`.
- `.claude/commands/refactor/modules_api_diff.cs:936-985` (`SurfaceComparer.MemberCandidates`). `removed` and `added` (`:938-939`) are built only from `before.Members` and `after.Members`, filtered by `IsPublicApi`. `member-removed` / `member-signature-changed` come from `:941-952`. The matched-key signature check is at `:954-961`. With empty member lists, no loop runs.
- `.claude/commands/refactor/modules_api_diff.cs:873-880` (`Compare`). For a type present on both sides it yields `TypeCandidates` plus `MemberCandidates` (`:876`).
- `.claude/commands/refactor/modules_api_diff.cs:889-890` (`IsChanged`, used by `NotInBaseline` at `:882-887`). It compares member texts only. A public enum missing from the baseline whose only change is in its members is therefore also not listed in `not_in_baseline`. This is a side effect of the same cause. (T18.11 plans to drop `IsChanged` from `NotInBaseline`.)
- `.claude/commands/refactor/modules_api_diff.cs:987-994` (`PairedWith`, `KindAndName`). `KindAndName` already handles keys with no bracket (`:994`, bugfix 0063), so a bare `enum-member Red` key would pair without crashing.
- `.claude/commands/refactor/modules_api_diff.cs:1707-1729` (`MemberKey.Of`). It produces `event`, `indexer`, `method`, `ctor`, `property` or `field` keys. It has no `enum-member` kind.

## Root-Cause Hypothesis

**Hypothesis (falsifiable):**

- `FileScan.ReadType` skips every enum body with `SkipBlock()` (`.claude/commands/refactor/modules_api_diff.cs:1132-1134`).
- So an enum's `TypeSurface.Members` is always empty on both sides.
- So `SurfaceComparer.MemberCandidates` (`:936-985`) has nothing to compare, and it never yields `member-removed` or `member-signature-changed` for an enum.
- If an enum fixture with a removed member gives zero candidates, the hypothesis holds.
- If it gives a `member-removed`, the hypothesis is refuted.

**What enum members fail to get, compared with class or interface members:**

- **A key in the ADR's form.** There is no `enum-member {Name}` key. `MemberKey.Of` (`:1709-1729`) has no such kind.
- **A normalised text.** This is the member's tokens after its attributes, with or without `= value`. The ADR is open on the value (see Symptom).
- **A location.** This is the line of the first token after the attributes.
- **Public-API status.** `MemberSurface.IsPublicApi` (`:762-763`) needs `public`/`protected` or an interface context. Enum members carry no modifiers.
  - So even if enum members were collected, they would be filtered out of `removed`/`added` (`:938-939`) and out of the signature loop (`:954`).
  - This is a second gate behind the `SkipBlock` gate.
  - It means `docs/adr/0096-modules-check.md:518` ("Every enum member is public") is not implemented anywhere.

**Secondary observations (for /bugfix:confirm to check, not fixes):**

- **Commas are not terminators.** Enum members are separated by `,`. `FindTerminator` (`:1424-1451`) stops only at `{`, `;` or `=` at depth 0. If the enum body were simply sent through `ScanScope` / `ReadMember`, `Red, Green` would read as one declaration ending at the closing `}`, with a wrong key such as `field Green`. Removing `SkipBlock` alone would therefore not meet the ADR.
- **Values.** An explicit value (`Red = 1 << 2`) would hit `FindTerminator`'s `=` stop and then `SkipBody` → `SkipPast(";")` (`:1470-1473`, `:1486-1499`). In an enum there is no `;`, so this would run past the enum's closing brace.
- **Suggested fix:** replace `SkipBlock` with enum-member scanning. **UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

**Edge cases the hypothesis and any later test should consider:**

- **Attributes on members** (`[Obsolete] Red`, `[EnumMember(Value = "r")] Red`). Attribute lists come before the member. `SkipAttributeLists` is called in `ReadDeclaration` (`:1062`). The ADR says text is taken after attribute lists (`:472`). `[Obsolete(..., true)]` on an enum member would be in scope for `member-obsolete-error` (`:492`).
- **Explicit values with expressions** (`Red = 1 << 2`, `All = Red | Green`, `None = 0x0`). Whether the value is part of the text is open. Normalisation spacing rules (`:472`) would apply to the operators.
- **Trailing comma** (`Red, Green,`). An empty final entry must not become a member.
- **Comments.** These never reach the token stream (`:513`), so they are not a concern.
- **`#if` inside an enum body.** `DirectiveBranches.Streams` (`:1017`) already reads every branch as a separate stream. A member in one branch only would show as removed and added (`docs/adr/0096-modules-check.md:527`).
- **`[Flags]` on the enum.** This is a type-level attribute. It is skipped by `SkipAttributeLists` before `ReadType`, and adding or removing it gives no candidate. That is consistent with the ADR (no attribute-based kind except obsolete-error).
- **Nested enums** (`Outer+Colour`). These go through the same `ReadType` path, so they are affected the same way.

**Other enum handling (not implicated):**

- **Underlying type.** `enum Colour : byte` is read by `ReadHeader` → `ReadBaseList` (`:1246-1305`), so `byte` becomes a `BaseList` entry. Changing `: byte` → `: int` gives `type-base-removed` for `byte` (`:922-925`). This matches `modules_measure.cs`, which also records enum underlying types as base-list entries (`.claude/commands/refactor/modules_measure.cs:1587-1591`, `BaseListOf`). This works and is not the bug.
- **The lexer is not involved.** The bug is in the surface scanner (`FileScan`), not in the `CSharpLexer` copy, so the S11 rule (the two scripts keep byte-identical copies of the lexer) is not touched.

**Test coverage:**

- No fixture under `.claude/test-fixtures/modules-api-diff/` contains an enum.
- `.claude/commands/refactor/modules_api_diff_tests.cs` has no enum-specific row. Its only `enum` matches are `IEnumerable` return types.
- The ADR's fixture table (`docs/adr/0096-modules-check.md:661-678`) lists no enum case.
- So no existing row asserts anything about enum members. The gap is untested rather than asserted wrongly.

## Confirmed Root Cause

**Verdict: CONFIRMED.** No path gives an enum `TypeSurface` any members, and no candidate producer looks at enum members. Removing an enum member gives zero candidates.

- `FileScan.ReadType` sends every enum body to `SkipBlock()` (`.claude/commands/refactor/modules_api_diff.cs:1132-1134`). `SkipBlock` (`:1476-1484`) counts braces and records nothing.
- The only writer of `TypeSurface.Members` is `ReadMember` (`:1324`). It is called only from `ReadDeclaration` (`:1086`), when `ScanScope(namespaceName, surface)` (`:1138`) handed it a type. That call is in the non-enum branch only.
- So an enum's `Members` (`:781`) is empty on both sides, and `MemberCandidates` (`:936-985`) iterates nothing.
- **Second gate:** `MemberSurface.IsPublicApi` (`:762-763`) has no enum rule. Enum members carry no modifiers, so they would be dropped at `:938`, `:939`, `:954`, `:963` and `:972` even if collected. ADR 0096:518 ("Every enum member is public") is implemented nowhere.
- **Third gap:** `MemberKey.Of` (`:1709-1729`) has no `enum-member` kind.

## Evidence

- [x] Code-trace
  1. **Every path into a type body goes through `ReadType`.** `SurfaceScanner.ScanSide` (`:1012-1024`) runs a fresh `FileScan(...).ScanScope("", null)` for each `#if` stream (`:1017`). `ScanScope` → `ReadDeclaration` (`:1055`) → `ReadType` when the keyword is in `TypeKeywords`, which holds `"enum"` (`:1034-1037`, `:1076-1078`). This covers top-level enums, nested enums (`Outer+Colour`) and every `#if` stream. Enums cannot be `partial`, so no merge brings in members. `Declare`/`Surface` (`:1180-1207`) never touch `Members`.
  2. **Nothing else populates members.** `Members` is written only at `:1324`. The `TypeSurface` constructor (`:773`) starts it empty.
  3. **No type-level candidate catches a member removal.** `TypeCandidates` (`:895-934`) compares modules, tracked text (`enum Colour`), header parts (empty for an enum), narrowing, obsolete and base list. None reads member text.
  4. **`MemberCandidates` emits nothing.** `removed`/`added` are empty (`:938-939`); the loops at `:954`, `:963`, `:972`, `:981` iterate nothing; `PairedWith` is never called.
  5. **`not_in_baseline` is also blind.** `IsChanged` (`:889-890`) compares only member texts, so a non-baseline public enum whose only change is a member is not listed. Same cause.
- [ ] Red repro — not run (Confirm is read-only). Described for /bugfix:test:
  - The harness: `CaseCandidatesFailures(caseName)` (`modules_api_diff_tests.cs:266-312`) commits `base/`, lays `head/` over the working tree, runs with `--base HEAD`, and compares the candidate lines exactly against the README's `json` block (`:314-319`). No `identities` block means an empty `not_in_baseline` expectation.
  - New case `.claude/test-fixtures/modules-api-diff/enum-member-removed/`:
    - `base/src/Acme/Colour.cs`: `namespace Acme { public enum Colour { Red, Green } }`, one token per line so `Red` is on line 5.
    - `head/src/Acme/Colour.cs`: the same with only `Green`.
    - `baseline.json`: shaped like `property-field-event-removed/baseline.json`, one type `Acme.Colour`, `kind` `enum`, public, unmarked, declared at `src/Acme/Colour.cs:3`.
    - `README.md` json block: `{"kind":"member-removed","type":"Acme.Colour","member":"enum-member Red","before":"Red","after":null,"base":{"path":"src/Acme/Colour.cs","line":5},"head":null}`.
  - Row `Row("enum-member-removed", () => CaseCandidatesFailures("enum-member-removed"));` beside `property-field-event-removed` (`:96`).
  - Fails today: the run exits 0 and the candidate list is empty. The members have no explicit values, so `"before":"Red"` holds whichever text option is chosen.

## Suggested-Fix Assessment

**PARTIAL.** Replacing `SkipBlock()` at `:1132-1134` with enum-member scanning is the right place, but not enough on its own:

- **Commas are not terminators.** `FindTerminator` (`:1424-1451`) stops only at `{`, `;` or `=` at depth 0. Through `ReadMember`, `Red, Green }` would run past the enum's `}`.
- **`= value` can eat the rest of the file.** It reaches `SkipBody` → `SkipPast(";")` (`:1470-1473`). `SkipPast` (`:1486-1499`) counts the enum's `}` as depth −1, so depth never returns to 0 at the next `;`. Every later type in the file would be dropped.

A complete fix covers:

- A dedicated enum-body reader that splits on `,` at depth 0 and stops at the closing `}`, leaving `index` just past it.
- No member for an empty final entry after a trailing comma.
- Key `enum-member {Name}` (ADR :472).
- Text: tokens after the attribute lists, normalised with `Join` (`:1584`), without the comma. Whether it includes `= value` is the owner decision below.
- Location: line of the first token after the attributes.
- Attributes: `SkipAttributeLists()` (`:1511-1529`) per member, its result kept as `IsObsoleteError`. Under ADR :492 + :518, `[Obsolete("x", true)]` on an enum member gives `member-obsolete-error`.
- Public-API status for enum members through an enum context (an `IsEnum` on `TypeSurface` or a flag on `MemberSurface`). **Trap:** do not treat enums as interfaces. `IsAbstractIn` (`:767-768`) and `member-added-abstract` (`:981`) would then report every added enum member as abstract.
- Empty modifiers, so `Signature` (`:765`) equals `Text` and `member-modifiers-changed` never fires.
- The key+text+location dedupe (`:1322`) kept, since each `#if` stream re-reads the file.
- `#if` inside the body and nested enums need nothing extra: each stream is scanned separately, and nested enums take the same `ReadType` path.

## Scope Notes

- **`IsChanged` / `NotInBaseline`** (`:882-890`). Once members are collected, a non-baseline enum whose members change is listed with no further work. Open task T18.11 (drop `IsChanged`) does not conflict in either order. T18.11 cites stale names and lines (`ApiSurfaceComparer.NotInBaseline (…:877-885)`; the code is `SurfaceComparer.NotInBaseline` at `:882-887`), worth correcting when it runs.
- **`PairedWith` / `KindAndName`** (`:987-994`). `KindAndName("enum-member Red")` is the whole key (bugfix 0063 guard), so there is no crash. Enum members never pair. A rename `Red`→`Crimson` gives one `member-removed`; the addition gives nothing (ADR :494). This matches ADR :489.
- **Implicit-value shifts are invisible under any text option.** In `Red, Green, Blue` → `Red, Blue`, `Blue` goes 2→1, which is binary-breaking. Only the removal is reported; a reorder alone gives nothing. Proposed: a known limitation in ADR 0096 (:523-530) and the README, not part of this fix.
- **`modules_measure.cs`: no parallel gap.** It records types, not members; enum underlying types are already base-list entries (`modules_measure.cs:1587`). The fix is in `FileScan`, not the shared `CSharpLexer`, so S11 is untouched.
- **ADR fixture table** (`docs/adr/0096-modules-check.md:661-678`) has no enum case; add `enum-member-removed` alongside the fixture.
- **Related, separate:** ADR :525 names only a string constant's value as unseen, which implies a numeric constant's value is seen. But field text stops at the initialiser `=` (`:1315-1316`), so `const int Max = 5` → `6` is invisible. A candidate for its own triage, not this fix.
- **Operator keys** are a separate defect (bugfix 0066).

### Owner decision: does an enum member's text include `= value`?

ADR 0096 does not settle it. :472 says the text is the declaration's tokens after its attribute lists. :513 says numeric literals keep their text. :519 cuts a member *header* at a field initialiser's `=`. No enum-member text example is given. The code replaces only string and character literals with `"…"` (`IsLiteral`, `:1606`); numeric literals are kept, and `Red = 1 << 2` normalises to `Red=1<<2`.

1. **Include `= value`** (text `Red=1`). `1`→`2` gives `member-signature-changed`, a real binary break. Matches :472, :513 and :525's implication. Cosmetic rewrites (`1`→`0x1`) also fire; check reviews candidates anyway.
2. **Stop at `=`** (text `Red`). Matches the field code. Only removal is detected.
3. **Compute effective values.** Catches shifts and reorders, but needs expression evaluation. Out of scope for a lexical scanner.

Sub-agent recommendation: option 1, with a one-line ADR 0096 clarification and the implicit-shift limitation added.

**RULED (owner, 2026-12-04): option 1.** An enum member's text runs to its separating comma or the closing brace, including any `= value` (e.g. `Red=1`). ADR 0096 gets a one-line clarification at :472/:519, and "implicit value shifts after a removal or reorder are not seen" joins the known limitations (:523-530). The `const` field-value gap stays out of this fix; it is a follow-up for a later triage (owner, 2026-12-04).

## Regression Test

- Row `enum-members` in `.claude/commands/refactor/modules_api_diff_tests.cs:97`, run through `CaseCandidatesFailures`.
- Fixture case `.claude/test-fixtures/modules-api-diff/enum-members/` (`README.md`, `baseline.json`, `base/src/Acme/Colour.cs`, `head/src/Acme/Colour.cs`).
- Covers in one exact-match case:
  - removal (`Red=1` → `member-removed`);
  - value change (`Green=2` → `Green=3`, `member-signature-changed`, per the owner's ruling);
  - `[Obsolete("x", true)]` added (`member-obsolete-error`);
  - an added member (`Magenta`) giving nothing, so no `member-added-abstract`;
  - a trailing comma giving no phantom member;
  - a class after an enum with values still scanned (`Palette`'s `property Size` removed).
- RED (2026-12-04): `1 row(s) failed, 62 passed`. Only `Palette`'s `member-removed` appeared; the three enum-member candidates were missing. The last three guards pass today only because enums are skipped; they bite once enum bodies are read.
- Approved by the owner (2026-12-04).

## Fix

- **Structural first** (`d3e5dae7c`, `refactor:`): `ReadMember`'s add-if-not-already-known step became `FileScan.AddMember`, so the enum reader shares it.
- **Fix** (`.claude/commands/refactor/modules_api_diff.cs`):
  - `FileScan.ReadType` reads an enum body with `ReadEnumMembers` instead of `SkipBlock()`.
  - `ReadEnumMembers` / `ReadEnumMember` / `FindEnumMemberEnd`: each entry is split at a depth-0 `,` or the closing `}`. Attribute lists are skipped and their obsolete-error result kept. The key is `enum-member {Name}`. The text is the entry's tokens through any `= value`, normalised with `Join`. There are no modifiers, the location is the first token after the attributes, and `HasBody` is false. An empty entry adds nothing. The closing `}` is consumed.
  - `TypeSurface.IsEnum` is added. `MemberSurface.IsPublicApi` takes the owning `TypeSurface` (owner's choice), counts every enum member as public API, and still reads interface-ness from the owner. The five call sites in `SurfaceComparer.MemberCandidates` pass `before` / `after`.
  - Enums are never treated as interfaces, so `IsAbstractIn` and `member-added-abstract` are unchanged.
- **Result:** `enum-members` is green; `63 row(s) passed`.
- **Named mutations** (each reverted, the file restored byte-identical):
  - M1: `ReadEnumMembers` leaves the closing `}` unconsumed. `Palette`'s `member-removed` disappears and `Palette` shows in `not_in_baseline`.
  - M2: `member-added-abstract` treats an enum like an interface. This gives a spurious `member-added-abstract` for `enum-member Magenta`.
  - The trailing-comma guard has no cheap mutation in this design. Taking away the closing-brace stop makes the reader loop forever, so that run was killed. A reader that split on commas without that stop would show the phantom as an extra base-only `member-removed`.
- **ADR 0096** (separate `docs:` commit) gets an "Enum members" rule beside "Member headers", the implicit-value-shift known limitation, and an `enum-members` row in the fixture table. The refactor README's known-limitations list gets the same limitation.
- **Verify (2026-12-04):** S1 green. resolve_route 135, spec_text 129 (re-run after the README edit), show_me_facts 27, comment_census PASS, comment_only_check PASS, modules_measure 62, modules_api_diff 63. comment_census `refs` 0, and the fix adds no comments.
