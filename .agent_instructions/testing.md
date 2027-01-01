# Testing

## TDD Style

<!-- crave:begin tdd-gate -->
**Always use `/tdd:test-first <behaviour>` to write a new test.** Do not write a test file by hand
and go on to the implementation.

- Red: write a failing test. **Stop and ask for approval.** The user reviews the test in their
  IDE, not in the CLI output. Do not run it further or start the implementation until they approve.
- Green: write the least code that makes the test pass.
- Refactor: improve the design, with the tests green.

This holds for integration tests too. Where the behaviour already exists, take the
characterisation route `/tdd:test-first` describes (RED observed through a named mutation). There
is no test-after.

The approval gate is **armed by default**. Only a deliberate, recorded and scoped gear shift that
the user makes with `/spec:gear` disarms it. Never disarm it by assumption, because a note in a
scratch file says so, or because the tasks look repetitive.
<!-- crave:end tdd-gate -->

<!-- crave:begin tdd-style -->
- A test is an executable specification of one behaviour. The trigger for a new test is a new
  behaviour, not a new method; the next test is the most obvious step towards the requirement.
- Couple tests to behaviour, not to implementation: it must be possible to refactor without
  breaking a test. The sections below follow from this.
- Write only the code a test needs, and no speculative code. Writing the test first is what gives
  you that scope control, and it pushes the design towards usable, self-describing types.
- Name test methods `When_[condition]_should_[expected_behavior]`, and the file after the method:
  `When_[condition]_should_[expected_behavior].cs`.
- Name test classes `[Behavior]Tests`, for example `OrderTotalCalculationTests`. `When_` is for
  methods and files only, never classes.
- Prefer one test case per file. Where tests share complex set-up, put them in one file named after
  the happy-path test, in a class named for the shared behaviour.
- Use Arrange/Act/Assert, marked with `//Arrange`, `//Act` and `//Assert` comments. Shared Arrange
  code goes in the test class's constructor or the framework's per-test setup hook.
- Assume tests run in parallel, including tests in the same class: some frameworks do this by
  default. Never share mutable state between tests. A test that touches process-wide state (a
  static, an environment variable, a global logger or clock) uses the framework's opt-out from
  parallel runs.
- Use Evident Data: make the state that decides the outcome stand out, and hide the rest behind a
  Test Data Builder if it is noisy.
<!-- crave:end tdd-style -->

- Write developer tests using TUnit: `[Test]` methods and `await Assert.That(...)` assertions.
- TUnit runs only the tests a class declares itself. Put `[InheritsTests]` on a class that takes its
  tests from a base class, or they are silently left out of the run.
- Examples of test class names: `PipelineValidatorErrorAggregationTests`,
  `CommandProcessorPostBoxBulkClearAsyncTests`.

### The review gear

<!-- crave:begin review-gear -->
Whether the approval gate fires is a **gear**: `review-before` (armed, the default) or
`review-after` (RED is still proved first; the tests are reviewed as a batch afterwards).

- The gear belongs to one spec, is recorded in `specs/{spec}/.current-gear` and is shifted only
  with `/spec:gear`. `/spec:implement` honours it, task by task.
- A standalone `/tdd:test-first` or `/bugfix:test` is always gated.
- A missing or unreadable gear, or a task outside the gear's scope, means `review-before`. If in
  doubt, the gate is armed.
<!-- crave:end review-gear -->

In Brighter, these conventions hold in both gears: naming, a test case per file where practical,
TestDoubles one class per file, a distinct request type per new test double, new closed generics
registered with the test project's logging `Initializer.cs`, no mocks for isolation, `InMemory*` for
I/O.

## Test Scope and Isolation

<!-- crave:begin test-scope -->
- A module is an assembly. Test it through its exports: public members of public types. Do not test
  private members or internal types directly; the behaviour that led to them covers them.
- Keep a module's surface narrow: do not export something only to test it. *Narrow and deep*
  below says when widening is legitimate.
- A failing developer test implicates the most recent edit. Isolation is between modules, not
  between classes: inside the module under test, use the real classes (see *Test Doubles*).
<!-- crave:end test-scope -->

### Narrow and deep — and when widening the surface is legitimate

<!-- crave:begin narrow-and-deep -->
- The goal is a module that is **narrow and deep**: a small surface hiding substantial behaviour.
  The rules here and in *No InternalsVisibleTo* forbid one thing: **coupling a test to the module's
  implementation details**.
- So "do not export to test" is conditional. Before widening, ask whether a path through the
  module's existing exports reaches the behaviour. If one does, test through it. If none does,
  widen **honestly**: make it public, and record what was widened and why, in the ADR or the PR.
- **Having to widen is a design signal.** The module's contract may be missing a name for something
  it already depends on. A widening other callers would want is a real term of the contract. One
  that only a test could want is a smell: the design is wrong somewhere else, and the export hides
  it. Check after the fact: if nothing but a test ever calls it, revisit it.
<!-- crave:end narrow-and-deep -->

## Tests Exercise the Production Path

<!-- crave:begin production-path -->
- **A test that drives a path production never takes has no value.** It pins an implementation
  instead of protecting behaviour, and makes removing that implementation look like a regression.
- Where a public seam can be reached in more than one way, reach it the way production does, with
  the collaborators production supplies, obtained the way production obtains them. A hand-rolled
  stand-in for something the framework always provides tests a configuration no user has.
- **When a design change removes a path only tests were exercising, move the tests onto the
  production path; do not keep the path so that the tests keep passing.** The moved tests must
  assert the same property. If it can no longer be asserted there, that is a finding about the
  design, not a reason to keep the old path.
<!-- crave:end production-path -->

## No InternalsVisibleTo

<!-- crave:begin no-internals-visible-to -->
- **Never use `InternalsVisibleTo` to reach internal types from tests.** It makes `internal` a lie:
  `internal` promises a member can be refactored freely because every dependency on it is inside
  the module, and a test in another assembly breaks that promise. If a type must be reached from
  outside, make it public and record the widening (see *Narrow and deep*).
- Internal types emerge through refactoring: implement the behaviour in the public type first, then
  extract internal helpers as complexity grows. The tests through the public type cover them.
<!-- crave:end no-internals-visible-to -->

## Exploratory Tests for Implementation Details

<!-- crave:begin exploratory-tests -->
- The one sanctioned exception to testing only exports, and a temporary one: while developing an
  algorithm, you may make its class public and test it directly to explore it.
- Once you are confident, make the class `internal` and delete the exploratory tests. The tests
  on the public types that use it now cover it. Never leave exploratory tests behind.
<!-- crave:end exploratory-tests -->

## Test Doubles

<!-- crave:begin test-doubles -->
- **A unit is a module.** A test may replace a type with a test double only when that type belongs
  to **another** module: it is a port of that module. Never use a double for a type in the module
  under test; inside the module, use the real classes.
- An integration test then replaces the double with the other module itself, and proves the two
  work together.
- I/O usually has its concrete implementation in another module (a transport, a store), so I/O is
  the usual thing to double. Doubling it also keeps the module's tests fast and free of shared
  fixtures.
- A double is injected through the module's public API, so the type it replaces is public. Never
  add an injection point only to isolate classes within one module.
- Prefer, in order: an in-memory implementation good enough for production use (name it
  `InMemory*`, and look for an existing one first), then a fake, then a mock.
- Test an adapter or integration (a transport, a store, a DI container) with a suite that uses the
  real dependency, in a test assembly of its own. The module's other tests then run without that
  dependency, and each suite shows what it needs to run.
<!-- crave:end test-doubles -->

- Use fakes or mocks for I/O for testing core libraries such as Paramore.Brighter or Paramore.Brighter.ServiceActivator
  - See [ADR 0023](../docs/adr/0023-reactor-and-nonblocking-io.md) for advice on how to replace I/O.
  - You should look at using an in-memory substitute if testing core functionality that can use a range of alternative I/O. For example you can use an in-memory substitute such as InMemoryMessageProducer or InMemoryOutbox.
  - The suites for messaging gateways (transports), outboxes and inboxes are in test assemblies that need a broker or database to run.

### Waiting for background work

<!-- crave:begin waiting-for-background-work -->
Do not wait for background work with a fixed `Thread.Sleep` or `Task.Delay`: it slows fast runs and
can expire too early on a busy machine. Wait for a signal from the operation the test cares about.

To make a one-shot signal, wrap the in-memory dependency the operation uses. Give the wrapper a
`TaskCompletionSource` created with `TaskCreationOptions.RunContinuationsAsynchronously`; delegate
to the wrapped dependency, then call `TrySetResult()`. Expose a bounded wait, such as
`_released.Task.WaitAsync(TimeSpan.FromSeconds(5))`, so an early signal stays observable and a
missing one fails the test at the timeout.
<!-- crave:end waiting-for-background-work -->

In timed outbox archiver tests, pass a fresh `SignallingLock` to the archiver. The archiver
releases the lock in a `finally` block after the archive attempt. Await the first release,
then check that the expected message reached the archive. [Archiver test example](../tests/Paramore.Brighter.Core.Tests/Archiving/When_archiving_with_async_only_outbox_should_call_async_archive.cs)

```csharp
var distributedLock = new SignallingLock();
var timedArchiver = new TimedOutboxArchiver<Message, CommittableTransaction>(archiver, distributedLock, options);

using var cts = new CancellationTokenSource();
await timedArchiver.StartAsync(cts.Token);
await distributedLock.WhenReleasedAsync();
await timedArchiver.StopAsync(cts.Token);

await Assert.That(archiveProvider.ArchivedMessages).Contains(new KeyValuePair<string, Message>(message.Id, message));
```

The `SignallingLock` wraps the lock in this way: [SignallingLock implementation](../tests/Paramore.Brighter.Core.Tests/Archiving/TestDoubles/SignallingLock.cs)

For in-memory message-pump tests, create a `DrainSignal` and pass `drain.Observe(consumer)` to
the channel. After queuing the messages and starting the pump, await `drain.WhenDrainedAsync(topic, pumpTask)`.
It returns when a receive started after the wait finds the topic empty, or when the supplied
pump task ends. Then assert the expected processing outcome. [Message-pump test example](../tests/Paramore.Brighter.Core.Tests/MessageDispatch/Proactor/When_a_command_handler_throws_unhandled_exception_Then_message_is_acked_async.cs)

## Integration Tests

- When testing messaging gateways (Kafka, RabbitMQ, etc.) or databases, use Docker for test infrastructure
- Docker Compose files for test infrastructure are located in the solution root (e.g., `docker-compose-kafka.yaml`)
- Integration tests that require middleware should:
  - Be in separate test assemblies (e.g., `Paramore.Brighter.Kafka.Tests`)
  - Use docker-compose to spin up required infrastructure
  - Test actual integration with the middleware, not mocked behavior

### Hand-written tests that use a generated pump must share its configuration's `NotInParallel` key

The generated `ConformanceDeferredPump` (one per provider configuration, under that configuration's
`Generated/` folder) keeps its dispatch count, requeue count and `HandledCount` log in **static**
counters. Every test that uses it calls `ConformanceDeferredPump.ResetDispatchCount()` in its
constructor, and that clears the counters for **every** message, not only the test's own.

TUnit runs all tests in parallel by default, including tests in the same class. So if two tests using
the same pump run at once, one test's reset wipes the other's in-flight counts. The failures are intermittent and
look like wrong counts (e.g. "Expected 0, Actual 1").

- The generated tests are already safe. Each `test-configuration.json` sets a `CollectionName` for
  every configuration, and the templates emit it as `[NotInParallel("<CollectionName>")]` on every
  generated test class. Tests that share a `NotInParallel` key run one at a time.
- **A hand-written test that uses a generated pump must use the same key.** Put
  `[NotInParallel("<CollectionName>")]` on the class, with the `CollectionName` of the configuration
  whose pump it imports. For example, a test using
  `Paramore.Brighter.AWS.Tests.MessagingGateway.SqsStandard.ConformanceDeferredPump` takes
  `[NotInParallel("SqsStandard")]`.
- Do not "fix" the race by removing the reset from a test or template. The reset is part of the
  spec 0037 harness contract (task 3.2) and a generator test enforces it.
- Before you accept a new test of this kind, run the full suite for the project more than once.
  This race does not show up in a filtered run.

### RabbitMQ: run each suite against the broker version it targets

The two RabbitMQ suites do not target the same broker, and pointing one at the other's version
produces a wall of red that is not a regression.

- **`RMQ.Async` runs on 4.2 and 4.3+.** `RmqSubscription.isDurable` defaults to `true` there (#4355),
  so a default subscription declares a queue 4.3 accepts.
- **`RMQ.Sync` runs on 4.2 only.** It targets the RabbitMQ 3.x line through `RabbitMQ.Client` 6.x, so
  its `isDurable` default is deliberately still `false`. RabbitMQ **4.3 removed transient
  non-exclusive queues**, so on a 4.3+ broker every queue declaration is rejected with
  `INTERNAL_ERROR - Feature 'transient_nonexcl_queues' is deprecated`. Measured against 4.3.5:
  **46 failed / 35 passed / 3 skipped**. This applies to the package, not just its tests — a default
  subscription from `Paramore.Brighter.MessagingGateway.RMQ.Sync` is rejected by 4.3+ too.

`docker-compose-rmq.yaml` is pinned to 4.2 for this reason and CI uses it, so `rabbitmq-sync-ci` is
green. **Check the broker version before reading a local RabbitMQ failure** — `docker ps` will show
an unrelated 4.3 container holding 5672 on a developer machine. Do not "fix" the `isDurable: false`
sites in `Paramore.Brighter.RMQ.Sync.Tests` to make a 4.3 run pass; they match the product default
the package deliberately keeps.

### Backend parity

The database backends must behave the same: MSSQL, PostgreSQL, MySQL, SQLite, Spanner and DynamoDB.
`/spec:review` and `/bugfix:fix` read this list.

- A change to one backend (a new safety check, a migration, a query) needs the same change, and the
  same test, in the others. If MSSQL gets a new safety check and PostgreSQL does not, that is a
  finding.
- Identifier case differs between them: PostgreSQL folds unquoted identifiers to lowercase, Spanner
  is strict, and the others vary. Compare column names (as in the `V1Columns` lists) with the
  `StringComparer` each backend needs.
- An integration test that touches a database runs against a real one. A mocked database once hid
  how a migration really behaved, so a mocked database in such a test is a High or Critical review
  finding.
