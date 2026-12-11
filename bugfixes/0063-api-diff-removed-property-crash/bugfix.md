# Bugfix: modules_api_diff crashes when a public property, field or event is removed (KindAndName Substring(0, -1))

**Linked Issue**: none (found by /refactor:smells, spec 0039)
**Status**: Verified

## Symptom

**Observed (from code reading, not yet run):** `dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/x.json --baseline b.json --base <sha> [--head <sha>]` throws an unhandled `System.ArgumentOutOfRangeException` from `string.Substring` when, in a type that passes the baseline filter, either of these holds:

1. **Direct trigger.** A public-API property, field or event at the scope base has no matching key at the scope head, so the type's `removed` list holds a key with no `(` or `[`.
2. **Wider trigger.** At least one public-API member of any kind is removed, and a public-API property, field or event is added to the same type, so the `added` list holds a bracket-free key that the pairing lookup reads.

No candidate file is written. The process ends with the .NET unhandled-exception status and a stack trace, not one of ADR 0094/0096's exit statuses (0, 2, 3, 70).

**Expected (`docs/adr/0096-modules-check.md:488-489`):** a removed public-API property, field or event gives a `member-removed` candidate, or, when exactly one unmatched base key and one unmatched head key share the same kind and name, they pair into one `member-signature-changed`. Exit 0. The ADR's member-key grammar (`docs/adr/0096-modules-check.md:472`) has `property Count`, `event Changed`, `field Name` and `enum-member Red` as keys with no parameter list, so for these the "kind and name" is the whole key.

**Minimal reproduction (direct trigger).** Shaped like the existing fixtures (`base/src/...`, `head/src/...`, and a `baseline.json` that lists `Acme.Meter` as an unmarked public type, as in `.claude/test-fixtures/modules-api-diff/return-type/baseline.json`):

`base/src/Acme/Meter.cs`
```csharp
namespace Acme
{
    public class Meter
    {
        public int Size { get; }
    }
}
```

`head/src/Acme/Meter.cs`
```csharp
namespace Acme
{
    public class Meter
    {
    }
}
```

Expected: one `member-removed` for `Acme.Meter`, member `property Size`, exit 0. Predicted: `ArgumentOutOfRangeException` (length -1) from `SurfaceComparer.KindAndName`. Removing `public int Count;` (`field Count`) or `public event System.EventHandler Changed;` (`event Changed`) should behave the same way.

**Minimal reproduction (wider trigger).** Base `public class Meter { public void Reset() { } }`; head `public class Meter { public int Size { get; } }`. Expected: one `member-removed` for `method Reset()`, exit 0 (the added non-abstract property gives no candidate). Predicted: the same exception, raised when the pairing lookup reads the added `property Size` key.

## Suspected Location

- `.claude/commands/refactor/modules_api_diff.cs:989`: `static string KindAndName(string key) => key.Substring(0, key.IndexOfAny(['(', '[']));`. With no `(` or `[` in the key, `IndexOfAny` returns -1 and `Substring(0, -1)` throws.
- `.claude/commands/refactor/modules_api_diff.cs:982-987`: `PairedWith`.
  - Line 984 calls `KindAndName` on every added key and on the removed key, when `added` is non-empty.
  - Line 985 calls `KindAndName` on every removed key. `removed` always contains `member` itself, so this line always runs it on the member's own key.
- `.claude/commands/refactor/modules_api_diff.cs:931-946`: `MemberCandidates`.
  - Line 933 builds `removed`, the public-API base members whose key is missing at head.
  - Line 934 builds `added`.
  - Line 938's loop over `removed` is the only route into `PairedWith`.
- `.claude/commands/refactor/modules_api_diff.cs:869-871`: `SurfaceComparer.Compare` calls `MemberCandidates` for each type that passes the filter and still exists at head. A type missing at head gets only `RemovedCandidate` (`:887-888`).
- Key construction: `.claude/commands/refactor/modules_api_diff.cs:1702-1725` (`MemberKey.Of`) and `:1727-1731` (`Named`).
  - Event keys (`:1713`) and property/field keys (`:1724`) are `"{kind} {name}"`, with no bracket.
  - Indexer keys (`:1719`) carry `[`, and method/ctor keys (via `Callable`) carry `(`.
- `.claude/commands/refactor/modules_api_diff.cs:757-758`: `MemberSurface.IsPublicApi` admits public or protected properties, fields and events, and interface members with no access modifier, so these keys reach `removed` and `added`.

## Root-Cause Hypothesis

**Hypothesis (falsifiable):** `SurfaceComparer.KindAndName` (`modules_api_diff.cs:989`) assumes every member key has a parameter list opened by `(` or `[`. ADR 0096's grammar (line 472), and `MemberKey.Of` (`:1713`, `:1724`), also produce bracket-free keys for properties, fields and events. Whenever `PairedWith` reads such a key, `IndexOfAny` returns -1 and `Substring(0, -1)` throws `ArgumentOutOfRangeException`. It reads one in two cases:

- it is in `removed`, which is always read; or
- it is in `added` while `removed` is non-empty.

The hypothesis is refuted if the minimal reproduction gives a `member-removed` candidate and exits 0.

Fixture coverage, checked case by case:

- **Every removal in the fixtures is a method:** `interface-member-removed`, `range` and `paths` remove `void Spin(int)`; `nested` removes `Reset()`; `not-api` removes `Spin()`/`Flatten()`; `not-in-baseline` removes `Whirr()`; `moves` moves `Second()` between partial files.
- **The property cases keep their keys.** `accessor-list` and `return-type` keep the key and change only the text, so they go through the signature loop (`:949-955`), not `removed`.
- **`interface-member-added` adds without removing.** It adds properties but `removed` is empty, so `PairedWith` never runs. This confirms the wider trigger needs a removal in the same type.
- **`type-removed` never reaches `MemberCandidates`.** It removes a whole type.
- **The rest are filtered or modifier-only.** `not-api` and `not-in-baseline` fail the filter first, and `narrowing` changes only modifiers.

So `.claude/commands/refactor/modules_api_diff_tests.cs` never runs a bracket-free key through `KindAndName`.

Other keys checked:

- **Indexers are safe:** `indexer this[int]` gives `indexer this`.
- **Operators are safe.** They get a key containing `(` through `Callable`. That key reads `method ==(Foo,Foo)` rather than ADR 0096's `operator ==(Foo,Foo)`, which is a separate observation.
- **Enum members are never scanned.** Enum bodies are skipped (`modules_api_diff.cs:1127-1129`), so `enum-member` keys never occur. Enum-member removal therefore goes undetected, which is a separate coverage gap and not this crash.

**Suggested fix from the review (restated only): UNVERIFIED — to be proven or refuted in /bugfix:confirm.** When `IndexOfAny` returns -1, `KindAndName` returns the whole key, so that "same kind and name" for a bracket-free key compares the full key, per ADR 0096's pairing rule (`docs/adr/0096-modules-check.md:489`).

**Related but separate (D2, not part of this hypothesis).** The top-level `try` (`modules_api_diff.cs:11-38`) catches only `UsageException`, and `ExitStatus.InternalFault = 70` (`:44`) is never returned. Any unexpected exception, including this one, escapes unhandled instead of exiting 70. D2 is tracked separately; neither fix depends on the other.

## Confirmed Root Cause

`.claude/commands/refactor/modules_api_diff.cs:989`: `KindAndName` runs `key.Substring(0, key.IndexOfAny(['(', '[']))`, which assumes every member key has a parameter list. `MemberKey.Of` builds event keys (`:1713`) and property/field keys (`:1724`, via `Named` at `:1727-1731`) as `"{kind} {name}"`, with no bracket, as ADR 0096's grammar allows (`docs/adr/0096-modules-check.md:472`). For those keys `IndexOfAny` returns -1 and `Substring(0, -1)` throws `ArgumentOutOfRangeException`. `PairedWith` reaches `KindAndName` in two ways:

- **Direct:** the removed member's own key, always (`:985`).
- **Wider:** every added key, whenever the type has at least one removal (`:984`).

The exception is raised inside `SurfaceComparer.Compare`, because `OrderBy…ToList()` at `:871-875` enumerates the lazy iterator. That is before the writer runs at `:29`, so no candidate file is written. Only `UsageException` is caught (`:33`), so the process aborts.

## Evidence

- [x] **Red repro**, run on 2026-12-04 in a throwaway git repo in the session scratchpad (no source written). The baseline is `return-type/baseline.json` (`Acme.Meter` public and unmarked); scope base is a commit, head is the working tree.

  | Case | Base → head | Result |
  | --- | --- | --- |
  | property | `public int Size { get; }` → removed | exit 134; `ArgumentOutOfRangeException: length ('-1')` at `SurfaceComparer.KindAndName` `:989`, from `PairedWith` `:985`; no `x.json` |
  | field | `public int Count;` → removed | exit 134, same frame |
  | event | `public event System.EventHandler Changed;` → removed | exit 134, same frame |
  | wider | `public void Reset() { }` → `public int Size { get; }` | exit 134, same frame |
  | control | `public void Reset() { }` → removed | exit 0; one `member-removed`, `method Reset()`, `before` `public void Reset()` |

- [x] **Code trace** (sub-agent, read-only):
  1. `IsPublicApi` (`:757-758`) admits public or protected properties, fields and events.
  2. `ReadMember` (`:1307`, `:1316`) stores `MemberKey.Of`'s key unchanged, and `TypeSurface.Member` (`:827`) matches keys exactly.
  3. `removed` (`:933`) filters only on public API and absence at head.
  4. Each `removed` entry goes to `PairedWith` (`:938-940`).
  5. `Compare` (`:871-875`) enumerates eagerly, at `:27`, before the write at `:29`.
  6. The sole handler is `catch (UsageException)` (`:33`), and `InternalFault` (70) is never returned.
- [x] **Coverage:** no fixture removes a property, field or event, and `modules_api_diff_tests.cs` holds no such key.

## Scope Notes

- **Suggested fix: CONFIRMED.** When `IndexOfAny` returns -1, `KindAndName` returns the whole key.
  - For a bracket-free key, kind plus name is the whole key (ADR 0096 `:472`).
  - Pairing then never fires for such a key, which is correct: an unmatched removed key has no equal added key, so the result is `member-removed`.
  - A property whose type changes keeps its key and goes through the signature loop (`:949-955`).
  - `property Size` → `field Size` is a different kind, so it gives `member-removed` only.
  - Field-like and property-like events share the key `event X` and match by key.
  - A bracket-free kind+name never collides with a bracketed one, because the kind prefixes differ.
- **No other key parser assumes brackets.**
  - `KindOf` (`:1338`) splits on a space, which is safe.
  - `Signature` (`:760`) parses `Text`, not the key.
  - Candidate ordering (`:872-874`) is plain ordinal comparison.
  - `modules_measure.cs` has no member-key logic.
- **The regression test must cover:** the direct trigger for a property, a field and an event, and the wider trigger (a method removed while a property is added).
- **Separate defects, out of this fix's scope:**
  - **D2:** no exit 70 for an unexpected exception (`:11-38`, `:44`). Its own bugfix.
  - **Enum members never scanned:** `:1127-1129` calls `SkipBlock()` for an enum body, while ADR 0096 lists `enum-member Red` keys (`:472`) and says every enum member is public (`:518`). Removing an enum member, a breaking change, gives no candidate. The keys are bracket-free, so this fix is needed before that one.
  - **Operator keys:** `FindTerminator` (`:1426-1433`) and `Callable` (`:1722`) key `operator ==(Foo a, Foo b)` as `method ==(Foo,Foo)` instead of ADR 0096's `operator ==(Foo,Foo)`. A conversion operator `implicit operator Foo(Bar)` becomes `method Foo(Bar)`, which can collide with a real method, and implicit and explicit forms share a key.

## Regression Test

Two rows in `.claude/commands/refactor/modules_api_diff_tests.cs` (after `interface-member-removed`), each a fixture case under `.claude/test-fixtures/modules-api-diff/` with its expected candidates in the case README:

- `property-field-event-removed`: `Acme.Meter` loses a public property, field and event (bracket-free keys). The row expects three `member-removed`: `event Changed`, `field Count`, `property Size`.
- `property-added-method-removed`: `Acme.Meter` loses `Reset()` and gains `int Size { get; }`. The row expects one `member-removed` for `method Reset()`, with no candidate for the added property.

RED (2026-12-04): both rows fail with exit 134, `ArgumentOutOfRangeException: length ('-1')`, at `KindAndName` (`:989`), reached from `PairedWith` `:985` (direct) and `:984` (added key), and with no candidates written. The other 59 rows pass. The test was approved at the `/tdd:test-first` gate.

## Fix

- `.claude/commands/refactor/modules_api_diff.cs:989`: `KindAndName` now returns the key up to its first `(` or `[`, or the whole key when it has neither, so a bracket-free property, field or event key compares by its whole kind and name, as ADR 0096's pairing rule reads.

GREEN (2026-12-04): `modules_api_diff_tests.cs`, 61 rows passed, including both regression rows. The field and event texts match ADR 0096's normalised-text rule as written in the case README.
