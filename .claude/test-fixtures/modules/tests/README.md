# tests fixture

Project files are tracked as `*.csproj.fixture`; the test script materialises the tree under
`.work/tests/` with the suffix removed.

## Counted source files

| File | Counted for | Why |
| --- | --- | --- |
| `src/Core/CommandProcessor.cs` | Core | a `public class CommandProcessor`, arity 0 |
| `src/Core/OutboxProducerMediator.cs` | Core | a `public class OutboxProducerMediator<TMessage, TTransaction>`, arity 2 |
| `src/Core/Factory.cs` | Core | constructs both classes, but it is a `src/` file, so it is not counted |
| `tests/Core.Tests/PlainTests.cs` | Core.Tests | `new CommandProcessor()` |
| `tests/Core.Tests/SpacedTests.cs` | Core.Tests | `new CommandProcessor ()` with a space, and `new OutboxProducerMediator<A, B>()` |
| `tests/Core.Tests/RepeatedTests.cs` | Core.Tests | `new CommandProcessor()` twice, which counts the file once, and `new OutboxProducerMediator<int, string>()` |

## Hand count

| Identity | Files | Count |
| --- | --- | --- |
| `Acme.CommandProcessor` | `tests/Core.Tests/PlainTests.cs`, `tests/Core.Tests/RepeatedTests.cs`, `tests/Core.Tests/SpacedTests.cs` | 3 |
| `Acme.OutboxProducerMediator`2` | `tests/Core.Tests/RepeatedTests.cs`, `tests/Core.Tests/SpacedTests.cs` | 2 |

`src/Core/Factory.cs` constructs both classes and contributes nothing to either count.
