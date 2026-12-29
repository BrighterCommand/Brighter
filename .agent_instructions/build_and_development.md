# Build and Development Commands

## Building the Solution

```bash
# Build entire solution
dotnet build Brighter.slnx

# Build specific project
dotnet build src/Paramore.Brighter/Paramore.Brighter.csproj

# Build in Release mode
dotnet build Brighter.slnx -c Release
```

## Running Tests

The tests use TUnit, and `global.json` selects Microsoft.Testing.Platform as the `dotnet test`
runner. Name the project with `--project` and filter with `--treenode-filter`. VSTest options such as
`--filter` and `--logger` are rejected.

```bash
# Run all tests
dotnet test --solution Brighter.slnx

# Run tests for specific project
dotnet test --project tests/Paramore.Brighter.Core.Tests/

# Run on one target framework
dotnet test --project tests/Paramore.Brighter.Core.Tests/ -f net10.0

# Run tests with coverage
dotnet test --project tests/Paramore.Brighter.Core.Tests/ --coverage

# Run one test method, or every method that matches a pattern
dotnet test --project tests/Paramore.Brighter.Core.Tests/ --treenode-filter "/*/*/*/When_Handling_A_Command*"

# Run one test class
dotnet test --project tests/Paramore.Brighter.Core.Tests/ --treenode-filter "/*/*/CommandProcessorSendTests/*"

# Filter on properties, such as Category
dotnet test --project tests/Paramore.Brighter.RMQ.Async.Tests/ --treenode-filter "/*/*/*/*[(Fragile!=CI)&(Requires!=Docker-mTLS)]"

# List the tests a filter selects without running them
dotnet test --project tests/Paramore.Brighter.Core.Tests/ --treenode-filter "/*/*/CommandProcessorSendTests/*" --list-tests
```

The filter's four segments are `/<assembly>/<namespace>/<class>/<method>`. `*` is a wildcard, and
property conditions go in square brackets after the last segment, each in parentheses when combined
with `&` or `|`. A filter that matches no tests fails the run with exit code 8.

## Docker Development Environment

```bash
# Start all infrastructure services
docker-compose up -d --build --scale redis-slave=2 --scale redis-sentinel=3

# Start specific services for testing
docker-compose -f docker-compose-rabbitmq.yaml up -d
docker-compose -f docker-compose-mysql.yaml up -d
docker-compose -f docker-compose-postgres.yaml up -d
```

## Merge train

`/pr:merge-train` reads this section.

- **Ready label:** `3 - Done`.
- **Merge method:** merge commit (`gh pr merge --merge`). `master` has a merge queue, which also
  merges with merge commits.
- **Combined build and tests:** build the solution, then run the suites that need no brokers,
  databases or cloud services. These are the suites CI's `build` and `memory` jobs run.

```bash
dotnet build Brighter.slnx
dotnet test --project tests/Paramore.Brighter.Core.Tests/ -f net10.0 --treenode-filter "/*/*/*/*[Fragile!=CI]"
dotnet test --project tests/Paramore.Brighter.Extensions.Tests/ -f net10.0
dotnet test --project tests/Paramore.Brighter.Extensions.AspNetCore.Tests/ -f net10.0
dotnet test --project tests/Paramore.Brighter.Transforms.Adaptors.Tests/ -f net10.0
dotnet test --project tests/Paramore.Brighter.BoxProvisioning.Tests/ -f net10.0
dotnet test --project tests/Paramore.Brighter.InMemory.Tests/ -f net10.0 --treenode-filter "/*/*/*/*[Fragile!=CI]"
```
