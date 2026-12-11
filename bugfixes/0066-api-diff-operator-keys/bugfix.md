# Bugfix: API diff keys operators as methods, and `operator >` crashes the scan

**Status**: Verified

## Symptom

- **Observed:** `.claude/commands/refactor/modules_api_diff.cs` gives every operator the kind `method`. Its "name" is the single punctuation token just before the `(`.
  - The owner's note says `operator ==(Foo a, Foo b)` keys as `method ==(Foo,Foo)`.
  - Reading the code shows it is worse: the key is `method =(Foo,Foo)`. The lexer emits `==` as two `=` tokens, and only the last one is taken as the name.
- **Expected:** ADR 0096 gives `operator ==(Foo,Foo)` as an example member key (`docs/adr/0096-modules-check.md:472`). So the kind is `operator` and the name is the full operator symbol.
- **Keys the code produces now.** Traced by hand through `FindTerminator` → `MemberKey.Of` → `Callable`; /bugfix:confirm should check them by running the code.

| Declaration | Header tokens seen by `MemberKey.Of` | Key produced |
| --- | --- | --- |
| `public static Foo operator ==(Foo a, Foo b)` | `bool operator = = ( Foo a , Foo b )` | `method =(Foo,Foo)` |
| `operator !=(Foo a, Foo b)` | `… ! = ( …` | `method =(Foo,Foo)` (same key as `==`) |
| `operator <=` / `operator >=` | `… < = (` / `… > = (` | `method =(Foo,Foo)` (same key again) |
| `operator -(Foo a)` (unary) | `Foo operator - ( Foo a )` | `method -(Foo)` |
| `operator --(Foo a)` | `… - - (` | `method -(Foo)` (same as unary `-`) |
| `operator ++(Foo a)` vs unary `operator +(Foo a)` | | both `method +(Foo)` |
| `operator true(Foo a)` / `operator false(Foo a)` | | `method true(Foo)` / `method false(Foo)` |
| `public static implicit operator Foo(Bar b)` | `implicit operator Foo ( Bar b )` (`implicit` is not a modifier) | `method Foo(Bar)` |
| `public static explicit operator Bar(Foo f)` | | `method Bar(Foo)` |
| `operator checked +(Foo a, Foo b)` | `Foo operator checked + ( …` | `method +(Foo,Foo)` (same as unchecked `+`) |
| `explicit operator checked Foo(Bar b)` | | `method Foo(Bar)` (same as unchecked `explicit operator Foo(Bar)`) |
| C# 14 `public void operator +=(Foo other)` | `void operator + = ( Foo other )` | `method =(Foo)` (every compound assignment operator shares it) |
| `operator <(Foo a, Foo b)` / `operator <<(Foo a, int b)` | | `method <(Foo,Foo)` / `method <(Foo,int)` |
| `operator >(Foo a, Foo b)`, `operator >>`, `operator >>>` | `bool operator > ( …` | **crash**: `ArgumentOutOfRangeException` (see the hypothesis) |
| `… operator +(Foo a, Foo b) => new Foo();` | terminator is the `=` of `=>` | same key as the block-bodied form; body skipped correctly |

- **Downstream effects** (inferred from reading the code, not yet run):
  - **False `member-signature-changed` when nothing changed.** Take a scanned, baseline-passing type that declares both `==` and `!=`. `!=` is compared against `after.Member("method =(Foo,Foo)")`, which returns the first match (`==`). The signatures differ, so a candidate is emitted. The same happens for `<=`/`>=`, `checked +`/`+`, `++`/unary `+`, `--`/unary `-`, and checked/unchecked conversions.
  - **A removal reported as a signature change.** Example: a conversion operator `implicit operator Foo(Bar)` and a method `Foo(Bar)` on type `Bar`, where the head removes the method. The key still matches (the conversion), so there is no `member-removed`, only a `member-signature-changed`. Removing a `checked` operator while the unchecked one stays behaves the same way.
  - **Wrong `member` text in the output.** Candidates name the member `method =(Foo,Foo)`, which a reader cannot map back to the declaration.
  - **The whole run aborts** on any scanned type that declares `operator >`, `>>` or `>>>` without a generic return type. The script exits 70 with `modules-api-diff: fault: ArgumentOutOfRangeException: …`.
- **Reproduction (expected):**
  1. Make a fixture case whose base and head both hold `public class Money { public static bool operator ==(Money a, Money b) => true; public static bool operator !=(Money a, Money b) => false; }`, plus a trivial change elsewhere in the file so it is in scope.
  2. Add a baseline listing `Acme.Money` as public and unmarked.
  3. Run the script. Expected: no candidates. Predicted actual: one `member-signature-changed` with member `method =(Money,Money)`.
  4. Add `public static bool operator >(Money a, Money b) => true;` to both sides. Predicted actual: exit 70, fault `ArgumentOutOfRangeException`.

## Suspected Location

- **Lexer: one-character punctuation tokens.** `.claude/commands/refactor/modules_api_diff.cs:507-511`.
  - Any character that is not a literal, letter, digit or `_` becomes its own token, so `==`, `!=`, `>=`, `>>`, `>>>`, `++`, `+=` and `=>` are all two or three tokens.
  - The copy in `.claude/commands/refactor/modules_measure.cs` is byte-identical (S11).
  - The lexer only explains the token shape. It is not the defect.
- **The modifier set has no `implicit`, `explicit`, `operator` or `checked`.** `modules_api_diff.cs:1030-1034`, read by `ReadModifiers` (`:1612-1622`). So the header starts at the return type, or at `implicit`/`explicit` for conversions.
- **`ReadDeclaration` → `ReadMember`.**
  - `ReadDeclaration` is at `modules_api_diff.cs:1062-1090` and calls `ReadMember` at `:1088`.
  - `ReadMember` is at `:1309-1328`. It cuts the header at `:1313`, calls `MemberKey.Of` at `:1314`, and builds the text at `:1317-1318`.
- **`FindTerminator`** (`modules_api_diff.cs:1467-1494`).
  - The `operator` special case (`:1474-1482`) jumps from `operator` to the next `(`. It never counts depth on those tokens, so the `=` inside `==` and the `>` in `operator >` cannot stop it early.
  - Depth counts only `(`/`[` and `)`/`]` (`:1484`).
  - After the parameter list, it stops at the first depth-0 `{`, `;` or `=` (`:1485`). For `=>` that is the `=`. `IsArrow` and `SkipBody` then handle it like a method.
  - It is not the faulty step for operators.
- **`MemberKey.Of`** (`modules_api_diff.cs:1752-1772`). Any header with a `(` goes to `Callable` (`:1770-1771`). There is no operator branch.
- **`MemberKey.Callable`** (`modules_api_diff.cs:1780-1806`). This is the faulty step.
  - `:1785-1796`: if the token before `(` is `>`, it is taken as the end of a generic argument list, and the code walks back to a `<` with no lower bound.
  - `:1798-1800`: the name is the single token at `open - 1`, or the one before the `<`.
  - `:1803-1805`: the kind is always `method`, or `ctor`.
- **`ParameterTypes` / `ParameterType`** (`modules_api_diff.cs:1808-1847`). These work for operators: parameter types come out right (`Foo,Foo`).
- **Comparer.**
  - `TypeSurface.Member` (`:834`) returns the first member with a given key.
  - Operators are always `public static`, so they are always public API (`IsPublicApi`, `:762-763`).
  - `SurfaceComparer.MemberCandidates` (`:938-987`): the removed and added sets are at `:940-941`, the signature loop at `:956-963`, the modifiers loop at `:965-972`.
  - `PairedWith` (`:989-994`) and `KindAndName` (`:996`) pair on the key up to the first `(`. That groups `method =` for all of `==`, `!=`, `<=`, `>=` and `+=`, and lets a conversion `method Foo` pair with a real method `Foo` that has different parameters.
- **Not affected.**
  - `AddMember` (`:1367-1373`) dedupes on key, text and location together, so colliding members are both kept.
  - `IsChanged` for `not_in_baseline` (`:891-892`) compares sorted member texts only, never keys.
- **Crash surfacing.** The catch-all at `modules_api_diff.cs:38-42` (bugfix 0064) turns the `Callable` exception into exit 70.
- **ADR 0096.**
  - `docs/adr/0096-modules-check.md:472` is the ADR's only operator key: `operator ==(Foo,Foo)`. It sets the kind (`operator`) and shows the name as the full symbol, with no space before `(`.
  - `:519` (a member header ends at the first `{`, `=>` or `;`, or a field initialiser's `=`, at depth 0) does not mention operators. The code's `operator` skip is consistent with it.
  - **The ADR is silent on:**
    - how a conversion operator is keyed (e.g. `operator implicit Foo(Bar)`, `operator Foo(Bar)` or `operator op_Implicit(Bar)`);
    - whether the `implicit` and `explicit` forms of one conversion get distinct keys;
    - `checked` operators;
    - C# 14 compound assignment and instance `++`/`--`;
    - unary operators and `true`/`false`.
- **Tests and fixtures.** No row in `.claude/commands/refactor/modules_api_diff_tests.cs` and no case under `.claude/test-fixtures/modules-api-diff/` holds an operator. Nothing asserts operator keys today.
- **Measurement script.** `.claude/commands/refactor/modules_measure.cs` has no `operator` handling. It records types, not members, so it is not involved beyond sharing the lexer.

## Root-Cause Hypothesis

- **H1: the key builder has no operator branch.** `MemberKey.Of` (`modules_api_diff.cs:1770-1771`) sends every operator to `Callable`. `Callable` (`:1798-1805`) always emits kind `method` and takes one token as the name. Because the lexer splits multi-character punctuation (`:507-511`), the "name" is only the last character of the operator symbol, or the target type for a conversion operator. Falsifiable claims:
  - (a) `operator ==(Foo a, Foo b)` and `operator !=(Foo a, Foo b)` both key as `method =(Foo,Foo)`, not `operator ==(Foo,Foo)` as `docs/adr/0096-modules-check.md:472` requires.
  - (b) An unchanged type declaring both gets a false `member-signature-changed`, because `TypeSurface.Member` (`:834`) returns the first match.
  - (c) `implicit operator Foo(Bar)` keys as `method Foo(Bar)`. It collides with a method `Foo(Bar)` on the same type, and hides that method's removal behind a `member-signature-changed`.
  - (d) The implicit and explicit forms of one conversion get the same key, so a switch from implicit to explicit shows as `member-signature-changed` rather than a removal plus an addition. C# does not let both forms coexist on one type, so this is a reporting-shape question for the ADR, not a collision. Checked and unchecked forms can coexist, and they do collide.
- **H2: `>`-ending operators crash the scan.** `Callable` (`:1785-1793`) assumes a `>` before `(` closes a generic argument list, and walks `nameEnd` down looking for `<` with no lower bound.
  - For `operator >`, `>>` or `>>>` with a non-generic return type, the walk runs past index 0 and `List<Token>` throws `ArgumentOutOfRangeException`. The catch-all (`:38-42`) then makes the run exit 70.
  - Falsifiable: a fixture with `public static bool operator >(Foo a, Foo b)` exits 70.
  - With a generic return type (e.g. `IEnumerable<int> operator >`), the walk instead finds the return type's `<` and yields a wrong name and arity.
- **Not the cause:**
  - `FindTerminator` (`:1467-1494`). It skips from `operator` to `(`, so it doesn't stop early at `==`, `<`, `>` or `>>`, and it handles `=>` correctly.
  - The lexer, which works as designed.
- The owner's note that the key is `method ==(Foo,Foo)` is **UNVERIFIED — to be proven or refuted in /bugfix:confirm**. The code reading predicts `method =(Foo,Foo)`.
- No fix was suggested beyond the ADR's key form. An operator branch in `MemberKey` is **UNVERIFIED — to be proven or refuted in /bugfix:confirm**.

## Confirmed Root Cause

**Verdict:** H1 CONFIRMED. H2 CONFIRMED. A third, live crash was found (tuple-first headers).

- `MemberKey.Of` (`modules_api_diff.cs:1752-1772`) has no operator branch. Any header with a `(` goes to `Callable` (`:1770-1771`).
- `Callable` (`:1780-1806`) always emits kind `method` (or `ctor`) and takes one token as the name (`header[nameEnd-1]`, `:1798-1800`).
  - The lexer makes every punctuation character its own token (`:507-511`).
  - So an operator's "name" is the last character of its symbol (`==` → `=`).
  - For a conversion, the name is the token before `(`, which is the target type's last token (`string?` → `?`).
- `Callable` also reads any `>` before `(` as the end of a generic argument list, and walks down looking for `<` with no lower bound (`:1785-1793`). `header` is a `List<Token>`, so `header[-1]` throws `ArgumentOutOfRangeException`.
- The catch-all (`:38-42`, bugfix 0064) turns that into exit 70, and no output file is written.
- The same index fault fires when a header *starts* with a tuple type (`public (int, int) M()`). `open` is 0, so `header[open-1]` is `header[-1]` (`:1785`).
- `MemberKey.Of` runs on every member before any public filter, so a private tuple-returning member is enough to abort the run.
- The owner's note that `==` keys as `method ==(Foo,Foo)` is refuted: the key is `method =(Foo,Foo)`.

## Evidence

- [x] **Red repro, run by the main agent** (2026-12-04, scratch repository in the session scratchpad, script at HEAD `80de1ca39`):
  - **Setup:** base and head both declare `==`, `!=`, `checked +`, `+`, `implicit operator Money(int)` and `operator true` unchanged. The only real change is removing `Old()`.
  - **Result:** exit 0, three candidates. Besides the true `member-removed` for `method Old()`, there are two false `member-signature-changed`:
    - `method =(Money,Money)`: before `public static bool operator!=(Money a, Money b)`, after `public static bool operator==(Money a, Money b)`;
    - `method +(Money,Money)`: before `operator+(…)`, after `operator checked+(…)`.
  - **Adding `public static bool operator >(Money a, Money b) => true;`:** exit 70, `modules-api-diff: fault: ArgumentOutOfRangeException: Index was out of range. Must be non-negative and less than the size of the collection. (Parameter 'index')`.
  - **A head holding only `private (int a, int b) Pair(int x) => (x, x);`:** exit 70, same fault.
- [x] **Code-trace (Confirm sub-agent).**
  - **Path:** `ReadDeclaration` (`:1062-1090`) → `ReadModifiers` (`:1612-1622`), with no `implicit`, `explicit`, `operator` or `checked` in the set (`:1030-1034`) → `ReadMember` (`:1309`) → `FindTerminator` (`:1467-1494`). `FindTerminator` skips from `operator` to `(` and handles `=>` correctly, so it is not at fault. Then `MemberKey.Of` → `Callable`; `ParameterTypes` (`:1808`) gives correct parameter types.
  - **Keys:** every key in triage's table holds.
    - `!=`, `<=`, `>=` and every C# 14 compound assignment operator key as `method =(…)`.
    - Unary `-`/`--` share a key, and so do `+`/`++`.
    - Checked and unchecked share a key.
    - `implicit`/`explicit operator Foo(Bar)` keys as `method Foo(Bar)`.
    - Instance `void operator ++()` keys as `method +()`.
  - **H2:**
    - `bool operator > (` walks `>`, `operator`, `bool`, then −1, and throws (`:1789`). The same happens for `>>` and `>>>`.
    - With a generic return type there is no crash, but the name is wrong: `IEnumerable<int> operator >` keys as `method IEnumerable`1(…)`.
    - `<`/`<<` are unaffected.
    - Generic methods (`M<T>(T)` → `method M`1(T)`) still work.
  - **Downstream, for colliding keys:**
    - **Signature loop** (`:956-963`): compares each base member with the head's *first* member with that key (`TypeSurface.Member`, `:834`). That gives a false `member-signature-changed`. N colliding members give N−1 identical-key candidates, and `Compare` (`:873-881`) does not dedupe them.
    - **Modifiers loop** (`:965-972`): a false `member-modifiers-changed` when the colliding members' modifiers differ, as for a method and a conversion.
    - **Obsolete loop** (`:974-981`): an error-level `[Obsolete]` added to the second member of a colliding pair is missed. One added to the first is also reported against the second.
    - **A removal is hidden:** removing a method `Cents(Money)` that collides with `implicit operator Cents(Money)` gives a signature change and a modifiers change, not `member-removed`. Removing `!=`, `--` or a `checked` operator while its partner stays behaves the same.
    - **Abstract additions are missed:** a C# 11 `static abstract bool operator !=(T,T);` added to an interface that already has `==` is not in `added` (`:941`), so its `member-added-abstract` (`:983`) is missed.
    - **Pairing** (`KindAndName`, `:996`): every `=`-keyed operator shares `method =`, so a removed `==` plus an added `+=` pairs as a signature change. A removed conversion `method Foo(Bar)` pairs with an added method `Foo(int)`.

## Suggested-Fix Assessment

**PARTIAL.** "An operator branch in `MemberKey`" is the right place. A complete fix must cover:

- **Detection:** branch in `Of` on an `operator` token, before the first-`(` search (`:1770`).
- **Kind:** `operator`.
- **Symbol:** every token between `operator` (after an optional `checked`) and the parameter list's `(`, joined with no spaces: `==`, `>>>`, `>>>=`, `++`, `true`.
- **Conversions:**
  - `implicit`/`explicit` sits just before `operator`.
  - The target type comes after `operator` (and `checked`), joined compactly like `ParameterType` does, keeping `?` and `<…>`. Brighter's `implicit operator string?(HostName rhs)` (`src/Paramore.Brighter.ServiceActivator/HostName.cs:71`) keys `method ?(HostName)` today.
  - The key form is an owner decision.
- **Qualified:** means "`.` immediately before `operator`", i.e. an explicit interface operator implementation (ADR :518). Today `implicit operator System.String(X)` is wrongly marked qualified and dropped from the public API.
- **`checked`:** distinct keys, for arithmetic and explicit conversions.
- **Parameter list `(`:** the `(` after the symbol or target, not the first `(` in the header, so that a tuple conversion target works.
- **Walk bound:** the `:1789` walk must stop at index 0 even after the branch exists, since non-operator headers still reach it.
- **Pairing:** no comparer change is needed. Once keys are unique, `MemberCandidates` is right, and kind `operator` never pairs with `method`.
- **Text:** no change. `Join`/`ReadableGap` give `public static bool operator==(Money a, Money b)`, which follows ADR :472's spacing rule.

## Scope Notes

- **Tuple-first headers crash (live today).** A header that starts with a tuple type has `open` at 0, so `header[-1]` throws (`:1785`). This was reproduced with a private member. In `src/` it occurs at:
  - `src/Paramore.Brighter/MessageMapperRegistry.cs:236,265`
  - `IAmAMessageMapperRegistry.cs:65`
  - `IAmAMessageMapperRegistryAsync.cs:66`
  - `RMQ.Sync/PullConsumer.cs:95`
  - private members in the SQS, Redis, RocketMQ and Postgres consumers, `ConsumerValidationRules.cs:302` and `NBaggageConverter.cs:81`

  Any check whose scope touches these files exits 70. Folding it in or splitting it out is the owner's decision.
- **A tuple inside a generic gives a wrong key.** `public Task<(bool, string?)> ValidateAsync(…)` keys `method <(bool,string?)` (`src/Paramore.Brighter.MessagingGateway.AWSSQS/ValidateQueueByName.cs:36` and others). A field such as `HashSet<(Type, Type)> _x = [];` keys as a method. The cause is "parameter list = first `(` in the header" (`:1770`): same family, a different site.
- **Indexers:** `indexer this[int]` hard-codes `IsQualified` false (`:1766`), so an explicit interface indexer inside an interface body would count as public. Minor and separate.
- **Finalizer `~Foo()`:** keys `method Foo()`. It is never public API, so harmless.
- **Explicit interface operator implementation** (`static bool I<Money>.operator ==(…)`): not marked qualified today. The fix's qualified rule covers it.
- **ADR :532's "warning for newer syntax" is not implemented.** `LexedFile.Warnings` are built (`:413-514`) but never surfaced, so C# 14 operators are mis-keyed, not warned about.
- **ADR 0096 follow-ups:** operator key examples at :472, conversion and `checked` forms, and a fixture-table row per new case (:661-680).
- **Kept out:** enum members (bugfix 0065, done) and const field values (later candidate).

### What ADR 0096 says

- **:472:** `operator ==(Foo,Foo)` is the only operator key. Parameter types carry no spaces. The text spacing rule gives `operator==(`.
- **:489:** pairing is by "exactly one base key and one head key of the same kind and name".
- **:518:** a qualified member is an explicit interface implementation and is never public API.
- **:532:** newer syntax should produce a warning (not implemented).
- **Silent on:** conversion keys; implicit vs explicit; `checked`; unary, `++`/`--`, `true`/`false`; C# 14 compound and instance operators; multi-character symbol spelling (implied compact by `==`); operator text; qualified and static abstract interface operators.

### Owner rulings (2026-12-04)

- **Diagnosis approved.**
- **Tuple crash scope:** 0066 bounds the `Callable` walk at index 0 and selects the parameter list's `(` properly, so a tuple-first header no longer crashes. A `tuple-return` case covers it. Wrong keys for a tuple inside a generic (`Task<(bool,string?)> M()` → `method <(…)`) and tuple fields go to **bugfix 0067**.
- **Conversion keys:** `operator implicit Foo(Bar)` / `operator explicit Foo(Bar)`, with the target written compactly like a parameter type (`string?`, `List<int>`). The checked form is `operator explicit checked Foo(Bar)`.
- **Other forms:** symbols joined compactly (`==`, `>>>`, `true`). `checked` is distinct: `operator checked +(Foo,Foo)`. C# 14 compound and instance operators are in scope: `operator +=(Foo)`, `operator checked +=(Foo)`, `operator ++()`.
- **ADR 0096** gets these key forms at :472, plus fixture-table rows for the new cases.

### Red repro (for /bugfix:test, sub-agent's recommendation)

- **Two cases**, because `CaseCandidatesFailures` asserts exit 0 first and a combined case would let the `>` crash mask the H1 rows.
- **`operator-keys`**
  - Base: `==`, `!=`, unary `-`, `--`, `+`, `checked +`, `implicit operator Cents(Money)` and a method `Cents(Money)`, each followed by a blank line.
  - Head: the same without `--` and the method.
  - Expected: exactly a `member-removed` for `method Cents(Money)` and one for `operator --(Money)`.
  - Today: five candidates, with no `member-removed` among them.
- **`operator-greater-than`**
  - Base: `<`, `>`, `<<(Money,int)`, `>>`, `>>>`.
  - Head: the same without `>>>`.
  - Expected: one `member-removed` for `operator >>>(Money,int)`.
  - Today: exit 70.
- **A third case, `tuple-return`**, if the tuple-first crash comes into scope.


## Regression Test

- Rows `operator-keys`, `operator-greater-than` and `tuple-return` in `.claude/commands/refactor/modules_api_diff_tests.cs`, after `enum-members`, each run through `CaseCandidatesFailures`.
- Fixture cases are under `.claude/test-fixtures/modules-api-diff/`:
  - **`operator-keys`:** `Money` declares `==`/`!=`, `-`/`--`, `+`/`checked +`, `true`/`false`, `implicit operator Cents`, `explicit operator Euros`, `explicit operator checked Euros`, methods `Cents(Money)` and `Euros(Money)`, and `+=`/`-=`. The head removes `--` and the method `Cents`. Expected: exactly `member-removed` for `method Cents(Money)` and `operator --(Money)`.
  - **`operator-greater-than`:** `<`, `>`, `<<`, `>>`, `>>>`; the head removes `>>>`. Expected: one `member-removed` for `operator >>>(Money,int)`.
  - **`tuple-return`:** `public (int a, int b) Pair(int x)` is removed. Expected: one `member-removed` for `method Pair(int)`, with the text `public(int a, int b)Pair(int x)` that ADR 0096's spacing rule gives.
- **RED (2026-12-04):** `3 row(s) failed, 63 passed`.
  - `operator-keys`: false `member-signature-changed` for `method +(Money,Money)`, `method -(Money)`, `method =(Money)`, `method =(Money,Money)` and more, and no `member-removed`.
  - `operator-greater-than` and `tuple-return`: exit 70, `ArgumentOutOfRangeException`.
- Approved by the owner (2026-12-04).

## Fix

All changes are in `MemberKey`, `.claude/commands/refactor/modules_api_diff.cs`. No structural step was needed.

- **`MemberKey.Of`** sends any header holding an `operator` token to a new `Operator` method, before looking for a parameter list.
- **`Operator`:**
  - The kind is `operator`.
  - An `implicit`/`explicit` before `operator` makes it a conversion, and an optional `checked` follows `operator`.
  - The symbol, or the conversion target, is joined compactly with `JoinCompact`: `==`, `>>>`, `+=`, `true`, `List<int>`.
  - The key words are `operator [implicit|explicit] [checked] {symbol}`, followed by the parameter types.
  - It is qualified only when `.` comes just before `operator`.
- **`SymbolEnd`:** a symbol runs to the next `(` with no depth counting, so `<`, `>`, `<<`, `>>` and `>>>` are symbol tokens.
- **`ConversionTargetEnd`:** a conversion target runs to the first depth-0 `(` after its first token, counting `(`/`<` against `)`/`>`, so tuple and generic targets work.
- **`ParameterListOpen`** replaces "the first `(` in the header". It takes the first depth-0 `(` that is not the header's first token, so a tuple-first header (`(int a, int b) Pair(int x)`) reads `Pair`'s list.
  - A header with only a leading tuple, such as a tuple property or field, now goes to `Named`.
  - Tuples inside a generic still mis-key: that is bugfix 0067.
- **`Callable`'s generic walk** stops at index 0. When it finds no `<` past the first token, the name is the token before `(` with no arity, so it can no longer read index −1.
- **Result:** `66 row(s) passed`. `operator-keys`, `operator-greater-than` and `tuple-return` were red before the change.
- **ADR 0096** (separate `docs:` commit) gains an "Operators" rule (key forms for operators, `checked`, conversions and C# 14 forms; `>` belongs to the symbol; qualified rule), a "Parameter lists" rule (tuple return types), and fixture-table rows for `operator-keys`, `operator-greater-than` and `tuple-return`.
- **Verify (2026-12-04):** S1 green. resolve_route 135, spec_text 129, show_me_facts 27, comment_census PASS, comment_only_check PASS, modules_measure 62, modules_api_diff 66. comment_census `refs` 0, and the fix adds no comments.
