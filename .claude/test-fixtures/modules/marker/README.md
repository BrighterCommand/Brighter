# marker fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed.

## Counted source files

| File | Counted for | Why |
| --- | --- | --- |
| `src/M/Forms.cs` | M | in M's directory; declares `Plain`, `Qualified`, `Suffixed`, `GlobalQualified` and `Combined` in `Acme.Marker` |
| `src/M/Split.A.cs` | M | in M's directory; `public partial class Split`, no attribute |
| `src/M/Split.B.cs` | M | in M's directory; `public partial class Split`, carrying the marker |

## Hand-computed expectations

Every type in module `M` has `"marked":true`.

| Type | Form | `marked` |
| --- | --- | --- |
| `Plain` | `[EditorBrowsable(EditorBrowsableState.Never)]` | true |
| `Qualified` | `[System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]` | true |
| `Suffixed` | `[EditorBrowsableAttribute(EditorBrowsableState.Never)]` | true |
| `GlobalQualified` | `[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]` | true |
| `Combined` | `[Serializable, EditorBrowsable(EditorBrowsableState.Never)]` | true |
| `Split` | marker on the second partial declaration only | true |

## Non-marker cases (module `N`)

| File | Counted for | Why |
| --- | --- | --- |
| `src/N/NonForms.cs` | N | in N's directory; declares `Advanced`, `Always`, `LineCommented`, `BlockCommented` and `MemberOnly` in `Acme.Marker.Other` |

Every type in module `N` has `"marked":false`.

| Type | Form | `marked` |
| --- | --- | --- |
| `Advanced` | `[EditorBrowsable(EditorBrowsableState.Advanced)]` | false |
| `Always` | `[EditorBrowsable(EditorBrowsableState.Always)]` | false |
| `LineCommented` | `// [EditorBrowsable(EditorBrowsableState.Never)]` before the type | false |
| `BlockCommented` | `/* [EditorBrowsable(EditorBrowsableState.Never)] */` before the type | false |
| `MemberOnly` | the marker on a method inside the type, none on the type | false |
