# candidates fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed. Two groups of files are not tracked: the hub modules' types and the
pinning test files. The test script generates them into the materialised tree, because 404 and 398
one-line declarations and twenty near-identical test files are arithmetic, not reading matter. Every
other file listed below is tracked.

## Hub modules (`hub-module`)

H1, H2 and H3 have a tracked project file. H1 and H2 hold no tracked source file: every type they
declare is generated. H3's three public classes are tracked.

| Module | Referenced by | Ca | Public | Internal | Raw `% public` | Recorded `percent_public` | Candidate |
| --- | --- | --- | --- | --- | --- | --- | --- |
| H1 | K01 to K10 | 10 | 323 | 81 | 79.95 | `80.0` | yes, on the `>= 80.0` boundary |
| H2 | K01 to K10 | 10 | 318 | 80 | 79.90 | `79.9` | no |
| H3 | K01 to K09 | 9 | 3 | 0 | 100 | `100.0` | no, Ca is below 10 |
| NoTypes | K01 to K10 | 10 | 0 | 0 | none | `null` | no, a null value never qualifies |

H1: 323 + 81 = 404 types, 323 / 404 = 79.950 raw, which rounds away from zero to `80.0`.
H2: 318 + 80 = 398 types, 318 / 398 = 79.899 raw, which rounds to `79.9`.
H3: Ca 9, and every type is public.

The generated files are the only types in H1 and H2, and each declares the namespace of its module
(`Acme.Candidates.H1`, `Acme.Candidates.H2`), which the K modules' `using` directives name:

| Generated file | Content |
| --- | --- |
| `src/H1/PublicTypes.cs` | 323 one-line `public class` declarations |
| `src/H1/InternalTypes.cs` | 81 one-line `internal class` declarations |
| `src/H2/PublicTypes.cs` | 318 one-line `public class` declarations |
| `src/H2/InternalTypes.cs` | 80 one-line `internal class` declarations |

K01 to K10 each have one tracked file with `using` directives of the hub namespaces and of
`Acme.Candidates.NoTypes`, so each of their edges to a hub is used. K10 omits H3, which gives H3 a Ca of
9. The K modules are referenced by nothing, so none of them is a hub. `NoTypes` declares a namespace and
no type, so its `percent_public` is `null`.

K01 also declares the generic `Box<T>` in `src/K01/Box.cs`, whose identity carries a backtick, so the
record's raw text holds a literal backtick.

## Public by necessity (`public-by-necessity`)

All in `src/Necessity/Types.cs`.

| Type | Doc comment | Result |
| --- | --- | --- |
| `TypeDocumented` | `Internal <b>use</b>   only.` on the type | candidate, once tags are removed and whitespace is collapsed |
| `MemberDocumented` | `NOT intended for direct   application use.` on a member | candidate, case ignored |
| `InternalDocumented` | `Internal use only.` | not public, absent |
| `OrdinaryComment` | an ordinary `//` comment holding the phrase | absent |
| `PlainDocumented` | a doc comment without a phrase | absent |

## Inheritance seams (`inheritance-seam`)

All classes are public, abstract and in `src/Seam/`. The hooks are `protected virtual` members.

| Class | Hooks | Deriving modules | Result |
| --- | --- | --- | --- |
| `Acme.Candidates.Seam.Wide` | 10 | `Deriver` | candidate, on the `>= 10` boundary |
| `Acme.Candidates.Seam.Narrow` | 9 | `Deriver` | absent, one hook short |
| `Acme.Candidates.Seam.Lonely` | 10 | none | absent, no deriving module |

## Test pinning (`test-pinning`)

The tracked part is `src/Pinning/Types.cs` and the project files `tests/Pin.Tests.A` and
`tests/Pin.Tests.B`, each referencing `Pinning`. No test file is tracked.

| Class | Base list | Test files constructing it | Result |
| --- | --- | --- | --- |
| `Pinned20` | `IAmAPinnedThing` | 20 | candidate, `count` 20, `test_projects` `[Pin.Tests.A, Pin.Tests.B]` |
| `Pinned19` | `IAmAnOtherThing` | 19 | absent, one file short |
| `Unpinned20` | `PlainBase` | 20 | absent, no `IAmA` or `IAmAn` base |

The 20-file class is `Pinned20`, and the 19-file class is `Pinned19`. The script generates 20 test files,
`NN` from `01` to `20`:

| Generated file | Constructs |
| --- | --- |
| `tests/Pin.Tests.A/PinTests{NN}.cs`, `NN` 01 to 10 | `Pinned20` and `Unpinned20`; `Pinned19` too, in each of the 10 |
| `tests/Pin.Tests.B/PinTests{NN}.cs`, `NN` 11 to 20 | `Pinned20` and `Unpinned20`; `Pinned19` too, in 11 to 19 only |

So `Pinned20` and `Unpinned20` are constructed in all 20 files, and `Pinned19` in the first 19.

## Spurious references (`spurious-reference`, rules U1 to U4)

`Target` (`src/Target/Types.cs`) declares namespace `Acme.Candidates.Target`, public `Widget` and
`MarkerAttribute`, and three internal types. It has Ca 12 but is 40% public, so it is not a hub.
Every module below references `Target`, and each has one tracked source file.

| Module | What its code holds | Result |
| --- | --- | --- |
| `S` | `Target`'s namespace and types only in comments and a string literal | candidate `S->Target` |
| `UsingStatement` | a `using (...)` statement, which is not a directive | candidate |
| `PrefixOnly` | `using Acme.Candidates;`, a prefix of `Target`'s namespace and not its name | candidate |
| `OwnNamespace` | `namespace Acme.Candidates.OwnNamespace.Widget;`, which is not a use of `Widget` | candidate |
| `UsesUsing` | `using Acme.Candidates.Target;` (U1) | absent |
| `UsesGlobal` | `global using Acme.Candidates.Target;` (U1) | absent |
| `UsesStatic` | `using static Acme.Candidates.Target;` (U1) | absent |
| `UsesAlias` | `using T = Acme.Candidates.Target;` (U1) | absent |
| `UsesQualified` | `global::Acme.Candidates.Target.Hidden1` in code (U2) | absent |
| `UsesSimple` | the identifier `Widget` (U3) | absent |
| `UsesAttribute` | `[Marker]` for `MarkerAttribute` (U3) | absent |
| `UsesShared` | `namespace Acme.Candidates.Target;` (U4) | absent |

`Deriver` (see seams) and the K modules also hold edges, and each uses its target through a `using`
directive or a base-class name, so none is a candidate.

## Duplicated modules (`duplicated-module`)

`N` and `N.V2` pair. `N.Vx` does not, because `x` is not a digit, so `N.Vx` gives no candidate.

Hand count of `differing_lines` for `N` and `N.V2`. Trailing whitespace is trimmed, blank lines are
dropped, a paired path counts the multiset symmetric difference of its lines, and an unpaired path counts
every non-blank line.

| Path | Kind | Count | Why |
| --- | --- | --- | --- |
| `Shared.cs` | paired | 5 | `N` only: `Edited() => 2`, `Extra()`, and one of its two `Twice()` lines. `N.V2` only: `Edited() => 3` and `Added()`. A trailing-whitespace difference on `Kept()` and extra blank lines do not count |
| `Sub/Inner.cs` | paired | 0 | the two files differ in blank lines only |
| `OnlyN.cs` | unpaired, `N` | 6 | six non-blank lines |
| `OnlyV2.cs` | unpaired, `N.V2` | 4 | four non-blank lines |
| `Old/Thing.cs` | unpaired, `N` | 4 | the same file name in another directory does not pair |
| `New/Thing.cs` | unpaired, `N.V2` | 4 | four non-blank lines |

`differing_lines` is 5 + 0 + 6 + 4 + 4 + 4 = 23.
