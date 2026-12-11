# Bugfix: API diff mis-keys members whose type has a tuple inside a generic

**Status**: Verified

## Symptom
- **Observed:** if a member's return or declared type has a tuple inside `<…>`, the member gets a callable key named after the token just before the tuple's `(`.
  - `public async Task<(bool, string?)> ValidateAsync(string queue, CancellationToken cancellationToken = default)` (`src/Paramore.Brighter.MessagingGateway.AWSSQS/ValidateQueueByName.cs:36`) keys as `method <(…)`. It should key as `method ValidateAsync(string,CancellationToken)`.
  - The field `private readonly HashSet<(Type RequestType, Type HandlerType)> _scannedHandlers = [];` (`src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionBrighterBuilder.cs:42`) keys as `method <(Type,Type)`. It should key as `field _scannedHandlers`.
  - A property gets the same wrong key. `public IReadOnlyList<(string Name, Location Location)> WrongWrappedMapToRequest => …` (`src/Paramore.Brighter.Analyzer/Visitors/Symbol/WrapAttributeSymbolVisitor.cs:36`) should key as `property WrongWrappedMapToRequest`.
- **Exact key text (confirmed by running the tool):** `ValidateQueueByName.cs:36` keys `method <(bool,string)`, not `method <(bool,string?)` as first reported. `ParameterType` drops an unnamed element's `?` as if it were a parameter name.
- **Knock-on effects (inferred, unverified):**
  - Unrelated members in one type can share a key: `WrapAttributeSymbolVisitor.cs:36` and `:38` would both be `method <(string,Location)`.
  - All such members share kind+name `method <`, so the "one unmatched base and one unmatched head of the same kind and name" pairing (`docs/adr/0096-modules-check.md:489`) can pair unrelated members as `member-signature-changed`.
  - A mis-keyed property loses its accessor list from its text, because `HasAccessorList` keys off kind.
  - An interface property with `{ get; }` would get `HasBody` true, so `member-added-abstract` would be missed.
- **Reproduction:** a fixture case with a public class in base whose member is `public Task<(int a, int b)> Pair(int x)` (or `public List<(int,int)> Items { get; }`), removed in head. Expected: one `member-removed` for `method Pair(int)` (or `property Items`).

## Suspected Location
- `.claude/commands/refactor/modules_api_diff.cs:1780-1795`, `MemberKey.ParameterListOpen`. Depth counts only `(` and `)` (`:1791`), so a `(` inside `<…>` is at depth 0.
- `.claude/commands/refactor/modules_api_diff.cs:1776-1777`, `MemberKey.Of`. Any `open >= 0` goes to `Callable`, whatever `hasAccessors` says. This is why fields and properties become methods.
- `.claude/commands/refactor/modules_api_diff.cs:1844-1869`, `Callable`. `header[open-1]` is `<` or `,`, so the name is that punctuation token.
- `.claude/commands/refactor/modules_api_diff.cs:1871-1913`, `ParameterTypes` and `ParameterType`. They read the tuple's elements as parameters and drop each element's last token as its name.
- Context, not the cause:
  - The lexer gives every punctuation character its own token (`:502-506`), so a closing `>>` is two `>` tokens.
  - The header comes from `FindTerminator` (`:1467-1493`), which stops at a depth-0 `{`, `;` or `=`. A field initialiser and an expression body are not in the header.
  - Attributes are skipped before the header (`:1062`); modifiers such as `async` are removed (`:1070-1071`, list at `:1033`).
- Spec text: ADR 0096 `docs/adr/0096-modules-check.md:521` ("the first `(` at depth 0 that is not the header's first token") does not say whether `<…>` counts toward depth. The code follows the literal text.

## Root-Cause Hypothesis
**UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

- **Owner's suspicion:** `MemberKey.ParameterListOpen` counts only parenthesis depth, so the first depth-0 `(` that is not the header's first token can be a `(` inside a generic argument list. It is taken as the parameter list; the member is classified callable and named from the token before it.
- **Falsifiable form:** for header `Task < ( bool , string ? ) > ValidateAsync ( string queue , … )`, `ParameterListOpen` returns 2, not 8. If it returned 8, the key would be correct with no other change.
  - For a field header `HashSet < ( Type , Type ) > _x`, it returns 2, not −1. If it returned −1, `Of` would call `Named("field", …)` and give `field _x`.

### Which variants share this cause (by code reading; for confirm to check)
- **Same cause:**
  - Tuple as the first generic argument, in a method, field or property; the name becomes `<`.
    - Methods: `ValidateQueueByName.cs:36`, `ValidateQueueByUrl.cs:26`, `ValidateTopicByName.cs:77`, `ValidateTopicByArn.cs:66`.
    - Interface methods: `IValidateQueue.cs:31`, `IValidateTopic.cs:31`.
    - Static methods: `src/Paramore.Brighter/SubscriptionChannelFactoryDeclaration.cs:87`, `src/Paramore.Brighter.DynamoDb.V4/DynamoDbTableBuilder.cs:89`, `src/Paramore.Brighter.MessagingGateway.RMQ.Async/PullConsumer.cs:109`.
    - Expression-bodied method: `src/Paramore.Brighter/Tasks/BrighterTaskQueue.cs:37`.
    - Property: `WrapAttributeSymbolVisitor.cs:36,38`.
    - Field: `ServiceCollectionBrighterBuilder.cs:42`.
  - Tuple as a later generic argument; the name becomes `,`. E.g. `ConcurrentDictionary<string, (ITimer Timer, long Generation)> _timers` (`src/Paramore.Brighter/InMemoryScheduler.cs:58`, private) keys `method ,(ITimer,long)`.
  - Tuple inside nested generics or an array inside a generic (`Task<List<(int,int)>>`, `List<(int,int)[]>`).
  - A generic method with a tuple-in-generic return: `public async Task<(bool completed, T? result)> TryCallAsync<T>(…)` (`src/Paramore.Brighter.MessagingGateway.GcpPubSub/GcpIamCallTolerance.cs:77`). Both name and arity are wrong.
- **Not this cause (should key correctly):**
  - Tuple-first types such as `(int,int)[] M()`, `(int,int)? M()`, `(int,int) F;`.
  - Generic methods `M<T>(…)` with no tuple in the return type.
  - Default values with parens, e.g. `M(int x = (1))`.
  - Generic constraints, including `where T : IEquatable<(int,int)>`.
  - Field initialisers `= Foo()` or `= new(...)` (cut by `FindTerminator`).
  - Attributes, events, indexers, operators (each handled before `ParameterListOpen`; `ConversionTargetEnd` counts `<`/`>`).
- **Sibling site, different code path (scope for confirm/owner):** `ReadDelegate` (`.claude/commands/refactor/modules_api_diff.cs:1144-1164`) takes the first `(` as the parameter list (`:1148`). So `delegate Task<(int,int)> D()` would name the delegate `<`, and `delegate (int,int) D()` would get an empty name. No tuple-returning delegate was found under `src/`.

### Where a falsifiable test would bite
- A new `CaseCandidatesFailures` row in `.claude/commands/refactor/modules_api_diff_tests.cs` (rows around `:82-91`, next to `tuple-return`), with a fixture under `.claude/test-fixtures/modules-api-diff/{case}/`.
- Removing `public Task<(int a, int b)> Pair(int x)`: expected `method Pair(int)`; today (predicted) `method <(int,int)`.
- A field or property case would show kind `method` where `field` or `property` is expected.

### Text spacing (noted, not decided)
- The bug is in keys, not text. Text comes from `SurfaceScanner.Join`/`ReadableGap` (`:1627-1648`).
- By that rule the expected text for the reproduction would be `public Task<(int a, int b)> Pair(int x)`: a space after `>` before a word, none around `(`/`)`.
- That differs in form from the `tuple-return` fixture's pinned `public(int a, int b)Pair(int x)`, which is the same rule applied to a tuple-first header. Any change to the rule is an ADR change and the owner's call.
- For mis-keyed properties, the text also lacks the accessor list (`:1318-1321`). A fixed key would add `{ get; }` and change the expected text.

## Confirmed Root Cause
**CONFIRMED.**

- `.claude/commands/refactor/modules_api_diff.cs:1786-1791`: `ParameterListOpen` returns the first `(` at paren depth 0 with `position > 0`. Depth changes only on `(` and `)` (`:1791`), never on `<` or `>`. So a `(` inside a generic argument list is taken as the parameter list.
- `:1777`: `open >= 0 ? Callable(...) : Named(hasAccessors ? "property" : "field", ...)`. A non-negative `open` wins over `hasAccessors`, so fields and properties become methods.
- `Callable` (`:1844-1869`) names the member from `header[open-1]`, which is `<` or `,`. `ParameterTypes`/`ParameterType` (`:1871-1898`) read the tuple's elements as parameters.
- The code follows ADR 0096 `:521` literally ("the first `(` at depth 0"). The ADR does not say whether `<…>` counts toward depth. `ConversionTargetEnd` (`:1820-1835`) and `ReadBaseList` (`:1289`) already count `<`/`>` with parens.
- Everything after `open` — `Of`'s routing, `Callable`'s name and arity, `KindAndName`, accessor text, `HasBody` — is correct once `open` is right. Those are symptoms, not separate defects.

## Evidence
- [x] **Code trace** (sub-agent, verified against the code):
  - `ValidateQueueByName.cs:36`: attributes skipped (`:1062`), `public async` removed (`:1033-1034`, `:1591-1600`). `FindTerminator` (`:1467-1493`) leaves the header `Task < ( bool , string ? ) > ValidateAsync ( string queue , CancellationToken cancellationToken = default )`. No event, indexer or operator route. `ParameterListOpen` returns 2, not 8, so the key is `method <(bool,string)`. With `open = 8` it would be `method ValidateAsync(string,CancellationToken)`.
  - Field `HashSet<(Type A, Type B)> _x = [];`: header cut at the depth-0 `=`; `open` is 2, so `method <(Type,Type)`. With `open = -1` it would be `field _x`.
  - Properties (`=> …` and `{ get; }`): `hasAccessors` is true but ignored, so the key is `method <(…)`.
  - Generic method `GcpIamCallTolerance.cs:77`: today `method <(bool,T?)`. With the right `open`, the backward scan (`:1849-1853`) gives arity 1: `method TryCallAsync`1(IamStep,Func<Task<T>>)`.
  - Knock-ons:
    - Pairing: `KindAndName` (`:996`) gives `method <` (or `method ,`) for all of them, so `PairedWith` (`:989-994`) can pair unrelated members as `member-signature-changed`.
    - Same full key: unrelated members can share a full key (`Task<(int,int)> A()` and `List<(int,int)> P`). `TypeSurface.Member` (`:834`) is `FirstOrDefault`, so a removal or addition can vanish (`:940`) or be reported against the wrong member (`:956-962`).
    - Text: `HasAccessorList` (`:1381`) sees kind `method`, so property text drops `{ get; }` (`:1318-1321`).
    - Interfaces: `HasBody` (`:1373-1378`) is true for an interface `{ get; }` property, so `IsAbstractIn` (`:767-768`) is false and `member-added-abstract` (`:983`) is missed.
- [x] **Red repro — run, not just predicted** (scratch repo, base = HEAD, head = working tree, the tool run directly, exit 0):
  - Class `Acme.Shapes` lost eight members. All eight `member-removed` rows had wrong keys:
    - `method <(bool,string)` for `public Task<(bool, string?)> ValidateAsync(string q, int c=0)`
    - `method <(bool,string?)` for `public Task<(bool ok, string? why)> Named(string q)`
    - `method <(Type,Type)` for the field `public HashSet<(Type A, Type B)> Pairs`
    - `method <(string,int)` twice, for the two properties `Wrong` and `Other` (same key)
    - `method <(int,int)` for `public List<(int, int)> Items` (text without `{ get; }`)
    - `method ,(int,long)` for the field `public Dictionary<string, (int X, long Y)> Map`
    - `method <(bool,T?)` for `TryCallAsync<T>`
  - Interface `Acme.IShape` gained `List<(int, int)> Added { get; }` beside an existing `List<(int, int)> Points { get; }`. **No candidate was produced.** Both key `method <(int,int)`, so the addition was lost (expected `member-added-abstract` for `property Added`).

## Scope Notes
- **Suggested fix: CONFIRMED.** Count one combined depth in `ParameterListOpen`: `(`/`<` +1, `)`/`>` −1, as `ConversionTargetEnd` does. Keep the `position > 0` guard. This fixes every variant above.
  - It is safe: every header that reaches `ParameterListOpen` has only type syntax before its parameter list.
  - Attributes are stripped (`:1062`). Event, indexer and operator headers return earlier (`:1759-1774`). Initialisers and expression bodies are cut at `=` (`:1485`).
  - Default values and `where` clauses come after the real `(`.
  - `>>` is two `>` tokens (`:502-506`).
  - An unbalanced `<` gives −1 (the `Named` route), which is safer than a wrong callable.
- **ADR 0096 `:521`** needs to say that `<…>` counts toward depth (a `docs:` commit). Its fixture table also needs a row for the new case.
- **Same cause, separate site: `ReadDelegate` (`:1144-1164`).**
  - It takes the first `(` or `;` with no angle depth (`:1148`). `delegate Task<(int,int)> D();` names the delegate `<`. Its identity then misses the baseline, so `type-removed`/`type-header-changed` for it are lost.
  - `delegate (int,int) D();` gets an empty name, because it has no `position > 0` guard either. That part is a different cause.
  - No such delegate exists under `src/`. Owner's call: fold in or defer.
- **Different cause, pre-existing, not in this fix unless the owner says so:**
  1. **Tuple-typed parameters** keep element names with spaces: `M((int a, int b) p)` keys `method M((int a,int b))` (`:1893-1897`). An element rename changes the key, and the key has spaces against ADR `:472` "carry no spaces".
  2. **Default values containing `<` or `>`** unbalance `ParameterTypes`: `M(bool x = 1 < 2, int y)` keys `M(bool)` (`:1882-1886`). Rare.
  3. **`KindAndName` on conversion keys:** `operator implicit (int,int)(Money)` gives `operator implicit ` with a trailing space; `operator explicit int[](Money)` gives `operator explicit int`. Only pairing granularity is affected. These follow on from bugfix 0066.
  4. **Primary constructors:** ADR `:533` names the member `ctor .ctor(…)`, but no code emits it and no fixture covers it. This is a spec/implementation gap.
- **Text spacing:** the fixed text reads `public Task<(int a, int b)> Pair(int x)` under `ReadableGap` (`:1646-1647`). This is the same rule that gives the pinned `tuple-return` text `public(int a, int b)Pair(int x)`. It is not part of this defect.
- **Proposed red repro for /bugfix:test:** a case `tuple-in-generic` (model `tuple-return/`; row next to `modules_api_diff_tests.cs:102`).
  - Class `Acme.Pairing` loses `public Task<(int a, int b)> Pair(int x)`, `public List<(int, int)> Items { get; } = [];` and `public HashSet<(int, int)> Seen = [];`.
  - Expected: `member-removed` for `field Seen`, `method Pair(int)` and `property Items` (text `public List<(int, int)> Items { get; }`).
  - Optionally, interface `Acme.IPairing` gains `List<(int, int)> Items { get; }`, expecting `member-added-abstract` for `property Items`.

### Owner rulings (2026-12-04)

- **Diagnosis approved.**
- **`ReadDelegate`: folded in.** The same depth rule, plus the `position > 0` guard, so `delegate Task<(int,int)> D();` and `delegate (int,int) D();` both name `D`.
- **All four different-cause issues are in scope for 0067:**
  1. **Tuple-typed parameters:** element names are dropped from the key: `M((int a, int b) p)` keys `method M((int,int))`. An element rename then shows as a text change under the same key.
  2. **Default values containing `<` or `>`:** these must not unbalance `ParameterTypes`.
  3. **`KindAndName` on conversion keys:** no trailing space, and the target is not cut at `[` or `(`.
  4. **Primary constructors:** emit `ctor .ctor(…)` per ADR 0096 `:523`. Text: the parameter list only, e.g. `(int x, string y)`. Changes to the type header stay with `type-header-changed`.

## Regression Test
Six fixture cases under `.claude/test-fixtures/modules-api-diff/`. Each has a row in `.claude/commands/refactor/modules_api_diff_tests.cs:101-106` that calls `CaseCandidatesFailures`. All six were red when approved (2026-12-05); the other 66 rows stayed green.

| Case | Pins | Red today |
|---|---|---|
| `tuple-in-generic` | A tuple inside `<…>` is not the parameter list. The method, property and fields (one with the tuple as a later argument) key by their own kind and name. Interface `Items` and `Points` of the same tuple type keep distinct keys, so `member-added-abstract` is reported. | `method <(int,int)` ×3 and `method ,(int,int)`; property text loses `{ get; }`; the interface addition is missing |
| `delegate-tuple-return` | Delegates returning `Task<(int, int)>` and `(int, int)` are named from the token before their real parameter list, so `type-header-changed` is reported. | No candidates (names `<` and empty miss the baseline) |
| `tuple-parameter` | Tuple element names are dropped from keys: `method Place((int,int))`, `method Plot(List<(int,int)>)`. | Keys keep element names, with spaces |
| `default-value-comparison` | A `<` or `>` in a default value does not stop the parameter split: `method Open(bool,int)`. | `method Open(bool)`, `method Shut(bool)` |
| `conversion-target-pairing` | A conversion's target is its name, so a changed target is `member-removed`, not paired. | Two `member-signature-changed` |
| `primary-constructor` | The member `ctor .ctor(…)`, with the parameter list alone as its text, at the line of its `(`. It is public API when its type is. A changed list pairs; a removed one is `member-removed`. | No candidates |

Expected texts follow ADR 0096's existing spacing rule. `tuple-parameter`'s `Place((int a, int b)at)` was corrected to the rule during RED.

## Fix
**File:** `.claude/commands/refactor/modules_api_diff.cs` (scanner and `MemberKey` only; the lexer copy is untouched, so S11 does not apply).

- **`MemberKey.ParameterListOpen`:** counts `<`/`>` with `(`/`)`, so a `(` inside a generic argument list is not the parameter list.
- **`ReadDelegate`:** finds its parameter list through the new `DelegateParameterListOpen`. That uses the same combined depth and skips the signature's first token.
- **`ParameterType`:** drops tuple element names through `WithoutTupleElementNames`, `AppendTupleElementTypes` and `WithoutElementName`. Nested tuples are handled, and qualified names such as `Foo.Bar` and `global::Foo` are kept.
- **`ParameterTypes`:** inside a default value, a `<` or `>` does not change depth.
- **`KindAndName`:** cuts at the start of the key's last bracketed group (`ParameterListStart`), not at the first `(` or `[`, so a conversion target that holds `(` or `[` stays whole.
- **`ReadType`:**
  - It calls `ReadPrimaryConstructor`, which adds the member `MemberKey.PrimaryConstructor` (`ctor .ctor(…)`).
  - Its text is the parameter list alone, at the line of the `(`.
  - Its modifier is `public`, which is what C# gives it, so it is public API whenever its type is.

**Verification:**
- **Fixture rows:** the six new rows pass, with 72 rows in all.
- **S1:** green on all seven scripts:
  - resolve_route 135
  - spec_text 129
  - show_me_facts 27
  - comment_census PASS
  - comment_only_check PASS
  - modules_measure 62
  - modules_api_diff 72
- **Scratch repro:** the triage repro now gives correct keys for all nine members, including `method ValidateAsync(string,int)` and ``method TryCallAsync`1(Func<T>)``.
- **Smoke test over all of `src/` (907 files):**
  - Every public member was narrowed to `internal` in head, with a synthetic baseline of the 1,158 scanned types.
  - Exit 0, and no malformed type identities.
  - 4,808 member candidates, none keyed `<…`/`,…`, none with tuple element names, none with a trailing space.

**Older defects found by the smoke test** (same behaviour under the HEAD version of the script, so not caused by this fix and not fixed here; for the owner to schedule):
1. **Array parameter types lose `[]` in keys.** `Fill(string[] items)` keys `method Fill(string)`, because `WithoutAttributes` drops every token inside `[…]`. So `M(string)` and `M(string[])` collide. Seen at `UsePolicyAttribute`/`UsePolicyAsyncAttribute`, whose overloaded constructors are reported as `member-signature-changed` against the wrong overload.
2. **Narrowing a tuple-first method also gives a spurious `member-signature-changed`.** The text `public(int, int)Pair()` glues the modifier to the tuple, so `MemberSurface.Signature` cannot strip it. Seen at `MessageMapperRegistry.ResolveMapperInfo`/`ResolveAsyncMapperInfo` and `RMQ.Sync.PullConsumer.DeQueue`.
