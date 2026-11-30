# faults fixture

| Project | Fault | Hand-computed expectation |
| --- | --- | --- |
| `src/A` | references `src/B` | cycle A↔B |
| `src/B` | references `src/A`, and `..\Gone\Gone.csproj` (missing) | cycle A↔B; missing-target fault |
| `src/C` | references `$(Foo)\X.csproj` | unresolvable-reference fault |
| `src/D` | malformed XML | unparseable-project fault |
