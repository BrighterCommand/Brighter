# Project Structure

- `src/Paramore.Brighter/` - Core framework
- `src/Paramore.Brighter.ServiceActivator/` - Message pump infrastructure  
- `src/Paramore.Brighter.MessagingGateway.*/` - Transport implementations (RMQ, AWS SQS, Kafka, etc.)
- `src/Paramore.Brighter.Outbox.*/` - Persistence implementations for outbox pattern
- `src/Paramore.Brighter.Extensions.*/` - DI container integrations
- `tests/` - Test suites organized by component
- Generated tests: the outbox and messaging gateway suites under each test project's `Generated/`
  folder come from the Liquid templates in `tools/Paramore.Brighter.Test.Generator/`. Never edit
  them by hand; see [generated_tests.md](generated_tests.md).

## Testing Framework

- **Test Framework**: xUnit with FakeItEasy for mocking
- **Test Patterns**: BDD-style naming (`When_X_Then_Y`)
- **Infrastructure**: Docker Compose for integration tests

## Package Management

- Uses Central Package Management via `Directory.Packages.props`
- Multi-targeting: .NET 10.0 and .NET 11.0, with .NET Standard 2.0 or .NET Framework where a package supports it
- Global tools: MinVer for versioning, SourceLink for debugging