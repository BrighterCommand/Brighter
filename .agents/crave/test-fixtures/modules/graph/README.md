# graph fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed.

| Project | References | Hand-computed expectation |
| --- | --- | --- |
| `src/A` | `..\B\B.csproj`, `../B/B.csproj` (same target, two spellings), `..\C\C.csproj` under a conditional `ItemGroup` | edges to B (once) and C |
| `src/B` | `..\C\C.csproj`, `..\..\tests\A.Tests\A.Tests.csproj` | edge to C; the test-project reference is not a module edge |
| `src/C` | `..\..\tools\X\X.csproj` (exists, outside `src/` and `tests/`) | no module edge |
| `src/D` | none | isolated |
| `tests/A.Tests` | `..\..\src\A\A.csproj` | test project of A |
