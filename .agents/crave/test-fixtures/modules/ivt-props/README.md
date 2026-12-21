# ivt-props fixture

Project and props files are tracked as `*.csproj.fixture` and `Directory.Build.props.fixture`; the test
script materialises the tree under `.work/tests/` with the suffix removed.

## Counted source files

| File | Counted for | Why |
| --- | --- | --- |
| `src/M/Widget.cs` | M | the word `InternalsVisibleTo` in a string literal, which is not an attribute |

## Props files

| File | Holds |
| --- | --- |
| `Directory.Build.props` | an `InternalsVisibleTo` item on line 3 |
| `tests/Directory.Build.props` | the same item inside an XML comment, which is not an element |

## Hand-computed expectations

| Path | Line | Form |
| --- | --- | --- |
| `Directory.Build.props` | 3 | `msbuild-item` |

`totals.internals_visible_to` is 1.
