# faults fixture

| Project | Fault | Hand-computed expectation |
| --- | --- | --- |
| `src/A` | references `src/B` | cycle A↔B |
| `src/B` | references `src/A`, `..\Gone\Gone.csproj` (missing, line 7), `..\a\A.csproj` (case mismatch, line 8) and `..\..\..\Out\Out.csproj` (leaves the root, line 9) | cycle A↔B; three unresolved faults |
| `src/C` | references `$(Foo)\X.csproj` | unresolvable-reference fault |
| `src/D` | malformed XML | unparseable-project fault |
