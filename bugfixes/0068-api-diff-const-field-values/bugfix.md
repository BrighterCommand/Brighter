# Bugfix: API diff misses const field value changes

**Status**: Parked — superseded by the Roslyn rewrite of the API diff (C-8 amended 2026-12-05)

## Symptom

- If a public constant's value changes, for example `public const int Max = 5;` to `public const int Max = 6;`, `modules_api_diff.cs` reports nothing.
- ADR 0096 lists only a *string* constant's value as unseen (`docs/adr/0096-modules-check.md:528`). That implies a numeric constant's value is seen. It is not.
- Found during bugfix 0065's confirm. That bugfix deferred this gap (`bugfixes/0065-api-diff-enum-members-unscanned/bugfix.md:155`, `:163`).
- C# copies a const's value into the code that uses it when that code is compiled. Changing it is a binary-breaking change, even though the old and new types still match.

## Suspected Location

All in `.claude/commands/refactor/modules_api_diff.cs`:

- **`FindTerminator`** (`:1528-1555`). It stops at the first `{`, `;` or `=` at bracket depth 0 (`:1546`). For a field with an initialiser, it stops at the `=`.
- **`ReadMember`** (`:1370-1389`).
  - The header is the tokens from `headerStart` up to the terminator (`:1374`).
  - `declaration = Join(tokens[first..terminator))` (`:1378`), so the text also stops before the `=`.
  - A `;` is added only when the terminator is `;` (`:1379`). With an `=` terminator, no `;` is added.
- **`SkipBody`** (`:1574-1577`). On `=` it runs `SkipPast(";")`, which throws away the initialiser and any later declarators.
- **`MemberSurface.Signature`** (`:765`). It is the text with leading modifiers removed. `MemberCandidates` compares it at `:959`.
- **`Join` / `IsLiteral`** (`:1692-1710`). These replace string and character literals with `"…"` and keep numeric tokens as written.
- **`MemberKey.Of` → `Named`** (`:1838`, `:1902-1906`). A field's key is `field` plus the **last** identifier in the header.

What `public const int Max = 5;` gives today:

- `const` is read as a modifier (`ReadModifiers` list, `:1048`), so the header is `int Max`.
- Key: `field Max`.
- Text: `public const int Max`, with no `;` and no value.
- Signature: `int Max`.
- Changing the value to 6 gives the same text, so no candidate.

## Root-Cause Hypothesis

**UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

The owner's suspected cause: a field's normalised text is cut at the initialiser `=`. `FindTerminator` treats a depth-0 `=` as the end of the header. `ReadMember` uses that same position as the end of the text. The value never reaches `MemberSurface.Text`, so the `Signature` comparison at `:959` cannot see a change in it.

Facts traced during triage, for confirm to check:

- **The `;` is not added.** The terminator is `=`, so `:1379` adds nothing.
  - This gives a second, separate defect: noise. Add an initialiser to an ordinary field and `public int X;` becomes `public int X`. That is a `member-signature-changed`, although the public contract did not change. Removing an initialiser does the same in reverse.
- **How each kind of initialiser fares today:**

| Case | Part of the public contract? | Seen today? |
| --- | --- | --- |
| `const` field value | Yes. Compiled into callers. | No (the bug). |
| `static readonly` or instance field initialiser | No | No, which is correct. But adding or removing one flips the `;` and gives noise, as above. |
| Property initialiser `{ get; } = 5;` | No | No, which is correct. The terminator is `{`, the text is the declaration plus `AccessorList` (`:1380-1383`), and `SkipBody` skips the block and the `= …;` (`:1566-1572`). No noise. |
| Default parameter value | Yes. Compiled into callers. | Yes, for numbers. `FindTerminator` counts `(` and `[` as depth (`:1545`), so an `=` inside a parameter list does not end the header. |
| String default parameter value | Yes | No, consistent with ADR `:528`. |
| Attribute arguments | — | No. Attribute lists are skipped before `first` (`SkipAttributeLists`, `:1079`, `:1615`). |

- **Default parameter values, details.** The `default-value-comparison` fixture expects the text `public void Open(bool on=1<2, int limit=0)`. The `noise` fixture changes a string default (`"old, default"` → `"new default"`, `noise/base/src/Acme/Sprocket.cs:7`, `noise/head/src/Acme/Sprocket.cs:10`) and expects no candidate.
- **String consts stay unseen whatever the fix.**
  - The lexer drops the text of string and character literals (ADR `:513`).
  - `Join` writes them as `"…"` (`:1698`, `:1710`).
  - So `const string A = "x"` → `"y"` would read `…A="…"` on both sides. That matches ADR `:528`.
  - A const whose value changes from a literal to an expression, or the reverse, would still be seen.
- **Multiple declarators are keyed wrongly.**
  - `public const int A = 1, B = 2;` stops at the first `=`. You get one member, `field A`, with text `public const int A`. `B` is lost by `SkipPast(";")` and is not keyed at all.
  - `public int A, B;` (no initialiser) has the header `int A, B`. `Named` takes the last identifier, giving `field B` with text `public int A, B;`. `A` is never keyed. Removing `A` shows as a `member-signature-changed` on `field B`.
  - This is a related, pre-existing defect. Confirm should decide whether it is in scope.
- **Changing `const` to `static readonly`** shows as `member-modifiers-changed`, since modifiers are compared as a set (`:964-971`). `const` is not in `TrackedModifiers` (`:813`), but that list is for types only.
- **Impact in `src/`.**
  - There are 399 `public` or `protected` const declarations at the start of a line. Only one is not a string: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxStaleMessageMonitorOptions.cs:42` (`public const int MAX_COUNT_CEILING = 1000;`).
  - String examples: `src/Paramore.Brighter.ServiceActivator/ControlBus/ControlBusReceiverBuilder.cs:51` (`CONFIGURATION`), `:55` (`HEARTBEAT`), and `src/Paramore.Brighter.ServiceActivator/MessagePump.cs:74` (`protected const string NoMessageReceivedDescription`).
  - No one-line multi-declarator const was found in `src/`.
  - So for real code today, a fix would mainly let the check see a string const changing to or from an expression, plus one numeric const. The ADR promise and the noise defect matter more than the count.
- **Whether the ADR text conflicts.**
  - `:519` cuts the member *header* at "the `=` of a field initialiser". That is the header used for the key.
  - `:472` says the normalised text is "its tokens after its attribute lists". It does not say where a field's text ends. It only gives an explicit end for properties and indexers (their accessor list), and `:522` gives one for enum members (includes `= value`).
  - The code uses the header end for the field text as well. Nothing in the ADR requires that.
  - `:513` (numeric literals keep their text) and `:528` (only string constants unseen) both imply a numeric const's value is in its text.
- **Bugfix 0067** changed `MemberKey` for tuples in generic keys. The field path (`Named`, `:1902`) does not use the parameter-type code. No interaction expected.

### Design questions for the owner (raised, not ruled)

1. Does a field's text include `= value` for `const` fields only, or for every field?
   - All fields: changes to `static readonly` and instance initialisers fire, which is not API-relevant.
   - `const` only: matches the binary-break reasoning and the enum-member ruling in bugfix 0065.
2. Should a field's text always end with `;` whether or not it has an initialiser? This would remove the add/remove-initialiser noise.
3. Should multiple declarators be split into one key per declarator, or left as a known limitation?
4. ADR wording: add a field-text sentence next to `:472`/`:519`, like the enum one at `:522`.

### Where a falsifiable test would bite

A new fixture case, modelled on `enum-members` and `property-field-event-removed`, registered as a `Row(…, () => CaseCandidatesFailures(…))` in `.claude/commands/refactor/modules_api_diff_tests.cs` near `:96-97`. Its base and head would hold:

- `public const int Max = 5;` → `6`. Today this gives no candidate. Expected: one `member-signature-changed`.
- An ordinary field gaining an initialiser. Today this gives a noise candidate.
- Optionally, a multiple-declarator line.

## Confirmed Root Cause
**CONFIRMED.**

- `FindTerminator` (`.claude/commands/refactor/modules_api_diff.cs:1528-1555`) stops at the first depth-0 `{`, `;` or `=` (`:1545-1546`).
- `ReadMember` (`:1370-1389`) uses that one position for three things:
  - the end of the header, which is correct and matches ADR `:519`;
  - the end of the text (`:1378`);
  - whether to add `;`, which happens only when the terminator is `;` (`:1379`).
- `SkipBody` then throws the rest away: on `=` it calls `SkipPast(";")` (`:1574-1577`).
- Results:
  - A field's value never reaches `Text`/`Signature` (`:765`), so the comparison at `:959` cannot see a value change.
  - The text ends in `;` only when the field has no initialiser, which gives a false `member-signature-changed` when one is added or removed.
  - Each declaration statement yields one key, so multiple declarators are mis-keyed.
- The enum path (`ReadEnumMember`/`FindEnumMemberEnd`, `:1401-1428`) already reads `=value` into the text. It is the model for the fix.

## Evidence
- [x] **Code trace** (sub-agent, verified against the code):
  - `public const int Max = 5;`: `ReadModifiers` takes `public const` (`:1048`, `:1664-1674`), so the header is `[int, Max]`.
  - `Named` (`:1902-1906`) gives the key `field Max`. The text is `public const int Max`, with no `;` and no value, and the signature is `int Max` on both sides.
  - `MemberCandidates` (`:938-985`) then fires nothing.
  - Noise: base `public int X;` vs head `public int X` fires from the signature loop (`:956-963`).
- [x] **Red repro: run, not just predicted** (scratch repo, base = HEAD, head = working tree, the tool run directly, exit 0):

  | Change | Candidate today | Expected |
  | --- | --- | --- |
  | `const int Max = 5` → `6` | none | `member-signature-changed` |
  | `int Plain;` → `int Plain = 1;` | `member-signature-changed` (`public int Plain;` → `public int Plain`) | none |
  | `const int A = 1, B = 2;` → `const int A = 1;` | none (`B` never keyed) | `member-removed field B` |
  | `int C, D;` → `int D;` | `member-signature-changed field D` (`public int C, D;` → `public int D;`) | `member-removed field C` |
  | `const string Name = "a"` → `"b"` | none | none (ADR `:528`) |
  | `static readonly int Ro = 1` → `2` | none | none (not contract) |

## Scope Notes
- **Suggested fix ("let a field's text include its initialiser value"): PARTIAL.** It is the right direction, with these constraints:
  - **Where the text ends:** extend past the `=` to the depth-0 `;`, only for fields (and events, if `;` is normalised there) and only when the `=` is not `=>`. `=>` is lexed as `=` `>`, and `IsArrow` is at `:1526`. Without that gate, expression-bodied methods and properties would gain their bodies in the text.
  - **`SkipPast` is depth-aware** (`:1590-1602`), so `= () => { a; b; };` and `= new() { X = 1 };` end at the right `;`.
  - **Which fields include the value:** `const` only, checked with `modifiers.Contains("const")`. Including it for every field would make `static readonly` and instance initialiser edits fire.
  - **The `;` noise** needs its own rule: every field's text ends with `;`. The value fix alone leaves it.
  - **Splitting multiple declarators** needs a depth-0 `,` scan. In the type part it counts `<`/`>` too (`Dictionary<int, int> a, b;`). In an initialiser, `<` is an operator, so only `(`, `[` and `{` count.
  - **String consts stay unseen** (`="…"`, `IsLiteral` `:1710`), which is consistent with ADR `:528`.
- **Same cause, events:**
  - `public event EventHandler E = delegate {};` reads `public event EventHandler E`, with no `;`.
  - `public event Action A, B;` keys only `event B`.
- **`const` ↔ `static readonly`:** after the fix this gives both `member-modifiers-changed` and `member-signature-changed`. That is acceptable; the fixture README should say so.
- **Different causes, found while tracing (not fixed unless the owner says so):**
  1. **Interface static field without an initialiser:** `HasBody` is `false`, so adding `static int X;` to an interface gives a false `member-added-abstract` (`:767`, `:1436`).
  2. **Interface default implementation:** `int M();` → `int M() => 5;` flips the `;`, which gives a false `member-signature-changed`.
  3. **Field-like vs accessor events:** `event EventHandler E;` vs `event EventHandler E { add{} remove{} }` differ only by `;`, which gives a false `member-signature-changed`.
- **Impact in `src/`:** one numeric public const (`src/Paramore.Brighter.Outbox.Hosting/TimedOutboxStaleMessageMonitorOptions.cs:42`), and no one-line multiple-declarator consts.
- **Bugfix 0067:** no interaction (`Named` does not use `ParameterTypes`).

### Owner rulings (2026-12-05)

- **Diagnosis approved.**
- **Value rule:** a field's text includes `= value` for `const` fields only.
- **In scope, same cause:**
  - every field's text ends with `;`;
  - multiple declarators get one key each, with text made of modifiers, type, that declarator and `;`;
  - field-like events follow the same `;` and declarator rules.
- **In scope, different causes:**
  - an interface static field is not abstract;
  - an interface default implementation (`;` → body) is not a signature change;
  - a field-like event and an accessor event do not differ only by `;`.
- **Open when parked:** how a method's text ends and how an event's text ends. The owner asked whether the lexer was the right approach at all.

### Parked (2026-12-05)

The owner reopened C-8: the API diff script will parse with Roslyn's syntax API (`specs/0039-refactor-modules/requirements.md`, C-8 and NFR-8). No regression test or fix was written here. The rulings above are carried into the design ADR as required behaviour, and this record's Scope Notes and red repro give that ADR's fixture cases. Bugfixes 0069 (array parameter keys) and 0070 (tuple-first narrowing) fold into the same rewrite.

## Regression Test
_(left blank — filled by /bugfix:test)_

## Fix
_(left blank — filled by /bugfix:fix)_
