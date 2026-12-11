# ivt fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed.

## Counted source files

| File | Counted for | Why |
| --- | --- | --- |
| `src/M/AssemblyInfo.cs` | M | `[assembly: InternalsVisibleTo("M.Tests")]` on line 3 |
| `src/M/Widget.cs` | M | a doc comment that mentions `InternalsVisibleTo`, which is not code |

## Hand-computed expectations

| Path | Line | Form |
| --- | --- | --- |
| `src/M/AssemblyInfo.cs` | 3 | `attribute` |
| `src/M/M.csproj` | 3 | `msbuild-item` |

`totals.internals_visible_to` is 2.
