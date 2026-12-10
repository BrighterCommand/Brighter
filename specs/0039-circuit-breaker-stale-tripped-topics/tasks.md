# Tasks: 0039 - Circuit breaker stale tripped topics (#4628)

**Spec**: `specs/0039-circuit-breaker-stale-tripped-topics/requirements.md`
**ADR**: `docs/adr/0089-distributed-outbox-circuit-breaker.md` (Accepted) for Phases 1 and 2, and `docs/adr/0093-trip-stores-for-every-outbox.md` (Accepted, amends ADR 0089) for Phase 3. Tasks implement the ADRs. They do not re-design them.

This list follows ADR 0089's *Implementation Approach* steps 1-16 for Phases 1 and 2, and ADR 0093's *Implementation Approach* steps 1-22 (its phases A to G) for Phase 3. **Phase 1** (ADR 0089 steps 1-5) puts a time limit on `InMemoryOutboxCircuitBreaker`. It touches only core and **merges as its own PR**. **Phase 2** (ADR 0089 steps 6-16) adds the distributed breaker, the trip stores, the async roles, sweeper refresh, health signals, SQL stores with provisioning, real-database tests and the documentation. **Phase 3** (ADR 0093 steps 1-22) gives each of the six outbox backends that lack one (Sqlite, Spanner, MongoDb, DynamoDB, DynamoDB V4, Firestore) a trip store. Each store lives in its outbox's package and is provisioned by that outbox's existing route. Phase 3 also replaces hand-written store contract tests with one generated suite. Phase 3a proves that suite on MsSql, PostgreSql and MySql before any new store relies on it. Phase 3 ends with an audit that fails the build when an outbox has no store, then the ADR 0089 amendments, the release notes and the Docs list. Phases 1 and 2 are complete and do not change.

Conventions:
- **Tags** (the label `/spec:implement` and `/spec:ralph-implement` dispatch on):
  - `TEST + IMPLEMENT`: use `/tdd:test-first`; the ⛔ gate applies; the test must be RED before any production code exists.
  - `CHARACTERISE`: use `/tdd:test-first`; the ⛔ gate applies. The test is expected to be **green on arrival** because earlier tasks already deliver the behaviour. Each such task names a 🔁 RED mutation. Apply it to *production* code (never the test), check the test fails **on the assertion the task is about**, revert, check green, and run the full suite. Commit the test alone as `test:`. The mutation is never committed. A `CHARACTERISE` test that is RED on arrival is simply RED: the behaviour is missing, so continue as `TEST + IMPLEMENT` and add the minimum production code that the task's *Depends on* tasks should have delivered, saying so in the commit. A `TEST + IMPLEMENT` test that is green on arrival, or a `CHARACTERISE` mutation that fails some other way, is a **stop and ask** (`ralph-implement` returns `ALREADY_COMPLETE` or `FAILED` for the owner to review) (`.agent_instructions/testing.md`, *When a new test passes on first run*).
  - `STRUCTURAL`: no behaviour change. Use `/refactor:tidy-first`. Commit as `refactor:` / `test:`.
  - `PROJECT`: project or package wiring, build and verification steps. Commit as `chore:`.
  - `DOC`: ADR notes, release notes and the Docs list. Commit as `docs:`.
- Production code in a `TEST + IMPLEMENT` task is limited to what that task's test requires. Behaviour that a later test specifies is added by that later task, not early.
- One deliberate exception to the rule above: a multi-topic store write applies its topics in ordinal topic order (T2.57-T2.59a, the SQL stores; the in-memory store of T2.8 holds one lock and needs no order), because the ADR forbids any other order (deadlock avoidance) and no single-write contract test can fail on it. T2.60 pins that order for the SQL stores with a named 🔁 RED mutation and the real-database deadlock tests.
- STRUCTURAL tasks: the named suites must be green before and after.
- `tasks.md` is amended during implementation when a refactoring or a review shows the task list is wrong; the owner approves each amendment (2026-11-07, after the Phase 2h smells review), and the commit that makes it says so.
- Commit shape for a behavioural task: a `feat:` (or `test:`) commit for the code, then a separate `docs:` commit that ticks the box in this file.
- Production trip stores are tested only against a real database or the backend's official emulator, never a mock.
  - **Phases 1-2**: the MsSql, PostgreSql and MySql stores were tested by hand-written per-store files, one file per case, with a setup-only base class. The in-memory store's cases are in `Core.Tests` (Phase 2b).
  - **Phase 3**: the store contract is a **generated suite** (ADR 0035, NFR-10, ADR 0093 *How the suite is generated and enforced*). The Liquid templates in `tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics` render one case per contract property into each outbox test project. Each project's `test-configuration.json` has a `TrippedTopicStore` entry, or named `TrippedTopicStores` entries, one per trip table, not one per outbox variant. A hand-written provider class implements the generated `IAmATrippedTopicStoreProvider`.
  - Generated files are never hand-edited. A failing generated case is fixed in one of three ways: in the template (only in Phase 3a, while the suite is proven on the three existing stores), in the store, or by a gap mark naming a tracked issue. A gap mark renders the case as `[Fact(Skip = "Deferred: #n ...")]`, as `OutstandingCountAgeGap` does.
  - To regenerate, build the generator and then run `./generate-test.sh`, or follow `.agent_instructions/generated_tests.md` *How to Modify Generated Tests* for one project.
  - Backend-specific cases stay hand-written, one file per case, in that backend's project under `CircuitBreaker/`: deadlock, abort or busy retry, purge, provisioning, missing table, TTL, per-row bounds and unsafe names.
  - The in-memory store's cases in `Core.Tests` stay, because no outbox project renders the in-memory store.
- Phase 3 `CHARACTERISE` tasks whose test is a generated case (Phase 3a) commit the template, the regenerated files and the provider, and nothing in `src`. Their 🔁 RED mutation is applied to a store, never to the template.
- Exception to the ordinal-order note above, for Phase 3: Sqlite and Spanner inherit the order from `RelationDatabaseTrippedTopicStore`. The MongoDb, DynamoDB (V3 and V4) and Firestore stores apply topics in ordinal order because ADR 0093 requires it. Each makes one atomic operation per topic, or per 500 topics on Firestore. No contract test can fail on the order, and T3.45, T3.61, T3.71 and T3.76 state it.
- Phase 3 test infrastructure (NFR-12; run with `/test-infra:run-tests`):
  - Sqlite runs in-process over a temporary file, never `:memory:`.
  - MsSql, PostgreSql, MySql, MongoDb and DynamoDB run in containers. DynamoDB Local serves both V3 and V4.
  - Firestore runs against Google Cloud. In CI it runs only on pushes and on pull requests that are not from forks.
  - Spanner trip tests run **locally against the Spanner emulator only** (`./setup-spanner-emulator.sh`), as the Spanner outbox tests do. CI's GCP job excludes `Category=Spanner` (`.github/workflows/ci.yml:872`), and Phase 3 adds no CI job. Any change to the Spanner store or to `RelationDatabaseTrippedTopicStore` is run against the emulator before it merges.
  - Each new test carries its project's existing `Category`, so the CI job that already runs that backend runs it. A case that cannot run in CI is skipped with the reason, never deleted.

## Dependency and phase overview

```
Phase 1 (core only, own PR)
  T1.1 (structural) -> T1.2 (option) -> T1.4 (expiry) -> T1.3, T1.5..T1.12 (copy of D, count, re-trip, Reset cause, concurrency, default)
  -> T1.13 (stale-trip sweep) -> T1.14, T1.14a (release note, ADR notes) -> T1.15 PR BOUNDARY (merge before Phase 2)

Phase 2 (starts only after T1.15 has merged)
  2a T2.1 (structural)            -> 2b T2.2..T2.8 (options, store contract)
  -> 2c T2.9..T2.24 incl. T2.16a (breaker view, coalesced writes, announcements, elapsed time)
  -> 2d T2.25..T2.38 (T2.37 retired) incl. T2.28a, T2.30a, T2.30b (timeouts, fallback, recovery, failure telemetry)
  -> 2e T2.39..T2.48 incl. T2.39a, T2.39c, T2.39d, T2.43a (mediator uses async role)
  -> 2f T2.49..T2.51 (sweeper refresh) -> 2g T2.52..T2.56 incl. T2.55a, T2.56a, T2.56b (health signals)
  -> 2h T2.57..T2.60 (SQL stores incl. T2.57a/b..T2.59a/b, the shared base T2.59c..T2.59e and T2.60a-c, real DBs; T2.60d-k split the read into EndExpiredAsync and ReadLiveAsync, before T2.60) -> 2i T2.61..T2.65 (provisioning)
  -> 2j T2.66..T2.67 (real-DB acceptance) -> 2k T2.68..T2.69 (dependency guard, verification)
  -> 2l T2.70..T2.72 (ADR notes, release notes, Docs list)

Phase 3 (ADR 0093; after Phase 2; 3a must complete before any new store relies on the suite; 3b-3f each depend on 3a and run in ADR order)
  3a T3.1 (test helpers) -> T3.2..T3.5 (generator: one entry, named entries, none, plan and audit)
     -> T3.6 (SQL providers and entries) -> T3.7..T3.13 (seven generated cases, CHARACTERISE on MsSql, PostgreSql, MySql)
     -> T3.14 (gap marks), T3.15 (generated_tests.md) -> T3.16 (3a verification) -> T3.17..T3.19 (retire duplicates per backend)
  3b T3.20 (SQLite >= 3.35 check), T3.21 (share the cancellation guard) -> T3.22 (Sqlite store, generated suite)
     -> T3.23, T3.23a..T3.29 (no blocking, wait behind an abandoned call, busy snapshot, held lock, two processes, purge, names, missing table) -> T3.30, T3.31 (provisioning) -> T3.32
  3c T3.33, T3.34 (emulator and parameter checks) [-> T3.34a only if T3.34 finds a quirk] -> T3.35 (Spanner store, generated suite)
     -> T3.36..T3.39 (ABORTED, purge, names, missing table) -> T3.40 (provisioning) -> T3.41 (local emulator run)
  3d T3.42 (configuration), T3.43, T3.44 (collection resolution) -> T3.45 (MongoDb store, generated suite)
     -> T3.46..T3.58 (validation, TTL minimum and index, rule-2 expiry, changed TTL, claim, revive, racing writes, purge, missing collection, CreateIfNotExists) -> T3.59
  3e T3.60 (DynamoDB Local check) -> T3.61 (V3 store, generated suite) -> T3.61a (a lost end is skipped), T3.62..T3.70 (names, TTL, expiry, no TTL, P pages, missing table, purge)
     -> T3.71 (V4 store, same suite) -> T3.72, T3.73 (V4 parity) -> T3.74
  3f T3.75 (configuration) -> T3.76 (Firestore store, generated suite) -> T3.76a, T3.76b (ABORTED retry, 500-topic write batches) -> T3.77..T3.87 (validation, TTL, '/', explicit null, 501 rows, expiry, purge) -> T3.88
  3g T3.89 (remove gap marks), T3.90 (retirement check) -> T3.91, T3.92 (audit) -> T3.93..T3.95 (ADR 0089, release notes, Docs list) -> T3.96 (verification)
  3i T3.105, T3.106 (DynamoDB V3, V4), T3.107 -> T3.108 (MongoDb), T3.109 -> T3.110 (Spanner) -> T3.111 (ADR 0093) -> T3.112 (verification)
```

---

## Phase 1 - Time-bound the in-memory breaker

### Phase 1a - Structural preparation of the in-memory breaker

- [x] **STRUCTURAL: T1.1 - Make in-memory trip entries immutable and inject a clock, with no behaviour change**
  - **USE COMMAND**: `/refactor:tidy-first make InMemoryOutboxCircuitBreaker entries immutable records with reference equality holding count and timestamp, add a trailing optional TimeProvider, replace AddOrUpdate decrement with TryUpdate retry, compare entries by reference on conditional remove`
  - Change:
    - `InMemoryOutboxCircuitBreaker.cs:44-53`: add a trailing `TimeProvider? timeProvider = null` parameter, defaulting to `TimeProvider.System`.
    - Change the dictionary value from `int` to a private sealed record (as ADR 0089 says) that overrides `Equals(Entry?)` to `ReferenceEquals` and `GetHashCode` to `RuntimeHelpers.GetHashCode`, because `TryUpdate` and the conditional remove compare with the default comparer and a record's default is value equality. It holds the remaining count and a `GetTimestamp()` value. Every trip creates a new instance.
    - A decrement replaces the entry through `TryUpdate(key, entry with count - 1, observedEntry)` and retries if that fails. It has no add branch, so it replaces `AddOrUpdate` at `:75`, and a key that another thread removed is never added back.
    - The conditional remove at `:81-98` compares entries by reference (the record's overridden equality), so a stale decrement or remove cannot hit a fresh trip with an equal count and timestamp.
    - No D check and no Reset handling here: D arrives in T1.2, and T1.4, T1.7, T1.8 and T1.9 add the expiry behaviour with their tests.
    - Leave the read of `CooldownCount` at each trip unchanged.
  - Green before and after: all of `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/` (including `When_cooldown_runs_concurrently_should_be_atomic.cs` and `When_Cooldown_On_TrippedTopic.cs`), `Sweeping/`, `Observability/Metrics/` and `Confirmation/`.
  - Covers: NFR-1 (constructor source compatible), NFR-5, NFR-8 (groundwork), FR-2.5 (D half). ADR step 1.
  - Depends on: none
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:44-53,:75,:81-98,:104`. ADR 0089 *Phase 1: an in-memory trip ends by count or by time* and *`InMemoryOutboxCircuitBreaker`*. ADR 0028.

### Phase 1b - Maximum trip duration option

- [x] **TEST + IMPLEMENT: T1.2 - The in-memory breaker rejects an out-of-range maximum trip duration and defaults to 5 minutes**
  - **USE COMMAND**: `/tdd:test-first when the maximum trip duration is out of range should reject the in-memory breaker at construction`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_the_maximum_trip_duration_is_out_of_range_should_reject_the_breaker.cs`
  - Test should verify:
    - `TimeSpan.Zero`, -1 s, `Timeout.InfiniteTimeSpan`, `TimeSpan.MaxValue` and 24 h + 1 ms each throw `ArgumentOutOfRangeException` from `new InMemoryOutboxCircuitBreaker(options)`.
    - 1 ms and exactly 24 h are accepted.
    - A default `OutboxCircuitBreakerOptions` has `MaximumTripDuration` = 5 minutes and `CooldownCount` = 10, unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `public TimeSpan MaximumTripDuration { get; set; } = TimeSpan.FromMinutes(5);` beside `CooldownCount` at `OutboxCircuitBreakerOptions.cs:37`.
    - Validate the range in the `InMemoryOutboxCircuitBreaker` constructor. The in-memory breaker validates D only.
  - Covers: FR-2, FR-2.1 (D), FR-2.2, FR-2.3, AC-6 (D half). ADR step 2. OQ-2, OQ-10 (D name).
  - Depends on: T1.1
  - References: `src/Paramore.Brighter/CircuitBreaker/OutboxCircuitBreakerOptions.cs:37`. ADR 0089 *`OutboxCircuitBreakerOptions`* and *Why 5 minutes for D*.

### Phase 1c - Expiry and the Reset cause

- [x] **TEST + IMPLEMENT: T1.4 - An in-memory trip ends at exactly D with no cooldown or sweep**
  - **USE COMMAND**: `/tdd:test-first when a tripped topic reaches the maximum trip duration with no cooldown should no longer be listed`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_a_trip_reaches_the_maximum_trip_duration_without_cooldown_should_no_longer_be_listed.cs`
  - Test should verify:
    - `CooldownCount = 10`, D = 5 min, `FakeTimeProvider`. `orders` is tripped at t = 0 and `CoolDown` is never called.
    - `TrippedTopics` contains `orders` at t = 4 min 59.999 s.
    - It is empty at exactly t = 5 min and at t = 10 min.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add D as a readonly field copied from the options in the constructor.
    - Add an expiry pass at the head of `TrippedTopics` (`:58`) only. The pass removes every entry whose `GetElapsedTime(entry.Timestamp) >= D`, using the conditional remove by reference, and `TrippedTopics` never lists an ended entry, even when another thread wins the remove.
    - Leave `CoolDown` and `TripTopic` without an expiry pass. T1.9 and T1.8 add them with the tests that need them.
  - Covers: FR-1, FR-1.2, FR-1.3, NFR-6 (D half), AC-1.
  - Depends on: T1.2
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:58`. ADR 0089 Phase 1 table, row 1. ADR step 3.

- [x] **CHARACTERISE: T1.3 - The in-memory breaker copies D at construction and keeps reading CooldownCount at each trip**
  - **USE COMMAND**: `/tdd:test-first when the options change after the in-memory breaker is built should keep the maximum trip duration it was built with`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_the_options_change_after_construction_should_keep_the_maximum_trip_duration_it_was_built_with.cs`
  - Test should verify:
    - Build with D = 5 min, then set `options.MaximumTripDuration` = 1 min. A trip at t = 0 is still listed at t = 4 min 59 s and has ended at t = 5 min.
    - Changing `CooldownCount` after construction still affects the next trip, as it does today (NFR-1).
  - 🔁 RED mutation: read `options.MaximumTripDuration` at each expiry check instead of the value copied at construction. The test must fail on the "still listed at t = 4 min 59 s" assertion, because the trip now ends at 1 min. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T1.4 copies D into a readonly field at construction, and the per-trip read of `CooldownCount` is unchanged (T1.1). This test guards both.
  - Covers: FR-2.1 (read once), AC-6 (options-change clause, D), NFR-1.
  - Depends on: T1.4
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs`. ADR 0089 *Deliberate readings*: "`CooldownCount` stays live".

- [x] **CHARACTERISE: T1.5 - The cooldown count still ends a trip first when it is shorter than D**
  - **USE COMMAND**: `/tdd:test-first when the cooldown count runs out before the maximum trip duration should end the trip on the third cooldown`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_the_cooldown_count_runs_out_before_the_maximum_trip_duration_should_end_the_trip.cs`
  - Test should verify:
    - `CooldownCount = 2`, D = 5 min, and the clock never moves.
    - After 2 `CoolDown` calls `orders` is still listed. The 3rd call ends it.
  - 🔁 RED mutation: make the expiry pass also treat the count as expired at 0, so the trip ends on the 2nd cycle. The test must fail on the "still listed after 2 `CoolDown` calls" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The count rule is unchanged from today (the (N+1)th cycle ends the trip, through the `TryUpdate` decrement from T1.1). This test pins it next to D.
  - Covers: FR-1 (count limit unchanged), FR-2.3, AC-2.
  - Depends on: T1.4
  - References: `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/When_Cooldown_On_TrippedTopic.cs`. ADR 0089 Phase 1 table, row 2.

- [x] **CHARACTERISE: T1.6 - A re-trip restarts both the D clock and the cooldown count**
  - **USE COMMAND**: `/tdd:test-first when a tripped topic is re-tripped should restart both the maximum trip duration and the cooldown count`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_a_tripped_topic_is_re_tripped_should_restart_both_limits.cs`
  - Test should verify:
    - D = 5 min. Trip at t = 0, re-trip at t = 4 min. The topic is listed at t = 8 min 59 s and not listed at t = 9 min.
    - `CooldownCount = 2`. Trip, run 2 cycles, re-trip, run 2 more cycles: still listed. The 3rd cycle ends it.
  - 🔁 RED mutation: in `TripTopic` on a live entry, reuse the observed entry's timestamp and count instead of the fresh ones. The test must fail on the "listed at t = 8 min 59 s" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T1.1 makes every trip a fresh entry (`CooldownCount`, fresh timestamp), and T1.4 judges by that timestamp. This test pins the re-trip rule (Phase 1 table, row 4).
  - Covers: FR-1.1, AC-3.
  - Depends on: T1.4
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:104-120`.

- [x] **TEST + IMPLEMENT: T1.7 - A time-ended trip announces one Reset, from the first observing call, naming its cause**
  - **USE COMMAND**: `/tdd:test-first when a trip ends by maximum trip duration should announce exactly one reset from the first observing call naming the cause`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_a_trip_ends_by_maximum_trip_duration_should_announce_one_reset_naming_the_cause.cs`
  - Test should verify:
    - With a tracer and log capture: trip `orders`, move past D, read `TrippedTopics` 3 times and call `CoolDown` once.
    - Exactly one Reset span, one Information reset log and one `paramore.brighter.circuit_breaker.trips` increment with the Reset operation are produced, all by the first read.
    - The log names `maximum trip duration`.
    - A separate trip ended by cooldown produces one Reset whose log names `cooldown`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add a `{ResetCause}` placeholder to the Reset `LoggerMessage` (`:127-137`, message at `:135`).
    - The expiry pass in `TrippedTopics` announces the Reset of every entry it removes, with cause `maximum trip duration`. The decrement path in `CoolDown` announces with cause `cooldown`.
    - Update `When_a_tripped_topic_cools_down_should_log_information_and_export_a_reset_span.cs` (assertion near `:50`) to the new template in this task. This is the one intended change to an existing assertion (FR-1.4, NFR-1).
  - Covers: FR-1.4, FR-8.6 (in-memory), FR-7.2 (Reset log wording), AC-5 (parts 1-2).
  - Depends on: T1.4
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:127-137`. `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/When_a_tripped_topic_cools_down_should_log_information_and_export_a_reset_span.cs`. `docs/adr/0058-outbox-circuit-breaker-trip-logging.md`.

- [x] **TEST + IMPLEMENT: T1.8 - A TripTopic that first observes an ended trip announces the Reset before the Trip**
  - **USE COMMAND**: `/tdd:test-first when trip topic is the first call after a trip has ended should announce the reset before the trip`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_trip_topic_is_the_first_call_after_a_trip_ended_should_announce_reset_before_trip.cs`
  - Test should verify:
    - `orders` is past D and not yet observed. The next call, `TripTopic(orders)`, produces a Reset and then a Trip, not a ReTrip, in that order.
    - `orders` is past D and not yet observed. The next call, `TripTopic(invoices)`, produces the Reset of `orders` and then the Trip of `invoices`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the expiry pass to the head of `TripTopic` (`:104`), before it classifies the trip, so the Reset of an ended entry is announced first and the same topic then becomes a fresh entry announced as a Trip, not a ReTrip (Phase 1 table, row 3).
  - Covers: FR-1.4, AC-5 (parts 3-4).
  - Depends on: T1.7
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:104`.

- [x] **TEST + IMPLEMENT: T1.9 - When both limits have passed, the maximum trip duration is named as the cause**
  - **USE COMMAND**: `/tdd:test-first when the first call after the maximum trip duration would also run the cooldown count out should name the maximum trip duration`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_both_limits_pass_in_one_cooldown_should_name_the_maximum_trip_duration.cs`
  - Test should verify:
    - `CooldownCount = 1`, D = 5 min. `orders` is tripped at t = 0 and one `CoolDown` runs at t = 1 min.
    - The 2nd `CoolDown`, at t = 5 min, produces exactly one Reset, and it names the maximum trip duration.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the expiry pass to the head of `CoolDown` (`:66`), before any decrement, so the Reset names the maximum trip duration when D has passed.
  - Covers: FR-1.4, AC-5 (part 5).
  - Depends on: T1.8
  - References: ADR 0089 Phase 1 invariant: "Time wins when both limits have passed".

- [x] **CHARACTERISE: T1.10 - Concurrent calls at expiry produce exactly one Reset**
  - **USE COMMAND**: `/tdd:test-first when two cooldowns run concurrently at expiry should produce exactly one reset and never list the topic again`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_two_cooldowns_run_concurrently_at_expiry_should_produce_one_reset.cs`
  - Test should verify:
    - Over 1,000 repetitions, two parallel `CoolDown` calls at t = D produce exactly one Reset.
    - `TrippedTopics` never lists the topic afterwards.
  - 🔁 RED mutation: announce the Reset before attempting the conditional remove, so two racing `CoolDown` calls both announce. The test must fail on the "exactly one Reset" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T1.1 removes by reference and T1.7-T1.9 announce only when the remove succeeds. This test guards NFR-5 at expiry.
  - Covers: FR-1.4, NFR-5, NFR-8. ADR step 3 (concurrent-expiry test).
  - Depends on: T1.9
  - References: `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/When_cooldown_runs_concurrently_should_be_atomic.cs`.

- [x] **CHARACTERISE: T1.11 - A trip that races the call ending the topic is never lost (in-memory)**
  - **USE COMMAND**: `/tdd:test-first when a trip races the call that would end the topic should leave the topic tripped with its limits restarted`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_a_trip_races_the_ending_call_should_restart_the_cooldown_at_the_trip.cs`
  - Test should verify:
    - Before each repetition `orders` is tripped and cooled `CooldownCount` times (count 0), so the first `CoolDown` of the race ends it, and the race tasks start together on a barrier.
    - `CooldownCount = 2`, `FakeTimeProvider`. `TripTopic`, `CoolDown` and `TrippedTopics` run concurrently from many tasks, repeated 1,000 times. The race makes at most `CooldownCount` `CoolDown` calls after the racing trip.
    - No exception is thrown, the topic is still tripped, and no reader sees a half-updated state.
    - Exactly `CooldownCount` - k further `CoolDown` calls leave it listed, where k is the number of race `CoolDown` calls that completed after the trip. The next call removes it.
    - In a separate run, moving the clock to trip time + D removes it.
  - 🔁 RED mutation: replace the conditional remove by reference with `TryRemove(key)`, so the call that ends the topic can delete a fresh trip that raced it. The test must fail on the "the topic is still tripped after the race" assertion within its 1,000 repetitions. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The immutable entry, the no-add `TryUpdate` decrement and the remove by reference (T1.1) already deliver this. This test extends `When_cooldown_runs_concurrently_should_be_atomic` to the time limit.
  - Covers: NFR-5, NFR-8, AC-37 (in-memory half).
  - Depends on: T1.6, T1.10
  - References: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs`.

- [x] **CHARACTERISE: T1.12 - Default D leaves default single-instance sweeping unchanged**
  - **USE COMMAND**: `/tdd:test-first when every sweep obtains the lock on schedule with default options should exclude a tripped topic from exactly ten sweeps`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_sweeps_run_on_schedule_with_default_options_should_exclude_a_tripped_topic_from_exactly_ten_sweeps.cs`
  - Test should verify:
    - Default options, `FakeTimeProvider`, `TimerInterval` 5 s, every sweep obtains the lock and takes no time.
    - `orders` tripped at t = 0 is excluded from exactly 10 sweeps and included in the 11th.
  - 🔁 RED mutation: set the default `MaximumTripDuration` to 30 s, so D ends the trip early. The test must fail on the "excluded from exactly 10 sweeps" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T1.2-T1.4 deliver this. Adjust the default only if the test proves the margin wrong.
  - Covers: FR-2.2, FR-7.2, AC-7.
  - Depends on: T1.4
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/When_a_topic_trips_on_the_shared_breaker_should_report_it_until_cooldown_evicts_it.cs`. `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/SweepableOutbox.cs`.

### Phase 1d - Stale-trip sweep

- [x] **CHARACTERISE: T1.13 - An instance with a stale trip sweeps the topic once it obtains the lock**
  - **USE COMMAND**: `/tdd:test-first when an instance that held a trip without the lock obtains the lock after the maximum trip duration should sweep with no tripped topics`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_a_stale_trip_instance_obtains_the_lock_after_the_maximum_trip_duration_should_sweep_the_topic.cs`
  - Test should verify:
    - A `TimedOutboxSweeper` with a shared-singleton `InMemoryOutboxCircuitBreaker` (D = 5 min) and a lock double that withholds the lock.
    - `orders` is tripped at t = 0, the clock moves to t = 6 min, and the double then grants the lock.
    - That sweep calls `OutstandingMessagesAsync` with no tripped topics.
  - 🔁 RED mutation: change the expiry comparison to 2 × D in both the `TrippedTopics` and `CoolDown` passes (the sweep's `CoolDown` runs before its read of `TrippedTopics`, so a single pass is not enough). The test must fail on the "no tripped topics" assertion, because the trip is still live at t = 6 min. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T1.4 delivers this. This test proves it through a real sweeper (ADR step 4).
  - Covers: FR-1, FR-1.2, AC-4.
  - Depends on: T1.4
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/SwitchableDistributedLock.cs`, `HeldDistributedLock.cs`, `SweepableOutbox.cs`. `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs`. ADR step 4.

### Phase 1e - Phase 1 release note and PR boundary

- [x] **DOC: T1.14 - Check the Phase 1 release-note items in the existing marked section**
  - The section `### Circuit-broken topics no longer stay tripped for ever ...` with marker `<!-- spec: 0039-circuit-breaker-stale-tripped-topics -->` already exists under `## Master` in `release_notes.md` (from commit 7f650ff19). Check it against what Phase 1 ships. Do not rewrite it blindly.
  - It must state: `MaximumTripDuration`, its 5-minute default and the effect on existing `InMemoryOutboxCircuitBreaker` users (FR-7.2); that the Reset log names its cause; and the trailing optional `TimeProvider` constructor parameter.
  - The third breaking-change bullet joins the `InMemoryOutboxCircuitBreaker` and `TimedOutboxSweeper` constructors. Split it: Phase 1 keeps the in-memory constructor part only.
  - Because Phase 1 merges alone, adjust the section with `/spec:write_release_notes` so that every statement is true of what has merged. Hold back the Phase 2 claims (`DistributedOutboxCircuitBreaker`, request-path write, health changes, the `TimedOutboxSweeper` constructor and `BoxType` bullets) until T2.71.
  - Covers: FR-9.2 (Phase 1 items), FR-7.2. ADR step 5.
  - Depends on: T1.2, T1.9
  - References: `release_notes.md:3-17`.

- [x] **DOC: T1.14a - Amend ADRs 0028 and 0058 for the Phase 1 changes**
  - Add a short amendment note to the Status section of each ADR, pointing to ADR 0089 and naming only what Phase 1 changes:
    - `docs/adr/0028-support-circuit-breaking-of-topics.md`: an in-memory trip also ends at the maximum trip duration D, and the cooldown no longer has to advance on the lock holder's sweep to end a trip.
    - `docs/adr/0058-outbox-circuit-breaker-trip-logging.md`: the in-memory Reset log names its cause.
  - T2.70 extends these notes with the Phase 2 parts, and adds the notes for ADRs 0085 and 0086.
  - Covers: FR-9.1 (Phase 1 part), ADR step 16 (Phase 1 part). Amendments to 0028 and 0058.
  - Depends on: T1.7
  - References: `docs/adr/0089-distributed-outbox-circuit-breaker.md` (*Amends*).

- [x] **PROJECT: T1.15 - Phase 1 PR boundary: run Core.Tests Sweeping/Metrics/CircuitBreaker suites + AC-31 + AC-38 check, merge as own PR before starting Phase 2**
  - Run `tests/Paramore.Brighter.Core.Tests` filtered to `CircuitBreaker`, `Sweeping`, `Observability/Metrics` and `Confirmation`. All must be green.
  - AC-31: `ListedTopicsCircuitBreaker` and `ThrowingOutboxCircuitBreaker` are unchanged and compile, and every existing `new InMemoryOutboxCircuitBreaker(...)` call compiles unchanged. The only changed assertion is the Reset template (T1.7).
  - AC-38: compare `dotnet list package --include-transitive` for `src/Paramore.Brighter` with the previous release. No new package.
  - Confirm that Phase 1 changes no interface, no package graph and no health signal.
  - Open and merge the Phase 1 PR. **Phase 2 work starts only after this merge.**
  - Covers: AC-31, AC-38 (Phase 1), NFR-1, NFR-7. ADR "Phase 1 ends here". OQ-13.
  - Depends on: T1.1-T1.14a
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/ListedTopicsCircuitBreaker.cs`, `ThrowingOutboxCircuitBreaker.cs`.

---

## Phase 2 - Distributed circuit breaker

### Phase 2a - Thread a trip batch through dispatch

- [x] **STRUCTURAL: T2.1 - Add an optional trip-batch parameter to the dispatch methods, passing null everywhere**
  - **USE COMMAND**: `/refactor:tidy-first add a trailing IAmATripBatch? trips parameter to DispatchAsync and BulkDispatchAsync, pass null from every caller, route TripTopic through the batch when present, and add empty role interfaces`
  - Change:
    - `OutboxProducerMediator.cs`: give `DispatchAsync` (`:1257`) and `BulkDispatchAsync` (`:1152`) a trailing `IAmATripBatch? trips` parameter.
    - Pass `null` from every caller (`:486`, `:776`, `:780`).
    - The helper at `:1542-1546` calls `trips?.TripTopic` when a batch is present, and otherwise the breaker's `TripTopic`.
    - Add `IAmAnOutboxCircuitBreakerAsync`, `IAmATripBatch` and `IAmASharedOutboxCircuitBreaker`, with the members ADR 0089 specifies, and `TrippedTopicStoreStatus`, in `Paramore.Brighter.CircuitBreaker`, as declarations only: nothing implements them yet, and T2.9 adds the implementing class with stubs. `IAmAnOutboxCircuitBreaker` is not touched.
  - Green before and after: `Core.Tests` `CircuitBreaker/`, `Sweeping/`, `Confirmation/`, `CommandProcessors/Clear/`, `CommandProcessors/Post/`, `Observability/Metrics/`.
  - Covers: NFR-1, OQ-7 (role names). ADR step 6.
  - Depends on: T1.15
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:486,:776,:780,:1152,:1257,:1542-1546`. `src/Paramore.Brighter/CircuitBreaker/IAmAnOutboxCircuitBreaker.cs`.

### Phase 2b - Options and the trip-store contract

- [x] **PROJECT: T2.2 - Give the SQL test projects what the trip store tests need**
  - Each store's tests are plain test files, one case per file with its assertions written out. The in-memory store's are in `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed`, and T2.57-T2.59b repeat the same cases in the MSSQL, PostgresSQL and MySQL test projects. There is no abstract contract class (owner decision, 2026-11-07: obvious tests over shared ones). Each SQL test project has a setup-only base class, added by its first store task, that creates the trip table from `GetDDL` and drops it after each test.
  - Add what T2.66 and T2.67 need and these projects lack, with versions in `Directory.Packages.props`: `Microsoft.Extensions.TimeProvider.Testing` to `Paramore.Brighter.MSSQL.Tests` and `Paramore.Brighter.MySQL.Tests` (PostgresSQL.Tests has it), and the OpenTelemetry packages the telemetry assertions use (`OpenTelemetry`, `OpenTelemetry.Exporter.InMemory`) to `Paramore.Brighter.MySQL.Tests`. Add the same two OpenTelemetry packages to `Paramore.Brighter.MSSQL.Tests` and `Paramore.Brighter.PostgresSQL.Tests` if they are missing.
  - Build the test solution to confirm the new package references cause no conflicts.
  - Covers: ADR step 7 (the SQL stores run the same cases as the in-memory store), ADR step 15.
  - Depends on: T2.1
  - References: `tests/Paramore.Brighter.Core.Tests/Paramore.Brighter.Core.Tests.csproj`.

- [x] **TEST + IMPLEMENT: T2.3 - The options expose the distributed defaults: C = 50 s, leeway zero, store timeout 2 s**
  - **USE COMMAND**: `/tdd:test-first when outbox circuit breaker options are created should default cooldown duration to fifty seconds, clock skew leeway to zero and store timeout to two seconds`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_outbox_circuit_breaker_options_are_created_should_default_the_distributed_durations.cs`
  - Test should verify:
    - `CooldownDuration` == 50 s, `ClockSkewLeeway` == `TimeSpan.Zero`, `StoreTimeout` == 2 s.
    - `CooldownCount` and `MaximumTripDuration` are unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the three properties to `OutboxCircuitBreakerOptions.cs`. Validation belongs to the distributed breaker (T2.9).
  - Covers: FR-2, FR-2.4, NFR-3 (configurable), OQ-4, OQ-6, OQ-10.
  - Depends on: T2.1
  - References: `src/Paramore.Brighter/CircuitBreaker/OutboxCircuitBreakerOptions.cs`. ADR 0089 options table and *Why 2 seconds for the store timeout*.

- [x] **TEST + IMPLEMENT: T2.4 - The trip store keeps the later stamp and returns the prior one**
  - **USE COMMAND**: `/tdd:test-first when a trip is written to the store should keep the later stamp and return the prior stamp`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs`
  - Test should verify:
    - First write: `PriorTripTime` is null, `StoredTripTime` equals the written stamp, `LeftEnded` is false.
    - A later write returns the old stamp as prior and stores the later stamp.
    - An earlier write returns the stored stamp as prior and leaves the stored stamp unchanged.
    - `ReadAsync` returns the row in `Live`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `IAmATrippedTopicStore`, `TopicTrip`, `TripWriteResult`, `TrippedTopicStoreRead` and `InMemoryTrippedTopicStore` (one lock) in `src/Paramore.Brighter/CircuitBreaker/`, with the signatures in ADR 0089 *`IAmATrippedTopicStore`*.
  - Covers: FR-3.8, FR-7.4 (in-memory store), OQ-9 (later-of upsert). ADR step 7.
  - Depends on: T2.2, T2.3
  - References: ADR 0089 *`IAmATrippedTopicStore`* and *The trip table and the SQL stores*.

- [x] **CHARACTERISE: T2.5 - A microsecond-truncated stamp reads back equal**
  - **USE COMMAND**: `/tdd:test-first when a stamp truncated to whole microseconds is written should read back equal`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_microsecond_stamp_is_written_should_read_back_equal.cs`
  - Test should verify:
    - A stamp with sub-microsecond ticks, truncated as the breaker takes it, comes back from `ReadAsync` and `WriteAsync` exactly equal (`TripTime`, `StoredTripTime`).
  - 🔁 RED mutation: round the stamp to whole milliseconds in `InMemoryTrippedTopicStore.WriteAsync`. The test must fail on the equality assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The in-memory store stores the value unchanged, so this test only pins the behaviour the SQL stores must meet (T2.57-T2.59b). The shared stamp-truncation helper is added by T2.10.
  - Covers: NFR-6 (stamp stored unchanged). ADR *Terms*: Stamp. ADR step 7.
  - Depends on: T2.4
  - References: ADR 0089 *Terms*.

- [x] **TEST + IMPLEMENT: T2.6 - A read marks ended rows and gives each one to exactly one caller, never deleting**
  - **USE COMMAND**: `/tdd:test-first when many readers read an ended row concurrently should return it as ended to exactly one caller`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_trips_have_run_out_should_end_each_row_and_return_it_to_exactly_one_caller.cs`
  - Test should verify:
    - Over 1,000 repetitions of parallel `ReadAsync(now, tripLength)`, a row stamped at or before `now - tripLength` appears in `Ended` for exactly one caller and in no caller's `Live`.
    - A row stamped after the cutoff stays in `Live`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `ReadAsync`, mark ended (set `EndedAt = now`), return the marked rows, then return the unmarked rows.
  - Covers: FR-4.4, OQ-9, NFR-5. ADR step 7.
  - Depends on: T2.4
  - References: ADR 0089 *How a read ends trips*. Alternative 15 (no `DELETE`).

- [x] **TEST + IMPLEMENT: T2.7 - A write over an ended row revives it only with a later stamp**
  - **USE COMMAND**: `/tdd:test-first when a trip is written over an ended row should revive it only with a later stamp and otherwise leave it ended`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs`
  - Test should verify:
    - A row marked ended by `ReadAsync` (T2.6), then written with an equal or earlier stamp: `LeftEnded` is true, prior is null, and the row is not in `Live`.
    - Written with a later stamp: `LeftEnded` is false, prior is null, and the row is in `Live` with the new stamp, so the marked row was never deleted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Apply the `EndedAt` and prior rules from the SQL table to the in-memory store's write, over a row that T2.6's read has marked.
  - Covers: FR-3.8, FR-4.4, NFR-5.
  - Depends on: T2.6
  - References: ADR 0089 *How a read ends trips* (re-trip race paragraph).

- [x] **TEST + IMPLEMENT: T2.8 - A store write rejects duplicate topics and is all-or-nothing**
  - **USE COMMAND**: `/tdd:test-first when a write contains the same topic twice should reject it with argument exception and change nothing`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_write_repeats_a_topic_should_reject_it_and_change_nothing.cs`
  - Test should verify:
    - `WriteAsync([orders, invoices, orders])` throws `ArgumentException`, and no topic is stored.
    - A valid multi-topic write returns one result per topic.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Validate distinct topics, then apply all topics under one lock.
  - Covers: FR-3.7 (one batched write), NFR-2. ADR step 7.
  - Depends on: T2.4
  - References: ADR 0089 *`IAmATrippedTopicStore`* (error conditions).

### Phase 2c - Distributed breaker view and coalesced writes

- [x] **TEST + IMPLEMENT: T2.9 - The distributed breaker validates C, the leeway and the store timeout at construction**
  - **USE COMMAND**: `/tdd:test-first when the distributed breaker is built with an out of range duration should throw argument out of range`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_distributed_breaker_is_built_with_an_out_of_range_duration_should_throw.cs`
  - Test should verify:
    - C rejects Zero, -1 s, `Timeout.InfiniteTimeSpan`, `TimeSpan.MaxValue` and 24 h + 1 ms, and accepts 1 ms and 24 h.
    - The leeway rejects negative values and values over 24 h, and accepts zero and exactly 24 h.
    - `StoreTimeout` rejects Zero, -1 s, `Timeout.InfiniteTimeSpan`, `TimeSpan.MaxValue`, 999 ms and 60 s + 1 ms, and accepts 1 s and 60 s.
    - A null store throws `ArgumentNullException`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `DistributedOutboxCircuitBreaker(IAmATrippedTopicStore store, OutboxCircuitBreakerOptions? options = null, IAmABrighterTracer? tracer = null, InstrumentationOptions instrumentationOptions = InstrumentationOptions.All, TimeProvider? timeProvider = null)` implementing the three roles. Members whose behaviour a later task's test drives are `throw new NotImplementedException()` stubs until that task: `TripTopic` and `TrippedTopics` (T2.10), `BeginTripBatch` (T2.12), `ReadTrippedTopicsAsync` (T2.19), `StoreStatus` (T2.25) and `StartRefresh` (T2.29). `CoolDown` is an empty body. A stub is replaced only by its named task, never early.
    - Copy C, the leeway and `StoreTimeout` at construction.
  - Covers: FR-2.1 (C, leeway, store timeout), FR-2.5 (C half), AC-6 (distributed half). ADR step 8 (validation slice).
  - Depends on: T2.3, T2.4
  - References: ADR 0089 *`DistributedOutboxCircuitBreaker`* and the options table.

- [x] **TEST + IMPLEMENT: T2.10 - A sync trip updates the view at once and never waits on the store**
  - **USE COMMAND**: `/tdd:test-first when a synchronous callback trips a topic while the store blocks should return at once and list the topic`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_synchronous_trip_happens_while_the_store_blocks_should_return_at_once_and_list_the_topic.cs`
  - Test should verify:
    - With a store double that blocks for ever, sync `TripTopic(orders)` returns within 1 s and `TrippedTopics` lists `orders` immediately.
    - The write is attempted off the calling thread.
    - Sync `TrippedTopics` makes no store call and announces nothing.
    - The stamp is the breaker clock's `GetUtcNow()`, truncated to microseconds.
    - Changing the options object after construction has no effect on the breaker: with C changed from 50 s to 10 s afterwards, `orders` is still listed at t = 49.9 s.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard the view and the fallback fields with a private lock that is never held across I/O.
    - Sync `TripTopic` updates the view and records a pending write per topic, started through `Task.Run` when none is in flight.
    - `TrippedTopics` filters the view by `now - stamp < tripLength`, where the trip length is C + `ClockSkewLeeway`, computed once and used by every judgement that a trip has ended (view, `ReadAsync` cutoff, write-over-ended). With the default leeway of zero it equals C.
  - Covers: FR-3, FR-3.6, FR-3.7 (sync callbacks), FR-4.4 (sync `TrippedTopics` never touches the store), NFR-3 (callback never waits), NFR-6, NFR-8, AC-30 (part 1).
  - Depends on: T2.9
  - References: ADR 0089 *`DistributedOutboxCircuitBreaker`* member table.

- [x] **TEST + IMPLEMENT: T2.11 - A burst of callbacks keeps at most one pending and one in-flight write per topic**
  - **USE COMMAND**: `/tdd:test-first when ten thousand callbacks trip a topic while its write is in flight should keep one pending write holding the latest stamp and write it afterwards`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_many_callbacks_trip_a_topic_during_an_in_flight_write_should_keep_one_pending_write.cs`
  - Test should verify:
    - 10,000 sync trips of `orders` while the store blocks leave at most one pending write (plus the one in flight), and the pending write holds the latest stamp.
    - When the in-flight write is released, its continuation starts the pending write, and the store ends with the latest stamp.
    - The same rule applies to trips from the async confirmation callback path.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Keep a per-topic pending stamp and in-flight flag. The continuation of a write starts that topic's pending write.
    - Leave the confirmation callbacks at `OutboxProducerMediator.cs:946` and `:1040` on the sync `TripTopic`.
  - Covers: FR-3.7 (synchronous callbacks, which paths use which rule), NFR-2, AC-30 (part 2). ADR step 8 (AC-30 burst slice).
  - Depends on: T2.10
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:946,:1040`. `tests/Paramore.Brighter.Core.Tests/Confirmation/When_concurrent_same_topic_confirmations_fail_should_not_lose_trips.cs`.

- [x] **TEST + IMPLEMENT: T2.12 - A trip batch writes each distinct topic once, in one store operation**
  - **USE COMMAND**: `/tdd:test-first when a trip batch collects many failures should write each distinct topic once in one store operation`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_trip_batch_collects_many_failures_should_write_each_topic_once.cs`
  - Test should verify:
    - With a counting store double, 100 batch trips of `orders` give exactly 1 topic entry written, with the latest stamp.
    - Trips across 50 topics give exactly 50 entries in 1 store operation.
    - A second `WriteAsync` does nothing.
    - A batch with no trips makes no store call.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `BeginTripBatch` returns a batch whose `TripTopic` updates the view at once and keeps the latest stamp per topic.
    - `WriteAsync` (no token) issues one `store.WriteAsync` for the distinct topics, and none when the batch holds no trips.
  - Covers: FR-3.7 (dispatch calls, cost of coalescing), FR-3.6, NFR-2, AC-36 (write parts). OQ-7.
  - Depends on: T2.10
  - References: ADR 0089 *`IAmAnOutboxCircuitBreakerAsync` and `IAmATripBatch`* and *Why one batched write*.

- [x] **CHARACTERISE: T2.13 - A batch trip shows in the view at once, and reaches the store only at the end of the call**
  - **USE COMMAND**: `/tdd:test-first when a topic is tripped mid batch should list it at once and write it to the store only when the batch is written`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_topic_is_tripped_mid_batch_should_list_it_at_once_and_write_it_at_the_end.cs`
  - Test should verify:
    - After `batch.TripTopic(orders)`, `TrippedTopics` lists `orders` and the store holds nothing.
    - After `WriteAsync`, the store holds `orders`.
  - 🔁 RED mutation: make the batch's `TripTopic` call `store.WriteAsync` at once. The test must fail on the "store holds nothing" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.12 makes the batch update the view at once and write only in `WriteAsync`. This test pins FR-3.7 (mid-call).
  - Covers: FR-3.1 (visible to the tripping instance first), FR-3.7 (mid-call), AC-40 (breaker half; the mediator half is T2.45).
  - Depends on: T2.12
  - References: ADR 0089 Phase 2 sequence diagram.

- [x] **TEST + IMPLEMENT: T2.14 - Writes landing out of order keep the later stamp, announce a ReTrip, and the writer's view takes the stored stamp**
  - **USE COMMAND**: `/tdd:test-first when an earlier stamped write lands after a later one should keep the later stamp, announce a retrip and move the writer's view to the stored stamp`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_an_earlier_stamped_write_lands_after_a_later_one_should_keep_the_later_stamp.cs`
  - Test should verify:
    - C = 50 s, ordered-apply store double, A stamps `orders` at 10 s and B at 30 s, both through a trip batch (`BeginTripBatch`), and B's write is applied first. The sync `TripTopic` path is T2.16a's.
    - The stored stamp is 30 s, and A's view takes 30 s when its write completes.
    - `orders` is listed on both until t = 79.9 s and not at t = 80 s.
    - A's write is announced as a ReTrip and B's as a Trip.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In the batch `WriteAsync` completion, classify per ADR *How a write is announced* rows 3 and 5, and set the view stamp to `StoredTripTime`. Do not yet apply this to the sync `TripTopic` write (T2.16a does).
  - Covers: FR-3.3 (classification at write completion), FR-3.8, NFR-6, AC-42 (part 1).
  - Depends on: T2.12
  - References: ADR 0089 *How a write is announced*.

- [x] **TEST + IMPLEMENT: T2.15 - A write whose stamp has already run out is not issued and is dropped silently**
  - **USE COMMAND**: `/tdd:test-first when a write's stamp is a trip length or more before the writer's clock should not issue it and drop the topic silently`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_write_stamp_has_already_run_out_should_not_write_and_drop_the_topic_silently.cs`
  - Test should verify:
    - A batch trip stamped t = 0, with the clock at t = 50 s when the batch's `WriteAsync` runs, leaves the store unchanged.
    - No Trip, ReTrip or Reset is produced, and the topic leaves the view.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Filter stale trips (row 1) before the store call.
  - Covers: FR-3.8 (stale write), AC-42 (part 2).
  - Depends on: T2.14
  - References: ADR 0089 *How a write is announced*, row 1.

- [x] **TEST + IMPLEMENT: T2.16 - A write over an ended but unmarked row announces Reset then Trip, by the writer only**
  - **USE COMMAND**: `/tdd:test-first when a later write lands over an ended but unmarked row should have the writer announce one reset then one trip`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_later_write_lands_over_an_ended_unmarked_row_should_announce_reset_then_trip.cs`
  - Test should verify:
    - C = 50 s and a stored entry stamped t = 0 that is not marked ended. A batch write stamped t = 60 s makes the writer produce one Reset and then one Trip. Another breaker over the same store that makes no call produces neither; cross-instance Reset uniqueness is T2.20's.
    - A write that leaves the row ended (row 6) announces nothing and drops the topic from the view.
    - Row 4/5 pre-check: when the stored stamp in the answer has already run out, the writer drops the topic and announces nothing.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Implement rows 4 and 6 and the pre-check paragraph from *How a write is announced*, for the batch `WriteAsync`.
  - Covers: FR-3.8 (Reset then Trip), FR-4.4, FR-8.6 (distributed), AC-42 (part 3).
  - Depends on: T2.14
  - References: ADR 0089 *How a write is announced*, rows 4 and 6 and the paragraph after the table.

- [x] **TEST + IMPLEMENT: T2.16a - A write started by a synchronous or callback trip is announced and reconciled like a batch write**
  - **USE COMMAND**: `/tdd:test-first when a synchronous trip's write completes should announce it by the stored prior stamp, take the stored stamp and drop a stamp that has run out`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_synchronous_trip_write_completes_should_announce_and_reconcile_like_a_batch_write.cs`
  - Test should verify:
    - A sync `TripTopic(orders)` on an untripped topic, once its write completes, produces exactly one Trip (row 3), and none before it completes.
    - A sync trip whose earlier stamp lands after a later stamp from another instance produces a ReTrip, and the writer's view takes the stored stamp (row 5), as T2.14 asserts for a batch.
    - A pending sync write whose stamp is a trip length or more before the clock when it is issued is not issued, announces nothing and leaves the view (row 1).
    - A sync write over an ended but unmarked row produces one Reset then one Trip from the writer (row 4), and one that leaves the row ended announces nothing (row 6).
    - A trip from the async confirmation callback (`OutboxProducerMediator.cs:1040`), driven through the mediator, produces exactly one Trip once its write completes (row 3). The other rows are driven through direct `TripTopic` calls only. The sync callback at `:946` shares the sync `TripTopic` path and is not driven separately.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Route the completion of the pending write that T2.11 starts through the same classification and reconciliation step as the batch `WriteAsync` completion (rows 1, 3, 4, 5 and 6, and adopting `StoredTripTime`), so there is one step, not two copies.
  - Covers: FR-3.3 (sync and callback trips), FR-3.7 (callbacks use the pending-write rule), FR-3.8, FR-8.6 (distributed).
  - Depends on: T2.16, T2.11
  - References: ADR 0089 *How a write is announced*. `src/Paramore.Brighter/OutboxProducerMediator.cs:946,:1040`.

- [x] **TEST + IMPLEMENT: T2.17 - Distributed breaker spans carry the cooldown duration, and the counter attributes are unchanged**
  - **USE COMMAND**: `/tdd:test-first when the distributed breaker announces a transition should tag its span with the cooldown duration and keep the counter attributes unchanged`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_distributed_breaker_announces_a_trip_should_tag_the_span_with_the_cooldown_duration.cs`
  - Test should verify:
    - A Trip span from the distributed breaker has `circuit_breaker.cooldown_duration` = C in seconds and a `CooldownCount` of 0.
    - An in-memory breaker span has no such attribute.
    - The `paramore.brighter.circuit_breaker.trips` attribute set is unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add an optional `TimeSpan? CooldownDuration { get; init; }` (not positional) to `CircuitBreakerSpanInfo.cs`.
    - Add the `circuit_breaker.cooldown_duration` constant to `BrighterSemanticConventions.cs`.
    - Set the attribute in `BrighterTracer.CreateCircuitBreakerSpan` only when the property is present.
  - Covers: FR-8.6 (counter attribute set unchanged), ADR 0058 extension (span attribute).
  - Depends on: T2.14
  - References: `src/Paramore.Brighter/Observability/CircuitBreakerSpanInfo.cs`, `BrighterSemanticConventions.cs`, `BrighterTracer.cs`. `docs/adr/0058-outbox-circuit-breaker-trip-logging.md`.

- [x] **CHARACTERISE: T2.18 - Concurrent first trips on two instances list the topic once, with one Trip and one ReTrip**
  - **USE COMMAND**: `/tdd:test-first when two instances trip the same untripped topic at the same moment should list it once with exactly one trip and one retrip`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_two_instances_trip_a_topic_at_the_same_moment_should_announce_one_trip_and_one_retrip.cs`
  - Test should verify:
    - Breakers A and B over one `InMemoryTrippedTopicStore` trip `orders` from parallel tasks through trip batches, repeated 1,000 times. The sync path is covered by T2.16a's classification step.
    - On every repetition `orders` is listed once, the deployment-wide telemetry has exactly one Trip and one ReTrip, and the topic ends C after the later stamp.
  - 🔁 RED mutation: classify Trip or ReTrip from whether the topic was already in the writer's own view, instead of from the store's `PriorTripTime`. The test must fail on the "exactly one Trip and one ReTrip" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.14 and T2.16a classify from the store's prior stamp, and the store's upsert is atomic. This test guards FR-3.3 under 1,000 races.
  - Covers: FR-3.3, NFR-5 (distributed), AC-11.
  - Depends on: T2.14
  - References: ADR 0089 *Testing strategy*.

- [x] **TEST + IMPLEMENT: T2.19 - A re-trip on another instance restarts the cooldown everywhere**
  - **USE COMMAND**: `/tdd:test-first when another instance re-trips a topic should restart its cooldown on every instance`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_another_instance_re_trips_a_topic_should_restart_the_cooldown_everywhere.cs`
  - Test should verify:
    - C = 50 s on a shared `FakeTimeProvider`. A trips at t = 0 and B re-trips at t = 30 s.
    - After reads, `orders` is listed on both at t = 79.9 s and on neither at t = 80 s.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Make `ReadTrippedTopicsAsync` merge store `Live` rows into the view.
  - Covers: FR-3.2, AC-10.
  - Depends on: T2.14
  - References: ADR 0089 Phase 2 invariants.

- [x] **TEST + IMPLEMENT: T2.20 - A distributed trip ends by elapsed time whichever instance reads, with one Reset**
  - **USE COMMAND**: `/tdd:test-first when instances alternate holding the lock should end a distributed trip at exactly the cooldown duration with one reset`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_instances_alternate_the_lock_should_end_the_trip_at_the_cooldown_duration_with_one_reset.cs`
  - Test should verify:
    - Default options (C = 50 s). A request-path trip of `orders` is recorded on A at t = 0, before any sweep.
    - Each simulated sweep, alternating between A and B, calls `ReadTrippedTopicsAsync`. Every read before t = 50 s excludes `orders`, and the first at or after t = 50 s includes it.
    - Exactly one Reset is produced deployment-wide. An instance whose read finds the row already ended announces none.
    - `CoolDown` calls do not advance or end the trip.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Announce a Reset for each `Ended` row this read marked (*How a read ends trips*), passing the same trip length (C + leeway) to `ReadAsync`.
    - `CoolDown` does nothing to a distributed trip. T2.33 adds the Reset of an unshared trip.
  - Covers: FR-2.4, FR-4, FR-4.3, FR-4.4, AC-13 (breaker level; the mediator's pass-through is spot-checked in T2.39d).
  - Depends on: T2.19, T2.6
  - References: ADR 0089 *How a read ends trips*.

- [x] **CHARACTERISE: T2.21 - The number of sweeps and instances does not change the cooldown**
  - **USE COMMAND**: `/tdd:test-first when three instances with offset ticks sweep should exclude the topic from every sweep before the cooldown duration`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_three_instances_with_offset_ticks_sweep_should_exclude_the_topic_until_the_cooldown_duration.cs`
  - Test should verify:
    - C = 50 s, 3 instances, `TimerInterval` 5 s, first ticks at 0.1 s, 1.8 s and 3.5 s.
    - The 12 lock-obtaining reads in [0, 20 s) all exclude `orders`, and the first read at or after 50 s includes it.
  - 🔁 RED mutation: end a trip after three reads of the same view, whatever the clock says. The test must fail on the "all 12 reads exclude `orders`" assertion (each view makes four reads in [0, 20 s), so the fourth read of the first instance, at about 15.1 s, lists nothing). Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.20 ends a trip by elapsed time alone. This test pins that sweep and instance counts play no part.
  - Covers: FR-4, AC-14.
  - Depends on: T2.20
  - References: requirements FR-4 example.

- [x] **CHARACTERISE: T2.22 - An instance that had lock_unavailable neither holds back nor keeps a trip**
  - **USE COMMAND**: `/tdd:test-first when an instance obtains the lock after a long lock unavailable spell should include the topic whose trip ended`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_an_instance_obtains_the_lock_after_lock_unavailable_should_include_the_ended_topic.cs`
  - Test should verify:
    - A trips `orders` at t = 0. B reads while A does nothing until t = 100 s.
    - At t = 100 s, before A reads, A's `TrippedTopics` does not list `orders`.
    - A's next read then includes `orders`.
  - 🔁 RED mutation: skip the elapsed-time check for entries in the view, listing every view entry until a read replaces it. The test must fail on the "A's `TrippedTopics` does not list `orders` at t = 100 s" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.10 and T2.20 judge view entries by elapsed time alone. This test pins FR-4.1.
  - Covers: FR-4.1, AC-15.
  - Depends on: T2.20
  - References: ADR 0089 Phase 2 invariants.

- [x] **CHARACTERISE: T2.23 - Trips survive a restart, are listed after the first read, and still end by C**
  - **USE COMMAND**: `/tdd:test-first when every breaker is recreated over a durable store should list a live trip after the first read and drop an ended one`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_breakers_are_recreated_over_the_store_should_list_live_trips_after_the_first_read.cs`
  - Test should verify:
    - C = 50 s. `orders` is tripped at t = 0 and the breakers are recreated at t = 10 s.
    - Before any read the new view holds no store trips. After `ReadTrippedTopicsAsync` it lists `orders`.
    - Recreated at t = 60 s, the breaker does not list it after a read.
    - With no sweeper running, the trip still ends at C.
  - 🔁 RED mutation: read the store in the breaker's constructor, so the view is seeded before any `ReadTrippedTopicsAsync`. The test must fail on the "before any read the new view holds no store trips" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.9/T2.10 start the view empty of store trips, and T2.19/T2.20 fill it on a read. This test pins FR-3.4 and AC-12.
  - Covers: FR-3.4, FR-4.2, AC-12. ADR *Deliberate readings*: "A new breaker reads before it lists".
  - Depends on: T2.20
  - References: ADR 0089 *Testing strategy* (AC-12).

- [x] **CHARACTERISE: T2.24 - The clock skew leeway bounds the trip across skewed clocks**
  - **USE COMMAND**: `/tdd:test-first when instance clocks differ by a skew covered by the leeway should list the topic until the cooldown and drop it by the cooldown plus twice the skew`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_instance_clocks_are_skewed_within_the_leeway_should_bound_the_trip.cs`
  - Test should verify:
    - Two `FakeTimeProvider`s differ by a skew, and each breaker has `ClockSkewLeeway` = skew. In a second run the leeway is the skew and the actual clock difference is skew / 2.
    - With C = 50 s, by the tripping instance's clock, `orders` is listed on every instance 1 ms before C and on none 1 ms after C + 2 × skew.
    - Every judgement that a trip has ended (view, store read cutoff, write-over-ended) uses C + leeway.
  - 🔁 RED mutation: judge view entries by C instead of C + leeway. The test must fail on the "listed on every instance 1 ms before C" assertion, because the instance whose clock runs ahead ends the trip early. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing, if T2.10 and T2.20 computed the trip length once as C + leeway as they say. This is the first test with a non-zero leeway, so it may be red on arrival; if so, the fix is to compute the trip length that way, and the task continues as `TEST + IMPLEMENT`. It pins NFR-6 and AC-32.
  - Covers: FR-5.6, NFR-6, AC-32. OQ-4.
  - Depends on: T2.20
  - References: ADR 0089 *Why a user-set leeway for clock skew*.

### Phase 2d - Store failure, timeouts and fallback

- [x] **TEST + IMPLEMENT: T2.25 - Every store operation is bounded by the store timeout and counts as a failure on timeout**
  - **USE COMMAND**: `/tdd:test-first when the store never completes should give up after the store timeout and use the fallback view`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_store_never_completes_should_give_up_after_the_store_timeout.cs`
  - Test should verify:
    - `StoreTimeout` = 2 s and a store double that never completes and ignores cancellation.
    - `ReadTrippedTopicsAsync` returns the fallback view after no more than 2 s on the breaker's `TimeProvider`.
    - A 2-topic batch `WriteAsync` returns after no more than 2 s, and the topics become unshared (observed through `StoreStatus.IsUsingFallback` staying true).
    - `StoreStatus.LastFailure` == `timeout`.
    - A token cancelled by the caller makes `ReadTrippedTopicsAsync` throw `OperationCanceledException` and changes no state.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Pass a token from `TimeProvider.CreateCancellationTokenSource(StoreTimeout)` and stop waiting with `WaitAsync(StoreTimeout, timeProvider)` (`Microsoft.Bcl.TimeProvider`, already referenced).
    - Attach a continuation that observes the abandoned task's exception.
    - Record a timeout in `StoreStatus` (`LastFailure` = `timeout`, `IsUsingFallback` = true) and mark the timed-out batch's topics unshared. Naming a thrown exception by its short type name is the catch's job: the read-path catch is T2.27's and the write-path catch is T2.28's.
  - Covers: FR-5.4, NFR-3, NFR-9, AC-19 (breaker part; the PostAsync part is T2.44). OQ-6, OQ-14 (the write ignores the caller's token).
  - Depends on: T2.12, T2.19
  - References: ADR 0089 *`IAmATrippedTopicStore`*, paragraph after the table.

- [x] **TEST + IMPLEMENT: T2.26 - Abandoned store calls are guarded, so a hung store cannot pile up calls or disable refresh**
  - **USE COMMAND**: `/tdd:test-first when a store call is abandoned after the timeout should hold its in flight guard until it completes or four store timeouts pass then release it with a warning`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_store_call_is_abandoned_should_hold_its_guard_until_four_store_timeouts.cs`
  - Test should verify:
    - While an abandoned sweep read is in flight, another sweep read starts no store call (dropped, not queued), uses the current view, changes no state and logs no Warning.
    - At 4 × `StoreTimeout` the guard is released with a Warning and the next request reaches the store.
    - The same rule holds for each topic's callback write. The refresh guard is T2.29's.
    - No `TaskScheduler.UnobservedTaskException` is raised.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add an in-flight guard helper and apply it to the sweep read and to each topic's callback write. It clears in a `finally` when the task completes or the 4× guard timer fires.
  - Covers: NFR-2, NFR-3, NFR-9. ADR risk "A store that ignores cancellation". OQ-14 (no overlapping calls). ADR *Deliberate readings*: "In flight".
  - Depends on: T2.25
  - References: ADR 0089 *How the remaining small points are settled*: "No overlapping calls".

- [x] **TEST + IMPLEMENT: T2.27 - A failed read falls back to the instance's own view, with a Warning and no exception**
  - **USE COMMAND**: `/tdd:test-first when the store throws on read should return the fallback view, log a warning and not throw`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_store_throws_on_read_should_return_the_fallback_view_and_log_a_warning.cs`
  - Test should verify:
    - The fallback view holds `orders`, tripped 20 s ago with C = 50 s, and the store throws on read.
    - `ReadTrippedTopicsAsync` returns `[orders]` only, so topics not in the view are not excluded.
    - A Warning names the failure, and `StoreStatus.IsUsingFallback` is true with `LastFailure` = the short type name.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Catch every store exception, set the read-failure part of the fallback state, and return the view.
  - Covers: FR-5, FR-5.1, FR-6.1, NFR-9, AC-17 (breaker half; the sweep half is T2.40).
  - Depends on: T2.25
  - References: ADR 0089 *Store failure and the health signals*, ladder row 4.

- [x] **TEST + IMPLEMENT: T2.28 - A failed write leaves the trip unshared and never aborts the batch**
  - **USE COMMAND**: `/tdd:test-first when the store throws on write during a batch should keep dispatching the batch and keep the trip as unshared`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_store_throws_on_write_during_a_batch_should_keep_dispatching_and_keep_the_trip_unshared.cs`
  - Test should verify:
    - Store throws on write. A mediator batch of `orders`, `invoices`, `invoices` where the `orders` send fails. Until T2.39 the mediator trips through the sync `TripTopic`, so this is the sync path.
    - A trip batch whose `WriteAsync` fails completes without throwing, logs a Warning and leaves its topics unshared.
    - Both `invoices` messages are sent and marked dispatched, the `orders` message stays outstanding, and no exception escapes.
    - A Warning names the failure. This instance's next read excludes `orders` until C.
    - The failed write announces exactly one Trip from this instance's view (a ReTrip when the view held a live `orders` entry before this trip), through `TripTopic` telemetry. Assert it in both scenarios: the mediator's sync path and a direct trip batch.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - On a write failure on any path (sync trip write, batch `WriteAsync`), announce Trip, or ReTrip when the view held a live `orders` entry before this trip, from the view (row 2), log a Warning, and keep the topics unshared. Catch every store exception on the write path, set `LastFailure` to its short type name and mark the failed topics unshared (T2.25 marks only timed-out topics).
  - Covers: FR-3.9, FR-5.2, FR-5.7 (row 2), NFR-9, AC-18.
  - Depends on: T2.25, T2.16a
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/SweepableOutbox.cs`. ADR *How a write is announced*, row 2.

- [x] **CHARACTERISE: T2.28a - A store disposed under a write at host shutdown logs a Warning and throws nothing**
  - **USE COMMAND**: `/tdd:test-first when the store is disposed under an in flight write should log a warning, throw nothing and keep the trip unshared`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_store_is_disposed_under_a_write_should_log_a_warning_and_throw_nothing.cs`
  - Test should verify:
    - A store double that throws `ObjectDisposedException` mid-write: the batch `WriteAsync` and a callback write log a Warning, throw nothing, and leave the topic unshared.
  - 🔁 RED mutation: catch every store exception in the write path except `ObjectDisposedException`. The test must fail on the "throw nothing" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.28 catches every store exception. This test pins ADR 0089's host-shutdown rule (work in flight is abandoned and drops its pending stamps).
  - Covers: FR-5.2, NFR-9. ADR 0089 *`DistributedOutboxCircuitBreaker`* (host shutdown).
  - Depends on: T2.28
  - References: ADR 0089 *`DistributedOutboxCircuitBreaker`*, paragraph after the member table.

- [x] **TEST + IMPLEMENT: T2.29 - A failed refresh keeps the fallback view, and no trip outlives C**
  - **USE COMMAND**: `/tdd:test-first when every refresh fails should keep the fallback view and still drop the trip at the cooldown duration`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_every_refresh_fails_should_keep_the_fallback_view_and_drop_the_trip_at_the_cooldown.cs`
  - Test should verify:
    - C = 50 s and a store that fails every operation from t = 0. `orders` is tripped locally at t = 0, and `StartRefresh` is called every 5 s.
    - `orders` is listed until t = 49.9 s and not at t = 50 s.
    - Each failed refresh logs one Warning and throws nothing.
    - `StartRefresh` never blocks the caller (it runs through `Task.Run`).
    - While an abandoned refresh is in flight, another `StartRefresh` starts no store call. At 4 × `StoreTimeout` the guard is released with a Warning and the next request reaches the store.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Implement `IAmASharedOutboxCircuitBreaker.StartRefresh` (thread pool, catch all, `finally`) behind the in-flight guard helper from T2.26.
  - Covers: FR-5.3, FR-5.6, AC-20. OQ-12 (breaker side).
  - Depends on: T2.26
  - References: ADR 0089 *Refresh on every running sweeper*.

- [x] **TEST + IMPLEMENT: T2.30 - A read failure sets the fallback state, and recovery merges per topic**
  - **USE COMMAND**: `/tdd:test-first when reads fail and then recover should report fallback until a read succeeds and merge the store's trips with the local ones`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_reads_and_writes_fail_and_recover_should_follow_the_fallback_rules.cs`
  - Test should verify:
    - Reads fail and then recover, with no unshared trip: the next successful read lists the store's trips plus local unshared, held and pending trips that have not ended, merged with the later stamp winning, and `IsUsingFallback` becomes false.
    - `LastFailure` persists until fallback ends, and is cleared when it ends.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - On a successful read, clear the read-failure part and (once no unshared trip remains) `LastFailure`, and merge the store's trips with this instance's unshared, held and pending trips per *The view after a successful read*. `StoreStatus` and the failure recording already exist (T2.25, T2.27).
  - Covers: FR-5.5 (read-failure part), FR-8.4 (state), AC-21 (first clause).
  - Depends on: T2.27, T2.28
  - References: ADR 0089 *Store failure and the health signals* (the paragraph after the ladder and the bullets).

- [x] **TEST + IMPLEMENT: T2.30a - An unshared trip keeps the fallback state through successful reads until a write of its topic succeeds or it ends**
  - **USE COMMAND**: `/tdd:test-first when reads succeed and writes fail should stay in fallback until a write of the topic succeeds or the trip ends`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_reads_succeed_and_writes_fail_should_stay_in_fallback_until_a_write_succeeds.cs`
  - Test should verify:
    - Reads succeed and writes fail: after tripping `orders`, `IsUsingFallback` is true and stays true through successful reads.
    - A later successful write of `orders` ends it, and so does the trip's end.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Make `IsUsingFallback` true while the most recent read failed or an unshared trip exists. A successful write of a topic, or the trip's end, ends that unshared trip. A successful read does not.
  - Covers: FR-5.5, FR-8.4 (state), AC-21 (second clause).
  - Depends on: T2.30, T2.28
  - References: ADR 0089 *Store failure and the health signals*, the paragraph after the ladder.

- [x] **CHARACTERISE: T2.30b - Writes that succeed do not end a read failure**
  - **USE COMMAND**: `/tdd:test-first when writes succeed and reads fail should stay in fallback until a read succeeds`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_writes_succeed_and_reads_fail_should_stay_in_fallback_until_a_read_succeeds.cs`
  - Test should verify:
    - Writes succeed while reads fail: `IsUsingFallback` is true until a read succeeds, and a successful write changes nothing.
  - 🔁 RED mutation: clear the read-failure flag when a write succeeds. The test must fail on the "`IsUsingFallback` is true" assertion after the successful write. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.30 sets the read-failure part from reads only, and T2.30a clears unshared status from writes only.
  - Covers: FR-5.5, FR-8.4 (state), AC-21 (third clause).
  - Depends on: T2.30a
  - References: ADR 0089 *Store failure and the health signals*.

- [x] **TEST + IMPLEMENT: T2.31 - A slow, stale read never undoes a newer read or drops a trip just written**
  - **USE COMMAND**: `/tdd:test-first when a slow refresh completes after a newer sweep read should discard its live rows but still announce its ended rows`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_slow_refresh_completes_after_a_newer_read_should_discard_its_live_rows.cs`
  - Test should verify:
    - A refresh that started before a sweep read, and completes after it, does not change the view's live entries. Its `Ended` rows are still announced once each.
    - A topic this instance wrote stays in the view until a read that started after the write completed has been applied.
    - A stale outcome changes neither the fallback state nor `LastFailure`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Give each read a sequence number, track recently written trips, and remove an ended topic only when the view's stamp is no later than the ended stamp.
  - Covers: FR-5.5, NFR-4, NFR-5. ADR risk "A slow refresh overwrites a newer sweep read".
  - Depends on: T2.30, T2.29
  - References: ADR 0089 bullets *Stale reads*, *Ended rows are always announced*, *Recently written trips*.

- [x] **TEST + IMPLEMENT: T2.32 - Unshared trips are written after recovery**
  - **USE COMMAND**: `/tdd:test-first when a read succeeds while unshared trips remain should write them in the background without the sweep awaiting it`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_read_succeeds_with_unshared_trips_should_write_them_in_the_background.cs`
  - Test should verify:
    - After a write failure and then a successful read, one recovery batch write of the unshared, unended trips is made in the background. `ReadTrippedTopicsAsync` returns without awaiting it, and another instance then reads the trip.
    - A request-only instance (no refresh) whose write of `orders` failed adds `orders` to the topics of its next trip write, driven through the sync `TripTopic` path of another topic, and the store then holds `orders`.
    - Only one recovery write runs at a time.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Submit the recovery write after a successful read, outside the refresh guard, with its own in-flight guard. Apply the stale-write rule.
    - Add the unshared, unended trips to the topics of the next trip write this instance issues, so a request-only instance (which never reads) retries them with that write. On the batch path they join the batch's single store call. On the sync pending-write path (before T2.39 and T2.43 a request-only instance has only this path) that write then carries several topics in one store call, while the per-topic pending/in-flight rule of T2.11 still applies to the topics the callback tripped.
  - Covers: FR-5.5 (OQ-5), FR-3.9, OQ-5.
  - Depends on: T2.30a, T2.16a
  - References: ADR 0089 *How the remaining small points are settled*: "Recovery writes".

- [x] **TEST + IMPLEMENT: T2.33 - Telemetry under failure: at most one Reset per instance per unshared trip, and no second announcement**
  - **USE COMMAND**: `/tdd:test-first when two instances hold the same unshared trip and it ends should each announce one reset from the first announcing call`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_two_instances_hold_an_unshared_trip_and_it_ends_should_each_announce_one_reset.cs`
  - Test should verify:
    - A and B each tripped `orders` while their writes failed. After C, each produces exactly one Reset, from the first `CoolDown`, `TripTopic`, sweep read or refresh. The deployment produces at most one per instance plus one for the store's entry.
    - Gauge, check and sync `TrippedTopics` reads in between produce none.
    - Reads succeed throughout, so `IsUsingFallback` is already false after C and before the announcing call, and the first `CoolDown` still produces exactly one Reset.
    - A trip announced from the fallback view is not announced again when a later write shares it, but a row-4 Reset still is.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Announce ended unshared trips at the head of `CoolDown`, sync `TripTopic`, batch `TripTopic`, `ReadTrippedTopicsAsync` and `StartRefresh`. Track the announced state per trip (row 7).
  - Covers: FR-5.7, FR-8.6, AC-22. OQ-14 (no second announcement).
  - Depends on: T2.30a, T2.29
  - References: ADR 0089 *How a write is announced*, row 7. *`DistributedOutboxCircuitBreaker`* member table.

- [x] **CHARACTERISE: T2.34 - A breaker started during an outage leaves out only its own trips, then uses the store's**
  - **USE COMMAND**: `/tdd:test-first when a breaker starts while the store cannot be read should exclude only its own trips and use the store's trips once a read succeeds`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_breaker_starts_during_a_store_outage_should_exclude_only_its_own_trips.cs`
  - Test should verify:
    - The store throws on every read and the breaker has never read successfully. `ReadTrippedTopicsAsync` returns nothing, a Warning is logged, and `IsUsingFallback` is true.
    - When the store then answers with `orders`, the next read excludes `orders`.
  - 🔁 RED mutation: clear the read-failure flag when the very first read throws (the never-read case). The test must fail on "`IsUsingFallback` is true". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.27 and T2.30 deliver the first-read and fallback state (ladder rows 7 and 8). This test pins FR-5.8 at breaker level.
  - Covers: FR-5.8, AC-23 (breaker part; the sweep and check parts are T2.40 and T2.55).
  - Depends on: T2.30
  - References: ADR 0089 ladder rows 7-8.

- [x] **CHARACTERISE: T2.35 - TrippedTopics and StoreStatus never wait on a blocked store**
  - **USE COMMAND**: `/tdd:test-first when the store blocks indefinitely should return tripped topics and store status within a second from the fallback view`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_store_blocks_indefinitely_should_return_tripped_topics_and_store_status_at_once.cs`
  - Test should verify:
    - With a blocking store and a read in flight, `TrippedTopics` returns `[orders]` and `StoreStatus` returns, each within 1 s.
  - 🔁 RED mutation: make `TrippedTopics` wait on the in-flight read (`GetAwaiter().GetResult()`). The test must fail on the "within 1 s" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.10 and T2.30 copy state under the short lock only. This test pins NFR-4 at breaker level.
  - Covers: NFR-4, AC-29 (breaker part; the gauge and check parts are T2.56).
  - Depends on: T2.30
  - References: ADR 0089 Phase 2 invariant: "No read waits on the store from a health signal".

- [x] **CHARACTERISE: T2.36 - A trip that races the read ending the topic is never lost (distributed)**
  - **USE COMMAND**: `/tdd:test-first when a distributed trip races the read that ends the topic should leave the topic tripped with its cooldown restarted at the trip`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_distributed_trip_races_the_ending_read_should_restart_the_cooldown_at_the_trip.cs`
  - Test should verify:
    - Batch `TripTopic` with `WriteAsync`, `ReadTrippedTopicsAsync`, sync `TrippedTopics` and `CoolDown` run concurrently from many tasks, repeated 1,000 times, as the topic reaches its trip length.
    - No exception is thrown, the topic is still tripped after the race with its C clock restarted at the trip, and no reader sees a half-updated state.
  - 🔁 RED mutation: remove an ended topic from the view by name, ignoring the view's stamp. The test must fail on the "still tripped after the race" assertion within its 1,000 repetitions. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.31 removes an ended topic only when the view's stamp is no later than the ended stamp. This test pins NFR-5 for the distributed breaker.
  - Covers: NFR-5, NFR-8, AC-37 (distributed half).
  - Depends on: T2.31
  - References: ADR 0089 *How a read ends trips* (re-trip race).

- [x] **CHARACTERISE: T2.38 - A failed write on a request-only instance or a callback is logged, and the message stays**
  - **USE COMMAND**: `/tdd:test-first when a request only instance cannot write a trip should log a warning, throw nothing and leave the message outstanding`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_request_only_instance_cannot_write_a_trip_should_log_a_warning_and_keep_the_message.cs`
  - Test should verify:
    - No sweeper, and the store throws on write. A `PostAsync` that fails to publish `orders` throws nothing, a Warning names the failure, and the message is still outstanding.
    - The same holds for a pending write from a confirmation callback.
    - The `PostAsync` scenario runs through the sync `TripTopic` path until T2.43 moves `ClearOutboxAsync` to a batch. T2.44 re-runs the request-path write through the batch and pins that route; this test must stay green after T2.43.
  - 🔁 RED mutation: swallow the failed callback write's exception without logging it. The test must fail on the "a Warning names the failure" assertion for the callback scenario. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.28 logs a Warning on every write failure path, and T2.11 runs the callback write through the same path. This test pins AC-44 for a request-only instance and a callback.
  - Covers: FR-3.9, NFR-9, AC-44.
  - Depends on: T2.28, T2.11
  - References: `tests/Paramore.Brighter.Core.Tests/Confirmation/When_a_confirmation_fails_should_trip_topic_on_wire_topic.cs`.

### Phase 2e - The mediator uses the async role

- [x] **TEST + IMPLEMENT: T2.39 - A sweep reads tripped topics asynchronously and writes one batch before it returns**
  - **USE COMMAND**: `/tdd:test-first when a sweep runs with a breaker that implements the async role should read tripped topics asynchronously and write one trip batch before returning`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_sweep_runs_with_an_async_breaker_should_read_asynchronously_and_write_one_batch.cs`
  - Test should verify:
    - Breakers A and B, each with its own mediator, over one store. A's sweep fails to publish `orders`, and when it returns the store holds `orders`.
    - B's sweep passes `orders` as tripped to `OutstandingMessagesAsync` and returns `invoices`.
    - Trips go through batch `TripTopic`, and only `WriteAsync` is awaited, not each trip.
    - `CoolDown()` is still called once per sweep.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `BackgroundDispatchUsingAsync` (`:740-790`), keep `CoolDown()` at `:749`.
    - Replace the `TrippedTopics` argument at `:763` with `await ReadTrippedTopicsAsync` when the breaker implements `IAmAnOutboxCircuitBreakerAsync`.
    - Create a batch around the dispatch and pass it as `trips` at both call sites, `:776` (bulk) and `:780` (non-bulk). Call `WriteAsync` first in the `finally` at `:791`.
  - Covers: FR-3.1, FR-3.6, FR-3.7, AC-8, AC-30 (part 3), FR-3.7 (cost of coalescing). ADR step 10. AC-43 is T2.39c; the pass-through spot check is T2.39d.
  - Depends on: T2.1, T2.12, T2.20
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:740-791`.

- [x] **CHARACTERISE: T2.39c - A trip lost with its process is retried by the next sweep**
  - **USE COMMAND**: `/tdd:test-first when a batch is discarded without being written should leave the store without the topic and let the next sweep trip it again`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_trip_batch_is_discarded_without_a_write_should_let_the_next_sweep_trip_it_again.cs`
  - Test should verify:
    - Breakers and mediators A and B over one store. A's batch from `BeginTripBatch` trips `orders` and is dropped without `WriteAsync`, as when a process dies, and the store is left without `orders`.
    - B's next sweep, with the broker still down, attempts `orders`, fails, trips it through its batch, and the store holds it when the sweep returns (AC-43).
  - 🔁 RED mutation: write each trip to the store as soon as `TripTopic` is called on the batch instead of at `WriteAsync`. The test must fail on "the store is without `orders`" after the discarded batch. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.39 writes only at `WriteAsync`. This test pins AC-43.
  - Covers: AC-43.
  - Depends on: T2.39
  - References: ADR 0089 step 10.

- [x] **CHARACTERISE: T2.39d - After the cooldown duration a sweep through the mediator includes the topic again**
  - **USE COMMAND**: `/tdd:test-first when the cooldown duration has passed a sweep through the mediator should include the tripped topic again`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_cooldown_duration_has_passed_a_sweep_should_include_the_topic_again.cs`
  - Test should verify:
    - Breakers and mediators A and B over one store. A trips `orders` at t = 0 and writes it, and B's sweep before C excludes `orders`.
    - After t = C, a later sweep through B includes `orders`. This is a spot check of the mediator's pass-through. AC-12 to AC-15 are verified at breaker level (T2.20-T2.23), because the mediator hands `ReadTrippedTopicsAsync` straight to `OutstandingMessagesAsync`.
  - 🔁 RED mutation: in the mediator, pass the breaker's synchronous `TrippedTopics` to `OutstandingMessagesAsync` instead of `ReadTrippedTopicsAsync`. The test must fail on the "B's sweep before C excludes `orders`" assertion, because B's own view is empty. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.39 hands `ReadTrippedTopicsAsync` straight to `OutstandingMessagesAsync`.
  - Covers: AC-12 to AC-15 (mediator pass-through).
  - Depends on: T2.39
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:763`.

- [x] **CHARACTERISE: T2.40 - A sweep whose store read fails uses the fallback view and completes**
  - **USE COMMAND**: `/tdd:test-first when the trip store cannot be read during a sweep should sweep with the fallback view and end completed`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_trip_store_cannot_be_read_during_a_sweep_should_use_the_fallback_view_and_complete.cs`
  - Test should verify:
    - A `TimedOutboxSweeper` sweep with a fallback view holding `orders` and a store double that throws on read excludes `orders`, dispatches `invoices`, records `completed` and logs a Warning.
    - A breaker that has never read successfully leaves out no topic.
    - When the store then answers with `orders`, the next sweep excludes it.
  - 🔁 RED mutation: let a store exception from the sweep's read escape `ReadTrippedTopicsAsync`. The test must fail on the "records `completed`" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.27 and T2.39 deliver this. This test proves it through a sweeper.
  - Covers: FR-5.1, FR-5.8, FR-6.1, NFR-9, AC-17, AC-23 (sweep parts).
  - Depends on: T2.39, T2.34
  - References: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs`. `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/SweepableOutbox.cs`.

- [x] **CHARACTERISE: T2.39a - A bulk sweep trips through the batch and writes once**
  - **USE COMMAND**: `/tdd:test-first when a bulk sweep runs with a breaker that implements the async role should trip through the batch and make one store write`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_bulk_sweep_runs_with_an_async_breaker_should_trip_through_the_batch_and_write_once.cs`
  - Test should verify:
    - A sweep with `UseBulk = true` over 100 `orders` messages that all fail makes exactly 1 store write for `orders`, completed before the sweep returns.
    - The sync `TripTopic` is not called from the bulk path (`:1240`).
  - 🔁 RED mutation: pass `null` as the batch at the bulk call site (`:776`). The test must fail on the "sync `TripTopic` is not called from the bulk path" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.39 passes the batch at both call sites (`:776` and `:780`). This test guards the bulk path.
  - Covers: FR-3.7 (bulk dispatch call), NFR-2, AC-36 (write parts).
  - Depends on: T2.39
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:776,:1152,:1240`.

- [x] **CHARACTERISE: T2.41 - The batch is written before the lock is released, and when dispatch throws**
  - **USE COMMAND**: `/tdd:test-first when a sweep trips a topic should write the trip before the sweeper releases the lock even when dispatch throws`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_a_sweep_trips_a_topic_should_write_it_before_the_lock_is_released.cs`
  - Test should verify:
    - The store holds `orders` before the lock double's `ReleaseLockAsync` is called. The store double completes its write asynchronously (a gated `TaskCompletionSource` released after a yield), so an unawaited write would still be pending.
    - With a working store, when `DispatchAsync` throws after tripping `orders`, the store holds `orders` and the exception that propagates is the dispatch's.
    - With a store double that throws on write, when `DispatchAsync` throws after tripping `orders`, the write is attempted and the exception that propagates is still the dispatch's, not the store's. The breaker swallows the store failure (T2.28); a third-party batch that throws is T2.42.
  - 🔁 RED mutation: move `WriteAsync` out of the `finally` to the end of the `try` block, and (in a second run) discard its task instead of awaiting it. The test must fail on the "the store holds `orders` when dispatch throws" assertion in the first run and on the "holds `orders` before `ReleaseLockAsync`" assertion in the second. Revert both.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.39 calls `WriteAsync` first in the `finally`. This test pins FR-3.7 and AC-39.
  - Covers: FR-3.7 (finally, before the lock release), NFR-9, AC-39.
  - Depends on: T2.39
  - References: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs` (lock released in `finally`). `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/CountingDistributedLock.cs`.

- [x] **TEST + IMPLEMENT: T2.42 - A third-party async breaker whose batch throws is contained**
  - **USE COMMAND**: `/tdd:test-first when a third party async breaker throws from begin trip batch or write should log a warning, keep the dispatch exception and release the semaphore`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_third_party_trip_batch_throws_should_contain_it_and_release_the_semaphore.cs`
  - Test should verify:
    - When `BeginTripBatch` throws, the call trips through sync `TripTopic` and a Warning is logged.
    - When `WriteAsync` throws, a Warning is logged, it does not replace a dispatch exception, and the next `ClearOutstandingFromOutboxAsync` is not blocked by the semaphore.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Wrap `BeginTripBatch` and `WriteAsync` in try/catch with a Warning, and release the semaphore in a nested `finally`.
  - Covers: NFR-9. ADR step 10 (containment).
  - Depends on: T2.41
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:791`.

- [x] **TEST + IMPLEMENT: T2.43 - One write for a whole ClearOutbox call**
  - **USE COMMAND**: `/tdd:test-first when clear outbox async dispatches many failing messages for one topic should make one store write before returning`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_clear_outbox_dispatches_many_failing_messages_should_make_one_store_write.cs`
  - Test should verify:
    - A counting store and 100 outstanding `orders` messages that all fail. `ClearOutboxAsync` makes exactly 1 write for `orders`, completed before the call returns.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `ClearOutboxAsync` (`:447-498`), create one batch around the whole loop and write it in the outer `finally`.
  - Covers: FR-3.7, NFR-2, AC-41.
  - Depends on: T2.39
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:447-498`. `tests/Paramore.Brighter.Core.Tests/CommandProcessors/Clear/`.

- [x] **CHARACTERISE: T2.43a - A third-party async breaker whose batch throws cannot escape a ClearOutbox or Post call**
  - **USE COMMAND**: `/tdd:test-first when a third party async breaker throws from begin trip batch or write during clear outbox should log a warning and throw nothing out of post async`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_a_third_party_trip_batch_throws_during_clear_outbox_should_throw_nothing_out_of_post_async.cs`
  - Test should verify:
    - A third-party async breaker whose `BeginTripBatch` throws: `PostAsync` and `ClearOutboxAsync` log a Warning, trip through sync `TripTopic` and throw nothing.
    - One whose `WriteAsync` throws: the call logs a Warning and throws nothing. When `ClearOutboxAsync` is called directly and a producer double throws a non-send exception during dispatch, that dispatch exception propagates and is not replaced by the batch's.
  - 🔁 RED mutations (one per helper; the behaviour already exists because T2.42 and T2.43 reuse the containment helpers in `ClearOutboxAsync`): remove the try/catch in `BeginTripBatchOrNull`, so the begin-throws test fails on its "throws nothing out of `PostAsync`/`ClearOutboxAsync`" assertion; restore it, then remove the try/catch in `WriteTripsOrWarnAsync`, so the write-throws test fails on the same assertion. Revert each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before committing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. `BeginTripBatchOrNull` and `WriteTripsOrWarnAsync` already contain a third-party batch's throw, with a Warning, for both `PostAsync` and `ClearOutboxAsync`.
  - Covers: NFR-9 ("a Post / ClearOutbox call"). ADR step 10 (containment).
  - Depends on: T2.43, T2.42
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:447-498`.

- [x] **CHARACTERISE: T2.44 - A request-path trip waits for its write and affects another instance's sweep**
  - **USE COMMAND**: `/tdd:test-first when post async on a request only instance fails to publish should wait for the store write and another instance's sweep should exclude the topic`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_post_async_fails_to_publish_should_wait_for_the_write_and_exclude_the_topic_elsewhere.cs`
  - Test should verify:
    - Instance A (no sweeper) and instance B (sweeper) on one store whose write completes asynchronously (a gated `TaskCompletionSource` released after a yield). `PostAsync` on A does not return until the write has completed, and B's next sweep excludes `orders`.
    - AC-19 part 2: with a store that never completes, `ClearOutboxAsync` over two ids on two distinct topics, the dispatch call that `PostAsync` delegates to, returns within 5 s.
  - 🔁 RED mutation: discard the task of `WriteAsync` in `ClearOutboxAsync` instead of awaiting it. The test must fail on the "does not return until the write has completed" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.43 writes the batch in `ClearOutboxAsync`'s outer `finally`, and `PostAsync` goes through it. This test pins FR-3.5 and AC-9.
  - Covers: FR-3.5, NFR-3, AC-9, AC-19 (part 2).
  - Depends on: T2.43, T2.25
  - References: `tests/Paramore.Brighter.Core.Tests/CommandProcessors/Post/`.

- [x] **CHARACTERISE: T2.45 - Messages later in a dispatch call are still attempted after a trip**
  - **USE COMMAND**: `/tdd:test-first when the first message of a batch trips its topic should still attempt the later messages for that topic`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_the_first_message_trips_its_topic_should_still_attempt_later_messages_for_it.cs`
  - Test should verify:
    - Batch `orders`, `orders`, `invoices`, where the first send fails. The second `orders` is attempted, `TrippedTopics` lists `orders` from the first failure, and the store sees it only at the end of the call.
  - 🔁 RED mutation: skip messages whose topic is already tripped in the batch. The test must fail on the "second `orders` is attempted" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. Mid-call dispatch is unchanged from today. This test pins AC-40 at mediator level.
  - Covers: FR-3.7 (mid-call dispatch unchanged), AC-40 (mediator half).
  - Depends on: T2.39
  - References: `src/Paramore.Brighter/OutboxProducerMediator.cs:1257-1313`.

- [x] **CHARACTERISE: T2.46 - A tripped topic does not hold back other topics, with either breaker**
  - **USE COMMAND**: `/tdd:test-first when one topic is tripped should sweep a full batch of other topics with either breaker`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_one_topic_is_tripped_should_sweep_a_full_batch_of_other_topics.cs`
  - Test should verify:
    - 200 outstanding `orders` messages, 100 `invoices`, BatchSize 100 and `orders` tripped. Once with the in-memory breaker and once with the distributed breaker, 100 `invoices` and no `orders` are dispatched.
    - With 50 tripped topics, a 51st topic's messages are dispatched.
  - 🔁 RED mutation: pass `trippedTopics: null` at `OutboxProducerMediator.cs:763` instead of the breaker's topics. The test must fail on "no `orders` are dispatched" for both the in-memory and the distributed breaker. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. ADR 0028's filter on `OutstandingMessagesAsync` stands.
  - Covers: FR-6, FR-6.2, AC-24.
  - Depends on: T2.39
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/SweepableOutbox.cs`. `docs/adr/0028-support-circuit-breaking-of-topics.md`.

- [x] **CHARACTERISE: T2.47 - Store reads per sweep and per refresh are a fixed number**
  - **USE COMMAND**: `/tdd:test-first when sweeps run with ten and with ten thousand outstanding messages should make the same fixed number of store reads and no writes`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test file: `When_sweeps_run_with_many_outstanding_messages_should_make_a_fixed_number_of_store_reads.cs`
  - Test should verify:
    - With a counting store, a sweep with 10 and a sweep with 10,000 outstanding messages, none failing, make the same number of reads (one) and no writes.
    - A `StartRefresh` makes the same fixed number of reads.
  - 🔁 RED mutation: call `ReadTrippedTopicsAsync` once per dispatched message instead of once per sweep. The test must fail on the "same number of reads" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.39 makes one read per sweep and T2.29 one per refresh. This test pins NFR-2 and AC-36.
  - Covers: NFR-2, AC-36 (read parts).
  - Depends on: T2.39, T2.29
  - References: ADR 0089 *Testing strategy* (counting double).

- [x] **CHARACTERISE: T2.48 - Breaker registration stays opt in**
  - **USE COMMAND**: `/tdd:test-first when no circuit breaker is registered and a publish fails should exclude no topic from later sweeps`
  - Test location: "tests/Paramore.Brighter.Extensions.Tests" (a real mediator is built there, as in `When_setting_the_options_registry_should_apply_the_pipeline_to_outbox_sends.cs`; `Core.Tests` cannot build one)
  - Test file: `When_no_circuit_breaker_is_registered_and_a_publish_fails_should_exclude_no_topic.cs`
  - Test should verify:
    - With no `IAmAnOutboxCircuitBreaker` registered, a failed publish leaves later sweeps with no tripped topics.
    - With `InMemoryOutboxCircuitBreaker` registered as a singleton, `TrippedTopics` reports only that instance's trips.
  - 🔁 RED mutation: make `ServiceCollectionExtensions.OutboxCircuitBreaker` fall back to a new `InMemoryOutboxCircuitBreaker`. The test must fail on the "no topic is excluded" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. Brighter still registers no breaker (OQ-3).
  - Covers: FR-7, FR-7.1, FR-7.2, AC-25. OQ-3.
  - Depends on: T2.39
  - References: `src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs` (`OutboxCircuitBreaker`, `GetService`).

### Phase 2f - Sweeper-driven refresh

- [x] **TEST + IMPLEMENT: T2.49 - Every running sweeper refreshes the view on each tick, whatever the lock outcome**
  - **USE COMMAND**: `/tdd:test-first when every sweep is lock unavailable should still refresh the shared breaker's view each tick`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_every_sweep_is_lock_unavailable_should_still_refresh_the_shared_breakers_view.cs`
  - Test should verify:
    - Instance B's every tick is `lock_unavailable`, and A's write of `orders` completed at t = 0. B's `TrippedTopics` lists `orders` by `TimerInterval` + `StoreTimeout`.
    - Requests closer together than half a `TimerInterval` are ignored.
    - A sweeper resolved through `UseOutboxSweeper` with a registered distributed breaker requests a refresh, so the optional constructor parameter is filled from DI.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add a trailing `IAmAnOutboxCircuitBreaker? circuitBreaker = null` parameter to the `TimedOutboxSweeper` constructor (`:75-95`).
    - In `SweepUntilStopped` (`:164-187`), call `StartRefresh` before `Sweep()` at `:178` when the breaker is `IAmASharedOutboxCircuitBreaker`.
    - Guard each request as `Record` does (`:286-290`), so an exception from the breaker never reaches the loop.
    - The sweeper, which knows `TimerInterval`, ignores a request made less than half a `TimerInterval` after the previous one, judged on its `TimeProvider`. The breaker does not know `TimerInterval` and has no such guard.
  - Covers: FR-4A, NFR-4 (freshness), AC-16 (part 1). OQ-12. ADR step 11. ADR 0085 amendment (one constructor parameter, refresh).
  - Depends on: T2.29
  - References: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs:75-95,:164-187,:286-290`. `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/HeldDistributedLock.cs`. `src/Paramore.Brighter.Outbox.Hosting/HostedServiceCollectionExtensions.cs:54`.

- [x] **TEST + IMPLEMENT: T2.50 - An overrun timer refreshes the view while a sweep is held**
  - **USE COMMAND**: `/tdd:test-first when a sweep overruns the timer interval should refresh the shared breaker's view from the overrun timer`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_a_sweep_overruns_the_timer_interval_should_refresh_the_view_from_the_overrun_timer.cs`
  - Test should verify:
    - A sweep held for 3 × `TimerInterval` by a dispatch double. Another instance's write of `orders` completes 0.5 × `TimerInterval` into the sweep.
    - This instance's `TrippedTopics` lists `orders` within `TimerInterval` + `StoreTimeout` of that write, before the held sweep ends.
    - After stop, the timer is disposed and no further refresh is requested.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Create the timer once from the sweeper's `TimeProvider` with an infinite due time, and only when the breaker is an `IAmASharedOutboxCircuitBreaker` (the same check as T2.49's refresh request).
    - Arm it at the start of `Sweep()` (`:224`), disarm it in a `finally`, and dispose it in the loop's `finally` (`:183`).
  - Covers: FR-4A (overrun), AC-16 (held-sweep part). ADR risk: "overrun timer fires late".
  - Depends on: T2.49
  - References: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs:183,:224`. `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/GatedOutboxProducerMediator.cs`.

- [x] **CHARACTERISE: T2.51 - A sweeper with an in-memory or no breaker creates no refresh timer**
  - **USE COMMAND**: `/tdd:test-first when the sweeper's breaker does not share trips should create no overrun timer and request no refresh`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_sweepers_breaker_does_not_share_trips_should_create_no_overrun_timer.cs`
  - Test should verify:
    - With `InMemoryOutboxCircuitBreaker`, and with no breaker, the sweeper's `TimeProvider` creates no timers beyond today's.
  - 🔁 RED mutation: create the overrun timer for every breaker type (move its creation out of the shared-breaker check). The test must fail on the "creates no timers beyond today's" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.50 creates the overrun timer only for a shared breaker. This test pins NFR-1 for the in-memory and no-breaker cases.
  - Covers: NFR-1. ADR *Why the sweeper's tick drives refresh*.
  - Depends on: T2.50
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/TimerCountingTimeProvider.cs`.

### Phase 2g - Health signals for a shared breaker

- [x] **TEST + IMPLEMENT: T2.52 - The tripped-topics gauge reports the shared view on every running sweeper**
  - **USE COMMAND**: `/tdd:test-first when the breaker shares trips should report the tripped topics gauge on an inactive running sweeper`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Observability/Metrics"
  - Test file: `When_the_breaker_shares_trips_should_report_the_tripped_topics_gauge_on_an_inactive_sweeper.cs`
  - Test should verify:
    - A (active) and B (last sweep `lock_unavailable`) share `orders` and `invoices`. B's gauge records 2, and still records 2 part-way through obtaining the lock.
    - Once stopped, B records 0. With no sweeper record, the gauge records 0.
    - Before any successful read, a sweeper that has tripped nothing records 0, and records 1 after tripping `orders` itself.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Change `SweeperMeter.ObserveTrippedTopics` (`SweeperMeter.cs:123-130`) to the ladder: a shared breaker is read on any running sweeper, and other breakers are gated on `IsActive` as today.
  - Covers: FR-8, FR-8.1, AC-26 (gauge parts), AC-16 (gauge parts). ADR step 12. ADR 0085 amendment.
  - Depends on: T2.49
  - References: `src/Paramore.Brighter/Observability/SweeperMeter.cs:123-130`. `tests/Paramore.Brighter.Core.Tests/Observability/Metrics/When_the_sweeper_is_not_active_should_report_zero_tripped_topics.cs`.

- [x] **TEST + IMPLEMENT: T2.53 - The investigate check reports shared trips on every running sweeper**
  - **USE COMMAND**: `/tdd:test-first when the breaker shares trips should report the tripped topics condition on an inactive running sweeper`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_breaker_shares_trips_should_report_tripped_topics_on_an_inactive_sweeper.cs`
  - Test should verify:
    - B is inactive. The check is Degraded with `tripped_topics` naming `invoices, orders`, with `Data` `count` and `topics` and remedy kind investigate unchanged.
    - Once stopped, B's check does not report the condition.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Change `TrippedTopicsConditionOrNone` (`OutboxSweeperInvestigateHealthCheck.cs:104-117`) to the ladder.
  - Covers: FR-8.2, AC-26 (check parts). ADR 0086 amendment.
  - Depends on: T2.52
  - References: `src/Paramore.Brighter.Outbox.Hosting/HealthChecks/OutboxSweeperInvestigateHealthCheck.cs:104-117`.

- [x] **CHARACTERISE: T2.54 - Gating is unchanged for in-memory and third-party breakers**
  - **USE COMMAND**: `/tdd:test-first when an in memory breaker has a trip on an inactive sweeper should report zero and healthy as before`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_an_in_memory_breaker_has_a_trip_on_an_inactive_sweeper_should_report_zero_and_healthy.cs`
  - Test should verify:
    - `InMemoryOutboxCircuitBreaker` with `orders` tripped and the sweeper inactive: the gauge records 0 and the check is Healthy.
    - The same for `ListedTopicsCircuitBreaker`, a third-party breaker that does not implement `IAmASharedOutboxCircuitBreaker`.
  - 🔁 RED mutation: remove the `IsActive` gate for every breaker type. The test must fail on "the gauge records 0" for both the in-memory and the third-party case. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.52 and T2.53 gate only breakers that implement `IAmASharedOutboxCircuitBreaker`.
  - Covers: FR-8.3, AC-27. OQ-8.
  - Depends on: T2.53
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/When_the_sweeper_is_not_active_should_not_report_tripped_topics.cs`, `When_a_third_party_circuit_breaker_reports_tripped_topics_should_report_them.cs`.

- [x] **TEST + IMPLEMENT: T2.55 - The investigate check reports the store-unavailable condition with exception_type**
  - **USE COMMAND**: `/tdd:test-first when the shared breaker is using its fallback view should report tripped topics store unavailable with the exception type`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_shared_breaker_is_using_its_fallback_view_should_report_store_unavailable.cs`
  - Test should verify:
    - The last store operation threw `InvalidOperationException`: the check is Degraded with `tripped_topics_store_unavailable`, remedy kind investigate, `Data` `exception_type` = `InvalidOperationException`, and the description text from the ADR.
    - After a timeout: `exception_type` = `timeout`.
    - `consecutive_failed_sweeps` is reported alongside it, in the order the ADR gives.
    - An instance that started during an outage reports the condition.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicsStoreUnavailable = "tripped_topics_store_unavailable"` beside `:49-55`, and evaluate it from `StoreStatus` through the shared `RemedyCondition` data builder.
  - Covers: FR-8.4 (report), FR-5.8 (check part), AC-28, AC-23 (check part). OQ-10. ADR 0086 amendment. ADR 0088 not amended.
  - Depends on: T2.53, T2.30a
  - References: `src/Paramore.Brighter.Outbox.Hosting/HealthChecks/OutboxSweeperInvestigateHealthCheck.cs:49-55`. `docs/adr/0088-shared-remedy-check-data-and-condition.md`.

- [x] **CHARACTERISE: T2.55a - The store-unavailable condition clears with the fallback state and is not reported before a read fails**
  - **USE COMMAND**: `/tdd:test-first when the fallback state ends should stop reporting the store unavailable condition and not report it before any read has failed`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_fallback_state_ends_should_stop_reporting_store_unavailable.cs`
  - Test should verify:
    - After a successful read and no unshared trip, the check no longer reports `tripped_topics_store_unavailable`.
    - A shared breaker that has not yet read and holds no unshared trip does not report it (ladder row 8).
  - 🔁 RED mutation: make `StoreStatus.IsUsingFallback` ignore a successful read, so the read-failure part is never cleared. The test must fail on the "no longer reports" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.55 reports the condition from `StoreStatus.IsUsingFallback` only.
  - Covers: FR-8.4 (clears), AC-21, ADR ladder rows 6 and 8.
  - Depends on: T2.55
  - References: `src/Paramore.Brighter.Outbox.Hosting/HealthChecks/OutboxSweeperInvestigateHealthCheck.cs:104-117`.

- [x] **CHARACTERISE: T2.56 - Health signals follow the fallback view and never block**
  - **USE COMMAND**: `/tdd:test-first when the trip store blocks indefinitely should observe the gauge and run the check within a second from the fallback view`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_trip_store_blocks_indefinitely_should_complete_the_gauge_and_check_within_a_second.cs`
  - Test should verify:
    - With a blocking store and a fallback view holding `orders`, `RecordObservableInstruments()` and `CheckHealthAsync` each return within 1 s, reporting 1 and `orders`.
  - 🔁 RED mutation: make `TrippedTopics` wait on the in-flight read (`GetAwaiter().GetResult()`). The test must fail on the "within 1 s" assertion for the gauge and the check. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.35 and T2.52-T2.55 read only the view and `StoreStatus`. This test pins AC-29 through the gauge and the check.
  - Covers: FR-8.5, NFR-4, AC-29.
  - Depends on: T2.55a, T2.35
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/When_the_sweep_is_blocked_indefinitely_should_complete_both_health_checks_within_a_second.cs`.

- [x] **CHARACTERISE: T2.56a - A breaker lookup that throws on an inactive running sweeper reports tripped_topics_unreadable**
  - **USE COMMAND**: `/tdd:test-first when the breaker lookup throws on an inactive sweeper should report tripped topics unreadable`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_the_breaker_lookup_throws_on_an_inactive_sweeper_should_report_tripped_topics_unreadable.cs`
  - Test should verify:
    - The sweeper is running and inactive (last sweep `lock_unavailable`) and the breaker lookup delegate throws `InvalidOperationException`: the check is Degraded with `tripped_topics_unreadable`, remedy kind investigate, and the failure is logged at Error.
    - The same inactive sweeper's gauge, with a lookup that throws: it records 0 and logs the gauge fault once.
    - The sweeper is stopped and the lookup delegate throws: the check is Healthy, and a delegate that counts its calls shows the lookup is never called.
  - 🔁 RED mutation (inactive bullets): return no tripped-topics condition for an inactive sweeper before calling the lookup (the pre-T2.53 `IsActive` gate), in the check and in `SweeperMeter.ObserveTrippedTopics`. The test must fail on the "check is Degraded" assertion and on the "logs the gauge fault" assertion. Revert.
  - 🔁 RED mutation (stopped bullet): remove the check's `if (snapshot.IsStopped) return [];` early return. Assert the call count before the status, so the test fails on "the lookup is never called". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.52 and T2.53 call the lookup on any running sweeper, because the ladder needs to know whether the breaker shares trips. Owner decision (2026-11-05): a lookup that throws on an inactive sweeper is reported as on the active one.
  - Covers: FR-8.3 (the owner-decision exception for the lookup). ADR 0089 *Health signals* and its *Amends* notes for ADRs 0085 and 0086.
  - Depends on: T2.53
  - References: `src/Paramore.Brighter.Outbox.Hosting/HealthChecks/OutboxSweeperInvestigateHealthCheck.cs` (`TrippedTopicsConditionOrNone`). `src/Paramore.Brighter/Observability/SweeperMeter.cs` (`ObserveTrippedTopics`). `tests/Paramore.Brighter.Core.Tests/Sweeping/When_reading_tripped_topics_throws_should_report_tripped_topics_unreadable.cs`.

- [x] **TEST + IMPLEMENT: T2.56b - Unreadable tripped topics do not hide the store-unavailable condition**
  - **USE COMMAND**: `/tdd:test-first when reading tripped topics throws on a shared breaker in its fallback state should report unreadable and store unavailable`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test file: `When_reading_tripped_topics_throws_on_a_shared_breaker_in_fallback_should_report_unreadable_and_store_unavailable.cs`
  - Test should verify:
    - RED: a shared breaker whose `TrippedTopics` throws and whose `StoreStatus` is `(IsUsingFallback: true, LastFailure: "timeout")`, on a running sweeper with three failed sweeps: the check is Degraded with `consecutive_failed_sweeps`, `tripped_topics_unreadable`, then `tripped_topics_store_unavailable` (`exception_type` = `timeout`), in that order.
    - Guard, expected green on arrival: the same breaker with `IsUsingFallback: false` reports `tripped_topics_unreadable` only.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `ThrowingSharedOutboxCircuitBreaker` in `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles` (one class per file): implements `IAmAnOutboxCircuitBreaker` and `IAmASharedOutboxCircuitBreaker`, `TrippedTopics` throws, `StoreStatus` returns the status it is given.
    - In `TrippedTopicsConditionOrNone`, read the topic names and `StoreStatus` separately, so a throw from `TrippedTopics` adds `tripped_topics_unreadable` and the store condition is still evaluated. A throw from the lookup still reports `tripped_topics_unreadable` alone.
  - Covers: FR-8.4, AC-28. ADR 0089 *health conditions* ("reports every condition that applies", in the order `consecutive_failed_sweeps`, `tripped_topics` or `tripped_topics_unreadable`, then `tripped_topics_store_unavailable`).
  - Depends on: T2.55, T2.56a
  - References: `src/Paramore.Brighter.Outbox.Hosting/HealthChecks/OutboxSweeperInvestigateHealthCheck.cs` (`TrippedTopicsConditionOrNone`). `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/ThrowingOutboxCircuitBreaker.cs`.

### Phase 2h - SQL trip stores on real databases

- [x] **TEST + IMPLEMENT: T2.57 - The MsSql trip store passes the write cases against SQL Server**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip store is written to against a real database should keep the later stamp, read microsecond stamps back equal and reject a repeated topic`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker"
  - Test files: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs`, `When_a_microsecond_stamp_is_written_should_read_back_equal.cs` and `When_a_write_repeats_a_topic_should_reject_it_and_change_nothing.cs`, plus a setup-only base class `MsSqlTrippedTopicStoreTestBase.cs` that creates the table from `GetDDL` and drops it after each test
  - Test should verify:
    - The three cases of T2.4, T2.5 and T2.8, each its own test file, pass on a real SQL Server.
    - `GetDDL(table, schema)` creates the table and the secondary index, and the test creates its table from it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `MsSqlTrippedTopicStore(IAmARelationalDbConnectionProvider, string tableName = "BrighterTrippedTopics", string? schemaName = null, TimeSpan? commandTimeout = null)` in `src/Paramore.Brighter.Outbox.MsSql/`.
    - `WriteAsync`: the UPDATE `WITH (UPDLOCK, SERIALIZABLE)` ... `OUTPUT` then INSERT pair per topic, in ordinal topic order, in one transaction and one command batch.
    - `ReadAsync`: return the unmarked rows (a `SELECT ... WHERE EndedAt IS NULL`); `Ended` is empty until T2.57a.
    - Add `public static string GetDDL(string tableName, string? schemaName = null)` creating the four-column table (`NVARCHAR(255)` topic key, `DATETIMEOFFSET(7)` stamps) and the secondary index on the ended marker and stamp.
  - Covers: FR-7.4, NFR-7, AC-33 (write contract part). ADR step 13. OQ-1.
  - Depends on: T2.8, T2.5, T2.2
  - References: `src/Paramore.Brighter.Outbox.MsSql/SqlOutboxBuilder.cs` (`GetDDL` pattern). `tests/Paramore.Brighter.MSSQL.Tests/MsSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.57a - The MsSql trip store marks ended rows and gives each to one caller**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip store ends trips against a real database should mark ended rows for exactly one caller and never delete one`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker"
  - Test files: `When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs`, `When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs` and `When_expired_trips_are_ended_should_mark_the_row_and_never_delete_it.cs`
  - Test should verify:
    - The two cases of T2.6 and T2.7, each its own test file, pass on a real SQL Server: a read marks ended rows and returns each to exactly one caller across 1,000 parallel repetitions, and a write over an ended row revives it only with a later stamp.
    - A read that ends a trip marks the row and never deletes it: afterwards the table still holds the row with the ended marker set (its own test).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `UPDATE ... SET EndedAt = @now OUTPUT INSERTED.Topic, INSERTED.TripTime WHERE EndedAt IS NULL AND TripTime <= @cutoff`, then the unmarked `SELECT`, in one batch.
  - Covers: FR-4.4, FR-7.4, NFR-5, AC-33 (ended contract part). ADR steps 13 and 15.
  - Depends on: T2.57, T2.6, T2.7
  - References: `src/Paramore.Brighter.Outbox.MsSql/SqlOutboxBuilder.cs` (`GetDDL` pattern). `tests/Paramore.Brighter.MSSQL.Tests/MsSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.57b - The MsSql trip store purges only old ended rows and rounds its command timeout**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip store is configured should round its command timeout up to whole seconds and offer a purge that deletes only old ended rows`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker"
  - Test files: `When_the_mssql_trip_store_has_a_command_timeout_should_round_it_up_to_whole_seconds_with_a_minimum_of_one.cs`, `When_the_mssql_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs` and `When_the_mssql_trip_store_runs_should_issue_no_delete_command.cs` (a characterisation test, green on arrival; 🔁 RED mutation: add a `DELETE` to the store's read, and it must fail on the no-`DELETE` assertion), plus the recording test doubles `RecordingConnectionProvider`, `RecordingDbConnection`, `RecordingDbCommand` and `RecordedCommand` in the project's `TestDoubles`
  - Test should verify:
    - `commandTimeout` is rounded up to whole seconds with a minimum of 1, observed on the executed command through a recording connection provider (a test double this task adds that wraps `DbConnection` and `DbCommand` and records `CommandTimeout`).
    - `GetPurgeSql` returns a parameterised `DELETE` with the parameter `@EndedBefore`. Run on a real SQL Server under a connection that may delete, with a bound cutoff, it removes only marked rows whose `EndedAt` is earlier than the cutoff, and never an unmarked row.
    - The store's own commands contain no `DELETE`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Apply the rounding to the command timeout of every command the store runs, creating every command through `connection.CreateCommand()` (never `new SqlCommand`/`new NpgsqlCommand`/`new MySqlCommand`) so the recording connection provider can see its `CommandTimeout`.
    - Add `public static string GetPurgeSql(string tableName, string? schemaName = null)`.
  - Covers: FR-7.4, NFR-3 (command timeout). ADR 0089 *The trip table and the SQL stores*, Alternative 15.
  - Depends on: T2.57a
  - References: `src/Paramore.Brighter.Outbox.MsSql/SqlOutboxBuilder.cs` (`GetDDL` pattern). `tests/Paramore.Brighter.MSSQL.Tests/MsSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.58 - The PostgreSql trip store passes the write cases against PostgreSQL**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip store is written to against a real database should keep the later stamp, read microsecond stamps back equal and reject a repeated topic`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test files: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs`, `When_a_microsecond_stamp_is_written_should_read_back_equal.cs` and `When_a_write_repeats_a_topic_should_reject_it_and_change_nothing.cs`, plus a setup-only base class `PostgreSqlTrippedTopicStoreTestBase.cs` that creates the table from `GetDDL` and drops it after each test
  - Test should verify:
    - The three cases of T2.4, T2.5 and T2.8, each its own test file, pass on a real PostgreSQL, with lower-case column names.
    - `GetDDL(table, schema)` creates the table and the secondary index, and the test creates its table from it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `PostgreSqlTrippedTopicStore` in `src/Paramore.Brighter.Outbox.PostgreSql/` with the constructor shape used by the MsSql store.
    - `WriteAsync`: one `INSERT ... VALUES (...) ON CONFLICT (topic) DO UPDATE SET ... RETURNING topic, prior_trip_time, trip_time, ended_at` in one transaction, topics in ordinal order.
    - `ReadAsync`: return the unmarked rows; `Ended` is empty until T2.58a.
    - Add `GetDDL(tableName, schemaName)` creating the table (`character varying(255)` key, `timestamptz` lower-case columns) and the secondary index.
  - Covers: FR-7.4, NFR-7, AC-33 (write contract part). ADR step 13.
  - Depends on: T2.8, T2.5, T2.2
  - References: `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlOutboxBuilder.cs`. `tests/Paramore.Brighter.PostgresSQL.Tests/PostgresSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.58a - The PostgreSql trip store marks ended rows and gives each to one caller**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip store ends trips against a real database should mark ended rows for exactly one caller and never delete one`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test files: `When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs`, `When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs` and `When_expired_trips_are_ended_should_mark_the_row_and_never_delete_it.cs`
  - Test should verify:
    - The two cases of T2.6 and T2.7, each its own test file, pass on a real PostgreSQL: a read marks ended rows and returns each to exactly one caller across 1,000 parallel repetitions, and a write over an ended row revives it only with a later stamp.
    - A read that ends a trip marks the row and never deletes it: afterwards the table still holds the row with the ended marker set (its own test).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `UPDATE ... SET ended_at = @now WHERE ended_at IS NULL AND trip_time <= @cutoff RETURNING ...`, then the unmarked `SELECT`, in one batch.
  - Covers: FR-4.4, FR-7.4, NFR-5, AC-33 (ended contract part). ADR steps 13 and 15.
  - Depends on: T2.58, T2.6, T2.7
  - References: `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlOutboxBuilder.cs`. `tests/Paramore.Brighter.PostgresSQL.Tests/PostgresSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.58b - The PostgreSql trip store purges only old ended rows and rounds its command timeout**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip store is configured should round its command timeout up to whole seconds and offer a purge that deletes only old ended rows`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test files: `When_the_postgresql_trip_store_has_a_command_timeout_should_round_it_up_to_whole_seconds_with_a_minimum_of_one.cs`, `When_the_postgresql_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs` and `When_the_postgresql_trip_store_runs_should_issue_no_delete_command.cs` (a characterisation test, green on arrival; 🔁 RED mutation: add a `DELETE` to the store's read, and it must fail on the no-`DELETE` assertion), plus the recording test doubles `RecordingConnectionProvider`, `RecordingDbConnection`, `RecordingDbCommand` and `RecordedCommand` in the project's `TestDoubles`
  - Test should verify:
    - `commandTimeout` is rounded up to whole seconds with a minimum of 1, observed on the executed command through a recording connection provider (a test double this task adds that wraps `DbConnection` and `DbCommand` and records `CommandTimeout`).
    - `GetPurgeSql` returns a parameterised `DELETE` with the parameter `@EndedBefore`. Run on a real PostgreSQL under a connection that may delete, with a bound cutoff, it removes only marked rows whose `EndedAt` is earlier than the cutoff, and never an unmarked row.
    - The store's own commands contain no `DELETE`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Apply the rounding to the command timeout of every command the store runs, creating every command through `connection.CreateCommand()` (never `new SqlCommand`/`new NpgsqlCommand`/`new MySqlCommand`) so the recording connection provider can see its `CommandTimeout`.
    - Add `public static string GetPurgeSql(string tableName, string? schemaName = null)`.
  - Covers: FR-7.4, NFR-3 (command timeout). ADR 0089 *The trip table and the SQL stores*, Alternative 15.
  - Depends on: T2.58a
  - References: `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlOutboxBuilder.cs`. `tests/Paramore.Brighter.PostgresSQL.Tests/PostgresSqlTestHelper.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.59 - The MySql trip store passes the write cases against MySQL**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip store is written to against a real database should keep the later stamp, read microsecond stamps back equal and reject a repeated topic`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test files: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs`, `When_a_microsecond_stamp_is_written_should_read_back_equal.cs` and `When_a_write_repeats_a_topic_should_reject_it_and_change_nothing.cs`, plus a setup-only base class `MySqlTrippedTopicStoreTestBase.cs` that creates the table from `GetDDL` and drops it after each test
  - Test should verify:
    - The three cases of T2.4, T2.5 and T2.8, each its own test file, pass on a real MySQL, with `DATETIME(6)` UTC stamps round-tripping exactly.
    - `GetDDL(table, schema)` creates the table and the secondary index, and the test creates its table from it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `MySqlTrippedTopicStore` in `src/Paramore.Brighter.Outbox.MySql/` with the constructor shape used by the MsSql store.
    - `WriteAsync`: `INSERT ... ON DUPLICATE KEY UPDATE` with the left-to-right assignment order `PriorTripTime`, `EndedAt`, `TripTime` and `VALUES()`, then a `SELECT` in the same transaction, topics in ordinal order.
    - `ReadAsync`: return the unmarked rows; `Ended` is empty until T2.59a.
    - Add `GetDDL(tableName, schemaName)` creating the table (`VARCHAR(255)` key, `DATETIME(6)` UTC stamps) and the secondary index.
  - Covers: FR-7.4, NFR-7, AC-33 (write contract part). ADR step 13.
  - Depends on: T2.8, T2.5, T2.2
  - References: `src/Paramore.Brighter.Outbox.MySql/MySqlOutboxBuilder.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.59a - The MySql trip store marks ended rows and gives each to one caller**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip store ends trips against a real database should mark ended rows for exactly one caller and never delete one`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test files: `When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs`, `When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs` and `When_expired_trips_are_ended_should_mark_the_row_and_never_delete_it.cs`
  - Test should verify:
    - The two cases of T2.6 and T2.7, each its own test file, pass on a real MySQL: a read marks ended rows and returns each to exactly one caller across 1,000 parallel repetitions, and a write over an ended row revives it only with a later stamp.
    - A read that ends a trip marks the row and never deletes it: afterwards the table still holds the row with the ended marker set (its own test).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Run the read as an explicit `REPEATABLE READ` transaction: `SELECT ... FOR UPDATE`, the marking `UPDATE` with the same predicate, then the unmarked `SELECT`.
  - Covers: FR-4.4, FR-7.4, NFR-5, AC-33 (ended contract part). ADR steps 13 and 15.
  - Depends on: T2.59, T2.6, T2.7
  - References: `src/Paramore.Brighter.Outbox.MySql/MySqlOutboxBuilder.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **TEST + IMPLEMENT: T2.59b - The MySql trip store purges only old ended rows and rounds its command timeout**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip store is configured should round its command timeout up to whole seconds and offer a purge that deletes only old ended rows`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test files: `When_the_mysql_trip_store_has_a_command_timeout_should_round_it_up_to_whole_seconds_with_a_minimum_of_one.cs`, `When_the_mysql_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs` and `When_the_mysql_trip_store_runs_should_issue_no_delete_command.cs` (a characterisation test, green on arrival; 🔁 RED mutation: add a `DELETE` to the store's read, and it must fail on the no-`DELETE` assertion), plus the recording test doubles `RecordingConnectionProvider`, `RecordingDbConnection`, `RecordingDbCommand` and `RecordedCommand` in the project's `TestDoubles`
  - Test should verify:
    - `commandTimeout` is rounded up to whole seconds with a minimum of 1, observed on the executed command through a recording connection provider (a test double this task adds that wraps `DbConnection` and `DbCommand` and records `CommandTimeout`).
    - `GetPurgeSql` returns a parameterised `DELETE` with the parameter `@EndedBefore`. Run on a real MySQL under a connection that may delete, with a bound cutoff, it removes only marked rows whose `EndedAt` is earlier than the cutoff, and never an unmarked row.
    - The store's own commands contain no `DELETE`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Apply the rounding to the command timeout of every command the store runs, creating every command through `connection.CreateCommand()` (never `new SqlCommand`/`new NpgsqlCommand`/`new MySqlCommand`) so the recording connection provider can see its `CommandTimeout`.
    - Add `public static string GetPurgeSql(string tableName, string? schemaName = null)`.
  - Covers: FR-7.4, NFR-3 (command timeout). ADR 0089 *The trip table and the SQL stores*, Alternative 15.
  - Depends on: T2.59a
  - References: `src/Paramore.Brighter.Outbox.MySql/MySqlOutboxBuilder.cs`. ADR 0089 *The trip table and the SQL stores*.

- [x] **DOC: T2.59c - Amend ADR 0089 for the shared base class `RelationDatabaseTrippedTopicStore`**
  - Amend ADR 0089 (*Key Components*, *The roles, and what each is responsible for*, *Where the pieces live*, *Where each type is touched* and the FR-7.4 line of *Scope*) to say that the three SQL trip stores derive from a public abstract class `RelationDatabaseTrippedTopicStore` in `Paramore.Brighter`, modelled on `RelationDatabaseOutbox`. Add an amendment note to its Status section, as ADRs 0028, 0085 and 0086 do for this spec.
    - **The base holds** what the three stores repeat: the constructor arguments (connection provider, table name, optional command timeout), the rule that a write names each topic once and applies topics in ordinal order, the command timeout rounded up to whole seconds with a minimum of one, command and parameter creation, row-to-`TopicTrip`/`TripWriteResult` mapping, and (from T2.60a) the retry-once-on-deadlock template `RunWithDeadlockRetryAsync` with a protected virtual `IsDeadlock(Exception)` that returns false.
    - **Each derived store keeps** its dialect: the SQL text and quoting, `GetDDL`, `GetPurgeSql`, the shape of its write and read (one batch on MsSql, one `INSERT ... RETURNING` on PostgreSql, an upsert plus `SELECT` and a `REPEATABLE READ` read on MySql), its `IsDeadlock` predicate, and connection and transaction handling, because core targets `netstandard2.0` and cannot assume async disposal.
    - The stores' public constructors, `GetDDL` and `GetPurgeSql` do not change. The base class is new public API in an unreleased package, additive, and needs no `InternalsVisibleTo`.
  - Covers: FR-7.4, NFR-7, NFR-9 (one retry template). ADR step 13.
  - Depends on: T2.59b
  - References: `docs/adr/0089-distributed-outbox-circuit-breaker.md`. `src/Paramore.Brighter/RelationDatabaseOutbox.cs` (the pattern).

- [x] **TEST + IMPLEMENT: T2.59c1 - The SQL trip stores default a null command timeout to 2 seconds**
  - **USE COMMAND**: `/tdd:test-first when a sql trip store is built with no command timeout should run its commands with the default store timeout of 2 seconds`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker" and "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test files: one per project, `When_the_{backend}_trip_store_has_no_command_timeout_should_default_it_to_two_seconds.cs`, using the project's recording connection provider
  - Test should verify:
    - A store built with `commandTimeout` null runs every command it issues with a `CommandTimeout` of 2 seconds, observed through the recording connection provider.
    - A store built with an explicit `commandTimeout` is unchanged: it still rounds up to whole seconds with a minimum of 1.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In each of the three stores, use `commandTimeout ?? TimeSpan.FromSeconds(2)` before the whole-second rounding, so a command always carries a timeout. Change no SQL. Done before T2.59d so the extraction moves no behaviour.
  - Covers: FR-7.4, NFR-3 (command timeout). ADR 0089 *Key Components* (the store constructor row: `commandTimeout` defaults to 2 seconds, the default `StoreTimeout`).
  - Depends on: T2.59c
  - Added 2026-11-07 with the owner's approval of this amendment, after the Phase 2h smells review found ADR 0089 and the three stores disagree.
  - References: `src/Paramore.Brighter.Outbox.MsSql/MsSqlTrippedTopicStore.cs`, `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlTrippedTopicStore.cs`, `src/Paramore.Brighter.Outbox.MySql/MySqlTrippedTopicStore.cs`.

- [x] **STRUCTURAL: T2.59d - Extract `RelationDatabaseTrippedTopicStore` from the three SQL trip stores**
  - **USE COMMAND**: `/refactor:tidy-first extract a RelationDatabaseTrippedTopicStore base class in core, following RelationDatabaseOutbox, and derive MsSqlTrippedTopicStore, PostgreSqlTrippedTopicStore and MySqlTrippedTopicStore from it to remove Duplicated Code`
  - Change:
    - Add `public abstract class RelationDatabaseTrippedTopicStore : IAmATrippedTopicStore` in `src/Paramore.Brighter/CircuitBreaker/`, with the responsibilities T2.59c lists, as protected members. Each store's public constructor, `GetDDL` and `GetPurgeSql` keep their signatures.
    - Move `InOrdinalTopicOrder`, `WholeSecondsAtLeastOne`, `CreateCommand`, `AddParameter` and the row mapping out of the three stores into the base. Leave each store's SQL, quoting, and write and read shape where they are.
    - Do not add the deadlock retry here (T2.60a adds it) and change no SQL.
    - The base compiles for `netstandard2.0`: no `await using`, `DisposeAsync` or `BeginTransactionAsync` in core. A store that wants them keeps that code.
  - Green before and after: every `*TrippedTopicStore*` test in `Paramore.Brighter.MSSQL.Tests` (net10.0 and net9.0), `Paramore.Brighter.PostgresSQL.Tests` and `Paramore.Brighter.MySQL.Tests`, and `Paramore.Brighter.Core.Tests/CircuitBreaker`. Build `Paramore.Brighter`, `Outbox.MsSql`, `Outbox.PostgreSql` and `Outbox.MySql` for every target framework.
  - Covers: ADR step 13. Smells review of 2026-11-07, finding 1.
  - Depends on: T2.59c1
  - References: `src/Paramore.Brighter.Outbox.MsSql/MsSqlTrippedTopicStore.cs`, `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlTrippedTopicStore.cs`, `src/Paramore.Brighter.Outbox.MySql/MySqlTrippedTopicStore.cs`. `src/Paramore.Brighter/RelationDatabaseOutbox.cs`.

- [x] **STRUCTURAL: T2.59e - Share the SQL trip store tests' setup and recording doubles through `Base.Test`**
  - **USE COMMAND**: `/refactor:tidy-first move the Recording test doubles into Paramore.Brighter.Base.Test and give the three trip store test setup bases a shared RelationDatabaseTrippedTopicStoreTestBase, following RelationDatabaseOutboxTest`
  - Change:
    - Move `RecordedCommand`, `RecordingConnectionProvider`, `RecordingDbCommand` and `RecordingDbConnection` from the three `TestDoubles` folders into one set in `tests/Paramore.Brighter.Base.Test/CircuitBreaker/`. Delete the copies.
    - Add `RelationDatabaseTrippedTopicStoreTestBase` there: the table name, the `IAsyncLifetime` that runs the DDL and drops the table, and the `Store` property, with abstract members for the connection provider, the DDL, the drop statement and the store's construction. Each project's `…TrippedTopicStoreTestBase` shrinks to those four members.
    - The test cases stay one per file in each project with their assertions written out. Only setup and doubles are shared.
  - Green before and after: every `*TrippedTopicStore*` test in the three SQL test projects.
  - Covers: smells review of 2026-11-07, findings 1 and 3.
  - Depends on: T2.59d
  - References: `tests/Paramore.Brighter.Base.Test/Outbox/RelationDatabaseOutboxTest.cs` (the pattern). The three `TestDoubles` folders and `*TrippedTopicStoreTestBase.cs` files.

- [x] **TEST + IMPLEMENT: T2.60a - The MsSql trip store retries a deadlock once against SQL Server**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip store write is chosen as a deadlock victim on a real database should retry once and succeed`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker"
  - Test file: `When_the_mssql_trip_store_is_chosen_as_a_deadlock_victim_should_retry_once_and_succeed.cs`
  - Test should verify:
    - Open a test connection and transaction that updates the row of the last topic in ordinal order (say `z`) and runs `SET DEADLOCK_PRIORITY HIGH`, so SQL Server picks the store as the deadlock victim. Start the store's write of `[a, z]`: it locks `a` and blocks on `z`. Then have the test connection update `a`, which closes the cycle.
    - Build the store with a `commandTimeout` of 30 s, well above SQL Server's 5 s deadlock-monitor interval, so the blocked command is chosen as the victim before it times out.
    - The store's write raises SQL Server error 1205 on its first attempt, is retried once after the test connection commits, and then succeeds: the call returns and the stored stamps are the written ones.
    - A non-deadlock failure (the trip table does not exist) is thrown to the caller as it is, so the breaker treats it as a store failure.
    - The same deadlock provoked against the store's read is retried once and succeeds.
    - Only the retry-once case is tested. A second deadlock cannot be provoked on demand on a real database, so that the helper retries exactly once and never loops is checked in review, not by a test.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `RunWithDeadlockRetryAsync` to `RelationDatabaseTrippedTopicStore`, which retries its operation once and never loops, with a protected virtual `IsDeadlock(Exception)` that returns false. Wrap the write and the read of every store in it. `MsSqlTrippedTopicStore` overrides `IsDeadlock` for SQL Server error 1205, so only MsSql retries until T2.60b and T2.60c. Use no test-only seam and no `InternalsVisibleTo`; the test drives a real database.
  - Covers: NFR-9. ADR risk "Two instances' batches deadlock".
  - Depends on: T2.57b, T2.59e
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs`, `src/Paramore.Brighter.Outbox.MsSql/`. ADR 0089 *Risks and Mitigations*.

- [x] **TEST + IMPLEMENT: T2.60b - The PostgreSql trip store retries a deadlock once against PostgreSQL**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip store write is chosen as a deadlock victim on a real database should retry once and succeed`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test file: `When_the_postgresql_trip_store_is_chosen_as_a_deadlock_victim_should_retry_once_and_succeed.cs`
  - Test should verify:
    - Open a test connection and transaction that updates the row of the last topic in ordinal order (`z`). Start the store's write of `[a, z]`: it locks `a` and blocks on `z`. About 200 ms later, well inside the default `deadlock_timeout` of 1 s, have the test connection update `a`. The store has been waiting longest, so its deadlock check fires first and it is the victim.
    - The store's write raises SQLSTATE 40P01 on its first attempt, is retried once after the test connection commits, and then succeeds: the call returns and the stored stamps are the written ones.
    - A non-deadlock failure (the trip table does not exist) is thrown to the caller as it is, so the breaker treats it as a store failure.
    - The same deadlock provoked against the store's read is retried once and succeeds.
    - Only the retry-once case is tested. A second deadlock cannot be provoked on demand on a real database, so that the helper retries exactly once and never loops is checked in review, not by a test.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Override `IsDeadlock` in `PostgreSqlTrippedTopicStore` for SQLSTATE 40P01. The retry template and the wrapping of the write and read are the base class's, from T2.60a. Use no test-only seam and no `InternalsVisibleTo`; the test drives a real database.
  - Covers: NFR-9. ADR risk "Two instances' batches deadlock".
  - Depends on: T2.58b, T2.60a
  - References: `src/Paramore.Brighter.Outbox.PostgreSql/`. ADR 0089 *Risks and Mitigations*.

- [x] **TEST + IMPLEMENT: T2.60c - The MySql trip store retries a deadlock once against MySQL**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip store write is chosen as a deadlock victim on a real database should retry once and succeed`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test file: `When_the_mysql_trip_store_is_chosen_as_a_deadlock_victim_should_retry_once_and_succeed.cs`
  - Test should verify:
    - Open a test connection and transaction that updates the row of the last topic in ordinal order (`z`) and also modifies several padding rows, so InnoDB, which picks the transaction that has changed fewer rows, chooses the store as the victim. Start the store's write of `[a, z]`: it locks `a` and blocks on `z`. Then have the test connection update `a`.
    - The store's write raises ER_LOCK_DEADLOCK (1213) on its first attempt, is retried once after the test connection commits, and then succeeds: the call returns and the stored stamps are the written ones.
    - A non-deadlock failure (the trip table does not exist) is thrown to the caller as it is, so the breaker treats it as a store failure.
    - The same deadlock provoked against the store's read is retried once and succeeds.
    - Only the retry-once case is tested. A second deadlock cannot be provoked on demand on a real database, so that the helper retries exactly once and never loops is checked in review, not by a test.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Override `IsDeadlock` in `MySqlTrippedTopicStore` for ER_LOCK_DEADLOCK (1213). The retry template and the wrapping of the write and read are the base class's, from T2.60a. Use no test-only seam and no `InternalsVisibleTo`; the test drives a real database.
  - Covers: NFR-9. ADR risk "Two instances' batches deadlock".
  - Depends on: T2.59b, T2.60a
  - References: `src/Paramore.Brighter.Outbox.MySql/`. ADR 0089 *Risks and Mitigations*.

- [x] **DOC: T2.60d - Amend ADR 0089 to split the store read into `EndExpiredAsync` and `ReadLiveAsync`**
  - Done 2026-11-09 with the owner's approval of the amendment to the approved design, found by the Phase 2h review: `ReadOnceAsync` updates rows, so a "read" hides its side effect from its callers (command-query separation).
  - ADR 0089 now says: `IAmATrippedTopicStore` has `EndExpiredAsync(now, tripLength)`, the one atomic claim, which marks expired unmarked rows ended and returns exactly those to one caller, and `ReadLiveAsync(now, tripLength)`, which returns the unmarked rows stamped after `now - tripLength` and changes nothing. `TrippedTopicStoreRead` is gone. A read is the two calls, `EndExpiredAsync` first, under one `StoreTimeout`, so a sweep's worst case does not change. The breaker announces the rows `EndExpiredAsync` returned even when `ReadLiveAsync` then fails. `ReadLiveAsync` needs `SELECT` only. Alternative 16 records the first design and why it was replaced.
  - Covers: FR-4.4 (wording), ADR 0089 *How a read ends trips*, *`IAmATrippedTopicStore`*, *The trip table and the SQL stores*, alternative 16.
  - References: `docs/adr/0089-distributed-outbox-circuit-breaker.md`.

- [x] **DOC: T2.60e - Reword FR-4.4 in the requirements for the split read**
  - In `requirements.md`, FR-4.4 and any sentence that says "one read operation" marks rows, say that the operation that marks ended entries is separate from the read of live entries, which changes nothing. No requirement changes: one announcer per Reset, mark and never delete, and `UPDATE` without `DELETE` permission all stand.
  - Covers: FR-4.4.
  - Depends on: T2.60d
  - References: `specs/0039-circuit-breaker-stale-tripped-topics/requirements.md`.

- [x] **TEST + IMPLEMENT: T2.60f - The store contract gains `EndExpiredAsync` and `ReadLiveAsync`, in core and the in-memory store**
  - **USE COMMAND**: `/tdd:test-first when the in-memory trip store ends expired trips and reads live trips should return each ended row to exactly one caller and change nothing on a live read`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test files, one case each: `When_trips_have_run_out_should_end_each_row_and_return_it_to_exactly_one_caller.cs` (over 1,000 repetitions of parallel `EndExpiredAsync(now, tripLength)`), `When_a_live_read_runs_should_change_nothing.cs` (repeated `ReadLiveAsync` returns the same rows, and a later `EndExpiredAsync` still returns each expired row), `When_a_row_has_run_out_but_is_not_ended_should_not_be_live.cs`
  - Test should verify:
    - `EndExpiredAsync` marks each unmarked row stamped at or before `now - tripLength` ended with `EndedAt = now` and returns it to exactly one caller. It returns nothing for a row that is already ended or still live.
    - `ReadLiveAsync` returns only unmarked rows stamped after `now - tripLength`, and changes nothing.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add both members to `IAmATrippedTopicStore` beside `ReadAsync`, which stays until T2.60k. Implement them in `InMemoryTrippedTopicStore` under its one lock.
    - In `RelationDatabaseTrippedTopicStore`, add public `EndExpiredAsync` and `ReadLiveAsync` that run protected abstract `EndExpiredOnceAsync` and `ReadLiveOnceAsync` through the deadlock retry, as `ReadAsync` does. Each SQL store implements them as `throw new NotImplementedException()` until T2.60g, T2.60h and T2.60i replace them.
    - Every test double that implements `IAmATrippedTopicStore` (the `*TrippedTopicStore.cs` files under `Core.Tests` `TestDoubles`) gains both members, forwarding to its inner store, so the project still builds.
  - Covers: FR-4.4, NFR-5. ADR 0089 *`IAmATrippedTopicStore`*.
  - Depends on: T2.60d
  - References: `src/Paramore.Brighter/CircuitBreaker/IAmATrippedTopicStore.cs`, `InMemoryTrippedTopicStore.cs`, `RelationDatabaseTrippedTopicStore.cs`.

- [x] **TEST + IMPLEMENT: T2.60g - The MsSql trip store ends expired trips and reads live trips against SQL Server**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip store ends expired trips and reads live trips against a real database should return each ended row to exactly one caller, never delete, and change nothing on a live read`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker"
  - Test files, one case each: `When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs` (1,000 parallel repetitions), `When_a_live_read_runs_should_change_nothing_and_not_return_an_expired_row.cs`, `When_the_mssql_trip_store_end_expired_is_chosen_as_a_deadlock_victim_should_retry_once_and_succeed.cs`
  - Test should verify:
    - The cases of T2.60f against a real SQL Server, and that a command issued by either call carries the store's command timeout.
    - An `EndExpiredAsync` deadlocked with a held row is retried once and succeeds (the existing read-deadlock test of T2.60a, aimed at the new call).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `EndExpiredOnceAsync`: one `UPDATE ... SET EndedAt = @now OUTPUT INSERTED.Topic, INSERTED.TripTime WHERE EndedAt IS NULL AND TripTime <= @cutoff`. `ReadLiveOnceAsync`: `SELECT Topic, TripTime ... WHERE EndedAt IS NULL AND TripTime > @cutoff`.
  - Covers: FR-4.4, NFR-5, NFR-9. ADR 0089 *The trip table and the SQL stores*.
  - Depends on: T2.60f, T2.60a
  - References: `src/Paramore.Brighter.Outbox.MsSql/MsSqlTrippedTopicStore.cs`.

- [x] **TEST + IMPLEMENT: T2.60h - The PostgreSql trip store ends expired trips and reads live trips against PostgreSQL**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip store ends expired trips and reads live trips against a real database should return each ended row to exactly one caller, never delete, and change nothing on a live read`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test files: the three cases of T2.60g, named for PostgreSQL.
  - Test should verify: the same as T2.60g on a real PostgreSQL.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `EndExpiredOnceAsync`: one `UPDATE ... SET ended_at = @now WHERE ended_at IS NULL AND trip_time <= @cutoff RETURNING topic, trip_time`. `ReadLiveOnceAsync`: `SELECT topic, trip_time ... WHERE ended_at IS NULL AND trip_time > @cutoff`.
  - Covers: FR-4.4, NFR-5, NFR-9. ADR 0089 *The trip table and the SQL stores*.
  - Depends on: T2.60f, T2.60b
  - References: `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlTrippedTopicStore.cs`.

- [x] **TEST + IMPLEMENT: T2.60i - The MySql trip store ends expired trips and reads live trips against MySQL**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip store ends expired trips and reads live trips against a real database should return each ended row to exactly one caller, never delete, and change nothing on a live read`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test files: the three cases of T2.60g, named for MySQL.
  - Test should verify: the same as T2.60g on a real MySQL.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - `EndExpiredOnceAsync`: one transaction at `REPEATABLE READ`, set explicitly: `SELECT ... WHERE EndedAt IS NULL AND TripTime <= @cutoff FOR UPDATE`, then the `UPDATE` with the same predicate. `ReadLiveOnceAsync`: `SELECT Topic, TripTime ... WHERE EndedAt IS NULL AND TripTime > @cutoff`, with no transaction.
  - Covers: FR-4.4, NFR-5, NFR-9. ADR 0089 *The trip table and the SQL stores*.
  - Depends on: T2.60f, T2.60c
  - References: `src/Paramore.Brighter.Outbox.MySql/MySqlTrippedTopicStore.cs`.

- [x] **TEST + IMPLEMENT: T2.60j - The distributed breaker ends expired trips then reads live trips under one store timeout**
  - **USE COMMAND**: `/tdd:test-first when the distributed breaker reads the store should end expired trips then read live trips under one store timeout and announce the ended rows even when the live read fails`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed"
  - Test files, one case each: `When_the_live_read_fails_after_trips_were_ended_should_still_announce_the_resets_and_enter_fallback.cs`, `When_ending_expired_trips_fails_should_not_read_live_trips_and_enter_fallback.cs`, `When_the_two_read_calls_together_take_longer_than_one_store_timeout_should_abandon_the_read_at_the_timeout.cs`
  - Test should verify:
    - A read calls `EndExpiredAsync`, then `ReadLiveAsync`, with one token and one wait for `StoreTimeout` around both.
    - When `EndExpiredAsync` returned rows and `ReadLiveAsync` then fails or times out, each returned row still announces its Reset and leaves the view, and the breaker records the read failure.
    - When `EndExpiredAsync` fails, `ReadLiveAsync` is not called and the breaker records the failure.
    - Every existing breaker test about reads still passes with its double aimed at the calls the breaker now makes.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `MergeStoreIntoViewAsync`, make the one store call the pair of calls. Keep the read's sequence number, the stale-read rule and `EndRowsFrom` for the rows `EndExpiredAsync` returned.
  - Covers: FR-4.4, NFR-3. ADR 0089 *How a read ends trips*, *Refresh on every running sweeper*.
  - Depends on: T2.60f
  - References: `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs`.

- [x] **STRUCTURAL: T2.60k - Remove `ReadAsync` and `TrippedTopicStoreRead` now that nothing calls them**
  - **USE COMMAND**: `/refactor:tidy-first remove ReadAsync and TrippedTopicStoreRead from IAmATrippedTopicStore, the in-memory store, RelationDatabaseTrippedTopicStore and the three SQL trip stores, and aim the tests and test doubles that used them at EndExpiredAsync and ReadLiveAsync`
  - Change:
    - Delete `ReadAsync`, `TrippedTopicStoreRead` and each store's `ReadOnceAsync`. Aim every test, helper and double that called `ReadAsync` at `ReadLiveAsync`, or at `EndExpiredAsync` where the test is about ending. That covers the T2.6 and T2.7 contract tests, the three SQL test bases' read-back, the three read-deadlock tests of T2.60a to T2.60c, and the failure and hang injection in the `Core.Tests` doubles.
    - Change no behaviour.
  - Green before and after: every `*TrippedTopicStore*` test in the three SQL test projects and `Paramore.Brighter.Core.Tests/CircuitBreaker` and `Sweeping`. Build `Paramore.Brighter` and the three `Outbox.*` projects for every target framework.
  - Covers: ADR 0089 alternative 16.
  - Depends on: T2.60g, T2.60h, T2.60i, T2.60j
  - References: `src/Paramore.Brighter/CircuitBreaker/`, the three `*TrippedTopicStore.cs` files, `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed/TestDoubles/`.

- [x] **CHARACTERISE: T2.60 - Overlapping batch writes and reads do not deadlock on MsSql and PostgreSql**
  - **USE COMMAND**: `/tdd:test-first when overlapping trip batches and reads run concurrently against the database should complete without a deadlock failure`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker"
  - Test file: `When_overlapping_trip_batches_run_concurrently_should_not_deadlock.cs` (one per backend; the MySql one is written by T2.60k1, because it was red on arrival: see the owner-approved amendment under T2.60k1)
  - Test should verify:
    - Parallel batches over overlapping topic sets, submitted in different orders, plus concurrent `EndExpiredAsync` and `ReadLiveAsync` calls, repeated many times, all complete.
    - The stored stamps equal the latest written per topic.
  - 🔁 RED mutation: write topics in the order the batch supplies them, with no ordinal sort, and make the deadlock retry call the operation only once, so the retry from T2.60a-T2.60c cannot absorb the deadlock, in one store (MsSql first, then the others). The test submits overlapping topic sets in different orders for a fixed 200 repetitions and must fail on the "all complete" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.57-T2.59a write topics in ordinal order inside one transaction. This test pins it on each real database.
  - Covers: NFR-5, NFR-9. ADR risk "Two instances' batches deadlock".
  - Depends on: T2.60a, T2.60b, T2.60c, T2.60k, T2.57a, T2.58a, T2.59a
  - References: ADR 0089 *Risks and Mitigations*.

- [x] **TEST + IMPLEMENT: T2.60k1 - MySql EndExpiredAsync locks by primary key so overlapping batches and ends do not deadlock**
  - *Added 2026-11-10 with the owner's approval, from the MySql run of T2.60: the overlap test was red on arrival, with `Deadlock found when trying to get lock` reaching the caller after the one retry, on every run. Writers alone and writers with `ReadLiveAsync` pass; writers with `EndExpiredAsync` always deadlock. The cause is the `REPEATABLE READ` `SELECT ... WHERE EndedAt IS NULL AND TripTime <= @cutoff FOR UPDATE`, which takes gap locks over the `(EndedAt, TripTime)` index range that the writers' inserts need. The old combined read had the same shape; the existing tests deadlock only against a held row. `READ COMMITTED` was tried and rejected: it does not remove the deadlock and breaks the race tests.*
  - **USE COMMAND**: `/tdd:test-first when overlapping trip batches and ends run concurrently against MySQL should complete without a deadlock failure`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test file: `When_overlapping_trip_batches_run_concurrently_should_not_deadlock.cs`, the MySql version of the T2.60 test: 200 repetitions of four parallel batches over six topics in alternating orders, with concurrent `EndExpiredAsync` and `ReadLiveAsync`, then each topic holds the latest written stamp.
  - Test should verify: every call completes with no deadlock failure, and the stored stamps equal the latest written per topic. The test is red before the change and stays as the pinning test after it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Keep the explicit `REPEATABLE READ` transaction in `EndExpiredOnceAsync`. A plain `SELECT` finds the candidate topics (`WHERE EndedAt IS NULL AND TripTime <= @cutoff`). Then lock them by primary key in ordinal topic order, the order writers use: `SELECT ... WHERE Topic IN (...) AND EndedAt IS NULL AND TripTime <= @cutoff ORDER BY Topic FOR UPDATE`, which re-checks the predicate under the lock, and `UPDATE` exactly the rows that query returned, by `Topic`. Return those rows. Exactly-once holds because the re-check runs under the row lock.
    - Reword the MySql cell of the *End expired* row in ADR 0089 *The trip table and the SQL stores* to match.
  - Covers: NFR-5, NFR-9, FR-4.4. ADR risk "Two instances' batches deadlock".
  - Depends on: T2.60, T2.60g, T2.60i, T2.60k
  - References: `src/Paramore.Brighter.Outbox.MySql/MySqlTrippedTopicStore.cs`, `docs/adr/0089-*.md`.

### Phase 2i - Provisioning the trip table

- [x] **TEST + IMPLEMENT: T2.61 - BoxType gains TrippedTopics, ordered after outboxes and before inboxes**
  - **USE COMMAND**: `/tdd:test-first when box provisioning runs a trip table provisioner should run it after outboxes and before inboxes`
  - Test location: "tests/Paramore.Brighter.Core.Tests/BoxProvisioning"
  - Test file: `When_box_provisioning_hosted_service_starts_it_should_provision_tripped_topics_after_outbox_before_inbox.cs`
  - Test should verify:
    - Provisioners for Inbox, TrippedTopics and Outbox run in the order Outbox, TrippedTopics, Inbox.
    - The existing `BoxType` values keep their numbers.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Append `TrippedTopics` to `BoxType.cs:29-41`, and add it to `OrderingOrdinal` in `BoxProvisioningHostedService.cs:111-118`.
  - Covers: FR-7.4 (provisioning). OQ-1 (box provisioning). ADR step 14.
  - Depends on: T2.1
  - References: `src/Paramore.Brighter.BoxProvisioning/BoxType.cs:29-41`. `src/Paramore.Brighter.BoxProvisioning/BoxProvisioningHostedService.cs:111-118`. `tests/Paramore.Brighter.Core.Tests/BoxProvisioning/When_box_provisioning_hosted_service_starts_it_should_provision_outbox_before_inbox.cs`.

- [x] **TEST + IMPLEMENT: T2.62 - TrippedTopicsProvisioner runs the backend migration runner for the trip table**
  - **USE COMMAND**: `/tdd:test-first when the tripped topics provisioner runs should guard the identifiers and run the backend migration runner for the trip table`
  - Test location: "tests/Paramore.Brighter.Core.Tests/BoxProvisioning"
  - Test file: `When_the_tripped_topics_provisioner_runs_it_should_invoke_the_migration_runner_for_the_trip_table.cs`
  - Test should verify:
    - The provisioner reports `BoxType.TrippedTopics`, rejects unsafe table or schema names, and calls the runner once with the trip table's name, the schema and `BoxType.TrippedTopics`. The catalog is bound when the runner is built and is T2.63-T2.65's.
    - No payload validation is performed.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicsProvisioner : IAmABoxProvisioner` in `src/Paramore.Brighter.BoxProvisioning/`, as the Spanner provisioners do.
  - Covers: FR-7.4. ADR step 14. Alternative 11 (do not generalise `SqlBoxProvisioner`).
  - Depends on: T2.61
  - References: `src/Paramore.Brighter.BoxProvisioning.Spanner/SpannerOutboxProvisioner.cs`. `docs/adr/0058-box-provisioning-rdd-role-interfaces.md`. `tests/Paramore.Brighter.Core.Tests/BoxProvisioning/TestDoubles/`.

- [x] **TEST + IMPLEMENT: T2.63 - MsSql trip-table provisioning: fresh install, re-run and hand-created table**
  - **USE COMMAND**: `/tdd:test-first when the mssql trip table provisioner runs on a fresh database should create the trip table and be idempotent on re-run`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/BoxProvisioning"
  - Test file: `When_mssql_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table.cs`
  - Test should verify:
    - A fresh install creates the table that `GetDDL` defines and records history keyed by the trip table's name.
    - A re-run is idempotent.
    - A table created by hand from `GetDDL` is bootstrapped, detected through the `TripTime` discriminator.
    - A non-default schema is honoured.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `MsSqlTrippedTopicsMigrationCatalog(tableName, schemaName)`, which calls `MsSqlTrippedTopicStore.GetDDL` as `MsSqlOutboxMigrationCatalog.cs:97` calls `SqlOutboxBuilder.GetDDL`.
    - Add `AddMsSqlTrippedTopics(...)` beside `AddMsSqlOutbox` (`MsSqlBoxProvisioningExtensions.cs:17`).
    - Add a `TrippedTopics => "TripTime"` case to `MsSqlBoxDetectionHelper.DiscriminatorFor` (`:199-204`).
  - Covers: FR-7.4. ADR steps 14 and 15. ADR risk "`GetDDL` and the catalog drift apart".
  - Depends on: T2.62, T2.57
  - References: `src/Paramore.Brighter.BoxProvisioning.MsSql/MsSqlOutboxMigrationCatalog.cs:97`, `MsSqlBoxProvisioningExtensions.cs:17`, `MsSqlBoxDetectionHelper.cs:199-204`. `tests/Paramore.Brighter.MSSQL.Tests/BoxProvisioning/When_mssql_outbox_provisioner_runs_on_fresh_database_it_should_create_outbox_table.cs`.

- [x] **TEST + IMPLEMENT: T2.64 - PostgreSql trip-table provisioning: fresh install, re-run and hand-created table**
  - **USE COMMAND**: `/tdd:test-first when the postgresql trip table provisioner runs on a fresh database should create the trip table and be idempotent on re-run`
  - Test location: "tests/Paramore.Brighter.PostgresSQL.Tests/BoxProvisioning"
  - Test file: `When_postgresql_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table.cs`
  - Test should verify:
    - Fresh install, re-run idempotence, a hand-created table bootstrapped through the `trip_time` discriminator, and a non-default schema.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `PostgreSqlTrippedTopicsMigrationCatalog` and `AddPostgreSqlTrippedTopics`.
    - Add a `TrippedTopics => "trip_time"` case to `PostgreSqlBoxDetectionHelper.DiscriminatorFor` (`:245-247`).
  - Covers: FR-7.4. ADR steps 14 and 15.
  - Depends on: T2.62, T2.58
  - References: `src/Paramore.Brighter.BoxProvisioning.PostgreSql/PostgreSqlBoxDetectionHelper.cs:245-247`, `PostgreSqlOutboxMigrationCatalog.cs`, `PostgreSqlBoxProvisioningExtensions.cs`.

- [x] **TEST + IMPLEMENT: T2.65 - MySql trip-table provisioning: fresh install, re-run and hand-created table**
  - **USE COMMAND**: `/tdd:test-first when the mysql trip table provisioner runs on a fresh database should create the trip table and be idempotent on re-run`
  - Test location: "tests/Paramore.Brighter.MySQL.Tests/BoxProvisioning"
  - Test file: `When_mysql_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table.cs`
  - Test should verify:
    - Fresh install, re-run idempotence, and a hand-created table bootstrapped through the `TripTime` discriminator.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `MySqlTrippedTopicsMigrationCatalog` and `AddMySqlTrippedTopics`.
    - Add a `TrippedTopics => "TripTime"` case to `MySqlBoxDetectionHelper.DiscriminatorFor` (`:194`).
  - Covers: FR-7.4. ADR steps 14 and 15.
  - Depends on: T2.62, T2.59
  - References: `src/Paramore.Brighter.BoxProvisioning.MySql/MySqlBoxDetectionHelper.cs:194`, `MySqlOutboxMigrationCatalog.cs`, `MySqlBoxProvisioningExtensions.cs`.

### Phase 2j - Real-database acceptance

- [x] **CHARACTERISE: T2.66 - On each real database, a trip is shared between breakers, ends by C and survives a restart**
  - **USE COMMAND**: `/tdd:test-first when two distributed breakers share a real database trip table should share a trip, end it by the cooldown duration and keep it across a restart`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test file: `When_two_breakers_share_a_trip_table_should_share_end_and_survive_restart.cs` (one per backend)
  - Test should verify:
    - The trip table is created through the provisioning extensions (T2.63-T2.65).
    - Breaker A trips `orders` and writes it, and breaker B reads it.
    - A recreated breaker lists it after its first read.
    - After C (shared `FakeTimeProvider`), one read marks it ended with exactly one Reset, and neither breaker lists it.
  - 🔁 RED mutation: skip the `UPDATE` that marks ended rows in the SQL read, so ended rows are never marked. The test must fail on the "exactly one Reset" assertion. Revert (per backend).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T2.57a-T2.59a implement the read. This test proves the acceptance criteria on each real database.
  - Covers: AC-33, FR-3.4, FR-4.4, FR-7.4. ADR step 15.
  - Depends on: T2.63, T2.64, T2.65, T2.57a, T2.58a, T2.59a, T2.23
  - References: ADR 0089 *Testing strategy*.

- [x] **CHARACTERISE: T2.67 - Concurrent first trips announce one Trip and one ReTrip on each real database**
  - **USE COMMAND**: `/tdd:test-first when two breakers trip the same topic concurrently against a real database should announce exactly one trip and one retrip`
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker", "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker"
  - Test file: `When_two_breakers_trip_a_topic_concurrently_against_the_database_should_announce_one_trip_and_one_retrip.cs` (one per backend)
  - Test should verify:
    - The AC-11 assertions (listed once, one Trip and one ReTrip, ends C after the later stamp), repeated 1,000 times against each database, with both breakers tripping through trip batches.
  - 🔁 RED mutation: replace the atomic upsert with a read-then-insert/update, so two writers can both insert. The test must fail on the "exactly one Trip and one ReTrip" assertion within its 1,000 repetitions. Revert (per backend).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The key-range lock (MsSql) or native upsert (PostgreSql, MySql) from T2.57-T2.59a delivers this.
  - Covers: FR-3.3, NFR-5, AC-11 (database parity). ADR risk "Two first trips both insert".
  - Depends on: T2.66
  - References: ADR 0089 *Testing strategy*, final paragraph.

### Phase 2k - Dependency guard and Phase 2 verification

- [!] **CHARACTERISE: T2.68 - A core-only project gains no new package** (DROPPED 2026-11-18, owner approved: the package-graph test is orthogonal to this work and was fragile; the test and `ExpectedCorePackages.txt` are removed, and AC-38 is dropped from requirements.md)
  - **USE COMMAND**: `/tdd:test-first when a project references only paramore brighter should have no new package in its dependency graph`
  - Test location: "tests/Paramore.Brighter.Core.Tests/Architecture"
  - Test file: `When_a_project_references_only_core_should_have_no_new_package_dependency.cs`
  - Test should verify:
    - The package dependencies of `Paramore.Brighter`, read from its `obj/project.assets.json`, match a checked-in expected list (`ExpectedCorePackages.txt`, beside the test, one `Id Version` per line) created by the T2.68 author from `dotnet list src/Paramore.Brighter package --include-transitive` run at the T1.15 merge commit, in the same form the test reads from `project.assets.json` (direct plus transitive, per target framework). The test runs offline.
  - 🔁 RED mutation: temporarily add a `PackageReference` to `src/Paramore.Brighter/Paramore.Brighter.csproj`. The test must fail on the package-list assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The stores live in existing Outbox packages, and core uses `Microsoft.Bcl.TimeProvider`, which it already references.
  - Covers: NFR-7, AC-38. ADR *Testing strategy* (AC-38 package-graph test).
  - Depends on: T2.59b
  - References: `tests/Paramore.Brighter.Core.Tests/Architecture/When_the_solution_is_built_it_should_declare_no_container_types_in_core.cs`. `src/Directory.Build.props`.

- [x] **PROJECT: T2.69 - Phase 2 verification: compatibility, full suites and database parity**
  - Build the solution. Run `Core.Tests` (`CircuitBreaker`, `Sweeping`, `Observability/Metrics`, `Confirmation`, `CommandProcessors`, `BoxProvisioning`, `Architecture`) and the MSSQL, PostgresSQL and MySQL test projects against real databases (`/test-infra:run-tests`).
  - AC-31: `ListedTopicsCircuitBreaker` and `ThrowingOutboxCircuitBreaker` are unchanged, `IAmAnOutboxCircuitBreaker` is unchanged, and every existing Sweeping and Metrics test passes unchanged.
  - Confirm the unchanged list in ADR 0089 *Where each type is touched* (`OutboxSweeperState`, `RemedyCondition`, the counter attributes, the sync `Dispatch()` path, the control-bus breakers).
  - Database parity: every contract case and acceptance test passes on all three backends.
  - Covers: NFR-1, AC-31, NFR-9 (suite-wide), FR-7.4.
  - Depends on: T2.1-T2.68
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/TestDoubles/ListedTopicsCircuitBreaker.cs`, `ThrowingOutboxCircuitBreaker.cs`.

### Phase 2l - Decision records, release notes and Docs list

- [x] **DOC: T2.70 - Add amendment notes to ADRs 0028, 0058, 0085 and 0086**
  - Add or extend a short amendment note in the Status section of each ADR that points to ADR 0089 and names the parts that change:
    - `docs/adr/0028-support-circuit-breaking-of-topics.md`: extend the T1.14a note to all three replaced decisions.
    - `docs/adr/0058-outbox-circuit-breaker-trip-logging.md`: extend the T1.14a note with the distributed announcer rules and the `circuit_breaker.cooldown_duration` span attribute.
    - `docs/adr/0085-track-outbox-sweeper-state-and-publish-gauges.md`: no `IsActive` gating for shared breakers, and the breaker lookup runs on every running sweeper (a throwing lookup records 0 and logs the fault on an inactive sweeper too). Not `0085-gcp-purge-server-boundary.md`.
    - `docs/adr/0086-sweeper-remedy-health-checks.md`: the new `tripped_topics` applies-when rule, `tripped_topics_store_unavailable`, and the breaker lookup on every running sweeper (a throwing lookup reports `tripped_topics_unreadable` on an inactive sweeper too).
  - Update frontmatter with `/adr:write_adr_metadata` where relevant.
  - Confirm that ADR 0089 is Accepted and that ADR 0088 needs no amendment.
  - Covers: FR-9.1, AC-34 (ADR part). OQ-11. ADR step 16. Amendments to 0028/0058/0085/0086.
  - Depends on: T2.69
  - References: `docs/adr/0089-distributed-outbox-circuit-breaker.md` (*Amends*).

- [x] **DOC: T2.71 - Complete the FR-9.2 release notes in the existing marked section**
  - Check the `<!-- spec: 0039-circuit-breaker-stale-tripped-topics -->` section under `## Master` in `release_notes.md` (from commit 7f650ff19, possibly narrowed in T1.14). Adjust it with `/spec:write_release_notes`, without rewriting it blindly, so that it names:
    - the new breaker, `IAmAnOutboxCircuitBreakerAsync`, `IAmATripBatch`, `IAmASharedOutboxCircuitBreaker`, and the options `CooldownDuration`, `ClockSkewLeeway` and `StoreTimeout`;
    - the D default and its effect on existing users (FR-7.2);
    - the request-path change, the latency of up to `StoreTimeout`, and write amplification of one write per distinct topic per dispatch call (FR-3.5);
    - the health-signal changes: no gating for shared breakers, and `tripped_topics_store_unavailable` (FR-8);
    - the breaking-change bullets for the `TimedOutboxSweeper` constructor and `BoxType`;
    - the SQL stores, provisioning extensions, `GetDDL` and `GetPurgeSql`.
  - Covers: FR-9.2, AC-34 (release-notes part). ADR step 16.
  - Depends on: T2.70
  - References: `release_notes.md:3-17`.

- [x] **DOC: T2.72 - List the BrighterCommand/Docs changes in the PR description**
  - In the Phase 2 PR description, list the pages to change in BrighterCommand/Docs (writing them is tracked separately):
    - Circuit-breaker page: register `DistributedOutboxCircuitBreaker` (and `InMemoryOutboxCircuitBreaker`) as a singleton shared with the mediator (FR-7.3). The clock assumption: hosts run NTP, and `ClockSkewLeeway` covers residual skew. The table name passed to the store must match the one passed to `Add{Backend}TrippedTopics`. Set the store's `commandTimeout` equal to `StoreTimeout`, and keep `StoreTimeout` at or under half of `TimerInterval`. The purge script (`GetPurgeSql`, with the `@EndedBefore` cutoff the operator binds) runs under a separate account with `DELETE` permission, so the application account needs only `SELECT`, `INSERT` and `UPDATE`.
    - Telemetry page: with the distributed breaker every instance reports the deployment-wide count, so alert on `max` across instances, not `sum`. Counts agree within `TimerInterval` + `StoreTimeout` (FR-8.7). The new span attribute. The difference in announcement rate between breakers.
    - Health-check page: the `tripped_topics_store_unavailable` condition, its `exception_type`, and the changed applies-when rule for `tripped_topics`.
  - End the PR description with the attribution line required by the session.
  - Covers: FR-9.3, FR-7.3, FR-8.7, AC-35. ADR step 16.
  - Depends on: T2.71
  - References: ADR 0089 *Constructing and registering the pieces* and *Why 2 seconds for the store timeout*.

### Phase 2m - Refactoring

*Scheduled by `/refactor:smells` against Phase 2i (`524b5410a..HEAD`) on 2026-11-11.*

- [x] **DOC: T2.73 - Decide how BoxType is handled so a new box type cannot fall into the inbox branch**
  - Smell: Repeated Switches — `SqlBoxProvisioner.cs:90` (`BoxType == BoxType.Outbox ? OutBoxTableName : InBoxTableName` maps every other box type to the inbox table name), `BoxProvisioningHostedService.OrderingOrdinal`, and the `DiscriminatorFor` switch in each backend's detection helper.
  - Refactoring: Replace Conditional with Polymorphism, or Decompose Conditional so `SqlBoxProvisioner` fails loudly on a box type it does not handle. Both change a public signature or behaviour, so this is a decision, not a tidy.
  - Decide which, and write an ADR if the polymorphic route is chosen. A loud failure in `SqlBoxProvisioner` is a behaviour change and goes through `/tdd:test-first`.
  - Depends on: T2.62

- [x] **DOC: T2.74 - Amend ADR 0089 so the store contract takes a `TripWindow` in place of `(now, tripLength)`**
  - Smell: Data Clumps (Phase 2h smells review, finding 2). `IAmATrippedTopicStore.EndExpiredAsync` and `ReadLiveAsync` take `(DateTimeOffset now, TimeSpan tripLength)`, and every store derives `now - tripLength` itself. The types are unreleased, so the public signature can change now.
  - Amend the contract block (`EndExpiredAsync(TripWindow window, CancellationToken)` and `ReadLiveAsync(TripWindow window, CancellationToken)`), the two operation-table rows, and the read description. A `TripWindow` is a public `readonly record struct TripWindow(DateTimeOffset Now, TimeSpan TripLength)` in `Paramore.Brighter.CircuitBreaker` with a computed `Cutoff` (`Now - TripLength`).
  - Add an amendment note to the ADR's Status section, with the owner's approval, as for the `ReadAsync` split.
  - Commit as `docs:`.
  - Depends on: T2.73

- [x] **STRUCTURAL: T2.75 - Replace `(now, tripLength)` with `TripWindow` across the trip store contract**
  - Run with `/refactor:tidy-first introduce a TripWindow value for the (now, tripLength) pair of the trip store contract, so each store reads window.Cutoff instead of subtracting`.
  - Change the interface, `InMemoryTrippedTopicStore`, `RelationDatabaseTrippedTopicStore` (including the protected `EndExpiredOnceAsync` and `ReadLiveOnceAsync`), the MsSql, PostgreSql and MySql stores, `DistributedOutboxCircuitBreaker.ExpiredThenLiveRead` (one window per read, built from the time provider and trip length), and every test double and test that calls the store.
  - Behaviour is unchanged and no new test is written. Validate with the full `Core.Tests` suite on both TFMs and the MSSQL, PostgreSQL and MySQL suites. Build every target of the touched `src` projects, including netstandard2.0.
  - Commit as `refactor:`.
  - Depends on: T2.74

---

## Phase 3 - A trip store for every outbox

### Phase 3a - The generated trip store suite, proven on MsSql, PostgreSql and MySql

- [x] **STRUCTURAL: T3.1 - Add the trip store suite's test helpers to Base.Test**
  - **USE COMMAND**: `/refactor:tidy-first add TrippedTopicStoreOperationCounter and TrippedTopicStoreCancellationSetup to Paramore.Brighter.Base.Test/CircuitBreaker beside RelationDatabaseTrippedTopicStoreTestBase, following OutstandingCountCancellationSetup, and give RecordingConnectionProvider a constructor that takes the counter`
  - Change:
    - Add `TrippedTopicStoreOperationCounter`, a thread-safe count of backend operations with `Increment()`, `Count` and `Reset()`. Each provider increments it at the boundary its backend offers: commands for SQL, command events for MongoDb, requests for DynamoDB and RPCs for Firestore.
    - Add `TrippedTopicStoreCancellationSetup`: a store, whether the backend is held, how to release it, the `TrippedTopicStoreOperationCounter` that the store's operations increment, and `ClientCancellationException`, the `Type?` of the exception the backend's client ends a cancelled call with (null when it ends one with `OperationCanceledException`). ADR 0093's provider table names the first three parts; the last two are tasks-only additions. The counter lets T3.13's held branch assert AC-51's "starts no further operation". The client exception lets it accept a driver that reports the cancellation in its own exception, as `OutstandingCountCancellationSetup.ClientCancellationException` and `OutstandingCountCancellationOutboxBaseTests.cs:66-68` do (`SqlException`, `PostgresException`, `MySqlException`, `SqliteException`). A not-held setup's counter is unused; that branch counts through `CreateCountingStoreAsync`. Model it on `tests/Paramore.Brighter.Base.Test/Outbox/OutstandingCountCancellationSetup.cs`.
    - Add a second `RecordingConnectionProvider` constructor, `(IAmARelationalDbConnectionProvider inner, TrippedTopicStoreOperationCounter counter)`. Pass the counter through `RecordingDbConnection` to `RecordingDbCommand`, whose `Record()` calls `counter.Increment()` as well as recording the command. The existing constructor records only, as now. This is the SQL providers' counting boundary in T3.6, T3.22 and T3.35.
    - Nothing uses them yet. No production code changes.
  - Green before and after: `Paramore.Brighter.Base.Test` builds, and every `CircuitBreaker` test in `Paramore.Brighter.MSSQL.Tests`, `Paramore.Brighter.PostgresSQL.Tests` and `Paramore.Brighter.MySQL.Tests` passes.
  - Covers: NFR-10 (groundwork). ADR 0093 step 1, *`IAmATrippedTopicStoreProvider`*.
  - Depends on: T2.75
  - References: `tests/Paramore.Brighter.Base.Test/CircuitBreaker/RelationDatabaseTrippedTopicStoreTestBase.cs`, `tests/Paramore.Brighter.Base.Test/Outbox/OutstandingCountCancellationSetup.cs`, `tests/Paramore.Brighter.Base.Test/CircuitBreaker/RecordingConnectionProvider.cs`, `RecordingDbConnection.cs`, `RecordingDbCommand.cs:91`. ADR 0093 *`IAmATrippedTopicStoreProvider`*.

- [x] **TEST + IMPLEMENT: T3.2 - One trip store entry renders the provider interface into the circuit breaker folder**
  - **USE COMMAND**: `/tdd:test-first when a test configuration declares one trip store should render the trip store provider interface into CircuitBreaker/Generated/TrippedTopics in the circuit breaker namespace`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/TrippedTopicStoreGenerator"
  - Test file: `When_generating_with_a_single_trip_store_should_render_the_provider_interface_into_the_circuit_breaker_folder.cs`
  - Test should verify:
    - A `TestConfiguration` with `Namespace` `My.Tests` and one `TrippedTopicStore` entry (a `StoreType`, a `StoreProvider`, a `Category` and a `CollectionName`, with no `Namespace` of its own) renders `IAmATrippedTopicStoreProvider.cs` into `{DestinationFolder}/CircuitBreaker/Generated/TrippedTopics/`.
    - The rendered file's namespace is `My.Tests.CircuitBreaker.TrippedTopics`, inherited from the root because the entry sets none.
    - The interface declares `CreateStoreAsync`, `CreateStoreOverTheSameTable`, `CreateCountingStoreAsync(TrippedTopicStoreOperationCounter)`, `CountRowsAsync`, `PrepareCancellationAsync(TimeSpan holdFor)` and `DeleteStoreAsync`, as ADR 0093's provider table gives them.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicStoreConfiguration` in `tools/Paramore.Brighter.Test.Generator/Configuration/`. It has `StoreType`, `StoreProvider`, `Namespace`, `Category` and `CollectionName`, and a defaults-from-root step like `OutboxConfiguration.WithDefaultsFrom`. Every property is a string or a value type. The gap marks arrive in T3.14.
    - Add `TrippedTopicStore` to `TestConfiguration.cs`, after `Outboxes` at `:65`.
    - Add `TrippedTopicStoreGenerator : BaseGenerator` with `GenerateAsync` over one private `Suites` description, as `OutboxGenerator.cs:88` does.
    - Add `Templates/TrippedTopics/IAmATrippedTopicStoreProvider.cs.liquid`. The case templates arrive in T3.7-T3.13.
  - Covers: NFR-10, AC-46 (provider interface). ADR 0093 step 2, *`TrippedTopicStoreGenerator` and its templates*, *Why a new generator rather than another `OutboxGenerator` suite*.
  - Depends on: T3.1
  - References: `tools/Paramore.Brighter.Test.Generator/Configuration/TestConfiguration.cs:60-65`, `tools/Paramore.Brighter.Test.Generator/Generators/OutboxGenerator.cs:48-124`, `tools/Paramore.Brighter.Test.Generator/Generators/GenerationSuite.cs`, `tests/Paramore.Brighter.Test.Generator.Tests/OutboxGenerator/When_generating_with_single_outbox_should_emit_sync_and_async_suites.cs`.

- [x] **TEST + IMPLEMENT: T3.3 - Named trip store entries each render into their own folder without changing the configuration**
  - **USE COMMAND**: `/tdd:test-first when a test configuration declares named trip stores should render each into CircuitBreaker/{name}/Generated/TrippedTopics and leave the configuration unchanged`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/TrippedTopicStoreGenerator"
  - Test files: `When_generating_with_named_trip_stores_should_render_each_into_its_own_folder.cs`, `When_planning_trip_stores_twice_should_not_change_the_configuration.cs`
  - Test should verify:
    - `TrippedTopicStores` with entries `Firestore` and `Spanner` renders into `CircuitBreaker/Firestore/Generated/TrippedTopics` and `CircuitBreaker/Spanner/Generated/TrippedTopics`, in the namespaces `{Namespace}.CircuitBreaker.Firestore.TrippedTopics` and `{Namespace}.CircuitBreaker.Spanner.TrippedTopics`.
    - Planning or generating twice leaves the caller's `TrippedTopicStoreConfiguration` objects unchanged, because each entry is copied with `MemberwiseClone`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicStores` (`Dictionary<string, TrippedTopicStoreConfiguration>?`) to `TestConfiguration`, after `TrippedTopicStore`.
    - In `Suites`, describe one suite per named entry. Copy each entry with `MemberwiseClone`, as `OutboxConfiguration.WithPrefix` does.
  - Covers: NFR-10, AC-47 (one entry per trip table). ADR 0093 step 2.
  - Depends on: T3.2
  - References: `tools/Paramore.Brighter.Test.Generator/Generators/OutboxGenerator.cs:100-117`, `tools/Paramore.Brighter.Test.Generator/Configuration/OutboxConfiguration.cs` (`WithPrefix`), `tests/Paramore.Brighter.Test.Generator.Tests/GeneratorPlan/When_planning_twice_should_not_change_the_configuration.cs`.

- [x] **TEST + IMPLEMENT: T3.4 - A configuration with no trip store renders no trip store files**
  - **USE COMMAND**: `/tdd:test-first when a test configuration declares no trip store should log it and render no trip store files`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/TrippedTopicStoreGenerator"
  - Test file: `When_generating_without_a_trip_store_configuration_should_log_and_render_nothing.cs`
  - Test should verify:
    - A configuration with an `Outbox` and neither `TrippedTopicStore` nor `TrippedTopicStores` completes, writes nothing under `CircuitBreaker/`, and logs that no trip store is configured.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the `else` branch to `Suites` that logs and returns no suites, as `OutboxGenerator.cs:118-121` does.
  - Covers: NFR-10. ADR 0093 step 2.
  - Depends on: T3.3
  - References: `tests/Paramore.Brighter.Test.Generator.Tests/OutboxGenerator/When_generating_without_outbox_configuration_should_log_and_complete.cs`.

- [x] **TEST + IMPLEMENT: T3.5 - The trip store plan lists exactly the files the generator writes, and the run and the tree audit use it**
  - **USE COMMAND**: `/tdd:test-first when the trip store generator is planned should list exactly the files it writes, and the generator run and the generated tree audit should include it`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/GeneratorPlan"
  - Test file: `When_planning_a_trip_store_should_cover_every_file_it_generates.cs`
  - Test should verify:
    - For one entry and for named entries, `TrippedTopicStoreGenerator.Plan(configuration)` returns exactly the set of paths that `GenerateAsync` writes into a temporary destination.
    - `GeneratedTreeAudit`'s expected files include the trip store plan, so the existing `When_auditing_the_generated_tree_should_find_no_missing_files` and `..._no_orphans` audits cover the `TrippedTopics` folders.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `Plan` over the same `Suites`, as `OutboxGenerator.Plan` (`:68`) does.
    - Call `new TrippedTopicStoreGenerator(...).GenerateAsync(configuration)` in `Program.cs:90-97`, after `OutboxGenerator`.
    - Add the plan to `ExpectedFilesUnder` in `GeneratedTreeAudit.cs:158-188`.
  - Covers: NFR-10. ADR 0093 step 2 ("a plan that matches the generated files").
  - Depends on: T3.4
  - References: `tools/Paramore.Brighter.Test.Generator/Program.cs:90-97`, `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/GeneratedTreeAudit.cs:158-188`, `tests/Paramore.Brighter.Test.Generator.Tests/GeneratorPlan/When_planning_a_gateway_should_cover_every_suite_it_generates.cs`.

- [x] **PROJECT: T3.6 - The MSSQL, PostgresSQL and MySQL test projects declare a trip store and a provider, and render the provider interface**
  - Add a `TrippedTopicStore` entry to each `test-configuration.json`. Declare one entry, not one per Text or Binary outbox. For example, in `tests/Paramore.Brighter.MSSQL.Tests/test-configuration.json`:
    `"TrippedTopicStore": { "StoreType": "Paramore.Brighter.Outbox.MsSql.MsSqlTrippedTopicStore", "StoreProvider": "Paramore.Brighter.MSSQL.Tests.CircuitBreaker.MsSqlTrippedTopicStoreProvider", "Category": "MSSQL", "CollectionName": "MSSQLTrippedTopicStore" }`.
    PostgresSQL uses `Category` `PostgresSql` and `PostgreSqlTrippedTopicStore`. MySQL uses `Category` `MySQL` and `MySqlTrippedTopicStore`.
  - Add the hand-written providers `MsSqlTrippedTopicStoreProvider`, `PostgresTrippedTopicStoreProvider` and `MySqlTrippedTopicStoreProvider` in each project's `CircuitBreaker/` folder. Each implements the generated `IAmATrippedTopicStoreProvider`:
    - `CreateStoreAsync` creates a trip table with a unique name from the store's `GetDDL` and returns a store over it.
    - `CreateStoreOverTheSameTable` returns a new store object over that table.
    - `CreateCountingStoreAsync` returns a store over `new RecordingConnectionProvider(inner, counter)` (T3.1), which increments the counter for each command.
    - `CountRowsAsync` counts every row, ended rows included.
    - `PrepareCancellationAsync` holds a row or table lock in an open transaction, as `DeadlockRowHolder` does, and releases it on dispose. Its store is over `new RecordingConnectionProvider(inner, setup's counter)` (T3.1), as `CreateCountingStoreAsync`'s is, with a command timeout that outlasts T3.13's `holdFor` of 10 seconds (for example 30 seconds). Its `ClientCancellationException` is the driver's, as the held outstanding-count stores give it: `SqlException` (`HeldMsSqlOutstandingCountStore.cs:66`), `PostgresException` and `MySqlException`.
    - `DeleteStoreAsync` drops the table and never throws.
  - Build the generator, regenerate the three projects, and build them for every target framework. The provider interface is the only file rendered under `CircuitBreaker/Generated/TrippedTopics`. The generated namespace (`{Namespace}.CircuitBreaker.TrippedTopics`) is a child of the hand-written one, so the case files that T3.7-T3.13 render beside the hand-written ones of the same name compile until T3.17-T3.19 retire the duplicates.
  - Covers: NFR-10, AC-47 (three of the outbox test projects). ADR 0093 step 4, the provider table in *`TrippedTopicStoreGenerator` and its templates*.
  - Depends on: T3.5
  - References: `tests/Paramore.Brighter.MSSQL.Tests/test-configuration.json`, `tests/Paramore.Brighter.PostgresSQL.Tests/test-configuration.json`, `tests/Paramore.Brighter.MySQL.Tests/test-configuration.json`, `tests/Paramore.Brighter.Base.Test/CircuitBreaker/RecordingConnectionProvider.cs`, `tests/Paramore.Brighter.Base.Test/CircuitBreaker/DeadlockRowHolder.cs`, `generate-test.sh`.

- [x] **CHARACTERISE: T3.7 - Generated case: a write keeps the later stamp and returns the prior, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when a trip is written at t1, t2 and t0 should keep t2 and return prior t1 on the second write, rendered from the trip store template into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into "tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/Generated/TrippedTopics", "tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker/Generated/TrippedTopics" and "tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker/Generated/TrippedTopics"
  - Test file: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs.liquid`, and its three rendered copies
  - Test should verify:
    - Over a store from `CreateStoreAsync`, writes of `orders` at t1, then t2 > t1, then t0 < t1 leave the stored stamp at t2, read back through `ReadLiveAsync`.
    - The second write returns prior stamp t1, and the third returns the stored t2 and moves nothing.
    - The test class carries `[Trait("Category", "{{ Category }}")]` and deletes the store in `DisposeAsync`.
  - 🔁 RED mutation: in `RelationDatabaseTrippedTopicStore.ToResult` (`:336`), return `null` as the prior stamp. The test must fail on the "second write returns prior t1" assertion on all three databases. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. The three stores already meet this (T2.57-T2.59). If a rendered case fails on one database, the template is wrong: fix the template, not the store (ADR 0093 *Why the suite is proven on the existing stores first*).
  - Covers: NFR-10, NFR-11, AC-46, AC-48 (later stamp). ADR 0093 steps 3 and 4, template row 1.
  - Depends on: T3.6
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs` (the hand-written original), `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:336`.

- [x] **CHARACTERISE: T3.8 - Generated case: an ended trip is revived only by a later stamp, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when an ended trip is written with an equal, earlier or later stamp should stay ended unless the stamp is later, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_an_ended_trip_is_written_should_revive_it_only_with_a_later_stamp.cs.liquid`, and its three rendered copies
  - Test should verify:
    - `orders` is written at t1 and marked ended by `EndExpiredAsync` over a `TripWindow` past its trip length.
    - A write at t1, or at an earlier stamp, returns the row as still ended, and `ReadLiveAsync` does not list it.
    - A write at t2 > t1 revives it: the result is not ended, and `ReadLiveAsync` lists it at t2.
  - 🔁 RED mutation: in `MsSqlTrippedTopicStore`'s write, set `EndedAt = NULL` on every matched row, whatever the stamp. The MsSql copy must fail on the "equal stamp leaves it ended" assertion. Repeat with the matching `CASE` in the PostgreSql write and with MySql's ``IF(`EndedAt` IS NOT NULL AND VALUES(`TripTime`) <= `TripTime`, `EndedAt`, NULL)`` (`MySqlTrippedTopicStore.cs:272`), replacing it with `NULL`. Revert each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, NFR-5, AC-46, AC-48 (revive). ADR 0093 steps 3 and 4, template row 2.
  - Depends on: T3.7
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs`.

- [x] **CHARACTERISE: T3.9 - Generated case: an expired trip is ended for exactly one of 8 racing callers, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when eight callers race to end one expired trip should return it to exactly one caller, a caller that throws counting as returning nothing, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_readers_race_over_an_expired_trip_should_end_it_for_exactly_one_caller.cs.liquid`, and its three rendered copies
  - Test should verify:
    - One expired `orders` row and 8 concurrent `EndExpiredAsync` calls, started together through a barrier.
    - Exactly one call returns the row. The case fails when none or more than one does.
    - A call that throws counts as returning nothing. The template's comment states the per-backend outcome from ADR 0093 template row 3 (rolled back on the relational stores and Firestore; on MongoDb and DynamoDB the row is left ended and unannounced).
  - 🔁 RED mutation, one store at a time, so every caller marks and returns the row:
    - MsSql and PostgreSql: drop the ended-at test from the end-expired `UPDATE` predicate, `EndedAt IS NULL` in `MsSqlTrippedTopicStore.cs:140` and `ended_at IS NULL` in `PostgreSqlTrippedTopicStore.cs:138`.
    - MySql: drop `` `EndedAt` IS NULL `` from `EXPIRED_ROW_PREDICATE` (`MySqlTrippedTopicStore.cs:48`), which both the candidate `SELECT` and the `SELECT ... FOR UPDATE` use. Its `UPDATE` in `MarkEndedAsync` has no `EndedAt` predicate.
    - That backend's copy must fail on "exactly one". Revert each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, NFR-5, FR-4.4, AC-46, AC-48 (racing end). ADR 0093 steps 3 and 4, template row 3. Risk "the Spanner emulator runs one read-write transaction at a time" (the throw-counts-as-nothing rule).
  - Depends on: T3.8
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs`.

- [x] **CHARACTERISE: T3.10 - Generated case: a live read changes nothing and no operation deletes a row, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when live trips are read should return only live rows, return the same rows twice, leave a run-out row unmarked and never reduce the row count, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_a_live_read_runs_should_change_nothing_and_delete_no_row.cs.liquid`, and its three rendered copies
  - Test should verify:
    - The table holds a live row, a run-out row that is not marked ended, and a marked row.
    - `ReadLiveAsync` returns only the live row, and returns the same rows when called twice.
    - A later `EndExpiredAsync` still returns the run-out row, so the read did not mark it.
    - `CountRowsAsync` never falls across writes, live reads and end-expired calls.
  - 🔁 RED mutation: in `RelationDatabaseTrippedTopicStore.ReadLiveAsync` (`:107`), run `EndExpiredOnceAsync` before `ReadLiveOnceAsync`. The test must fail on the "a later `EndExpiredAsync` still returns the run-out row" assertion. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, FR-10.6, FR-4.4 (a read never ends an entry), AC-46, AC-48 (live read, no delete). ADR 0093 steps 3 and 4, template row 4.
  - Depends on: T3.9
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_a_live_read_runs_should_change_nothing_and_not_return_an_expired_row.cs`, `When_expired_trips_are_ended_should_mark_the_row_and_never_delete_it.cs`.

- [x] **CHARACTERISE: T3.11 - Generated case: a recreated store keeps its trips and is of the configured StoreType, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when the trip store is recreated over the same table should read the first store's trip, and the store should be of the configured store type, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_the_store_is_recreated_over_the_same_table_should_keep_its_trips.cs.liquid`, and its three rendered copies
  - Test should verify:
    - A trip written through the store from `CreateStoreAsync` is returned by `ReadLiveAsync` on the store from `CreateStoreOverTheSameTable`, with an equal stamp.
    - The provider's store is of type `{{ StoreType }}` (an `Assert.IsType`).
    - The template holds a method that assigns a `{{ StoreType }}` to an `IAmATrippedTopicStore` variable. The project then does not compile when the configured type does not implement the contract. That check holds wherever the project builds, Spanner included, and reads no `project.assets.json`.
  - 🔁 RED mutation, one per store, each applied and reverted alone:
    - MsSql: in `MsSqlTrippedTopicStore.WriteOnceAsync`, remove `transaction.CommitAsync` (`MsSqlTrippedTopicStore.cs:186`).
    - PostgreSql: `WriteOnceAsync` is one autocommit statement with no transaction (`PostgreSqlTrippedTopicStore.cs:157-174`), so replace the upsert with a `SELECT` of the same columns, which stores nothing.
    - MySql: in `MySqlTrippedTopicStore.WriteOnceAsync`, remove `transaction.CommitAsync` (`MySqlTrippedTopicStore.cs:189`).
    - Each store's copy must fail on "the second store reads the trip".
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, FR-10.3, FR-10.10 (compile-time `StoreType` check), AC-46, AC-49. ADR 0093 steps 3 and 4, template row 5, *How the suite is generated and enforced* (the restart case's two checks).
  - Depends on: T3.10
  - References: `src/Paramore.Brighter.Outbox.MsSql/MsSqlTrippedTopicStore.cs:158-186`.

- [x] **CHARACTERISE: T3.12 - Generated case: a read over many ended trips makes the same number of operations, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when end expired and read live run over ten and then a thousand ended trips should make the same number of backend operations, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_a_read_runs_over_many_ended_trips_should_make_the_same_number_of_operations.cs.liquid`, and its three rendered copies
  - Test should verify:
    - Over a table seeded with 10 rows marked ended, the counter from `CreateCountingStoreAsync` records the operations of one `EndExpiredAsync` plus one `ReadLiveAsync`.
    - Over 1,000 rows marked ended, the count is the same. The two counts come from one provider, so a constant offset at the counting boundary cancels out.
    - The case seeds through `WriteAsync` in calls of at most 100 topics, so no store's per-call write limit (Firestore's 500) is reached before that store batches its writes.
    - A template comment says that on DynamoDB both tables fit in one scan page, so T3.68 covers P.
  - 🔁 RED mutation: in `MsSqlTrippedTopicStore.ReadLiveOnceAsync`, read the table in pages of 100 rows, ended rows included, and filter in C#. The MsSql copy must fail on "the same count". Repeat in the PostgreSql and MySql live reads. Revert each.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, FR-10.7, NFR-2, AC-46, AC-50. ADR 0093 steps 3 and 4, template row 6. Risk "a provider counts operations at the wrong boundary".
  - Depends on: T3.11
  - References: `tests/Paramore.Brighter.Base.Test/CircuitBreaker/RecordingConnectionProvider.cs`.

- [x] **CHARACTERISE: T3.13 - Generated case: a cancelled call ends with the cancellation, on MsSql, PostgreSql and MySql**
  - **USE COMMAND**: `/tdd:test-first when a trip store call is cancelled while the backend is held should end the call with the cancellation, rendered into the three sql test projects`
  - Test location: "tools/Paramore.Brighter.Test.Generator/Templates/TrippedTopics", rendered into the three projects' `CircuitBreaker/Generated/TrippedTopics`
  - Test file: `When_a_trip_store_call_is_cancelled_should_end_the_call.cs.liquid`, and its three rendered copies
  - Test should verify:
    - The cancelled call is `EndExpiredAsync`, over one run-out row.
    - Held branch: `PrepareCancellationAsync(holdFor)`, with `holdFor` 10 seconds, returns a held store. 10 seconds is under the held store's command timeout (T3.6, T3.22) and under MySQL's default `innodb_lock_wait_timeout` of 50 seconds, so no driver timeout can end the call while it is held. The test awaits the call to completion, bounded by `holdFor` plus 5 seconds, and asserts first that it ended with the cancellation, then that it ended well before `holdFor`. `EndExpiredAsync` on it, with a token cancelled after a short delay, ends with the cancellation well before `holdFor`: an `OperationCanceledException`, or an exception of the setup's `ClientCancellationException` type, as `OutstandingCountCancellationOutboxBaseTests.cs:66-68` accepts. The call does not complete synchronously before its first `await`: the returned task is not completed when the call returns. It starts no further operation: once `holdFor` has elapsed, the hold is released and a further settle delay of twice the cancel delay has passed, the setup's counter is no higher than when the call ended.
    - Not-held branch, where the provider reports the backend cannot be held and gives the reason: `EndExpiredAsync` on a store from `CreateCountingStoreAsync`, with a token already cancelled, does not throw synchronously; the returned task ends cancelled with `OperationCanceledException`; and that store's counter records no backend operation. A not-held store meets this by checking the token before its first backend call (each store task, T3.35, T3.45, T3.61 and T3.76, says so), because its counting boundary (a command event, an SDK decorator, a gRPC interceptor) can see a call before the client checks the token. The reason names the tracked issue for held-backend cancellation on that backend.
  - 🔁 RED mutation, one per store, each applied and reverted alone, passing `CancellationToken.None` to the command that blocks on the held row:
    - MsSql and PostgreSql: pass `CancellationToken.None` to the `QueryTripsAsync` call in each store's `EndExpiredOnceAsync` (`MsSqlTrippedTopicStore.cs:130-142`, `PostgreSqlTrippedTopicStore.cs:129-142`), so both of its awaits get it: the blocked `ExecuteReaderAsync` and the `ReadAsync` loop in `ReadTripsAsync` (`RelationDatabaseTrippedTopicStore.cs:300-315`, `:322-329`). Mutating only `ExecuteReaderAsync` is not enough: `SqlDataReader.ReadAsync` would end on the cancelled token once the hold is released, and the copy would fail on "well before `holdFor`" instead, as the MySql bullet explains for its own awaits.
    - MySql: one mutation that passes `CancellationToken.None` to every await in `EndExpiredOnceAsync` after `BeginTransactionAsync` (`MySqlTrippedTopicStore.cs:144-154`): the candidate `SELECT` through `QueryTripsAsync`, the `SELECT ... FOR UPDATE` command and its `ReadTripsAsync` in `LockStillExpiredAsync` (`:210-211`), the `UPDATE` in `MarkEndedAsync` (`:215-226`) and `transaction.CommitAsync` (`:154`). The `FOR UPDATE` and the `UPDATE` are the commands a held row blocks; the candidate `SELECT` is a consistent read that it does not. Mutating only the blocked commands is not enough: once the hold is released, the next await on the cancelled token throws `OperationCanceledException` late, and the copy would fail on "well before `holdFor`" instead.
    - Under each mutation the call does not end with the cancellation: the held store's command timeout outlasts `holdFor` (T3.6), so the call returns normally once the hold is released, and no driver exception is thrown that the client-exception slot could accept. Each store's copy must fail on "ends with the cancellation".
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Fix template defects in the template.
  - Covers: NFR-10, NFR-11, FR-10.5, NFR-3, AC-46, AC-51. ADR 0093 steps 3 and 4, template row 7.
  - Depends on: T3.12
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:81,:300`, `tests/Paramore.Brighter.Base.Test/Outbox/OutstandingCountCancellationOutboxBaseTests.cs`.

- [x] **TEST + IMPLEMENT: T3.14 - A trip store gap mark renders only its case as a deferred skip naming the issue**
  - **USE COMMAND**: `/tdd:test-first when a trip store case has a gap mark should render that case as a skipped fact naming the tracked issue and leave the other cases as facts`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/TrippedTopicStoreGenerator"
  - Test file: `When_a_trip_store_gap_is_marked_should_render_that_case_as_a_deferred_skip.cs`
  - Test should verify:
    - For each of the seven gap marks in turn (`LaterStampGap`, `ReviveGap`, `RacingEndGap`, `LiveReadGap`, `RestartGap`, `ReadCostGap`, `CancellationGap`), set to `4711`, the matching case renders `[Fact(Skip = "Deferred: #4711 ...")]`, and the other six render as plain `[Fact]`.
    - With no mark, all seven cases and the provider interface are rendered. This is the template half of AC-46.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the seven `int?` gap properties to `TrippedTopicStoreConfiguration`, and the `Skip` branch to each case template, using the wording of `OutstandingCountAgeGap`.
  - Covers: NFR-10, AC-46, AC-47 ("a skipped case names a tracked issue"). ADR 0093 step 2 ("gap marks rendering `Skip`"), *How the suite is generated and enforced*.
  - Depends on: T3.13
  - References: `tools/Paramore.Brighter.Test.Generator/Configuration/OutboxConfiguration.cs:104-116`, `tests/Paramore.Brighter.Test.Generator.Tests/OutboxGenerator/When_an_outstanding_count_gap_is_marked_should_render_a_deferred_skip.cs`.

- [x] **DOC: T3.15 - Describe the TrippedTopics suite in generated_tests.md**
  - In `.agent_instructions/generated_tests.md`, beside the `OutstandingCount` section:
    - Add `CircuitBreaker/Generated/TrippedTopics` to the *Architecture* tree.
    - Add a **TrippedTopics** row set to *Templates*: the provider interface and the seven cases, one line each, as ADR 0093's template table gives them.
    - Add the `TrippedTopicStore` / `TrippedTopicStores` fields and the seven gap marks to *Configuration*.
    - Add a *Trip Store Provider Pattern* subsection: one entry per trip table, not per outbox variant; the six provider members; the counting boundary per backend; `PrepareCancellationAsync` and the setup's counter and `ClientCancellationException`.
    - Add the trip store projects to *Projects Using the Generator*, and `Templates/TrippedTopics/` to *Step 1* of *How to Modify Generated Tests*.
  - Covers: AC-46 (the description). NFR-10. ADR 0093 step 3.
  - Depends on: T3.14
  - References: `.agent_instructions/generated_tests.md:9-48,:97-135,:347-370,:437-445`.

- [x] **PROJECT: T3.16 - Phase 3a verification: the generated suite is green on SQL Server, PostgreSQL and MySQL**
  - Build the generator, run `./generate-test.sh`, and confirm `git status` shows no change under any `Generated/` folder beyond the `TrippedTopics` folders of the three SQL projects.
  - Run `tests/Paramore.Brighter.Test.Generator.Tests`, including both generated-tree audits.
  - Run the MSSQL, PostgresSQL and MySQL test projects against their containers (`/test-infra:run-tests`) on every test target framework. All seven generated cases pass with no gap mark on all three databases, and every hand-written `CircuitBreaker` test still passes.
  - Confirm that no file under `src/` changed in Phase 3a (NFR-11: `IAmATrippedTopicStore`, `RelationDatabaseTrippedTopicStore` and the three stores keep their shape).
  - This is the risk mitigation for "a template defect is read as a store defect". No new store starts until this task is ticked.
  - Covers: NFR-10, NFR-11, NFR-12, AC-47 (three projects). ADR 0093 step 4, *Why the suite is proven on the existing stores first*, Risk row 1.
  - Depends on: T3.15
  - References: `generate-test.sh`, `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/`.

- [x] **STRUCTURAL: T3.17 - Retire the MsSql hand-written cases that a green generated case duplicates**
  - **USE COMMAND**: `/refactor:tidy-first delete each hand-written MsSql trip store case whose generated TrippedTopics case is green on SQL Server and asserts the same thing`
  - Change:
    - For each file in `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/`, compare it with its generated counterpart and delete it only if the generated case asserts the same thing.
      - Candidates: `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs`, `When_a_trip_is_written_over_an_ended_row_should_revive_only_with_a_later_stamp.cs`, `When_a_live_read_runs_should_change_nothing_and_not_return_an_expired_row.cs` and `When_expired_trips_are_ended_should_mark_the_row_and_never_delete_it.cs`.
      - Keep `When_readers_race_over_an_expired_row_should_end_it_for_exactly_one_caller.cs` unless the generated case asserts the same thing: the hand-written one runs 1,000 repetitions and the generated one runs 8 callers once.
    - Keep every backend-specific case: microsecond stamp, repeated topic, deadlock retry and non-deadlock failure, command timeout rounding and default, purge, no-`DELETE`, unsafe name, shared and closed connection, schema, overlapping batches, and both breaker acceptance tests.
    - Record each deletion and each kept candidate, with the reason, in the commit message. One commit for this backend.
  - Green before and after: the MSSQL generated `TrippedTopics` suite and every remaining test in `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/`, on net10.0 and net9.0.
  - Covers: NFR-10 (the retirement decision, per backend). ADR 0093 step 5, the retirement rule in *How the suite is generated and enforced*.
  - Depends on: T3.16
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/`.

- [x] **STRUCTURAL: T3.18 - Retire the PostgreSql hand-written cases that a green generated case duplicates**
  - **USE COMMAND**: `/refactor:tidy-first delete each hand-written PostgreSql trip store case whose generated TrippedTopics case is green on PostgreSQL and asserts the same thing`
  - Change: as T3.17, for `tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker/`, in its own commit.
  - Green before and after: the PostgresSQL generated `TrippedTopics` suite and every remaining test in `tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker/`.
  - Covers: NFR-10. ADR 0093 step 5.
  - Depends on: T3.17
  - References: `tests/Paramore.Brighter.PostgresSQL.Tests/CircuitBreaker/`.

- [x] **STRUCTURAL: T3.19 - Retire the MySql hand-written cases that a green generated case duplicates**
  - **USE COMMAND**: `/refactor:tidy-first delete each hand-written MySql trip store case whose generated TrippedTopics case is green on MySQL and asserts the same thing`
  - Change: as T3.17, for `tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker/`, in its own commit. The Core in-memory store cases stay, because no outbox project renders the in-memory store.
  - Green before and after: the MySQL generated `TrippedTopics` suite and every remaining test in `tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker/`.
  - Covers: NFR-10. ADR 0093 step 5.
  - Depends on: T3.18
  - References: `tests/Paramore.Brighter.MySQL.Tests/CircuitBreaker/`.

### Phase 3b - Sqlite

- [x] **PROJECT: T3.20 - Check that the SQLite native library supports UPSERT with RETURNING on every target**
  - The ADR says Microsoft.Data.Sqlite 10.0.12 ships SQLite 3.35 or later through SQLitePCLRaw 2.1, but that is unverified (*Why the Sqlite upsert needs no probe*). Check it before T3.22 relies on it:
    - Run `SELECT sqlite_version()` from `tests/Paramore.Brighter.Sqlite.Tests` on each test target framework.
    - Run one `INSERT ... ON CONFLICT (Topic) DO UPDATE SET ... RETURNING ...` against a temporary file.
    - Confirm from `Directory.Packages.props:88-89` and the restore graph that `Paramore.Brighter.Outbox.Sqlite` (`netstandard2.0;net8.0;net9.0;net10.0`) gets the same native bundle on every target.
  - Record the versions in the commit message (`chore:`, no code change). If any target is below 3.35, stop and ask: ADR 0093 rejects alternative 10 (probe then upsert in `BEGIN IMMEDIATE`), so a lower version reopens the design.
  - Covers: FR-10.4 (precondition). ADR 0093 *Why the Sqlite upsert needs no probe*, and the requirements' last *Additional Context* bullet (Sqlite: how the upsert returns the prior stamp).
  - Depends on: T3.16
  - References: `Directory.Packages.props:88-89`, `src/Paramore.Brighter.Outbox.Sqlite/Paramore.Brighter.Outbox.Sqlite.csproj`, `src/Directory.Build.props:42`.

- [x] **STRUCTURAL: T3.21 - Move SqliteOutbox's abandon-on-cancel guard into an internal type**
  - **USE COMMAND**: `/refactor:tidy-first extract the abandoned-reads guard of SqliteOutbox into an internal type in Paramore.Brighter.Outbox.Sqlite, with SqliteOutbox's behaviour unchanged`
  - Change:
    - Move `AbandonedReads`, `Abandon` and `EndsBeforeCancellationAsync`, and the offload-or-inline decision in `ReadFromStoreAsync` (`SqliteOutbox.cs:113-171`), into one internal type in `src/Paramore.Brighter.Outbox.Sqlite/`. Suggested name: `SqliteAbandonOnCancelGuard`. It runs a call on the thread pool, stops waiting when the token is cancelled, observes the abandoned task, and makes a later call wait for an abandoned one.
    - Keep the inline path for a token that cannot be cancelled, as `SqliteOutbox` has it today, so a `CancellationToken.None` read still runs inline. No new option or branch is added here; T3.23 adds the always-offload option with the test that needs it.
  - Green before and after: all of `tests/Paramore.Brighter.Sqlite.Tests/Outbox/`, generated and hand-written, the outstanding-count cancellation cases included, on every test target framework. Build `Paramore.Brighter.Outbox.Sqlite` for `netstandard2.0`, `net8.0`, `net9.0` and `net10.0`.
  - Covers: FR-10.5 (groundwork). ADR 0093 step 6, *Why Sqlite work runs on the thread pool*, *Where each type is touched* (`SqliteOutbox` row).
  - Depends on: T3.16
  - References: `src/Paramore.Brighter.Outbox.Sqlite/SqliteOutbox.cs:113-171`.

- [x] **TEST + IMPLEMENT: T3.22 - The Sqlite trip store passes the generated trip store suite over a file**
  - **USE COMMAND**: `/tdd:test-first when the sqlite trip store runs the generated trip store suite over a file database should pass every contract case`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test files: the seven generated cases, rendered from a new `TrippedTopicStore` entry in `tests/Paramore.Brighter.Sqlite.Tests/test-configuration.json`. Declare one entry for the Text and Binary outboxes: `"StoreType": "Paramore.Brighter.Outbox.Sqlite.SqliteTrippedTopicStore"`, `"Category": "Sqlite"`. Add the hand-written `SqliteTrippedTopicStoreProvider`:
    - The store is over a temporary file, never `:memory:`, with a unique table from `GetDDL`.
    - Counting is through `RecordingConnectionProvider`'s counter constructor (T3.1).
    - The backend is held by a second connection's `BEGIN IMMEDIATE` on the file. The held store is over a `RecordingConnectionProvider` built with the setup's counter (T3.1), with a command timeout that outlasts T3.13's `holdFor` of 10 seconds (for example 30 seconds), so a `SQLITE_BUSY` at the default 2 seconds (T3.25) cannot pass for the cancellation. Its `ClientCancellationException` is `SqliteException`, as `HeldSqliteOutstandingCountStore.cs:66` gives it. An abandoned statement still completes after the release; that is not a further operation, because no new command is started.
    - `DeleteStoreAsync` drops the table and deletes the file.
  - Test should verify:
    - All seven generated cases pass (RED first: the store type does not exist, so the project does not compile).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `SqliteTrippedTopicStore : RelationDatabaseTrippedTopicStore` in `src/Paramore.Brighter.Outbox.Sqlite/`, with constructor `(IAmARelationalDbConnectionProvider connectionProvider, string tableName = "BrighterTrippedTopics", TimeSpan? commandTimeout = null)`. The second constructor arrives in T3.26.
    - Add `public static string GetDDL(string tableName)`: one script that creates the table (`Topic TEXT` primary key with binary collation, `TripTime INTEGER`, `PriorTripTime INTEGER NULL`, `EndedAt INTEGER NULL`) and the `(EndedAt, TripTime)` index if they do not exist.
    - Write: one autocommit `INSERT ... VALUES ... ON CONFLICT (Topic) DO UPDATE SET ... RETURNING Topic, PriorTripTime, TripTime, EndedAt`, with PostgreSql's `CASE` rules and `max()`. No explicit transaction and no `BEGIN IMMEDIATE`.
    - End expired: one `UPDATE ... SET EndedAt = @now WHERE EndedAt IS NULL AND TripTime <= @cutoff RETURNING Topic, TripTime`.
    - Read live: one `SELECT`.
    - Override `AddStampParameter` (`RelationDatabaseTrippedTopicStore.cs:225`) and `ReadStamp` (`:349`) to bind and read UTC ticks as `INTEGER`.
    - Run every call through T3.21's guard. T3.23 adds always-offload.
  - Covers: FR-10, FR-10.1, FR-10.2, FR-10.3, FR-10.4, FR-10.5, NFR-10, AC-47 (Sqlite), AC-48, AC-49, AC-50, AC-51. ADR 0093 step 7, the Sqlite rows of both store tables, *Why UTC ticks where the native time type is not exact*, *`SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`*.
  - Depends on: T3.20, T3.21, T3.16
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:44,:127-147,:225,:349`, `src/Paramore.Brighter.Outbox.PostgreSql/PostgreSqlTrippedTopicStore.cs` (the `CASE` rules), `src/Paramore.Brighter.Outbox.Sqlite/SqliteOutboxBuilder.cs` (`GetDDL` pattern), `tests/Paramore.Brighter.Sqlite.Tests/test-configuration.json`.

- [x] **TEST + IMPLEMENT: T3.23 - A Sqlite trip store call with CancellationToken.None does not block its caller**
  - **USE COMMAND**: `/tdd:test-first when a sqlite trip store call is made with CancellationToken.None while the database is write locked should return an incomplete task without blocking the calling thread, and a read should run off the calling thread`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_a_sqlite_trip_store_call_has_an_uncancellable_token_should_not_block_its_caller.cs`
  - Test should verify:
    - A second connection holds `BEGIN IMMEDIATE` on the file. `WriteAsync` and `EndExpiredAsync`, each called with `CancellationToken.None`, return within 100 ms with a task that is not completed. Each task completes only after the lock is released.
    - `ReadLiveAsync` is not held by the lock: `BEGIN IMMEDIATE` does not block a Sqlite reader (readers still take a shared lock, and in WAL mode read the last commit). So the read is checked over a store whose connection provider blocks synchronously in `GetConnectionAsync` on a gate the test opens (a `ManualResetEventSlim` with a 5-second bound, so a RED run ends), standing in for a step Microsoft.Data.Sqlite runs synchronously. Called with `CancellationToken.None`, `ReadLiveAsync` returns within 100 ms with a task that is not completed, and the task completes after the gate is opened. On the inline path the call does not return until the gate opens or its bound runs out.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add an option to T3.21's guard (for example `offloadUncancellableCalls`) that offloads a call whose token cannot be cancelled, and makes that call wait behind an abandoned one as a cancellable call does. `SqliteOutbox` leaves it off, so its behaviour is unchanged; `SqliteTrippedTopicStore` turns it on.
  - Covers: FR-10.5, NFR-3. ADR 0093 *Why Sqlite work runs on the thread pool* (second paragraph), the Sqlite cancellation cell of the property-5 table.
  - Depends on: T3.22
  - References: `src/Paramore.Brighter.Outbox.Sqlite/SqliteOutbox.cs:118-122` (the inline path the store must not take), `src/Paramore.Brighter/CircuitBreaker/IAmATrippedTopicStore.cs`.


- [x] **CHARACTERISE: T3.23a - A Sqlite trip store call after an abandoned one waits for it to finish**
  - **USE COMMAND**: `/tdd:test-first when a sqlite trip store call was abandoned on cancellation and another call starts should wait for the abandoned call to finish before running`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_a_sqlite_trip_store_call_follows_an_abandoned_one_should_wait_for_it.cs`
  - Test should verify:
    - A second connection holds `BEGIN IMMEDIATE`. A `WriteAsync` whose token is cancelled ends with `OperationCanceledException` and is abandoned while still blocked.
    - A following `ReadLiveAsync`, with a cancellable token that is never cancelled, does not complete before the lock is released and the abandoned write has finished, then completes and returns the abandoned write's row. The store's command timeout outlasts the hold, so the abandoned write commits once the lock is released.
  - Green on arrival: T3.21 moved the wait behind an abandoned call into the guard, and T3.22 runs every call through it.
  - 🔁 RED mutation: in the guard, start a call without waiting for the abandoned calls (skip the `EndsBeforeCancellationAsync(AbandonedReads, ...)` step). The test must fail on "does not complete before the abandoned write has finished". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.5, NFR-3, AC-51 (Sqlite: a cancelled call blocked on the lock ends with the cancellation). ADR 0093 *Why Sqlite work runs on the thread pool* (the wait behind an abandoned call), the Sqlite cancellation cell of the property-5 table.
  - Depends on: T3.23
  - References: `src/Paramore.Brighter.Outbox.Sqlite/SqliteOutbox.cs:124-127` (the wait before a call starts).

- [x] **TEST + IMPLEMENT: T3.24 - The Sqlite trip store retries SQLITE_BUSY_SNAPSHOT once and does not retry a plain SQLITE_BUSY**
  - **USE COMMAND**: `/tdd:test-first when a sqlite trip store call fails with SQLITE_BUSY_SNAPSHOT should retry it once and succeed, and when it fails with plain SQLITE_BUSY should throw without retrying`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_the_sqlite_trip_store_meets_a_stale_wal_snapshot_should_retry_once_and_succeed.cs`
  - Test should verify:
    - Provoke a stale WAL snapshot against the real file. If that cannot be done reliably, use a connection provider over the real file whose first command throws `SqliteException` with error code 5 and extended code 517 (`SQLITE_BUSY_SNAPSHOT`).
    - The call is run a second time and returns the written result.
    - A first failure with code 5 and extended code 5 (plain `SQLITE_BUSY`) reaches the caller with no second attempt.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Override `IsDeadlock` (`RelationDatabaseTrippedTopicStore.cs:172`) to return true only for a `SqliteException` whose `SqliteExtendedErrorCode` is 517.
  - Covers: FR-10.4. ADR 0093 step 7, *`SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`* (`IsDeadlock` row and the plain `SQLITE_BUSY` note), Key Components "retries a stale WAL snapshot".
  - Depends on: T3.22
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:151-172`, `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_the_mssql_trip_store_fails_for_a_reason_other_than_a_deadlock_should_throw_without_retrying.cs`.

- [x] **CHARACTERISE: T3.25 - A Sqlite trip store write behind a held write lock ends at the command timeout without a retry**
  - **USE COMMAND**: `/tdd:test-first when a sqlite trip store write waits behind another connection's write lock should fail at its command timeout with SQLITE_BUSY and make one attempt`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_a_sqlite_write_lock_is_held_past_the_command_timeout_should_fail_without_a_retry.cs`
  - Test should verify:
    - A second connection holds `BEGIN IMMEDIATE`. A store with `commandTimeout` of 1 s fails a `WriteAsync` with `SqliteException` code 5 in about 1 s, not 2.
    - A recording connection provider shows one command executed.
  - 🔁 RED mutation: make `SqliteTrippedTopicStore.IsDeadlock` return true for any `SqliteException` with code 5. The test must fail on "one command executed" (two are run, taking about 2 s). Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.24 retries only 517, and the base applies the command timeout.
  - Covers: FR-10.4, NFR-3. ADR 0093 step 7 ("a held write lock that ends at the command timeout without a retry"), the Sqlite cancellation cell ("A blocked step ends at the command timeout"), Consequences Negative (one writer).
  - Depends on: T3.24
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs` (command timeout rounding).

- [x] **TEST + IMPLEMENT: T3.26 - A Sqlite trip store built from a relational database configuration shares its file with another store**
  - **USE COMMAND**: `/tdd:test-first when a sqlite trip store is built from a relational database configuration over a file should share trips with another store over that file and serialise their writes`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file.cs`
  - The RED is the missing configuration constructor. The second store, over its own connection with pooling off, stands in for a second process: SQLite locks the file per connection, so two connections in one process contend as two processes do.
  - Test should verify:
    - Two stores, each built with `new SqliteTrippedTopicStore(new RelationalDatabaseConfiguration(connectionString, ...))` over the same temporary file with pooling off, stand for two processes that share only the file. Each reads the other's written trip.
    - 50 concurrent writes split across the two stores all complete, and every topic is stored once with its latest stamp.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the constructor `(IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics", TimeSpan? commandTimeout = null)`, which builds a `SqliteConnectionProvider` as `SqliteOutbox`'s one-argument constructor does.
  - Covers: FR-10.2, FR-10.3, AC-49. ADR 0093 step 7 ("two processes over one file"), *Why a store per outbox, and not per lock provider*, the constructor rows of *`SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`*. Alternative 3.
  - Depends on: T3.22
  - References: `src/Paramore.Brighter.Outbox.Sqlite/SqliteOutbox.cs` (one-argument constructor).

- [x] **TEST + IMPLEMENT: T3.27 - The Sqlite purge deletes only rows marked ended before the cutoff**
  - **USE COMMAND**: `/tdd:test-first when the sqlite purge runs with a cutoff bound as utc ticks should delete only rows marked ended before it and keep unmarked and revived rows`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_the_sqlite_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`
  - Test should verify:
    - `GetPurgeSql(table)` is a parameterised `DELETE` with `@EndedBefore`.
    - Bound as UTC ticks and run, it removes rows whose `EndedAt` is before the cutoff, and keeps rows marked after it, unmarked rows, and a row revived by a later write.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `public static string GetPurgeSql(string tableName)`.
  - Covers: FR-10.6. ADR 0093 step 7, the Sqlite row of *How trip rows are removed* and rule 7.
  - Depends on: T3.22
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_the_mssql_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`.

- [x] **TEST + IMPLEMENT: T3.28 - The Sqlite trip store and its scripts reject an unsafe table name**
  - **USE COMMAND**: `/tdd:test-first when the sqlite trip store or its ddl or purge script is given an unsafe table name should throw a configuration exception`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_the_sqlite_trip_store_is_given_an_unsafe_name_should_throw.cs`
  - Test should verify:
    - A name such as `trips; DROP TABLE x` makes both constructors, `GetDDL` and `GetPurgeSql` throw `ConfigurationException`, before any connection is opened.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard `GetDDL` and `GetPurgeSql` with `Identifiers.AssertSafe`. The constructors use the base's `RequireSafeNames` (`RelationDatabaseTrippedTopicStore.cs:260`).
  - Covers: FR-10A.6. ADR 0093 Scope FR-10A.6, the error column of *`SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`*.
  - Depends on: T3.27
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_the_mssql_trip_store_is_given_an_unsafe_name_should_throw.cs`.

- [x] **CHARACTERISE: T3.29 - A read over a missing Sqlite trip table falls back through the breaker with one read-failure Warning naming the table**
  - **USE COMMAND**: `/tdd:test-first when a distributed breaker reads through a sqlite trip store whose table does not exist should fall back, log one read failure warning naming the table and report the failure in store status`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker"
  - Test file: `When_the_sqlite_trip_table_is_missing_should_fall_back_and_name_the_table.cs`
  - Test should verify:
    - A `DistributedOutboxCircuitBreaker` over a `SqliteTrippedTopicStore` whose table was never created. The order is fixed, because the breaker keeps one last failure type for reads and writes: a failure of the same type as the last one logs `ReadStillFailing` at Debug, not `ReadFailed` at Warning (`DistributedOutboxCircuitBreaker.cs:150-157`, `:729-756`). A local trip's write starts on the thread pool at once (`:214-226`), so a trip made before the first read could fail first and turn that read's Warning into a Debug.
    - The first read (`ReadTrippedTopicsAsync`), before any trip, does not throw and logs one `ReadFailed` Warning carrying a `SqliteException` whose message contains `no such table: {name}`.
    - Then the breaker trips `orders` and runs a second read. A read made while the first read's store call has not settled is skipped and logs nothing (`MergeStoreIntoViewAsync` returns when `_readGuard` is held, released by a continuation on `Settled`, `:444-469`), so the test repeats the second read, within a 5-second bound, until it logs. It does not throw, lists `orders` from the local view, and logs `ReadStillFailing` at Debug, with no second `ReadFailed` Warning. The trip's failed write logs its own `WriteFailed` Warning with the same exception type, whenever it lands; count the read failure by its log message, not by level alone.
    - `StoreStatus` reports the failure with that exception type.
  - 🔁 RED mutation: make `SqliteTrippedTopicStore` create its table when a call finds it missing (run `GetDDL` and retry), in all three of `WriteOnceAsync`, `EndExpiredOnceAsync` and `ReadLiveOnceAsync`. All three are mutated so that every assertion would pass with the store fixed, not only the first: the breaker calls `EndExpiredAsync` before `ReadLiveAsync` (`:657-658`), and a write that still fails marks the topic unshared (`:300-307`), which keeps `IsFallbackActive` and `StoreStatus` failing (`:729-736`, `:767`). The first read runs before any write, so it is the assertion that fails first. The test must fail on "the first read logs one `ReadFailed` Warning". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. The store creates no schema, and the breaker's fallback is Phase 2's.
  - Covers: FR-10A.5, FR-5, AC-54 (Sqlite). ADR 0093 step 7, the property-5 table's missing-table column and the paragraph after it.
  - Depends on: T3.22
  - AC-54's "the sweep and the publish continue" and FR-10A.5's investigate check are store-independent, and the Phase 2 Core tests hold them for any failing store: `Sweeping/When_the_trip_store_cannot_be_read_during_a_sweep_should_use_the_fallback_view_and_complete.cs` (the sweep completes), `CircuitBreaker/Distributed/When_a_request_only_instance_cannot_write_a_trip_should_log_a_warning_and_keep_the_message.cs` (the publish continues) and `Sweeping/When_the_shared_breaker_is_using_its_fallback_view_should_report_store_unavailable.cs` (`tripped_topics_store_unavailable`). This task and its copies (T3.39, T3.57, T3.69, T3.72) add the real-backend part: the named error reaches the fallback.
  - References: `tests/Paramore.Brighter.Core.Tests/Sweeping/When_the_trip_store_cannot_be_read_during_a_sweep_should_use_the_fallback_view_and_complete.cs`, ADR 0089 amendment of 2026-11-16 (Warning once per failure type).

- [x] **TEST + IMPLEMENT: T3.30 - AddSqliteTrippedTopics creates the trip table on a fresh database, is idempotent, and matches GetDDL run by hand**
  - **USE COMMAND**: `/tdd:test-first when the sqlite trip table provisioner runs on a fresh database should create the table GetDDL declares, change nothing on a re-run, and match a table created by hand from GetDDL`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/BoxProvisioning"
  - Test file: `When_sqlite_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table.cs`
  - Test should verify:
    - `AddSqliteTrippedTopics(configuration)` registers a `TrippedTopicsProvisioner`. Running it on a fresh file creates the table with the columns and index `GetDDL` declares, and records version 1 keyed by the table name.
    - A second run changes nothing.
    - A table created by hand from `GetDDL` on another file has the same columns.
    - `enableWalMode: false` reaches the runner.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `SqliteTrippedTopicsMigrationCatalog(string tableName)` deriving from `TrippedTopicsMigrationCatalog` with no schema. Its version 1 migration is `SqliteTrippedTopicStore.GetDDL(tableName)`.
    - Add `AddSqliteTrippedTopics(this BoxProvisioningOptions options, IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics", bool enableWalMode = true)` beside `SqliteBoxProvisioningExtensions.cs:48`, modelled on `MsSqlBoxProvisioningExtensions.cs:154-171`, over a `SqliteBoxMigrationRunner`.
  - Covers: FR-10.9, FR-10A, FR-10A.1, AC-52 (Sqlite). ADR 0093 step 8, *How each table is provisioned*, *The provisioning extensions and the Sqlite catalog*.
  - Depends on: T3.22
  - References: `src/Paramore.Brighter.BoxProvisioning.Sqlite/SqliteBoxProvisioningExtensions.cs:48`, `src/Paramore.Brighter.BoxProvisioning.MsSql/MsSqlBoxProvisioningExtensions.cs:154-171`, `src/Paramore.Brighter.BoxProvisioning.MsSql/MsSqlTrippedTopicsMigrationCatalog.cs`, `tests/Paramore.Brighter.Sqlite.Tests/BoxProvisioning/When_sqlite_outbox_provisioner_runs_on_fresh_database_it_should_create_outbox_table.cs`.

- [x] **TEST + IMPLEMENT: T3.31 - A Sqlite trip table created by hand is bootstrapped through the TripTime discriminator**
  - **USE COMMAND**: `/tdd:test-first when the sqlite trip table provisioner finds a trip table created by hand without history should detect it by its TripTime column and record version 1`
  - Test location: "tests/Paramore.Brighter.Sqlite.Tests/BoxProvisioning"
  - Test file: `When_sqlite_tripped_topics_provisioner_finds_existing_table_without_history_it_should_bootstrap.cs`
  - Test should verify:
    - A table created from `GetDDL` with no history row is bootstrapped: history is stamped at version 1 and the table is unchanged.
    - `SqliteBoxDetectionHelper.DiscriminatorFor(BoxType.TrippedTopics)` is `TripTime`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `BoxType.TrippedTopics => "TripTime"` to `SqliteBoxDetectionHelper.cs:191-196`.
  - Covers: FR-10A.1, AC-52. ADR 0093 step 8, *How each table is provisioned* (`DiscriminatorFor` gains `TripTime`).
  - Depends on: T3.30
  - References: `src/Paramore.Brighter.BoxProvisioning.Sqlite/SqliteBoxDetectionHelper.cs:191-196`, `tests/Paramore.Brighter.Sqlite.Tests/BoxProvisioning/When_sqlite_outbox_provisioner_finds_existing_table_without_history_it_should_bootstrap.cs`.

- [x] **PROJECT: T3.32 - Phase 3b verification: Sqlite**
  - Regenerate. Run `tests/Paramore.Brighter.Sqlite.Tests` on every test target framework, and the generator tests including both tree audits. Build `Paramore.Brighter.Outbox.Sqlite` and `Paramore.Brighter.BoxProvisioning.Sqlite` for every target, `netstandard2.0` included.
  - Confirm that every new test has `Category` `Sqlite`, so it runs in the CI job that already runs the Sqlite tests. Confirm that no gap mark is set, or that each one names a tracked issue.
  - Covers: NFR-12, AC-47 (Sqlite), FR-10.2 (no new package). ADR 0093 phase B.
  - Depends on: T3.23-T3.31
  - References: `.github/workflows/ci.yml`.

### Phase 3c - Spanner

- [x] **PROJECT: T3.33 - Check the Spanner emulator's THEN RETURN and GoogleSQL's reading of the old row in SET**
  - Against the local Spanner emulator (`./setup-spanner-emulator.sh`), in a scratch test that is not committed:
    - Run `UPDATE ... SET ... WHERE Topic = @t THEN RETURN Topic, PriorTripTime, TripTime, EndedAt`.
    - Run `INSERT ... THEN RETURN ...`.
    - Run an `UPDATE` whose later `SET` expressions read `TripTime` and `EndedAt` after an earlier `SET` assigns them, and confirm they read the **old** row's values.
  - Record the results in the commit message (`chore:`). If `THEN RETURN` is unsupported, or `SET` reads assigned values, stop and ask before T3.35: the ADR's write depends on both (*Why Spanner uses `UPDATE ... THEN RETURN` rather than `INSERT OR UPDATE`*; Risk "`SET` expressions on Spanner read assigned values, not the old row").
  - Covers: FR-10.4 (precondition). ADR 0093 Risks row 9, and the requirements' last *Additional Context* bullet (Spanner: `INSERT OR UPDATE` and `THEN RETURN`).
  - Depends on: T3.16
  - References: `setup-spanner-emulator.sh`, `tests/Paramore.Brighter.Gcp.Tests/Spanner/SpannerTestHelper.cs`.

- [x] **PROJECT: T3.34 - Check that a SpannerParameter accepts the base's DbType.String topic parameter**
  - Against the emulator, create a `SpannerCommand` through `connection.CreateCommand()`, and add a parameter as `RelationDatabaseTrippedTopicStore.AddParameter` does (`:193`, `DbType.String`, `:211`). Confirm that it binds to a `STRING(255)` column in `WHERE` and in `VALUES`.
  - If it binds, record that in the commit message (`chore:`) and skip T3.34a. If it does not, T3.34a runs.
  - Covers: NFR-11. ADR 0093 step 11, *Where each type is touched* (the `RelationDatabaseTrippedTopicStore` exception).
  - Depends on: T3.33
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:193-211`.

- [!] **TEST + IMPLEMENT: T3.34a - Only if T3.34 finds a quirk: the base lets a dialect bind its own topic parameter, with no change on MsSql, PostgreSql and MySql** <!-- RALPH-SKIPPED: T3.34 found no quirk, the DbType.String topic binds in WHERE and VALUES -->
  - **USE COMMAND**: `/tdd:test-first when a relational trip store dialect overrides how the topic parameter is bound should bind the topic its way while the existing stores bind it as before`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test file: `When_a_relational_trip_store_dialect_binds_a_spanner_topic_should_match_the_string_column.cs`
  - Test should verify:
    - A write and a read of `orders` through a test-only subclass of `RelationDatabaseTrippedTopicStore` in `Gcp.Tests`, which overrides the new hook for Spanner, match the stored row on the emulator. No `SpannerTrippedTopicStore` is created here; T3.35 creates it.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the smallest protected virtual hook to `RelationDatabaseTrippedTopicStore` (for example `AddTopicParameter`, defaulting to today's `DbType.String`). Change no public member.
    - Re-run the MSSQL, PostgresSQL and MySQL `CircuitBreaker` suites, generated and hand-written, before committing (NFR-11).
  - Covers: NFR-11, FR-10.4. ADR 0093 step 11.
  - Depends on: T3.34 (only when it finds the quirk)
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:207-226`.

- [x] **TEST + IMPLEMENT: T3.35 - The Spanner trip store passes the generated trip store suite on the emulator**
  - **USE COMMAND**: `/tdd:test-first when the spanner trip store runs the generated trip store suite on the spanner emulator should pass every contract case`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/CircuitBreaker/Spanner/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test files: the seven generated cases, rendered from a new `TrippedTopicStores` section in `tests/Paramore.Brighter.Gcp.Tests/test-configuration.json` with one named entry `Spanner`: `"StoreType": "Paramore.Brighter.Outbox.Spanner.SpannerTrippedTopicStore"`, `"Category": "Spanner"`. One entry serves both `SpannerBinary` and `SpannerText`. Add the hand-written `SpannerTrippedTopicStoreProvider`:
    - The table is unique, created from `GetDDL` and `GetIndexDDL`.
    - Counting is through `RecordingConnectionProvider`'s counter constructor (T3.1), over the `SpannerConnectionProvider`. That works only if the store uses `DbConnection` APIs alone; if it needs `SpannerConnection`-specific ones, count at the gRPC boundary instead (a call interceptor, as T3.76a does for Firestore) and say so in the provider. T3.36 then injects its `ABORTED` at that boundary too, failing the first `Commit` RPC as T3.76a does for Firestore, and counts attempts as `Commit` RPCs.
    - The backend is reported as not held, with a reason naming a tracked issue for held-backend cancellation on Spanner. The emulator runs one read-write transaction at a time and aborts a concurrent one rather than blocking it, so an open transaction cannot hold the store's call. Opening that issue is part of this task.
    - `DeleteStoreAsync` drops the index and the table and never throws.
  - Test should verify:
    - All seven generated cases pass on the emulator. RED first: the store type does not exist, on either path (T3.34a uses a test-only subclass, not this type).
    - Risk mitigation: the emulator runs one read-write transaction at a time, so racing callers can abort. The racing case counts a caller that throws as returning nothing. If it still fails, set `RacingEndGap` to a tracked issue number instead of changing the template.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `SpannerTrippedTopicStore : RelationDatabaseTrippedTopicStore` in `src/Paramore.Brighter.Outbox.Spanner/`, with both constructors from *`SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`*.
    - Add `GetDDL(tableName)` (`CREATE TABLE IF NOT EXISTS`, `Topic STRING(255)` key, `TIMESTAMP` stamps) and `GetIndexDDL(tableName)` (`CREATE INDEX IF NOT EXISTS` on `(EndedAt, TripTime)`, separate as `SpannerOutboxBuilder.GetCausationIndexDDL` is).
    - Write: one read-write transaction. Per topic, in ordinal order, `UPDATE ... THEN RETURN` with MsSql's `CASE` rules and `GREATEST`, then `INSERT ... THEN RETURN` when no row matched.
    - End expired: one `UPDATE ... WHERE EndedAt IS NULL AND TripTime <= @cutoff THEN RETURN Topic, TripTime` in a read-write transaction.
    - Read live: one single-use `SELECT`.
    - Override `AddStampParameter` and `ReadStamp` for a UTC `Timestamp`. Pass the token and the command timeout to every call. When the token is already cancelled, throw `OperationCanceledException` inside the async path before the first backend call, so the returned task ends cancelled and the call does not throw synchronously (T3.13's not-held branch).
  - Covers: FR-10, FR-10.1, FR-10.2, FR-10.3, FR-10.4, FR-10.5 (partly: not-held branch), NFR-10, NFR-12, AC-47 (Spanner), AC-48, AC-49, AC-50, AC-51 (partly: not-held branch). ADR 0093 step 9, the Spanner rows of both store tables. Risk row 2.
  - Depends on: T3.34 (and T3.34a if it ran), T3.16
  - References: `src/Paramore.Brighter.Outbox.Spanner/SpannerOutboxBuilder.cs` (`GetDDL`, `GetCausationIndexDDL`), `src/Paramore.Brighter.Outbox.MsSql/MsSqlTrippedTopicStore.cs` (the `CASE` rules), `tests/Paramore.Brighter.Gcp.Tests/test-configuration.json`, `tests/Paramore.Brighter.Gcp.Tests/Spanner/SpannerTestHelper.cs`.

- [x] **TEST + IMPLEMENT: T3.36 - The Spanner trip store retries ABORTED once**
  - **USE COMMAND**: `/tdd:test-first when a spanner trip store write is aborted should retry it once and succeed, a second abort should reach the caller, and a failure that is not an abort should reach the caller with no retry`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test file: `When_the_spanner_trip_store_is_aborted_should_retry_once_and_succeed.cs`
  - Test should verify:
    - How the abort is provoked: a conflicting transaction on the emulator cannot be ended between the two attempts, because `RunWithDeadlockRetryAsync` (`RelationDatabaseTrippedTopicStore.cs:152-162`) retries at once with no hook. So, as T3.24 does for Sqlite, the store is built over a connection provider over the real emulator whose first connection's first command (in the second case, the first command of each of the first two connections) throws `RpcException` with `StatusCode.Aborted`. Every other command runs on the emulator. Each attempt opens its own connection, so the provider counts attempts as connections. If T3.35 had to count at the gRPC boundary instead, the same cases run through that interceptor: it fails the first `Commit` RPC (second case: the first two) with `StatusCode.Aborted`, and attempts are counted as `Commit` RPCs.
    - First case: the store runs the write once more, on a second connection, and returns its result, and the row is stored.
    - Second case: the second `ABORTED` reaches the caller, and the provider sees exactly two connections, so there is no third attempt.
    - A failure that is not `ABORTED` (a missing table, on the real emulator) reaches the caller after one connection, with no retry.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Override `IsDeadlock` to return true for an `RpcException` with `StatusCode.Aborted` (the test injects it) and for a `SpannerException` with `ErrorCode.Aborted`.
  - Covers: FR-10.4. ADR 0093 step 9, *Why Spanner uses `UPDATE ... THEN RETURN`* (two first trips abort, retried once), the `IsDeadlock` row.
  - Depends on: T3.35
  - References: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:151-172`.

- [x] **TEST + IMPLEMENT: T3.37 - The Spanner purge deletes only rows marked ended before the cutoff**
  - **USE COMMAND**: `/tdd:test-first when the spanner purge runs with a timestamp cutoff should delete only rows marked ended before it and keep unmarked and revived rows`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test file: `When_the_spanner_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`
  - Test should verify:
    - `GetPurgeSql(table)` is a parameterised `DELETE` with `@EndedBefore`.
    - Bound as a timestamp and run in a read-write transaction, it removes only rows whose `EndedAt` is before the cutoff, and keeps unmarked and revived rows.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `public static string GetPurgeSql(string tableName)`.
  - Covers: FR-10.6. ADR 0093 step 9, the Spanner row of *How trip rows are removed*, rule 7.
  - Depends on: T3.35
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_the_mssql_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`.

- [x] **TEST + IMPLEMENT: T3.38 - The Spanner trip store and its scripts reject an unsafe table name**
  - **USE COMMAND**: `/tdd:test-first when the spanner trip store or its ddl, index ddl or purge script is given an unsafe table name should throw a configuration exception`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test file: `When_the_spanner_trip_store_is_given_an_unsafe_name_should_throw.cs`
  - Test should verify:
    - Both constructors, `GetDDL`, `GetIndexDDL` and `GetPurgeSql` throw `ConfigurationException` for an unsafe name, and open no connection.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard the three static scripts with `Identifiers.AssertSafe`.
  - Covers: FR-10A.6. ADR 0093 Scope FR-10A.6.
  - Depends on: T3.37
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_the_mssql_trip_store_is_given_an_unsafe_name_should_throw.cs`.

- [x] **CHARACTERISE: T3.39 - A read over a missing Spanner trip table falls back through the breaker with one read-failure Warning naming the table**
  - **USE COMMAND**: `/tdd:test-first when a distributed breaker reads through a spanner trip store whose table does not exist should fall back, log one read failure warning naming the table and report the failure in store status`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test file: `When_the_spanner_trip_table_is_missing_should_fall_back_and_name_the_table.cs`
  - Test should verify:
    - The same assertions as T3.29, in the same order (the first read before any trip), with a `SpannerException` naming the table.
  - 🔁 RED mutation: in `SpannerTrippedTopicStore`, catch the missing-table `SpannerException` in all three of `WriteOnceAsync`, `EndExpiredOnceAsync` and `ReadLiveOnceAsync`. The two reads return an empty list. The write returns each trip as written: not ended, at its own stamp, with no prior stamp. All three are mutated, as in T3.29, so that every assertion would pass with the store fixed. The test must fail on "the first read logs one `ReadFailed` Warning". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10A.5, FR-5, AC-54 (Spanner). ADR 0093 step 9, the property-5 missing-table column.
  - Depends on: T3.35
  - References: T3.29.

- [x] **TEST + IMPLEMENT: T3.40 - AddSpannerTrippedTopics creates the trip table and index on a fresh database, is idempotent, and matches GetDDL run by hand**
  - **USE COMMAND**: `/tdd:test-first when the spanner trip table provisioner runs on a fresh emulator database should create the table and index and stamp version 1, change nothing on a re-run, and match the table created by hand from GetDDL`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/BoxProvisioning"
  - Test file: `When_spanner_tripped_topics_provisioner_runs_on_fresh_database_it_should_create_the_trip_table.cs`
  - Test should verify:
    - `AddSpannerTrippedTopics(configuration)` registers a `TrippedTopicsProvisioner` over a `SpannerBoxMigrationRunner`. Running it creates the table and the `(EndedAt, TripTime)` index and stamps version 1.
    - A second run changes nothing and inserts no duplicate history row.
    - Running `GetDDL` and `GetIndexDDL` by hand on a second database gives the same columns and index.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `BoxType.TrippedTopics => 1` to `LatestVersionFor` (`SpannerBoxMigrationRunner.cs:182-187`), and `BoxType.TrippedTopics => [SpannerTrippedTopicStore.GetDDL(tableName), SpannerTrippedTopicStore.GetIndexDDL(tableName)]` to `BuildBoxDdl` (`:205-214`). There is no catalog, because the runner is fresh-only (ADR 0057).
    - Add `AddSpannerTrippedTopics(this BoxProvisioningOptions options, IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics")` beside `SpannerBoxProvisioningExtensions.cs:40`.
  - Covers: FR-10.9, FR-10A, FR-10A.1, AC-52 (Spanner). ADR 0093 step 10, *How each table is provisioned*, *The provisioning extensions and the Sqlite catalog*.
  - Depends on: T3.35
  - References: `src/Paramore.Brighter.BoxProvisioning.Spanner/SpannerBoxMigrationRunner.cs:182-187,:205-214`, `src/Paramore.Brighter.BoxProvisioning.Spanner/SpannerBoxProvisioningExtensions.cs:40`, `tests/Paramore.Brighter.Gcp.Tests/Spanner/BoxProvisioning/When_spanner_fresh_install_runs_it_should_create_table_and_stamp_v_latest_and_skip_duplicate_history_insert.cs`. `docs/adr/0057-box-schema-versioning-and-migrations.md`.

- [x] **PROJECT: T3.41 - Phase 3c verification: Spanner, locally against the emulator**
  - Regenerate. Run `dotnet test tests/Paramore.Brighter.Gcp.Tests --filter "Category=Spanner"` locally against the emulator, covering the generated `Spanner` trip suite, every `Spanner/CircuitBreaker` test and `Spanner/BoxProvisioning`. No CI job runs these (`.github/workflows/ci.yml:872`), and none is added (NFR-12, ADR 0093 alternative 13).
  - If T3.34a ran, also re-run the MSSQL, PostgresSQL and MySQL `CircuitBreaker` suites.
  - Build `Paramore.Brighter.Outbox.Spanner` and `Paramore.Brighter.BoxProvisioning.Spanner` for every target.
  - Covers: NFR-12 (Spanner exception), AC-47 (Spanner), NFR-11. ADR 0093 phase C, Risk "Spanner trip tests run in no CI job".
  - Depends on: T3.36-T3.40
  - References: `.github/workflows/ci.yml:872`, `setup-spanner-emulator.sh`.

### Phase 3d - MongoDb

- [x] **TEST + IMPLEMENT: T3.42 - The MongoDb configuration names a trip collection beside the outbox's**
  - **USE COMMAND**: `/tdd:test-first when a mongodb configuration is built should hold an optional trip collection configuration beside the outbox, inbox and locking collections`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_a_mongodb_configuration_names_a_trip_collection_should_hold_it_beside_the_outbox.cs`
  - Test should verify:
    - `new MongoDbConfiguration(...)` has `TrippedTopics` null by default. A `MongoDbCollectionConfiguration` assigned to it is read back through `IAmAMongoDbConfiguration.TrippedTopics`.
    - `Outbox`, `Inbox` and `Locking` are unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `MongoDbCollectionConfiguration? TrippedTopics { get; set; }` to `IAmAMongoDbConfiguration` (after `Locking`, `:63`) and to `MongoDbConfiguration` (after `:62`), as `OutstandingCountTimeout` was added. This is source-breaking for an outside implementation (T3.94).
  - Covers: FR-10A.2, FR-10.2. ADR 0093 step 12, *How each table is provisioned* (MongoDb), alternative 12.
  - Depends on: T3.16
  - References: `src/Paramore.Brighter.MongoDb/IAmAMongoDbConfiguration.cs:49-73`, `src/Paramore.Brighter.MongoDb/MongoDbConfiguration.cs:56-66`.

- [x] **TEST + IMPLEMENT: T3.43 - A MongoDb collection missing under Validate fails naming the collection**
  - **USE COMMAND**: `/tdd:test-first when a mongodb collection is resolved under Validate and does not exist should throw an error that names the collection`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/Outbox"
  - Test file: `When_a_collection_is_missing_under_validate_should_name_it.cs`
  - Test should verify:
    - A `MongoDbOutbox` whose `Outbox` collection is configured with `OnResolvingACollection.Validate`, over a database without that collection, throws `InvalidOperationException` on first use, and its message contains the collection's name.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Change the `Validate` failure in `BaseMongoDb.cs:122-125` to name `CollectionConfiguration.Name`. This is a behavioural change to the message (T3.94).
  - Covers: FR-10A.5, AC-53 ("fails naming the collection"). ADR 0093 step 13, *Where each type is touched* (`BaseMongoDb<T>` row).
  - Depends on: T3.42
  - References: `src/Paramore.Brighter.MongoDb/BaseMongoDb.cs:79-129`.

- [x] **TEST + IMPLEMENT: T3.44 - BaseMongoDb resolves a collection asynchronously by the same rules**
  - **USE COMMAND**: `/tdd:test-first when a mongodb collection is resolved asynchronously should apply the Assume, Validate and CreateIfNotExists rules and the ttl index without blocking before the first await`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/Outbox"
  - Test file: `When_a_collection_is_resolved_asynchronously_should_apply_the_configured_rule.cs`, with a test subclass of `BaseMongoDb<T>` in the project's `TestDoubles`
  - Test should verify:
    - Under `Validate` with no collection, the async resolution returns a faulted task that carries the T3.43 error. It does not throw synchronously.
    - Under `CreateIfNotExists`, the collection exists afterwards.
    - Under `Assume` with a TTL, the TTL index exists afterwards.
    - A second resolution reuses the first.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add a protected async resolution beside `Collection` (`BaseMongoDb.cs:75`) that uses the driver's async calls (`ListCollectionNamesAsync`, `CreateCollectionAsync`, `Indexes.CreateOneAsync`) and caches the result.
    - The existing outbox, inbox and locking tests stay green.
  - Covers: FR-10.5, FR-10A.2. ADR 0093 step 13, the MongoDb cancellation cell, Risk "a first resolution of a MongoDb collection blocks the sweeper".
  - Depends on: T3.43
  - References: `src/Paramore.Brighter.MongoDb/BaseMongoDb.cs:75-129`, `tests/Paramore.Brighter.MongoDb.Tests/When_resolving_an_existing_collection_with_ttl_should_ensure_the_index.cs`.

- [x] **TEST + IMPLEMENT: T3.45 - The MongoDb trip store passes the generated trip store suite**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip store runs the generated trip store suite against mongodb should pass every contract case`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test files: the seven generated cases, from a new `TrippedTopicStore` entry in `tests/Paramore.Brighter.MongoDb.Tests/test-configuration.json` (`"StoreType": "Paramore.Brighter.Outbox.MongoDb.MongoDbTrippedTopicStore"`, `"Category": "MongoDB"`). Add the hand-written `MongoDbTrippedTopicStoreProvider`:
    - Each store uses a unique collection.
    - Counting is through a `MongoClientSettings.ClusterConfigurator` subscription to `CommandStartedEvent`.
    - The backend is reported as not held, with a reason naming a tracked issue for held-backend cancellation on MongoDb. A `CommandStartedEvent` handler on a second client cannot block the store's commands, and one on the store's own client blocks synchronously inside the driver, where the token cannot interrupt it, so the call could not end well before `holdFor`. Opening that issue is part of this task.
    - `DeleteStoreAsync` drops the collection.
  - Test should verify:
    - All seven generated cases pass. RED first: the store type does not exist.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicDocument : IMongoDbCollectionTTL`, with the fields from ADR 0093's table: `_id` topic, `TripTime` and `PriorTripTime` as int64 ticks, `EndedAt`, `ClaimToken`, `ClaimedTripTime`, `TimeStamp` as `DateTimeOffset` with `[BsonRepresentation(BsonType.DateTime)]`, and `ExpireAfterSeconds` always null.
    - Add `MongoDbTrippedTopicStore : BaseMongoDb<TrippedTopicDocument>, IAmATrippedTopicStore` over `configuration.TrippedTopics`, with both constructors, resolving the collection through T3.44.
    - Write: per topic, in ordinal order, `FindOneAndUpdateAsync` on `_id` with `IsUpsert`, an aggregation-pipeline update that sets `PriorTripTime`, `EndedAt` and `TripTime` from the old document, and `ReturnDocument.After`. `TimeStamp` arrives in T3.49.
    - End expired: `UpdateManyAsync` with a pipeline that sets `EndedAt`, a fresh `ClaimToken` and `ClaimedTripTime = TripTime` on unmarked rows at or before the cutoff, then `FindAsync` by the claim token, returning `_id` and `ClaimedTripTime`.
    - Read live: one `FindAsync` on `EndedAt` null and `TripTime` after the cutoff.
    - Pass the token to every driver call. When the token is already cancelled, throw `OperationCanceledException` inside the async path before the first driver call, collection resolution included, so the returned task ends cancelled and the call does not throw synchronously (T3.13's not-held branch).
  - Covers: FR-10, FR-10.1, FR-10.2, FR-10.3, FR-10.5 (partly: not-held branch), NFR-5, NFR-10, AC-47 (MongoDb), AC-48, AC-49, AC-50, AC-51 (partly: not-held branch). ADR 0093 step 14, the MongoDb rows of both store tables, *`MongoDbTrippedTopicStore`*, *Why MongoDb ends rows with a claim token*, *Why UTC ticks*.
  - Depends on: T3.44, T3.16
  - References: `src/Paramore.Brighter.Outbox.MongoDb/MongoDbOutbox.cs`, `src/Paramore.Brighter.Outbox.MongoDb/OutboxMessage.cs` (`IMongoDbCollectionTTL`), `tests/Paramore.Brighter.MongoDb.Tests/Outbox/MongoDbOutboxProvider.cs`, `tests/Paramore.Brighter.MongoDb.Tests/test-configuration.json`.

- [x] **TEST + IMPLEMENT: T3.46 - The MongoDb trip store rejects a configuration with no trip collection or an unsafe name**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip store is built with no trip collection or an unsafe collection name should reject it at construction`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_store_has_no_trip_collection_or_an_unsafe_name_should_throw.cs`
  - Test should verify:
    - `TrippedTopics` null throws `ArgumentException`, as the outbox does for `Outbox`.
    - An unsafe name throws `ConfigurationException`.
    - Neither contacts the server.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard both in the constructors, the name through `Identifiers.AssertSafe`.
  - Covers: FR-10A.6, FR-10A.2. ADR 0093 *`MongoDbTrippedTopicStore`* constructor row.
  - Depends on: T3.45
  - References: `src/Paramore.Brighter.Outbox.MongoDb/MongoDbOutbox.cs` (the `Outbox` null check).

- [x] **TEST + IMPLEMENT: T3.47 - The MongoDb trip store rejects a TTL under 7 days**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip collection has a time to live under seven days should reject the store at construction, and accept exactly seven days`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_store_ttl_is_under_seven_days_should_throw.cs`
  - Test should verify:
    - `TrippedTopics.TimeToLive` of 7 days minus 1 s throws `ConfigurationException`, and exactly 7 days and no TTL are accepted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Check the floor in the constructors.
  - Covers: FR-4.4 (the TTL exception's 7-day floor), FR-10.6. ADR 0093 *How trip rows are removed* rule 3, Risk "a user sets a short TTL".
  - Depends on: T3.46
  - References: ADR 0093 rule 3.

- [x] **CHARACTERISE: T3.48 - Resolving the MongoDb trip collection with a TTL creates brighter_ttl_{name}, under every rule**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip collection is resolved with a time to live should create the brighter_ttl index on TimeStamp with that expiry under Assume, Validate and CreateIfNotExists, and create no index without one`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_collection_has_a_ttl_should_create_the_ttl_index.cs`
  - Test should verify:
    - With `TimeToLive` 7 days, the first store call creates the index `brighter_ttl_{name}` keyed on `TimeStamp`, with `expireAfterSeconds` equal to the TTL, under each `OnResolvingACollection` rule (`Validate` over an existing collection).
    - Under `Assume`, the index creation creates the collection.
    - With no TTL, only `_id_` exists.
  - Green on arrival: T3.44's async resolution creates the index from `CollectionConfiguration.TimeToLive`, and T3.45 passes `configuration.TrippedTopics` and gives `TimeStamp` its `DateTime` representation.
  - 🔁 RED mutation: in the async resolution T3.44 added to `BaseMongoDb<T>`, skip the TTL-index `CreateOneAsync`. The test must fail on "the index `brighter_ttl_{name}` exists". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. `TrippedTopicDocument.TimeStamp` is the key `BaseMongoDb.CreateTtlIndexKeys` uses.
  - Covers: FR-10A.2, FR-10.6, FR-4.4 (TTL). ADR 0093 the MongoDb row of *How trip rows are removed* ("Brighter: resolving the collection creates the index"), *Why document stores remove trips with their outbox's TTL mechanism*.
  - Depends on: T3.47
  - References: `src/Paramore.Brighter.MongoDb/BaseMongoDb.cs:86-104`, `tests/Paramore.Brighter.MongoDb.Tests/When_resolving_an_existing_collection_with_ttl_should_ensure_the_index.cs`.

- [x] **TEST + IMPLEMENT: T3.49 - A first MongoDb trip sets TimeStamp to its stamp**
  - **USE COMMAND**: `/tdd:test-first when a topic is first tripped through the mongodb trip store should set the document's TimeStamp to the stamp as a bson date, with or without a ttl`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_a_mongodb_trip_is_first_written_should_set_its_expiry_from_the_stamp.cs`
  - Test should verify:
    - After a first write stamped t1, the raw document's `TimeStamp` is the BSON date of t1, to the millisecond. This holds with a TTL set and with none.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In the write's pipeline, set `TimeStamp` to `{ $toDate: { $divide: [ { $subtract: [ <kept ticks>, 621355968000000000 ] }, 10000 ] } }`, where `<kept ticks>` is the `TripTime` the pipeline keeps.
  - Covers: FR-10.6, FR-4.4 (TTL). ADR 0093 rule 2 (case 1: a first trip sets it), the `TimeStamp` field row.
  - Depends on: T3.48
  - References: ADR 0093 *`MongoDbTrippedTopicStore`* (the `$toDate` expression).

- [x] **CHARACTERISE: T3.50 - A later MongoDb re-trip and a revive move TimeStamp forward**
  - **USE COMMAND**: `/tdd:test-first when a mongodb trip is re-tripped with a later stamp or an ended row is revived should move TimeStamp forward to the new stamp`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test files: `When_a_mongodb_trip_is_re_tripped_later_should_move_its_expiry_forward.cs`, `When_an_ended_mongodb_trip_is_revived_should_move_its_expiry_forward.cs`
  - Test should verify:
    - A write at t1 then t2 > t1 leaves `TimeStamp` at t2.
    - A row marked ended, then written at t3, has `TimeStamp` t3.
  - 🔁 RED mutation: make the pipeline keep the old `TimeStamp` when the document exists (`$ifNull` on the old value). Both tests must fail on "`TimeStamp` is the new stamp". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.49 sets `TimeStamp` from the kept stamp on every write.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 2 and 3).
  - Depends on: T3.49
  - References: ADR 0093 rule 2.

- [x] **CHARACTERISE: T3.51 - A losing MongoDb write and EndExpiredAsync leave TimeStamp as it was**
  - **USE COMMAND**: `/tdd:test-first when a mongodb write loses to the stored stamp or expired trips are ended should leave TimeStamp unchanged`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test files: `When_a_mongodb_write_loses_to_the_stored_stamp_should_leave_its_expiry.cs`, `When_mongodb_expired_trips_are_ended_should_leave_their_expiry.cs`
  - Test should verify:
    - After a write at t2, a write at t1 < t2 leaves `TimeStamp` at t2.
    - `EndExpiredAsync` that marks the row leaves `TimeStamp` at t2.
  - 🔁 RED mutation: set `TimeStamp` from the written stamp rather than the kept one, and set it to `$$NOW` in the end-expired pipeline. Each test must fail on "`TimeStamp` is unchanged". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 4 and 5: "nothing else changes it").
  - Depends on: T3.50
  - References: ADR 0093 rule 2.

- [x] **CHARACTERISE: T3.52 - A changed MongoDb TTL fails resolution, so the breaker falls back, and Brighter never drops the index**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip collection already has a brighter_ttl index with a different expiry should fail every store call, let the breaker fall back and report it, and leave the old index in place`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_ttl_is_changed_without_dropping_the_index_should_fail_resolution.cs`
  - Test should verify:
    - The collection has `brighter_ttl_{name}` with 7 days, and the store is configured with 8 days.
    - A read through a `DistributedOutboxCircuitBreaker` falls back, logs one Warning carrying the index conflict, and `StoreStatus` reports the failure.
    - The old index still exists with 7 days.
  - 🔁 RED mutation: in `BaseMongoDb`'s async resolution, catch the `MongoCommandException` from index creation and continue. The read then succeeds, so the test must fail on "falls back, logs one Warning carrying the index conflict", the first assertion it reaches. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. MongoDB refuses an index whose name exists with other options.
  - Covers: FR-10.6, FR-10A.5, FR-5. ADR 0093 rule 8, the MongoDb "Changing or removing the TTL" cell.
  - Depends on: T3.48
  - References: ADR 0093 *How trip rows are removed* rule 8.

- [x] **CHARACTERISE: T3.53 - MongoDb EndExpiredAsync returns only the rows its own claim token marked, in two commands**
  - **USE COMMAND**: `/tdd:test-first when mongodb end expired runs after an earlier call has marked other rows should return only the rows it marked with its own claim token and make two commands`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_mongodb_expired_trips_are_ended_should_return_only_the_rows_its_claim_marked.cs`
  - Test should verify:
    - `orders` is marked by a first `EndExpiredAsync`. Then `invoices` runs out. A second call returns only `invoices`.
    - Each call makes exactly two commands (`update`, `find`), observed by command events.
    - Each returned stamp is the row's `ClaimedTripTime`.
  - 🔁 RED mutation: in the second command, find by `EndedAt != null` instead of the claim token. The test must fail on "returns only `invoices`". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.45 implements the claim.
  - Covers: FR-4.4, FR-10.7, NFR-5. ADR 0093 *Why MongoDb ends rows with a claim token*, the property-5 MongoDb read cost.
  - Depends on: T3.45
  - References: ADR 0093 the MongoDb row of *How each store meets the first three properties*.

- [x] **CHARACTERISE: T3.54 - A MongoDb revive between the claim's two commands yields exactly one Reset and one Trip**
  - **USE COMMAND**: `/tdd:test-first when a mongodb trip is revived between end expired's update and find should return the stamp the marking call marked, and announce exactly one reset from that call and one trip from the reviving write`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test files: `When_a_mongodb_trip_is_revived_between_the_claim_commands_should_return_the_marked_stamp.cs` (store level), `When_a_mongodb_trip_is_revived_between_the_claim_commands_should_announce_one_reset_and_one_trip.cs` (breaker level)
  - Test should verify:
    - Store level: two `MongoDbTrippedTopicStore`s over one collection, each with its own `MongoClient`, so the handler holds only A's commands. `orders` is written at t1 and runs out. A `CommandStartedEvent` handler on store A's client holds A's `find` after its `update` has marked `orders`. The handler blocks synchronously inside the driver, so A's call is started on the thread pool. Store B writes `orders` at t2 > t1, which revives it. The handler then releases A's `find`. A's `EndExpiredAsync` returns `orders` at t1, not t2, and `ReadLiveAsync` lists `orders` at t2.
    - Breaker level: two `DistributedOutboxCircuitBreaker`s over one collection, with a shared `FakeTimeProvider` and a tracer. Each breaker's store has its own `MongoClient`, so the handler holds only A's commands. `orders` is seeded at t1 through a third store over its own client (neither A's nor B's), not by tripping a breaker, so no Trip is announced for it, and it runs out.
    - A `CommandStartedEvent` handler on A's client holds breaker A's `find` command after its `update` has marked `orders`. The handler blocks synchronously inside the driver, so A's read (`ReadTrippedTopicsAsync`) is started on the thread pool. Breaker B then trips `orders` with a later stamp. `TripTopic` writes on the thread pool and returns nothing to await, so the test waits, within a bound, until a third store over its own client lists `orders` at B's stamp through `ReadLiveAsync`, before releasing A. The shared clock moves by less than `StoreTimeout` while A is held (one small step is enough for B's later stamp), because A's store-call timeout runs on that clock (`DistributedOutboxCircuitBreaker.cs:177`) and would cancel A's read, leaving no Reset. The handler then releases A's `find`.
    - The deployment-wide telemetry has exactly one Reset (from A) and one Trip (from B), and no ReTrip. The store-level test holds the stamp; the telemetry carries none.
  - 🔁 RED mutation: return the row's `TripTime` instead of `ClaimedTripTime` from the second command. The store-level test must fail on "returns `orders` at t1". The breaker-level test stays green under it, because `EndRowsFrom` (`DistributedOutboxCircuitBreaker.cs:498-505`) announces a Reset per returned row whatever its stamp; it checks the announcements only. Revert. Then, in the second command, find by `EndedAt != null` instead of the claim token. After the revive `EndedAt` is null, so A returns nothing. The breaker-level test must fail on "exactly one Reset". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-4.4, FR-8.6, NFR-5. ADR 0093 *`MongoDbTrippedTopicStore`* (the revive-between-commands paragraph), step 14.
  - Depends on: T3.53
  - References: `tests/Paramore.Brighter.MSSQL.Tests/CircuitBreaker/When_two_breakers_share_a_trip_table_should_share_end_and_survive_restart.cs` (breaker-level pattern).

- [x] **TEST + IMPLEMENT: T3.55 - Two racing first MongoDb writes of one topic both succeed, and a duplicate key is retried once**
  - **USE COMMAND**: `/tdd:test-first when two first writes of one topic race against mongodb should both succeed with one stored row, and a duplicate key error should be retried once`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_two_first_mongodb_writes_of_a_topic_race_should_both_succeed.cs`
  - Test should verify:
    - Over 1,000 repetitions against MongoDB, two concurrent first writes of a new topic both return. The topic has one document with the later stamp, and exactly one result reports no prior row.
    - With a test `IAmAMongoDbConnectionProvider` whose collection throws a `MongoCommandException` with `Code == 11000` on the first `FindOneAndUpdateAsync` (the type the driver raises for `findAndModify`, which `FindOneAndUpdateAsync` runs), the write is retried once and succeeds. A second duplicate-key error reaches the caller. The double reaches the collection through `IAmAMongoDbConnectionProvider.Client`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Retry a topic's upsert once on a duplicate-key error: a `MongoCommandException` with `Code == 11000`, or a `MongoWriteException` whose `WriteError.Category` is `DuplicateKey`. Retry as the relational stores retry a deadlock. Use no multi-document transaction.
  - Covers: NFR-5, FR-3.3 (stored once). ADR 0093 *`MongoDbTrippedTopicStore`* (the 4.2 server retry and the store's one retry), alternative 14.
  - Depends on: T3.45
  - References: ADR 0093 *`MongoDbTrippedTopicStore`*, last paragraph.

- [x] **CHARACTERISE: T3.56 - The MongoDb purge with no TTL deletes only old ended rows and keeps a row revived before it runs**
  - **USE COMMAND**: `/tdd:test-first when the documented mongodb purge runs with no ttl and a cutoff a day old should delete only rows marked ended before it and keep a row revived before it runs`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`
  - Test should verify:
    - The documented purge (one `DeleteMany` on `EndedAt` < cutoff, as UTC ticks, with the cutoff at least a day old) removes rows marked before the cutoff, and keeps unmarked rows and rows marked after it.
    - A row written with a `TripTime` earlier than two days back minus the trip length, marked ended before the cutoff by an `EndExpiredAsync` whose `TripWindow.Now` is two days back (so that call marks it), and then revived by a write before the purge runs, is kept. Its mark is older than the cutoff, so only the revive (which clears `EndedAt`) keeps it.
    - The test's purge is the exact snippet that T3.94 and T3.95 give operators.
  - 🔁 RED mutation: make the write's pipeline leave `EndedAt` set on a revive. The test must fail on "the revived row is kept". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. The purge is an operator script.
  - Covers: FR-10.6. ADR 0093 the MongoDb "Purge with no TTL" cell, rule 7 (the cutoff at least a day old).
  - Depends on: T3.45
  - References: ADR 0093 *How trip rows are removed*.

- [x] **CHARACTERISE: T3.57 - A read over a MongoDb trip collection missing under Validate falls back through the breaker naming the collection**
  - **USE COMMAND**: `/tdd:test-first when a distributed breaker reads through a mongodb trip store whose collection is missing under Validate should fall back, log one read failure warning naming the collection and report the failure in store status`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_collection_is_missing_under_validate_should_fall_back_and_name_it.cs`
  - Test should verify:
    - The T3.29 assertions, in the same order (the first read before any trip), with `InvalidOperationException` naming the collection.
    - Under `Assume`, a read over a missing collection returns no trips and fails nothing.
  - 🔁 RED mutation: make the async resolution under `Validate` create the missing collection. The test must fail on "the first read logs one `ReadFailed` Warning". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10A.5, FR-5, AC-53 (`Validate`), AC-54 (MongoDb). ADR 0093 the MongoDb missing-collection cell.
  - Depends on: T3.45, T3.43
  - References: T3.29.

- [x] **CHARACTERISE: T3.58 - Under CreateIfNotExists the MongoDb trip collection exists after first use, one document per topic keyed by _id**
  - **USE COMMAND**: `/tdd:test-first when the mongodb trip collection is configured CreateIfNotExists should exist after the first store call and hold each topic as one document keyed by _id`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test file: `When_the_mongodb_trip_collection_is_created_if_not_exists_should_key_each_topic_by_id.cs`
  - Test should verify:
    - The collection does not exist before the first call and does after it.
    - Three writes of `orders` leave one document whose `_id` is `orders`.
    - The collection has no index beyond `_id_`, with no TTL.
  - 🔁 RED mutation: map the topic to a `Topic` field and let the driver generate an `ObjectId` `_id`. The test must fail on "one document whose `_id` is `orders`". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10A.2, AC-53 (MongoDb `CreateIfNotExists`). ADR 0093 *How each table is provisioned* (topic is `_id`).
  - Depends on: T3.45
  - References: ADR 0093 the `TrippedTopicDocument` table.

- [x] **PROJECT: T3.59 - Phase 3d verification: MongoDb**
  - Regenerate. Run `tests/Paramore.Brighter.MongoDb.Tests` against the MongoDB container (`/test-infra:run-tests`): the generated trip suite, every `CircuitBreaker` test, and the existing outbox, inbox and locking tests, unchanged (T3.43, T3.44). Confirm the container runs MongoDB 4.2 or later (pipeline updates).
  - Build `Paramore.Brighter.MongoDb` and `Paramore.Brighter.Outbox.MongoDb` for every target (`net472;net8.0;net9.0;net10.0`). Confirm the new tests carry `Category` `MongoDB`.
  - Covers: NFR-12, AC-47 (MongoDb). ADR 0093 phase D.
  - Depends on: T3.46-T3.58
  - References: `src/Directory.Build.props:45`.

### Phase 3e - DynamoDB, then DynamoDB V4

- [x] **PROJECT: T3.60 - Check that DynamoDB Local returns the old item on a failed condition**
  - Against the DynamoDB Local container, in a scratch test that is not committed, run an `UpdateItem` whose condition fails with `ReturnValuesOnConditionCheckFailure = ALL_OLD`, and check whether the `ConditionalCheckFailedException` carries the old item.
  - Record the result in the commit message (`chore:`).
    - If DynamoDB Local supports it, T3.61 uses it.
    - If not, T3.61 uses the ADR's fallback: a consistent `GetItem` after a failed condition, which cannot move the stored stamp backwards. T3.61 states which path it took, and the store comment names the reason.
  - Covers: FR-10.8 (precondition), FR-10.5. ADR 0093 Risk "DynamoDB Local does not support `ReturnValuesOnConditionCheckFailure`" ("Step 15 tests it first").
  - Depends on: T3.16
  - References: `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/DynamoDbOutboxTable.cs`.

- [x] **TEST + IMPLEMENT: T3.61 - The DynamoDB V3 trip store passes the generated trip store suite on a table built from TrippedTopicItem**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb trip store runs the generated trip store suite against a table built from TrippedTopicItem should pass every contract case`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test files: the seven generated cases, from a new `TrippedTopicStore` entry in `tests/Paramore.Brighter.DynamoDB.Tests/test-configuration.json` (`"StoreType": "Paramore.Brighter.Outbox.DynamoDB.DynamoDbTrippedTopicStore"`, `"Category": "DynamoDB"`). Add the hand-written `DynamoDbTrippedTopicStoreProvider`:
    - The table is built from `TrippedTopicItem` through `DynamoDbTableFactory.GenerateCreateTableRequest` and `DynamoDbTableBuilder`, as `DynamoDbOutboxTable.cs:76-99` does, with a unique name.
    - Requests are counted by a pipeline handler or an `IAmazonDynamoDB` decorator.
    - The backend is reported as not held, with a reason naming a tracked issue for held-backend cancellation on DynamoDB. Opening that issue is part of this task, and T3.71's V4 provider names the same issue.
    - `DeleteStoreAsync` deletes the table.
  - Test should verify:
    - All seven generated cases pass on DynamoDB Local. RED first: the store type does not exist.
    - The table built from the documented definition accepts every store operation (AC-53).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the public, attributed `TrippedTopicItem` (`[DynamoDBTable("brighter_tripped_topics")]`, `Topic` `S` hash key, `TripTime` `N`, `EndedAt` `N`, `ExpiresAt` `N`), keyed as `MessageItem.cs:12-13` declares its table.
    - Add `DynamoDbTrippedTopicStore(IAmazonDynamoDB client, string tableName = "brighter_tripped_topics", TimeSpan? timeToLive = null)` in `src/Paramore.Brighter.Outbox.DynamoDB/`.
    - Write: per topic, in ordinal order, `UpdateItem` with `SET TripTime = :t REMOVE EndedAt`, condition `attribute_not_exists(Topic) OR TripTime < :t`, `ReturnValues ALL_OLD`, and `ReturnValuesOnConditionCheckFailure ALL_OLD` or the T3.60 fallback. Map the old item to the result. `ExpiresAt` arrives in T3.64 and T3.67.
    - End expired: a consistent `Scan` for unmarked rows at or before the cutoff, then per row a conditional `UpdateItem` that sets `EndedAt` while the row is still unmarked and still expired. T3.61 does not catch `ConditionalCheckFailedException`; what a failed condition means arrives in T3.61a.
    - Read live: a consistent `Scan` for unmarked rows after the cutoff.
    - Stamps are UTC ticks as `N`. Pass the token to every SDK call. When the token is already cancelled, throw `OperationCanceledException` inside the async path before the first SDK call, so the returned task ends cancelled and the call does not throw synchronously (T3.13's not-held branch). Paging arrives in T3.68.
  - Covers: FR-10, FR-10.1, FR-10.2, FR-10.3, FR-10.5 (partly: not-held branch), FR-10A.3, FR-10.9, NFR-5, NFR-10, AC-47 (DynamoDB), AC-48, AC-49, AC-50, AC-51 (partly: not-held branch), AC-53 (DynamoDB). ADR 0093 step 15, the DynamoDB rows of both store tables, *`DynamoDbTrippedTopicStore`*, *Why DynamoDB scans rather than querying a sparse index*.
  - Depends on: T3.60, T3.16
  - References: `src/Paramore.Brighter.Outbox.DynamoDB/MessageItem.cs:12-13`, `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/DynamoDbOutboxTable.cs:76-99`, `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/DynamoDBOutboxProvider.cs`, `src/Paramore.Brighter.DynamoDb/` (`DynamoDbTableFactory`, `DynamoDbTableBuilder`).

- [x] **TEST + IMPLEMENT: T3.61a - A DynamoDB end of expired trips skips a row another caller ended between its Scan and its update**
  - **USE COMMAND**: `/tdd:test-first when another caller ends a dynamodb trip row between end expired's scan and its conditional update should skip that row without failing and return the other rows it ended`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_a_dynamodb_trip_row_is_ended_by_another_caller_during_end_expired_should_skip_it.cs`
  - Test should verify:
    - Three run-out rows, `orders`, `payments` and `refunds`. The store is over an `IAmazonDynamoDB` decorator that, on the end-expired `UpdateItem` whose key is `orders`, wherever it falls in the `Scan` order, first marks `orders` ended through the raw client, then forwards the request. That request's condition fails with `ConditionalCheckFailedException`.
    - `EndExpiredAsync` does not throw, and returns `payments` and `refunds` only.
    - `orders` keeps the `EndedAt` the other caller wrote.
    - RED first: T3.61's end-expired lets the `ConditionalCheckFailedException` escape.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Catch `ConditionalCheckFailedException` from the end-expired `UpdateItem`: another caller ended that row, or a write revived it, so it is not this call's. Skip it and go on. It is not a store failure. Any other exception still reaches the caller.
  - Covers: FR-4.4 (each ended trip is returned to exactly one caller), FR-10.5, NFR-5, AC-48 (racing end, the losing caller). ADR 0093 the DynamoDB end-expired cell ("sets `EndedAt` only while the row is still unmarked and still expired"). T3.9 counts a throwing caller as returning nothing, so only this test catches a loser that throws, which the breaker would log as a read failure and fall back on.
  - Depends on: T3.61
  - References: `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs:150-157` (a thrown read failure logs and falls back).

- [x] **TEST + IMPLEMENT: T3.62 - The DynamoDB trip store rejects an unsafe table name or one outside 3 to 255 characters**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb trip store is given an unsafe table name or one shorter than three or longer than 255 characters should reject it at construction`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_the_dynamodb_trip_store_is_given_an_unsafe_name_should_throw.cs`
  - Test should verify:
    - `ConfigurationException` for an unsafe name, for a 2-character name and for a 256-character name.
    - 3 and 255 characters are accepted. No request is made.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard in the constructor with `Identifiers.AssertSafe` and the length rule.
  - Covers: FR-10A.6. ADR 0093 *`DynamoDbTrippedTopicStore`* constructor row.
  - Depends on: T3.61
  - References: ADR 0093 *`DynamoDbTrippedTopicStore`*.

- [x] **TEST + IMPLEMENT: T3.63 - The DynamoDB trip store rejects a TTL under 7 days**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb trip store is given a time to live under seven days should reject it at construction, and accept exactly seven days`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_the_dynamodb_trip_store_ttl_is_under_seven_days_should_throw.cs`
  - Test should verify:
    - `timeToLive` of 7 days minus 1 s throws `ConfigurationException`, and 7 days and null are accepted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Check the floor in the constructor.
  - Covers: FR-4.4 (7-day floor), FR-10.6. ADR 0093 rule 1 (constructor argument), rule 3.
  - Depends on: T3.62
  - References: ADR 0093 rules 1 and 3.

- [x] **TEST + IMPLEMENT: T3.64 - A first DynamoDB trip with a TTL sets ExpiresAt to the stamp plus the TTL**
  - **USE COMMAND**: `/tdd:test-first when a topic is first tripped through a dynamodb trip store with a time to live should set ExpiresAt to the unix seconds of the stamp plus the ttl, rounded up`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_a_dynamodb_trip_is_first_written_should_set_its_expiry_from_the_stamp.cs`
  - Test should verify:
    - With a TTL of 7 days, the raw item's `ExpiresAt` is the Unix seconds of t1 + 7 days, rounded up when t1 has sub-second ticks.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `, ExpiresAt = :expires` to the write's `SET` when a TTL is set.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (case 1), the `ExpiresAt` attribute row.
  - Depends on: T3.63
  - References: `src/Paramore.Brighter.Outbox.DynamoDB/DynamoDbOutbox.cs:1469-1471` (Unix seconds form).

- [x] **CHARACTERISE: T3.65 - A later DynamoDB re-trip and a revive move ExpiresAt forward**
  - **USE COMMAND**: `/tdd:test-first when a dynamodb trip is re-tripped with a later stamp or an ended row is revived should move ExpiresAt forward from the new stamp`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test files: `When_a_dynamodb_trip_is_re_tripped_later_should_move_its_expiry_forward.cs`, `When_an_ended_dynamodb_trip_is_revived_should_move_its_expiry_forward.cs`
  - Test should verify:
    - `ExpiresAt` follows t2 after a later re-trip, and t3 after a revive of a marked row.
  - 🔁 RED mutation: write `ExpiresAt = if_not_exists(ExpiresAt, :expires)`. Both tests must fail on "`ExpiresAt` follows the new stamp". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 2 and 3).
  - Depends on: T3.64
  - References: ADR 0093 rule 2.

- [x] **CHARACTERISE: T3.66 - A losing DynamoDB write and EndExpiredAsync leave ExpiresAt as it was**
  - **USE COMMAND**: `/tdd:test-first when a dynamodb write loses to the stored stamp or expired trips are ended should leave ExpiresAt unchanged`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test files: `When_a_dynamodb_write_loses_to_the_stored_stamp_should_leave_its_expiry.cs`, `When_dynamodb_expired_trips_are_ended_should_leave_their_expiry.cs`
  - Test should verify:
    - A write at t1 < t2 leaves `ExpiresAt` from t2, and marking the row ended leaves it too.
  - 🔁 RED mutation: in the end-expired conditional update, also `SET ExpiresAt = :nowPlusTtl`. The second test must fail on "`ExpiresAt` is unchanged". Revert. Then remove the write's `ConditionExpression`, so a losing write is applied. The first test must fail on "`ExpiresAt` from t2". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 4 and 5).
  - Depends on: T3.65
  - References: ADR 0093 rule 2.

- [x] **TEST + IMPLEMENT: T3.67 - A DynamoDB store with no TTL removes ExpiresAt from a row written under one**
  - **USE COMMAND**: `/tdd:test-first when a dynamodb trip store with no time to live writes a kept stamp over a row written under a ttl should remove ExpiresAt`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_a_dynamodb_store_with_no_ttl_writes_over_a_row_with_an_expiry_should_remove_it.cs`
  - Test should verify:
    - A row is written by a store with a 7-day TTL and has `ExpiresAt`. A store with no TTL then revives it with a later stamp, and the item has no `ExpiresAt` attribute.
    - A losing write by the no-TTL store leaves `ExpiresAt` in place.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - With no TTL, write `REMOVE EndedAt, ExpiresAt`.
  - Covers: FR-10.6, FR-4.4. ADR 0093 the DynamoDB "Changing or removing the TTL" cell, rule 8.
  - Depends on: T3.66
  - References: ADR 0093 *How trip rows are removed*.

- [x] **TEST + IMPLEMENT: T3.68 - A DynamoDB read over a table larger than one scan page costs P pages plus k updates and misses no row**
  - **USE COMMAND**: `/tdd:test-first when dynamodb end expired and read live run over a trip table larger than one scan page should return every matching row and cost P pages plus one update per row ended`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_a_dynamodb_trip_table_spans_several_scan_pages_should_cost_pages_plus_ended_rows.cs`
  - Test should verify:
    - Rows are seeded through the raw `IAmazonDynamoDB` client until the table spans more than one 1 MB page: about 10,000 rows, or fewer items padded with a large unused attribute. The store takes no page-size setting.
    - P is measured, not assumed: before each store call, the test runs a raw consistent paginated `Scan` through the uncounted client, with that call's own filter (live rows for `ReadLiveAsync`, run-out unmarked rows for `EndExpiredAsync`), follows `LastEvaluatedKey`, and counts its pages. P > 1 is asserted, so the table really spans several pages.
    - `ReadLiveAsync` returns every live row and makes exactly P `Scan` requests.
    - `EndExpiredAsync` with k run-out rows makes P `Scan` requests plus k `UpdateItem` requests, returns all k rows, and no row past the first page is missed.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Follow `LastEvaluatedKey` through every page in both scans, passing the token.
  - Covers: FR-10.7, NFR-2, AC-50 (DynamoDB bound), AC-55 (the bound that is recorded). ADR 0093 step 15, the property-5 DynamoDB read cost, the paragraph on P and k.
  - Depends on: T3.61
  - References: `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/When_a_large_topic_is_tripped_should_bound_each_sweep_and_resume.cs` (large-table seeding).

- [x] **TEST + IMPLEMENT: T3.69 - A read over a missing DynamoDB trip table falls back through the breaker with a ConfigurationException naming the table**
  - **USE COMMAND**: `/tdd:test-first when a distributed breaker reads through a dynamodb trip store whose table does not exist should fall back, log one read failure warning with a configuration exception naming the table and report the failure in store status`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_the_dynamodb_trip_table_is_missing_should_fall_back_and_name_the_table.cs`
  - Test should verify:
    - The T3.29 assertions, in the same order (the first read before any trip), with a `ConfigurationException` whose message names the table and whose inner exception is `ResourceNotFoundException`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Wrap `ResourceNotFoundException` from every SDK call in `ConfigurationException` naming the table. Create no table.
  - Covers: FR-10A.5, FR-5, AC-54 (DynamoDB). ADR 0093 step 15, the DynamoDB missing-table cell, the contract-members error row.
  - Depends on: T3.61
  - References: T3.29.

- [x] **CHARACTERISE: T3.70 - The DynamoDB purge with no TTL deletes only old ended rows and keeps a row revived during it**
  - **USE COMMAND**: `/tdd:test-first when the documented dynamodb purge runs with no ttl should delete only rows marked ended before the cutoff, each conditioned on EndedAt, and keep a row revived during it`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: `When_the_dynamodb_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`
  - Test should verify:
    - The documented purge scans for rows marked ended, then deletes each with a `DeleteItem` conditioned on `EndedAt < :cutoff` (UTC ticks). It removes only rows marked before the cutoff.
    - A row revived between the scan and its delete fails the condition and is kept, and the snippet catches that `ConditionalCheckFailedException` and goes on: the other rows marked before the cutoff are still deleted. The revive is made by an `IAmazonDynamoDB` decorator the snippet runs over (the snippet takes the client as a parameter), which, before forwarding the first `DeleteItem` it sees, revives that `DeleteItem`'s row (the table holds at least one other row marked before the cutoff, so a snippet that stops after the failed condition leaves a row behind and fails "still deleted") with `WriteAsync` at a later stamp on a second `DynamoDbTrippedTopicStore` over the undecorated client. The revive goes through the store's write path, so the RED mutation below changes it. The snippet itself is not split or changed for the test.
    - The snippet is the one T3.94 and T3.95 give.
  - 🔁 RED mutation: make the write's `UpdateExpression` leave `EndedAt` in place (drop `REMOVE EndedAt`). The test must fail on "the revived row is kept". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`.
  - Covers: FR-10.6. ADR 0093 the DynamoDB "Purge with no TTL" cell, rule 7.
  - Depends on: T3.61
  - References: ADR 0093 *How trip rows are removed*.

- [x] **TEST + IMPLEMENT: T3.71 - The DynamoDB V4 trip store passes the same generated suite with the same settings**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb v4 trip store runs the generated trip store suite with the same settings as v3 should pass every contract case`
  - Test location: "tests/Paramore.Brighter.DynamoDB.V4.Tests/CircuitBreaker/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.DynamoDB.V4.Tests/CircuitBreaker"
  - Test files: the seven generated cases, from a `TrippedTopicStore` entry in `tests/Paramore.Brighter.DynamoDB.V4.Tests/test-configuration.json` that differs from V3's only in the V4 namespaces (`"StoreType": "Paramore.Brighter.Outbox.DynamoDB.V4.DynamoDbTrippedTopicStore"`), with the same `Category` and gap marks. Add a copy of `DynamoDbTrippedTopicStoreProvider` built from the V4 `DynamoDbTableFactory` and `DynamoDbTableBuilder`. It reports the backend as not held with the same reason and tracked issue as T3.61's provider.
  - Test should verify:
    - All seven generated cases pass on DynamoDB Local. RED first: the V4 store type does not exist.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Copy `DynamoDbTrippedTopicStore` and `TrippedTopicItem` into `src/Paramore.Brighter.Outbox.DynamoDB.V4/` with the V4 namespace, as the outbox is duplicated. Copy everything T3.61-T3.69 (with T3.61a) delivered, and change only what the V4 SDK requires.
  - Covers: FR-10.1, FR-10.5 (partly: not-held branch), FR-10.8, FR-10A.3, NFR-10, AC-47 (DynamoDB V4), AC-51 (partly: not-held branch), AC-53 (V3 and V4 same results). ADR 0093 step 16, alternative 15, Risk "a V3 or V4 fix lands in one copy only".
  - Depends on: T3.70, T3.69, T3.68, T3.67, T3.61a
  - References: `src/Paramore.Brighter.Outbox.DynamoDB.V4/`, `src/Paramore.Brighter.DynamoDb.V4/`, `tests/Paramore.Brighter.DynamoDB.V4.Tests/test-configuration.json`.

- [x] **CHARACTERISE: T3.72 - DynamoDB V4 rejects bad names and short TTLs, skips a lost end, keeps the P-pages bound and names a missing table, as V3 does**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb v4 trip store is given the v3 name, ttl, lost end, paging and missing table cases should behave exactly as v3`
  - Test location: "tests/Paramore.Brighter.DynamoDB.V4.Tests/CircuitBreaker"
  - Test files: V4 copies of the T3.61a, T3.62, T3.63, T3.68 and T3.69 test files, one file per case, with the V4 namespaces only. One behaviour: V3 and V4 parity (FR-10.8).
  - Test should verify:
    - Each copied case's assertions, unchanged. The T3.69 copy keeps T3.29's order: the first read before any trip.
  - 🔁 RED mutation, one per copied file, each in the V4 store only, applied and reverted alone:
    - T3.61a copy: let the end-expired `ConditionalCheckFailedException` escape; it must fail on "does not throw".
    - T3.62 copy: remove the 3-to-255-character guard from the constructor; it must fail on "a name outside 3 to 255 characters is rejected".
    - T3.63 copy: remove the 7-day TTL floor; it must fail on "a TTL under 7 days is rejected".
    - T3.68 copy: stop following `LastEvaluatedKey`; it must fail on "every live row returned".
    - T3.69 copy: let `ResourceNotFoundException` escape unwrapped at every SDK call (in the shared wrap); it must fail on "a `ConfigurationException` naming the table".
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. A failure is a V4 copy defect, fixed in V4 to match V3.
  - Covers: FR-10.8, FR-10A.5, FR-10A.6, FR-10.7, AC-48 (V4 losing caller), AC-50 (V4 P-pages bound), AC-54 (DynamoDB V4), AC-53. ADR 0093 step 16.
  - Depends on: T3.71
  - References: the T3.61a, T3.62, T3.63, T3.68 and T3.69 test files.

- [x] **CHARACTERISE: T3.73 - DynamoDB V4 sets and keeps ExpiresAt, removes it with no TTL, and purges, as V3 does**
  - **USE COMMAND**: `/tdd:test-first when the dynamodb v4 trip store is given the v3 expiry, no ttl and purge cases should behave exactly as v3`
  - Test location: "tests/Paramore.Brighter.DynamoDB.V4.Tests/CircuitBreaker"
  - Test files: V4 copies of the T3.64, T3.65, T3.66, T3.67 and T3.70 test files, one file per case.
  - Test should verify:
    - Each copied case's assertions, unchanged.
  - 🔁 RED mutation, one per copied file, each in the V4 store only, applied and reverted alone:
    - T3.64 copy: leave `ExpiresAt` out of the `SET`; it must fail on "`ExpiresAt` is the stamp plus the TTL".
    - T3.65 copy: set `ExpiresAt` with `if_not_exists`, so it never moves; it must fail on "`ExpiresAt` moves forward".
    - T3.66 copies: T3.66's two mutations, in V4.
    - T3.67 copy: drop `ExpiresAt` from the `REMOVE` clause with no TTL; it must fail on "`ExpiresAt` is removed".
    - T3.70 copy: T3.70's mutation (drop `REMOVE EndedAt`), in V4; it must fail on "the revived row is kept".
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.8, FR-10.6, FR-4.4. ADR 0093 step 16, rule 2.
  - Depends on: T3.72
  - References: the T3.64-T3.67 and T3.70 test files.

- [x] **PROJECT: T3.74 - Phase 3e verification: DynamoDB V3 and V4 parity**
  - Regenerate. Run `tests/Paramore.Brighter.DynamoDB.Tests` and `tests/Paramore.Brighter.DynamoDB.V4.Tests` against DynamoDB Local (`/test-infra:run-tests`).
  - Confirm that the two `TrippedTopicStore` entries differ only in namespaces.
  - Diff the two `DynamoDbTrippedTopicStore.cs` and `TrippedTopicItem.cs` copies, and confirm that they differ only in namespaces and SDK-required types. Record the diff summary in the commit message.
  - Build `Paramore.Brighter.Outbox.DynamoDB` and `.V4` for every target. Confirm `Category` `DynamoDB` on the new tests.
  - Covers: FR-10.8, NFR-12, AC-47 (DynamoDB, DynamoDB V4), AC-53. ADR 0093 phase E, Risk "a V3 or V4 fix lands in one copy only".
  - Depends on: T3.73
  - References: both `test-configuration.json` files.

### Phase 3f - Firestore

- [x] **TEST + IMPLEMENT: T3.75 - The Firestore configuration names a trip collection beside the outbox's**
  - **USE COMMAND**: `/tdd:test-first when a firestore configuration is built should hold an optional trip collection beside the outbox, inbox and locking collections`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_configuration_names_a_trip_collection_should_hold_it_beside_the_outbox.cs`
  - Test should verify:
    - `FirestoreConfiguration.TrippedTopics` is a `FirestoreCollection?`, null by default, and holds an assigned collection.
    - `Outbox`, `Inbox` and `Locking` are unchanged.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `public FirestoreCollection? TrippedTopics { get; set; }` after `Outbox` (`FirestoreConfiguration.cs:36`).
  - Covers: FR-10A.4, FR-10.2. ADR 0093 step 17, *How each table is provisioned* (Firestore).
  - Depends on: T3.16
  - References: `src/Paramore.Brighter.Firestore/FirestoreConfiguration.cs:30-40`.

- [x] **TEST + IMPLEMENT: T3.76 - The Firestore trip store passes the generated trip store suite**
  - **USE COMMAND**: `/tdd:test-first when the firestore trip store runs the generated trip store suite against firestore should pass every contract case`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/CircuitBreaker/Firestore/Generated/TrippedTopics" (generated), with the provider in "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test files: the seven generated cases, from a second named entry `Firestore` in the Gcp `TrippedTopicStores` section (`"StoreType": "Paramore.Brighter.Outbox.Firestore.FirestoreTrippedTopicStore"`, `"Category": "Firestore"`). Add the hand-written `FirestoreTrippedTopicStoreProvider`:
    - Each store uses a unique collection.
    - RPCs are counted by a call interceptor on the client.
    - The backend is reported as not held, with a reason naming a tracked issue for held-backend cancellation on Firestore. Opening that issue is part of this task.
    - `DeleteStoreAsync` deletes the documents and never throws.
  - Test should verify:
    - All seven generated cases pass against Google Cloud Firestore. RED first: the store type does not exist.
    - Risk mitigation: racing end-expired transactions contend for the row's lock, and on the emulator all of them can abort with a lock timeout. The racing case counts a caller that throws as returning nothing. If it still fails, set `RacingEndGap` to a tracked issue number instead of changing the template (set to #4813, owner approved 2026-12-04).
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `FirestoreTrippedTopicStore(IAmAFirestoreConnectionProvider connectionProvider, FirestoreConfiguration configuration)` and `(FirestoreConfiguration configuration)` in `src/Paramore.Brighter.Outbox.Firestore/`.
    - Each document has `Topic`, `TripTime` (`Timestamp`) and `EndedAt` (always present: an explicit null while unmarked).
    - Write: one transaction, topics in ordinal order. `BatchGetDocuments` in the transaction, the later-of rule in the store, then `Commit`. A losing write changes nothing. Batches of 500 arrive in T3.76b.
    - End expired: `RunQuery` on `EndedAt == null`, filtering the run-out rows in the store. If any has run out, then per batch of 500, a transaction that re-reads them, marks them ended and commits. The `ABORTED` retry arrives in T3.76a.
    - Read live: one `RunQuery` on `EndedAt == null`, dropping rows at or before the cutoff.
    - Pass `CallSettings.FromCancellationToken` on every RPC. When the token is already cancelled, throw `OperationCanceledException` inside the async path before the first RPC, so the returned task ends cancelled and the call does not throw synchronously (T3.13's not-held branch). `Ttl` arrives in T3.83 and T3.86, and topic encoding in T3.80.
  - Covers: FR-10, FR-10.1, FR-10.2, FR-10.3, FR-10.5 (partly: not-held branch), FR-10.7, NFR-5, NFR-10, AC-47 (Firestore), AC-48, AC-49, AC-50, AC-51 (partly: not-held branch). ADR 0093 step 18, the Firestore rows of both store tables, *`FirestoreTrippedTopicStore`*, *Why Firestore queries one field*, alternative 9.
  - Depends on: T3.75
  - References: `src/Paramore.Brighter.Outbox.Firestore/FirestoreOutbox.cs`, `tests/Paramore.Brighter.Gcp.Tests/test-configuration.json`, `tests/Paramore.Brighter.Gcp.Tests/Firestore/Configuration.cs`.


- [x] **TEST + IMPLEMENT: T3.76a - A Firestore end of expired trips retries one ABORTED transaction, and a second ABORTED is a store failure**
  - **USE COMMAND**: `/tdd:test-first when a firestore end expired transaction is aborted should retry it once and treat a second abort as a store failure`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_end_expired_transaction_is_aborted_should_retry_once.cs`
  - Test should verify:
    - A run-out row. The store's end-expired transaction is aborted once: its commit fails with `ABORTED`. The store retries once, the retry marks the row, and the call returns it.
    - When the retry is aborted too, the call fails with the `RpcException` carrying `ABORTED`, and the row is unmarked.
    - How the abort is provoked: Firestore's server SDKs take pessimistic locks, so a conflicting write waits for the open transaction rather than aborting it. `ABORTED` comes from lock contention, an older transaction contending for the row's lock with the store's younger one, and that is hard to provoke once, let alone twice, against Google Cloud. So the store is built over a gRPC call interceptor that fails the first `Commit` of the end-expired transaction (the second case: its first two) with `StatusCode.Aborted`, and passes every other call through to the real database. A write also commits, so the row is seeded through a client without the interceptor, or the interceptor is armed after seeding.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Retry an `ABORTED` end-expired transaction once. A second `ABORTED` reaches the caller as a store failure.
  - Covers: NFR-5. ADR 0093 the Firestore end-expired cell ("`ABORTED` is retried once"), *`FirestoreTrippedTopicStore`* error conditions ("A second `ABORTED` is a store failure"), the roles table ("retries `ABORTED`").
  - Depends on: T3.76
  - References: ADR 0093 *`FirestoreTrippedTopicStore`*.

- [x] **TEST + IMPLEMENT: T3.76b - A Firestore write of 501 topics commits in two transactions and stores every topic**
  - **USE COMMAND**: `/tdd:test-first when a firestore trip write holds more than 500 topics should commit one transaction per 500 topics and store every topic with the later of each stamp`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_trip_write_holds_501_topics_should_commit_in_two_transactions.cs`
  - Test should verify:
    - A `WriteAsync` of 501 distinct topics makes exactly two `Commit` RPCs, counted by the provider's interceptor, and returns 501 results.
    - Every topic is stored, and a second write of the same 501 topics with earlier stamps changes none of them.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Split a write into batches of 500 topics, in ordinal order, one transaction each, as the ADR's Firestore write cell states.
  - Covers: FR-10.7, FR-10. ADR 0093 the Firestore write cell ("One transaction per 500 topics"), *Amends ADR 0089* (Firestore is all-or-nothing per 500 topics).
  - Depends on: T3.76
  - References: ADR 0093 the first property table, Firestore row.

- [x] **TEST + IMPLEMENT: T3.77 - The Firestore trip store rejects a missing or unnamed trip collection and an unsafe name**
  - **USE COMMAND**: `/tdd:test-first when the firestore trip store is built with no trip collection, an unnamed one or an unsafe name should reject it at construction`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_the_firestore_trip_store_has_no_trip_collection_or_an_unsafe_name_should_throw.cs`
  - Test should verify:
    - `TrippedTopics` null, or with an empty name, throws `ArgumentException`.
    - An unsafe name throws `ConfigurationException`.
    - No RPC is made.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Guard in the constructors.
  - Covers: FR-10A.4, FR-10A.6. ADR 0093 *`FirestoreTrippedTopicStore`* constructor row.
  - Depends on: T3.76
  - References: `src/Paramore.Brighter.Outbox.Firestore/FirestoreOutbox.cs` (constructor checks).

- [x] **TEST + IMPLEMENT: T3.78 - The Firestore trip store rejects a TTL under 7 days**
  - **USE COMMAND**: `/tdd:test-first when the firestore trip collection has a ttl under seven days should reject the store at construction, and accept exactly seven days`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_the_firestore_trip_store_ttl_is_under_seven_days_should_throw.cs`
  - Test should verify:
    - `TrippedTopics.Ttl` of 7 days minus 1 s throws `ConfigurationException`, and 7 days and null are accepted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Check the floor in the constructors, applying it to any non-null `Ttl`.
  - Covers: FR-4.4 (7-day floor), FR-10.6. ADR 0093 rule 3.
  - Depends on: T3.77
  - References: ADR 0093 rule 3.

- [x] **CHARACTERISE: T3.79 - A Firestore trip collection Ttl of TimeSpan.Zero is rejected, where the outbox reads it as no TTL**
  - **USE COMMAND**: `/tdd:test-first when the firestore trip collection's ttl is TimeSpan.Zero should reject the store at construction rather than treat it as no ttl`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_the_firestore_trip_store_ttl_is_zero_should_throw.cs`
  - Test should verify:
    - `Ttl = TimeSpan.Zero` throws `ConfigurationException`.
  - 🔁 RED mutation: treat `TimeSpan.Zero` as no TTL, as `FirestoreOutbox.cs:1297` does. The test must fail on the throw. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.78's floor rejects zero.
  - Covers: FR-10.6, FR-4.4. ADR 0093 the Firestore `Ttl` field row ("A `Ttl` of `TimeSpan.Zero` is under the floor and rejected").
  - Depends on: T3.78
  - References: `src/Paramore.Brighter.Outbox.Firestore/FirestoreOutbox.cs:1297-1305`.

- [x] **TEST + IMPLEMENT: T3.80 - A Firestore topic that contains '/' is stored under a base64url document ID**
  - **USE COMMAND**: `/tdd:test-first when a topic containing a slash is tripped through the firestore trip store should store it under the base64url of its utf-8 bytes and read the topic back from its field`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_topic_contains_a_slash_should_encode_it_as_the_document_id.cs`
  - Test should verify:
    - Writing `orders/eu` succeeds. The document ID is the base64url of `orders/eu`'s UTF-8 bytes, the `Topic` field is `orders/eu`, and `ReadLiveAsync` and `EndExpiredAsync` return `orders/eu`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Encode every topic as base64url for the document name, and read topics from the `Topic` field.
  - Covers: FR-10. ADR 0093 *`FirestoreTrippedTopicStore`* (the `/` paragraph), Risk "a Firestore topic is not a legal document ID".
  - Depends on: T3.76
  - References: `src/Paramore.Brighter.Firestore/FirestoreConfiguration.cs` (`GetDocumentName`).

- [x] **CHARACTERISE: T3.81 - A Firestore revive writes EndedAt as an explicit null**
  - **USE COMMAND**: `/tdd:test-first when an ended firestore trip is revived should hold EndedAt as an explicit null field so the unmarked query finds it`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_an_ended_firestore_trip_is_revived_should_write_ended_at_as_null.cs`
  - Test should verify:
    - After marking ended and a later write, the raw document has an `EndedAt` field holding `NullValue`, and `ReadLiveAsync` lists the topic.
  - 🔁 RED mutation: on a revive, delete the `EndedAt` field (an update mask with no value) instead of writing null. The test must fail on "the field exists and holds null". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.76 writes the field.
  - Covers: FR-10, AC-48 (revive). ADR 0093 the Firestore `EndedAt` field row.
  - Depends on: T3.76
  - References: ADR 0093 *`FirestoreTrippedTopicStore`*.

- [x] **CHARACTERISE: T3.82 - 501 expired Firestore rows are ended in two transactions**
  - **USE COMMAND**: `/tdd:test-first when firestore end expired finds 501 run-out rows should end all of them in two transactions at one query plus three rpcs per batch of 500`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_501_firestore_trips_have_expired_should_end_them_in_two_transactions.cs`
  - Test should verify:
    - 501 run-out rows, seeded through `WriteAsync` in calls of at most 500 topics: one `EndExpiredAsync` returns all 501 and leaves each marked.
    - The RPC counter records 1 + 3 × 2 = 7 (the `RunQuery`, then begin, read and commit per batch).
    - With no row run out, the call costs one RPC.
  - 🔁 RED mutation: set the batch size to 250. The test must fail on "7 RPCs" (10 are made). Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. T3.76 batches at 500, because the generated read-cost case seeds 1,000 rows.
  - Covers: FR-10.7, NFR-2, AC-50 (Firestore bound), AC-55. ADR 0093 step 18, the property-5 Firestore read cost.
  - Depends on: T3.76
  - References: ADR 0093 *How each store meets the last two properties*.

- [x] **TEST + IMPLEMENT: T3.83 - A first Firestore trip with a TTL sets Ttl to the stamp plus the TTL**
  - **USE COMMAND**: `/tdd:test-first when a topic is first tripped through a firestore trip store with a ttl should set the Ttl field to the stamp plus the ttl as a timestamp`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_trip_is_first_written_should_set_its_expiry_from_the_stamp.cs`
  - Test should verify:
    - With `Ttl` 7 days, the document's `Ttl` is the `Timestamp` of t1 + 7 days. It is counted from the stamp, not from now.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Write `Ttl` in the form `FirestoreOutbox.cs:1297-1311` uses, with the value of the kept stamp plus the TTL, in every write whose stamp is kept.
  - Covers: FR-10.6, FR-4.4. ADR 0093 step 18, rule 2 (case 1), the `Ttl` field row.
  - Depends on: T3.79
  - References: `src/Paramore.Brighter.Outbox.Firestore/FirestoreOutbox.cs:1297-1311`.

- [x] **CHARACTERISE: T3.84 - A later Firestore re-trip and a revive move Ttl forward**
  - **USE COMMAND**: `/tdd:test-first when a firestore trip is re-tripped with a later stamp or an ended row is revived should move the Ttl field forward from the new stamp`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test files: `When_a_firestore_trip_is_re_tripped_later_should_move_its_expiry_forward.cs`, `When_an_ended_firestore_trip_is_revived_should_move_its_expiry_forward.cs`
  - Test should verify:
    - `Ttl` follows t2 after a later re-trip, and t3 after a revive.
  - 🔁 RED mutation: write `Ttl` only when the document did not exist. Both must fail on "`Ttl` follows the new stamp". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 2 and 3).
  - Depends on: T3.83
  - References: ADR 0093 rule 2.

- [x] **CHARACTERISE: T3.85 - A losing Firestore write and EndExpiredAsync leave Ttl as it was**
  - **USE COMMAND**: `/tdd:test-first when a firestore write loses to the stored stamp or expired trips are ended should leave the Ttl field unchanged`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test files: `When_a_firestore_write_loses_to_the_stored_stamp_should_leave_its_expiry.cs`, `When_firestore_expired_trips_are_ended_should_leave_their_expiry.cs`
  - Test should verify:
    - A write at t1 < t2 and a marking as ended each leave `Ttl` from t2.
  - 🔁 RED mutation: in the end-expired transaction, also set `Ttl` to now plus the TTL. The second test must fail on "`Ttl` is unchanged". Revert. Then write `Ttl` from the written stamp even when that stamp loses. The first test must fail on "`Ttl` from t2". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing.
  - Covers: FR-10.6, FR-4.4. ADR 0093 rule 2 (cases 4 and 5).
  - Depends on: T3.84
  - References: ADR 0093 rule 2.

- [x] **TEST + IMPLEMENT: T3.86 - A Firestore store with no TTL writes Ttl as null, also over a row written under one**
  - **USE COMMAND**: `/tdd:test-first when a firestore trip store with no ttl writes a kept stamp should write the Ttl field as null, including over a row written under a ttl`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_a_firestore_store_with_no_ttl_writes_should_write_ttl_as_null.cs`
  - Test should verify:
    - A first write with no TTL has `Ttl` null.
    - A row written under a 7-day TTL, then revived by a no-TTL store, has `Ttl` null.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Write `Ttl` as `NullValue` in every kept write when no TTL is set.
  - Covers: FR-10.6, FR-4.4. ADR 0093 the Firestore "Changing or removing the TTL" cell, rule 8.
  - Depends on: T3.85
  - References: `src/Paramore.Brighter.Outbox.Firestore/FirestoreOutbox.cs:1303-1305`.

- [x] **CHARACTERISE: T3.87 - The Firestore purge with no TTL deletes only old ended rows and keeps a row revived during it**
  - **USE COMMAND**: `/tdd:test-first when the documented firestore purge runs with no ttl should delete only rows marked ended before the cutoff, re-reading each in a transaction, and keep a row revived during it`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker"
  - Test file: `When_the_firestore_purge_runs_should_delete_only_marked_rows_older_than_the_cutoff.cs`
  - Test should verify:
    - First run, with no interceptor: the documented purge queries `EndedAt < cutoff` (a `Timestamp`), then deletes each row in a transaction that re-reads it. Over a collection with several rows marked before the cutoff, some marked after it and some unmarked, it removes only the first set.
    - Second run, its own `[Fact]` over a fresh collection: a row revived between the query and its delete is kept. This runs on its own, over a collection with exactly one row marked before the cutoff, so the first purge transaction is that row's. The revive is made by a gRPC call interceptor on the snippet's client (the snippet takes the `FirestoreDb` as a parameter; T3.76a uses the same kind of interceptor on a store's client), which, before forwarding the first `BeginTransaction` after the query, revives the row with `WriteAsync` at a later stamp on a second `FirestoreTrippedTopicStore` over a client without the interceptor. If the SDK starts the transaction inline on its first read instead of with a `BeginTransaction` RPC, the interceptor revives before that read. So the transaction's re-read sees the revived row, no write waits on the transaction's lock, and the revive goes through the store's write path, which the RED mutation below changes. The snippet itself is not split or changed for the test.
    - The snippet is the one T3.94 and T3.95 give.
  - 🔁 RED mutation: on a revive, leave `EndedAt` as it was. The test must fail on "the revived row is kept". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`.
  - Covers: FR-10.6. ADR 0093 the Firestore "Purge with no TTL" cell, rule 7.
  - Depends on: T3.76
  - References: ADR 0093 *How trip rows are removed*.

- [x] **PROJECT: T3.88 - Phase 3f verification: Firestore, with no composite index** <!-- Local checks passed 2026-12-04 (regeneration no diff; both Firestore projects build for all four targets; Category=Firestore on the emulator 85 pass, 1 skipped (#4813), 15 known Inbox failures). Google Cloud run (AC-53) passed in gcp-ci on 2026-12-05, run 47514952360 at c525e18f2: the job creates a composite index only for outbox_outstanding_count, none for the trip store. -->
  - Regenerate. Run `tests/Paramore.Brighter.Gcp.Tests --filter "Category=Firestore"` against Google Cloud, on a project that has only Firestore's automatic single-field indexes. Every trip query succeeds (AC-53), and `gcp-ci` would fail on a missing composite index.
  - Confirm the CI GCP job's filter (`.github/workflows/ci.yml:872`) does not exclude `Category=Firestore` (it lists only `Category!=` exclusions), so the trip tests run on pushes and non-fork pull requests.
  - Build `Paramore.Brighter.Firestore` and `Paramore.Brighter.Outbox.Firestore` for every target.
  - Covers: FR-10A.4, NFR-12, AC-47 (Firestore), AC-53 (Firestore). ADR 0093 phase F, *Why Firestore queries one field*.
  - Depends on: T3.76a, T3.76b, T3.77-T3.87
  - References: `.github/workflows/ci.yml:872`.

### Phase 3g - Enforcement, decision records, release notes and Docs

- [x] **STRUCTURAL: T3.89 - Remove every trip store gap mark whose case is now green**
  - **USE COMMAND**: `/refactor:tidy-first remove each TrippedTopicStore gap mark in every test-configuration.json whose generated case now passes, and regenerate`
  - Change:
    - For each gap mark set in Phases 3b-3f, remove it if its case passes, then regenerate. Leave any mark whose case still fails, with its issue number.
    - Confirm that every remaining mark names an open issue.
  - Green before and after: each affected project's generated `TrippedTopics` suite. Spanner is run locally against the emulator.
  - Covers: NFR-10, AC-47 ("a skipped case names a tracked issue"). ADR 0093 step 19.
  - Depends on: T3.32, T3.41, T3.59, T3.74, T3.88
  - References: every `tests/*/test-configuration.json` with a trip store entry.

- [x] **STRUCTURAL: T3.90 - Apply the retirement rule to the remaining hand-written trip store cases**
  - **USE COMMAND**: `/refactor:tidy-first apply ADR 0093's retirement rule to the remaining hand-written trip store cases in MSSQL, PostgresSQL, MySQL and Core tests`
  - Change:
    - Re-check the MSSQL, PostgresSQL, MySQL and Core trip store tests that T3.17-T3.19 kept. Delete a case only if a generated case is green on that backend and asserts the same thing.
    - The Core in-memory store cases stay, because no outbox project renders the in-memory store.
    - Keep the backend-specific cases: deadlock or abort retry, command timeout rounding, statement counts, provisioning, purge and per-row bounds.
    - Record the decisions in the commit message. Delete nothing in the new backends' hand-written folders: every one is backend-specific.
  - Green before and after: the generated and hand-written `CircuitBreaker` suites of the three SQL projects, and `Core.Tests/CircuitBreaker`.
  - Covers: NFR-10 (retirement decision). ADR 0093 step 20, the retirement rule.
  - Depends on: T3.89
  - References: `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/Distributed/`.

- [x] **TEST + IMPLEMENT: T3.91 - The trip store audit reports an unconfigured or doubly configured outbox by exact namespace, excluding Hosting**
  - **USE COMMAND**: `/tdd:test-first when the trip store audit compares synthetic outbox directories with configured store types should report a directory with no store type in exactly its namespace, one with two, and never Paramore.Brighter.Outbox.Hosting`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit"
  - Test file: `When_auditing_synthetic_trip_store_configuration_should_report_unconfigured_and_doubly_configured_outboxes.cs`
  - Test should verify:
    - `TrippedTopicStoreAudit.Of(outboxDirectories, configuredStoreTypes)` takes the directories `Paramore.Brighter.Outbox.A`, `.DynamoDB`, `.DynamoDB.V4` and `.Hosting`, and the store types `Paramore.Brighter.Outbox.DynamoDB.V4.X` and twice `Paramore.Brighter.Outbox.A.Y`. It reports:
      - `.DynamoDB` as unconfigured, because the V4 type does not count for it under an exact namespace match;
      - `.A` as doubly configured;
      - nothing for `.Hosting` or `.DynamoDB.V4`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TrippedTopicStoreAudit` beside `GatewayConformanceAudit.cs:69`, with the same split into a pure `Of` and a thin `OfRepository` (`:143`). The audit reads `StoreType` from each `TrippedTopicStore` and `TrippedTopicStores` entry through `TestConfigurationLoader`, takes the namespace as everything before the last `.`, and excludes `Paramore.Brighter.Outbox.Hosting` by name. It reads no `project.assets.json` and loads no assembly.
  - Covers: FR-10.10, AC-45. ADR 0093 step 21, *How the suite is generated and enforced* (the audit), alternative 16.
  - Depends on: T3.90
  - References: `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/GatewayConformanceAudit.cs:69,:106,:143`, `When_auditing_synthetic_gateway_conformance_configuration_should_report_unconfigured_and_doubly_configured_gateways.cs`.

- [x] **CHARACTERISE: T3.92 - The repository audit finds every outbox backend named by exactly one trip store**
  - **USE COMMAND**: `/tdd:test-first when the trip store audit runs over the repository should find every src/Paramore.Brighter.Outbox directory except Hosting named by exactly one configured store type`
  - Test location: "tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit"
  - Test file: `When_auditing_trip_store_configuration_should_find_every_outbox_named_exactly_once.cs`
  - Test should verify:
    - `TrippedTopicStoreAudit.OfRepository(testsRoot)` reports no unconfigured and no doubly configured outbox. It lists the nine backends `DynamoDB`, `DynamoDB.V4`, `Firestore`, `MongoDb`, `MsSql`, `MySql`, `PostgreSql`, `Spanner` and `Sqlite`, each once.
    - A new `src/Paramore.Brighter.Outbox.*` directory without a store would fail this test.
  - 🔁 RED mutation: in `TrippedTopicStoreAudit`, match by namespace prefix (`StartsWith`) instead of exact equality. The test must fail on "`DynamoDB` named exactly once", because the V4 store now counts twice. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing. Every store exists by now.
  - Covers: FR-10.1, FR-10.10, AC-45. ADR 0093 step 21.
  - Depends on: T3.91
  - References: `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/When_auditing_gateway_conformance_configuration_should_find_every_gateway_named_exactly_once.cs`, `src/Paramore.Brighter.Outbox.*`.

- [x] **DOC: T3.93 - Make the ADR 0089 amendments ADR 0093 lists, and rewrite its Status note**
  - In `docs/adr/0089-distributed-outbox-circuit-breaker.md`, make each edit from ADR 0093 *Scope*, *Amends ADR 0089*:
    - **Status**: rewrite the 2026-11-20 note (`:42`) to state what changed. ADR 0093 adds stores for Sqlite, Spanner, MongoDb, DynamoDB, DynamoDB V4 and Firestore, each provisioned by its outbox's route. The store contract suite is generated. A document store may let its database delete rows by TTL, with a 7-day floor and the one FR-4.4 exception. *Where this ADR sits* (`:122-127`) already lists both ADRs; confirm it.
    - *Scope*: remove the Out of scope bullet "Trip stores for Sqlite, DynamoDB, MongoDb, Firestore and Spanner". Point the FR-7.4 In scope bullet to ADR 0093 for the six new stores.
    - *Why the outbox database*:
      - MsSql, PostgreSql and MySql shipped first, and ADR 0093 adds the rest. Sqlite and Spanner need a store without a lock provider.
      - The DynamoDB sentence gives the bound of P scan pages plus k updates. P grows with rows marked ended, and ending k rows costs k updates.
      - Add the Firestore sentence: `ReadLiveAsync` costs one RPC, and an uncontended `EndExpiredAsync` costs one query plus one commit per batch of up to 500 expired topics (AC-55).
    - *How a read ends trips*: keep "the store never deletes rows" and the purge script. Add that on a document store with a TTL the database also deletes rows (*How trip rows are removed*).
    - *Ended rows are always announced*: add the FR-4.4 TTL case, in which the database deletes a row before any call ends it, or before a MongoDb `EndExpiredAsync` reads it back.
    - *`IAmATrippedTopicStore`*: "All-or-nothing in one transaction" holds for the relational stores. MongoDb and DynamoDB are atomic per topic, and Firestore is all-or-nothing per 500 topics.
    - *Ending a trip marks a row and never deletes it*, *A Reset has exactly one announcer while the store works*, and the Negative bullet "Ended rows stay until an operator runs the purge script": each gains the document-store TTL and its one Reset exception.
    - *Terms*: widen **trip table** to a table or collection in the outbox's database.
    - *Technology Choices*, the OQ-1 row, and *Testing strategy*: name the six later stores, and say the store contract suite is the generated suite.
    - *Consequences*, Negative: remove "Sqlite, DynamoDB, MongoDb, Firestore and Spanner users cannot use the distributed breaker until a backend ships".
  - Name each new store with its provisioning extension or table definition (AC-55). Update the frontmatter with `/adr:write_adr_metadata` if its summary or tags change.
  - Covers: FR-9 (Phase 3 records), FR-9.1, AC-55 (ADR part), FR-4.4 (the recorded exception). ADR 0093 step 22, *Amends ADR 0089*.
  - Depends on: T3.92
  - References: `docs/adr/0089-distributed-outbox-circuit-breaker.md:22-42,:122-127`, `docs/adr/0093-trip-stores-for-every-outbox.md:68-80`.

- [x] **DOC: T3.94 - Replace the 0039 release notes section with the Phase 3 content**
  - Run `/spec:write_release_notes` to replace the `<!-- spec: 0039-circuit-breaker-stale-tripped-topics -->` section (`release_notes.md:168`). Keep its Phase 1-2 content and add the following.
  - Each new store with its constructor and its provisioning:
    - `SqliteTrippedTopicStore` with `AddSqliteTrippedTopics`, `GetDDL` and `GetPurgeSql`;
    - `SpannerTrippedTopicStore` with `AddSpannerTrippedTopics`, `GetDDL`, `GetIndexDDL` and `GetPurgeSql`;
    - `MongoDbTrippedTopicStore` with `IAmAMongoDbConfiguration.TrippedTopics`;
    - `DynamoDbTrippedTopicStore` (V3 and V4) with the `TrippedTopicItem` table definition;
    - `FirestoreTrippedTopicStore` with the new `FirestoreConfiguration.TrippedTopics`.
  - The DynamoDB bound (P scan pages plus k updates, P growing with rows marked ended) and the Firestore bound (one query plus one commit per batch of up to 500 expired topics when uncontended) (AC-55).
  - Two new items in the existing *Breaking changes* list:
    - `IAmAMongoDbConfiguration.TrippedTopics` *(source)*. An outside implementation of the interface must add the property. Give a migration snippet: `public MongoDbCollectionConfiguration? TrippedTopics { get; set; }`.
    - The `Validate` failure in `BaseMongoDb` now names the collection *(behavioural)*, for anyone matching the old message.
  - Prose on the rules of *How trip rows are removed* that a user acts on:
    - the 7-day TTL minimum;
    - switching TTL on and off for DynamoDB (TTL on `ExpiresAt`) and Firestore (a TTL policy on `Ttl`), which the store cannot do or detect;
    - a Firestore `Ttl` of `TimeSpan.Zero` is rejected, where the outbox reads it as no TTL;
    - the MongoDb index `brighter_ttl_{name}`, and dropping it before changing or removing the TTL;
    - the purge with no TTL for each document store, with its cutoff form (UTC ticks on MongoDb, at least a day old, and on DynamoDB; a `Timestamp` on Firestore), using the snippets tested in T3.56, T3.70 and T3.87. Each snippet takes its client (`IMongoCollection`, `IAmazonDynamoDB`, `FirestoreDb`) as a parameter, and the DynamoDB snippet catches `ConditionalCheckFailedException` per row and goes on, since a failed condition means the row was revived.
  - Covers: FR-9, FR-9.2 (Phase 3), FR-4.4 (the release note of its TTL exception), AC-55. ADR 0093 step 22.
  - Depends on: T3.93
  - References: `release_notes.md:168`.

- [x] **DOC: T3.95 - List the Phase 3 BrighterCommand/Docs changes in the PR description**
  - In the Phase 3 PR description, list the Docs changes (writing them is tracked separately):
    - per-backend construction of each store;
    - provisioning: `AddSqliteTrippedTopics` and `AddSpannerTrippedTopics`, the DynamoDB `TrippedTopicItem` table definition, and the MongoDb and Firestore collections (`TrippedTopics` on each configuration, no composite index);
    - the 7-day TTL minimum;
    - switching TTL on and off for DynamoDB (`ExpiresAt`) and Firestore (a policy on `Ttl`), placed beside the table definition and the collection name;
    - dropping the MongoDb TTL index before changing or removing the TTL;
    - the purge for each document store, with its cutoff;
    - the Spanner and Sqlite `GetPurgeSql` cutoffs, a timestamp and UTC ticks respectively.
  - End the PR description with the attribution line required by the session.
  - Covers: FR-9, FR-9.3 (Phase 3). ADR 0093 step 22, Risk "a user sets a TTL on DynamoDB or Firestore and never switches it on".
  - Depends on: T3.94
  - References: ADR 0093 *How trip rows are removed*.

- [x] **PROJECT: T3.96 - Phase 3 verification: every touched project on every target, every backend's suites, and NFR-11**
  - Build every touched `src` project for every target framework, `netstandard2.0`, `net472` and `net462` included where they apply. `Core.Tests` never builds `netstandard2.0`. The touched projects are:
    - `Paramore.Brighter` (if T3.34a ran);
    - `Outbox.Sqlite`, `BoxProvisioning.Sqlite`, `Outbox.Spanner`, `BoxProvisioning.Spanner`;
    - `MongoDb`, `Outbox.MongoDb`;
    - `Outbox.DynamoDB`, `Outbox.DynamoDB.V4`;
    - `Firestore`, `Outbox.Firestore`.
  - Run `./generate-test.sh`, and confirm no diff under any `Generated/` folder.
  - Run:
    - `tests/Paramore.Brighter.Test.Generator.Tests`, including both generated-tree audits and both trip store audits;
    - `Core.Tests` (`CircuitBreaker`, `Sweeping`, `BoxProvisioning`);
    - MSSQL, PostgresSQL, MySQL, Sqlite, MongoDb, DynamoDB and DynamoDB.V4 against their services (`/test-infra:run-tests`);
    - Gcp `Category=Firestore` against Google Cloud;
    - Gcp `Category=Spanner` locally against the emulator.
  - NFR-11: confirm with `git diff` from the Phase 3 base that nothing listed in ADR 0093 *Where each type is touched*, "The following stay unchanged", has changed. That list covers `IAmATrippedTopicStore`, `TripWindow`, `TopicTrip`, `TripWriteResult`, `InMemoryTrippedTopicStore`, `RelationDatabaseTrippedTopicStore` (except T3.34a), the three SQL stores, their catalogs and extensions, `TrippedTopicsProvisioner`, `TrippedTopicsMigrationCatalog`, `BoxType`, `BoxProvisioningHostedService`, `DistributedOutboxCircuitBreaker`, every outbox class except `SqliteOutbox` (T3.21 moves its guard into an internal type, behaviour unchanged), `DynamoDbConfiguration`, `DynamoDbTableFactory`, `DynamoDbTableBuilder`, `OutboxGenerator`, `OutboxConfiguration` and every outbox template.
  - FR-10.2 / NFR-7: confirm no `PackageReference` or `ProjectReference` was added to any `src` project.
  - Covers: NFR-11, NFR-12, NFR-7, FR-10.1, FR-10.2, AC-47. ADR 0093 *Where each type is touched*, *Where the pieces live*.
  - Depends on: T3.95
  - References: `src/Directory.Build.props:41-47`, `docs/adr/0093-trip-stores-for-every-outbox.md:436-463`.

### Phase 3h - Refactoring

*Scheduled by `/refactor:smells` against `e2e5c2e74..HEAD` (Phases 3f and 3g) on 2026-12-06.*

- [x] **DOC: T3.97 - Decide where the document trip stores' 7-day TTL floor lives**
  - Smell: Duplicated Code / Primitive Obsession — `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:57,140-145`, `src/Paramore.Brighter.Outbox.MongoDb/MongoDbTrippedTopicStore.cs:47,76-77`, `src/Paramore.Brighter.Outbox.DynamoDB/DynamoDbTrippedTopicStore.cs:56,88-90`, `src/Paramore.Brighter.Outbox.DynamoDB.V4/DynamoDbTrippedTopicStore.cs:56,88-90`. Each store holds its own `TimeSpan.FromDays(7)`, its own check and its own `ConfigurationException` message for one ADR 0093 rule.
  - Refactoring: Replace Primitive with Object. A shared type, for example `TripTimeToLive` in `Paramore.Brighter.CircuitBreaker`, would hold the floor and its check. It must be public, because `InternalsVisibleTo` across packages is forbidden.
  - Decide: whether to add the public type, or to keep four private copies so each package stays self-contained. Record the decision in ADR 0093 (*How trip rows are removed*, rule 3), through `/adr` if it needs a new record.
  - If the type is added, the code change is a later `TEST + IMPLEMENT` task for the new type and a `STRUCTURAL` task that moves the four stores onto it. Add both only after this decision.
  - Decision (owner, 2026-12-06): add the public type `TripTimeToLive` in `Paramore.Brighter.CircuitBreaker`. Recorded in ADR 0093 rule 3; T3.97a and T3.97b follow.
  - Kind: public API change. Size: medium.
  - Depends on: T3.96

- [x] **TEST + IMPLEMENT: T3.97a - TripTimeToLive holds the document trip stores' 7-day TTL floor and rejects a shorter TTL**
  - **USE COMMAND**: `/tdd:test-first when a trip time to live is checked should reject one under seven days and accept seven days, longer or none`
  - Test location: "tests/Paramore.Brighter.Core.Tests/CircuitBreaker"
  - Test file: `When_a_trip_time_to_live_is_checked_should_reject_one_under_seven_days.cs`
  - Test should verify:
    - `TripTimeToLive.Minimum` is 7 days.
    - `AssertAtLeastTheMinimum(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1), "table")` throws `ConfigurationException`, and its message names "table".
    - `TimeSpan.Zero` throws.
    - 7 days, 30 days and null are accepted.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `public static class TripTimeToLive` in `src/Paramore.Brighter/CircuitBreaker/TripTimeToLive.cs`, with `public static TimeSpan Minimum` and `public static void AssertAtLeastTheMinimum(TimeSpan? timeToLive, string storeKind)`. The message is "The trip {storeKind}'s time to live must be at least {Minimum.TotalDays} days, but is {timeToLive}". It has XML docs that cite ADR 0093 rule 3 and the MIT licence header.
    - Build `Paramore.Brighter` for every target, `netstandard2.0` included.
  - Covers: ADR 0093 *How trip rows are removed*, rule 3. Decided by T3.97.
  - Kind: public API change (new type). Size: small.
  - Depends on: T3.97

- [x] **STRUCTURAL: T3.97b - Move the four document trip stores onto TripTimeToLive to remove Duplicated Code**
  - Smell: Duplicated Code / Primitive Obsession, as given in T3.97.
  - Refactoring: Replace Primitive with Object. Each store drops its `s_minimumTtl`/`s_minimumTimeToLive` field and its private check, and calls `TripTimeToLive.AssertAtLeastTheMinimum(ttl, "collection")` (Firestore, MongoDb) or `(ttl, "table")` (DynamoDB, DynamoDB.V4). The message text and the place where it throws stay the same.
  - Run with: `/refactor:tidy-first move the Firestore, MongoDb, DynamoDB and DynamoDB.V4 trip stores' 7-day TTL check onto TripTimeToLive.AssertAtLeastTheMinimum`
  - Green before and after: the guard test classes `FirestoreTrippedTopicStoreTtlGuardTests`, `FirestoreTrippedTopicStoreZeroTtlTests`, `MongoDbTrippedTopicStoreTimeToLiveGuardTests` and `DynamoDbTrippedTopicStoreTimeToLiveGuardTests` (V3 and V4), filtered by class name; then the four stores' expiry cases against their backends. Build each of the four src projects for every target.
  - Kind: structural. Size: small.
  - Depends on: T3.97a

- [x] **STRUCTURAL: T3.98 - Extract the shared naming count and configuration loading from the two conformance audits to remove Duplicated Code**
  - Smell: Duplicated Code — `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/TrippedTopicStoreAudit.cs:86-167` against `GatewayConformanceAudit.cs:106-178`. The naming-count loop in `Of`, the `OfRepository` pipeline (repository root, then `src` directories, then `TestConfigurationLoader.Load` over every project), `ContainingNamespace` and `Sorted` are near-identical. `Sorted` is also in `GeneratedTreeAudit.cs:246`. The audits differ only in the directory glob, how each configuration is projected to type names, and the Hosting exclusion.
  - Refactoring: Extract Function. Put the exact-namespace naming count and the loading of every project's `test-configuration.json` in one place, for example `ExactNamespaceNamingCount` and `LoadEveryTestConfiguration(testsRoot)`. Each audit keeps its own glob and projection, and `TrippedTopicStoreAudit` keeps the Hosting exclusion.
  - Run with: `/refactor:tidy-first extract the exact-namespace naming count and the test configuration loading shared by GatewayConformanceAudit and TrippedTopicStoreAudit`
  - Green before and after: `tests/Paramore.Brighter.Test.Generator.Tests`, both frameworks (362 tests).
  - Kind: structural, test project only. Size: medium.
  - Depends on: T3.96

- [x] **STRUCTURAL: T3.99 - Give TrippedTopicStoreAudit the same reporting shape as GatewayConformanceAudit to remove Alternative Classes with Different Interfaces**
  - Smell: Alternative Classes with Different Interfaces — `tests/Paramore.Brighter.Test.Generator.Tests/GeneratedFileAudit/TrippedTopicStoreAudit.cs` exposes `NamingCounts` (`IReadOnlyDictionary<string, int>`), and `GatewayConformanceAudit.cs` exposes `AuditedGateways` (`IReadOnlyList<string>`). Their XML docs give both the same job: to pin that a real set was read.
  - Refactoring: Change Function Declaration. Replace `NamingCounts` with `AuditedOutboxes` (a sorted `IReadOnlyList<string>`), following the gateway audit's established shape. Rewrite the assertions of `When_auditing_trip_store_configuration_should_find_every_outbox_named_exactly_once` to match. "Each of the nine named exactly once" becomes "`AuditedOutboxes` equals the nine, `Unconfigured` and `ConfiguredMoreThanOnce` are empty", which says the same thing. Keep the test's name and its RED mutation, and re-observe RED under T3.92's prefix-match mutation after the change.
  - Run with: `/refactor:tidy-first replace TrippedTopicStoreAudit.NamingCounts with AuditedOutboxes to match GatewayConformanceAudit.AuditedGateways`
  - Green before and after: `tests/Paramore.Brighter.Test.Generator.Tests`, both frameworks.
  - Kind: structural, test project only. Size: small.
  - Depends on: T3.98

- [x] **STRUCTURAL: T3.100 - Extract the 500-topic batching loop in FirestoreTrippedTopicStore to remove Duplicated Code**
  - Smell: Duplicated Code — `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:103-107` and `:131-135`. `EndExpiredAsync` and `WriteAsync` each run `for (var start = 0; …; start += BatchSize) { var batch = x.Skip(start).Take(BatchSize).ToList(); … }`. The repeated `Skip` also walks the list from its start for every batch.
  - Refactoring: Extract Function. Add a private static `InBatches<T>(IReadOnlyList<T>)` that yields `BatchSize`-long lists, and have both methods loop over it. `Enumerable.Chunk` is not available on `netstandard2.0`, so the helper is hand-written. Batch order and contents stay the same.
  - Run with: `/refactor:tidy-first extract the 500-topic batching in FirestoreTrippedTopicStore.EndExpiredAsync and WriteAsync into one InBatches helper`
  - Green before and after: Gcp.Tests `Category=Firestore` against the emulator. That includes the 501-topic write and end cases and the generated `TrippedTopics` suite; the known failures are listed in PROMPT.md. Build `Outbox.Firestore` for every target, `netstandard2.0` included.
  - Kind: structural. Size: small.
  - Depends on: T3.96

- [x] **STRUCTURAL: T3.101 - Extract the configuration over a message handler in FirestoreTrippedTopicStoreProvider to remove Duplicated Code**
  - Smell: Duplicated Code — `tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker/FirestoreTrippedTopicStoreProvider.cs:70-78`, `:87-95` and `:136-145`. `CreateStoreOver`, `CreateClientOverAsync` and `CreateCountingStore` each build a `CreateTrippedTopics` configuration, keep its `Configure`, and wrap it to set `builder.GrpcAdapter = GrpcNetClientAdapter.Default.WithAdditionalOptions(options => options.HttpHandler = handler)`.
  - Refactoring: Extract Function. Add a private `ConfigurationOver(HttpMessageHandler handler)` that returns the wrapped configuration, and have all three methods call it. `CreateCountingStore` passes its `CountingHandler`.
  - Run with: `/refactor:tidy-first extract ConfigurationOver(handler) from the three handler-wrapping methods of FirestoreTrippedTopicStoreProvider`
  - Green before and after: Gcp.Tests `Category=Firestore` against the emulator; the known failures are listed in PROMPT.md.
  - Kind: structural, test project only. Size: small.
  - Depends on: T3.96

- [x] **STRUCTURAL: T3.102 - Extract the timestamp-or-null field value in FirestoreTrippedTopicStore.ToWrite to remove Duplicated Code**
  - Smell: Duplicated Code — `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:319-328`. The `EndedAt` and `Ttl` fields each build either `new Value { TimestampValue = Timestamp.FromDateTimeOffset(…) }` or `new Value { NullValue = Google.Protobuf.WellKnownTypes.NullValue.NullValue }`. `Ttl` is also set after the object initializer rather than inside it.
  - Refactoring: Extract Function. Add a private static `TimestampOrNull(DateTimeOffset? value)`, use it for both fields, and move `Ttl` into the `Fields` initializer. Both fields are still always written, an explicit null when unset, so the `EndedAt == null` query and the null `Ttl` keep working.
  - Run with: `/refactor:tidy-first extract TimestampOrNull for the EndedAt and Ttl fields in FirestoreTrippedTopicStore.ToWrite`
  - Green before and after: Gcp.Tests `Category=Firestore` against the emulator, including the no-TTL null `Ttl` case and the revived null `EndedAt` case; the known failures are listed in PROMPT.md. Build `Outbox.Firestore` for every target.
  - Kind: structural. Size: small.
  - Depends on: T3.100

- [x] **STRUCTURAL: T3.103 - Capture the time to live in FirestoreTrippedTopicStore's constructor to remove a Message Chain**
  - Smell: Message Chain / Temporary Field — `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:326`. The constructor validates `configuration.TrippedTopics` and caches `_collectionName` from it. But each write still reaches through `_configuration.TrippedTopics!.Ttl`, with a null-forgiving `!` the constructor has already made unnecessary.
  - Refactoring: Encapsulate Variable. Add `private readonly TimeSpan? _timeToLive`, set it in the constructor beside `_collectionName`, and read it in `ToWrite`. The TTL a store uses stays fixed when it is built, as it is now in practice.
  - Run with: `/refactor:tidy-first capture TrippedTopics.Ttl in a readonly _timeToLive field in the FirestoreTrippedTopicStore constructor`
  - Green before and after: Gcp.Tests `Category=Firestore` against the emulator, including the expiry cases; the known failures are listed in PROMPT.md. Build `Outbox.Firestore` for every target.
  - Kind: structural. Size: small.
  - Depends on: T3.102

- [x] **STRUCTURAL: T3.104 - Rename FirestoreTrippedTopicStore.Apply to say it decides a write's outcome, removing a Mysterious Name**
  - Smell: Mysterious Name — `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:169`. `Apply(TopicTrip, StoredTrip?)` changes nothing. It decides the `TripWriteResult` and returns the `Write` to commit, or null when the stored stamp wins. `WriteBatchAsync` then commits the writes.
  - Refactoring: Change Function Declaration. Rename it `OutcomeOf(TopicTrip trip, StoredTrip? existing)`. The method is private, so only its one caller in `WriteBatchAsync` changes.
  - Run with: `/refactor:tidy-first rename FirestoreTrippedTopicStore.Apply to OutcomeOf`
  - Green before and after: Gcp.Tests `Category=Firestore` against the emulator; the known failures are listed in PROMPT.md.
  - Kind: structural. Size: small.
  - Depends on: T3.103

### Phase 3i - Held-backend cancellation on DynamoDB, MongoDb and Spanner (issues #4807, #4805, #4801)

Owner-approved amendment, 2026-12-08. The show-me rebuilt on 2026-12-07 found AC-51 proven in its held form only on MsSql, PostgreSql, MySql and Sqlite. On the other stores, the generated cancellation case takes its not-held branch, which checks only a token that was cancelled before the call. This phase gives DynamoDB V3 and V4, MongoDb and Spanner a held branch. Firestore (#4812) is out of scope: the issue is assigned elsewhere.

On these backends "held" means an injected delay at the client's transport boundary, below the store, that ends when the token the client passes down is cancelled. A second client cannot hold the row, which is why each issue was opened. Each issue's acceptance allows an "equivalent injected delay". The store is not changed. If a store turns out not to pass the caller's token down, that is a store defect: stop and raise it as a `/bugfix`, and do not fix it inside the CHARACTERISE task.

```
3i T3.105 (DynamoDB V3) -> T3.106 (DynamoDB V4)
   T3.107 (MongoDb hold check) -> T3.108 (MongoDb held branch)
   T3.109 (Spanner hold check) -> T3.110 (Spanner held branch)
   -> T3.111 (ADR 0093 cancellation column) -> T3.112 (verification)
```

- [x] **CHARACTERISE: T3.105 - A cancelled DynamoDB trip store call ends while the SDK's HTTP request is held**
  - **USE COMMAND**: `/tdd:test-first when a dynamodb trip store call is cancelled while its http request is held should end the call with the cancellation`
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/CircuitBreaker"
  - Test file: the rendered `CircuitBreaker/Generated/TrippedTopics/When_a_trip_store_call_is_cancelled_should_end_the_call.cs`, unchanged; the change is in the provider and a new test double
  - Test should verify:
    - `DynamoDbTrippedTopicStoreProvider.PrepareCancellationAsync(holdFor)` returns `storeHeld: true`. Its client is built with `AmazonDynamoDBConfig.HttpClientFactory` over a new `TestDoubles/HoldingHttpMessageHandler`. Once the hold is armed, the handler delays every request by `await Task.Delay(holdFor, cancellationToken)` before forwarding it, and `release` disarms it. The counter still increments on `BeforeRequestEvent`.
    - The generated case's held branch passes: the call ends with the cancellation well before `holdFor`, and the counter does not rise after it ends.
    - The not-held reason, and the XML doc that cites #4807, are removed from the provider.
  - 🔁 RED mutation: pass `CancellationToken.None` to the `ScanAsync` call that `EndExpiredAsync` makes in `src/Paramore.Brighter.Outbox.DynamoDB/DynamoDbTrippedTopicStore.cs`. The held delay then runs to `holdFor`, and the case must fail on "ends with the cancellation". Revert.
  - Risk mitigation: if the SDK does not pass the caller's token to `HttpClient.SendAsync`, the handler cannot see the cancellation. Hold instead in an `IAmazonDynamoDB` decorator that delays each call on the token it is given. Record the choice in the commit message.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`. Provider and test double only.
  - Covers: FR-10.5, NFR-3, AC-51. Issue #4807.
  - Depends on: T3.104

- [x] **CHARACTERISE: T3.106 - The DynamoDB V4 trip store takes the same held branch**
  - **USE COMMAND**: `/tdd:test-first when a dynamodb v4 trip store call is cancelled while its http request is held should end the call with the cancellation`
  - Test location: "tests/Paramore.Brighter.DynamoDB.V4.Tests/CircuitBreaker"
  - Test should verify:
    - The V4 provider holds the same way as T3.105, with its own copy of the test double in the V4 test project, and the generated case's held branch passes. FR-10.8: V3 and V4 pass the same tests with the same expectations.
  - 🔁 RED mutation: the same as T3.105, in `src/Paramore.Brighter.Outbox.DynamoDB.V4/DynamoDbTrippedTopicStore.cs`. Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`.
  - Covers: FR-10.5, FR-10.8, NFR-3, AC-51. Issue #4807.
  - Depends on: T3.105

- [x] **PROJECT: T3.107 - Find a MongoDb hold that the driver's token can end**
  - Check, in a scratch test that is not committed, whether a stream factory registered through `ClusterConfigurator` (`builder.RegisterStreamFactory`) can delay a command's read or write so that cancelling the operation's token ends the call. A `CommandStartedEvent` handler is already ruled out (#4805): it blocks synchronously inside the driver.
  - Also check how the cancellation surfaces: `OperationCanceledException`, or a driver exception the setup's `ClientCancellationException` slot must name. Also check whether a cancelled call leaves the pooled connection usable.
  - Outcome: record the hold that works, its exception type and the pool behaviour in a `chore:` commit message, and T3.108 uses it. If no hold works, record why, mark T3.108 `[!]` with that reason, and #4805 stays open.
  - Covers: AC-51 (feasibility). Issue #4805.
  - Depends on: T3.104

- [x] **CHARACTERISE: T3.108 - A cancelled MongoDb trip store call ends while the driver's stream is held**
  - **USE COMMAND**: `/tdd:test-first when a mongodb trip store call is cancelled while its connection stream is held should end the call with the cancellation`
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/CircuitBreaker"
  - Test should verify:
    - `MongoDbTrippedTopicStoreProvider.PrepareCancellationAsync(holdFor)` returns `storeHeld: true`, held by T3.107's mechanism through a new test double in `TestDoubles/`, with the counter still on `CommandStartedEvent`. The setup names T3.107's exception type when the driver does not throw `OperationCanceledException`.
    - The generated case's held branch passes. The not-held reason, and the XML doc that cites #4805, are removed.
  - 🔁 RED mutation: pass `CancellationToken.None` to the first driver call that `EndExpiredAsync` makes in `src/Paramore.Brighter.Outbox.MongoDb/MongoDbTrippedTopicStore.cs`. The case must fail on "ends with the cancellation". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`.
  - Covers: FR-10.5, NFR-3, AC-51. Issue #4805.
  - Depends on: T3.107

- [x] **PROJECT: T3.109 - Find a Spanner hold that the token can end, below the store**
  - Check, in a scratch test that is not committed, whether a gRPC call interceptor or a delaying `HttpMessageHandler` can be given to the connection that `SpannerConnectionProvider` opens, through the Spanner client's settings or the session pool, and whether cancelling the command's token then ends a delayed `ExecuteStreamingSql` or `Commit`. A second transaction is already ruled out (#4801): the emulator aborts a concurrent one rather than blocking it.
  - A gated `GetConnectionAsync` in the connection provider is the fallback. It holds before any gRPC call, so it proves only that the base class honours the token when it opens a connection, not that the token reaches the gRPC call. Choose it only if no lower hold works, and say so in the outcome.
  - Outcome: record the hold and its exception type in a `chore:` commit message. If nothing works, mark T3.110 `[!]` with the reason, and #4801 stays open.
  - Covers: AC-51 (feasibility). Issue #4801.
  - Depends on: T3.104

- [x] **CHARACTERISE: T3.110 - A cancelled Spanner trip store call ends while its gRPC call is held**
  - **USE COMMAND**: `/tdd:test-first when a spanner trip store call is cancelled while its grpc call is held should end the call with the cancellation`
  - Test location: "tests/Paramore.Brighter.Gcp.Tests/Spanner/CircuitBreaker"
  - Test should verify:
    - `SpannerTrippedTopicStoreProvider.PrepareCancellationAsync(holdFor)` returns `storeHeld: true`, held by T3.109's mechanism, with `holdFor` under the store's command timeout. The generated case's held branch passes on the emulator. The not-held reason, and the XML doc that cites #4801, are removed.
  - 🔁 RED mutation: pass `CancellationToken.None` to the command that the held call blocks on in `EndExpiredOnceAsync`, through `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs` or `SpannerTrippedTopicStore.cs`, whichever issues it. If T3.109 fell back to the gated connection, mutate the token passed to the connection open instead. The case must fail on "ends with the cancellation". Revert.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Nothing in `src`.
  - Covers: FR-10.5, NFR-3, NFR-11, AC-51. Issue #4801. Spanner runs locally only (NFR-12's exception).
  - Depends on: T3.109

- [x] **DOC: T3.111 - Say in ADR 0093 how cancellation is proven on each store**
  - In ADR 0093's backend table (*Cancellation and `StoreTimeout`* column) and in the `PrepareCancellationAsync` row, say that DynamoDB, MongoDb and Spanner are held by an injected delay at the client's transport boundary, naming each mechanism. Firestore stays not held (#4812). Add an amendment line to the Status section.
  - Covers: FR-9.1, AC-51.
  - Depends on: T3.106, T3.108, T3.110

- [x] **PROJECT: T3.112 - Phase 3i verification**
  - Regenerate the trip store suites: no diff. Run the CircuitBreaker tests on DynamoDB V3 and V4 (net9.0 and net10.0), MongoDb, and Spanner on the emulator. Every generated cancellation case takes the held branch, except Firestore's.
  - For each task that passed, the PR description says `Fixes #4807`, `Fixes #4805` or `Fixes #4801`, so each issue closes on merge. Do not close an issue by hand. An issue whose task is `[!]` stays open and is not named.
  - Covers: AC-51, NFR-12.
  - Depends on: T3.111

---

## Coverage cross-reference

### 1. Requirements to tasks

| Requirement | Tasks |
| --- | --- |
| FR-1 | T1.4, T1.5, T1.13 |
| FR-1.1 | T1.6 |
| FR-1.2 | T1.4, T1.13 |
| FR-1.3 | T1.4 |
| FR-1.4 | T1.7, T1.8, T1.9, T1.10 |
| FR-2 | T1.2, T2.3 |
| FR-2.1 | T1.2, T1.3, T2.9 |
| FR-2.2 | T1.2, T1.12 |
| FR-2.3 | T1.2, T1.5 |
| FR-2.4 | T2.3, T2.20 |
| FR-2.5 | T1.1, T2.9 |
| FR-3 | T2.10 |
| FR-3.1 | T2.13, T2.39 |
| FR-3.2 | T2.19 |
| FR-3.3 | T2.14, T2.16a, T2.18, T2.67; Phase 3: T3.55 |
| FR-3.4 | T2.23, T2.66 |
| FR-3.5 | T2.44 |
| FR-3.6 | T2.10, T2.12, T2.39 |
| FR-3.7 | T2.8, T2.10, T2.11, T2.12, T2.13, T2.16a, T2.39, T2.39a, T2.41, T2.43, T2.45 |
| FR-3.8 | T2.4, T2.7, T2.14, T2.15, T2.16, T2.16a |
| FR-3.9 | T2.28, T2.32, T2.38 |
| FR-4 | T2.20, T2.21 |
| FR-4.1 | T2.22 |
| FR-4.2 | T2.23 |
| FR-4.3 | T2.20 |
| FR-4.4 | T2.6, T2.7, T2.10, T2.16, T2.20, T2.57a, T2.58a, T2.59a, T2.66 |
| FR-4A | T2.49, T2.50 |
| FR-5 | T2.27; Phase 3: T3.29, T3.39, T3.52, T3.57, T3.69 (each backend's failure reaches the fallback) |
| FR-5.1 | T2.27, T2.40 |
| FR-5.2 | T2.28, T2.28a |
| FR-5.3 | T2.29 |
| FR-5.4 | T2.25 |
| FR-5.5 | T2.30, T2.30a, T2.30b, T2.31, T2.32 |
| FR-5.6 | T2.24, T2.29 |
| FR-5.7 | T2.28, T2.33 |
| FR-5.8 | T2.34, T2.40, T2.55 |
| FR-6 | T2.46 |
| FR-6.1 | T2.27, T2.40 |
| FR-6.2 | T2.46 |
| FR-7 | T2.48 |
| FR-7.1 | T2.48 |
| FR-7.2 | T1.7, T1.12, T1.14, T2.48 |
| FR-7.3 | T2.72 |
| FR-7.4 | T2.4, T2.57-T2.59b, T2.61-T2.66, T2.69 |
| FR-8 | T2.52 |
| FR-8.1 | T2.52 |
| FR-8.2 | T2.53 |
| FR-8.3 | T2.54, T2.56a |
| FR-8.4 | T2.30, T2.30a, T2.30b, T2.55, T2.55a, T2.56b |
| FR-8.5 | T2.56 |
| FR-8.6 | T1.7, T2.16, T2.16a, T2.17, T2.33; Phase 3: T3.54 |
| FR-8.7 | T2.72 |
| FR-9 | T1.14, T1.14a, T2.70-T2.72 (sub-items below) |
| FR-9.1 | T1.14a, T2.70 |
| FR-9.2 | T1.14, T2.71 |
| FR-9.3 | T2.72 |
| NFR-1 | T1.1, T1.3, T1.15, T2.1, T2.51, T2.69 |
| NFR-2 | T2.8, T2.11, T2.12, T2.26, T2.39a, T2.43, T2.47; Phase 3: T3.12, T3.68, T3.82 |
| NFR-3 | T2.3, T2.10, T2.25, T2.26, T2.44, T2.57b, T2.58b, T2.59b; Phase 3: T3.13, T3.23, T3.23a, T3.25 |
| NFR-4 | T2.31, T2.35, T2.49, T2.56 |
| NFR-5 | T1.1, T1.10, T1.11, T2.6, T2.7, T2.18, T2.31, T2.36, T2.57a, T2.58a, T2.59a, T2.60, T2.67; Phase 3: T3.8, T3.9, T3.45, T3.53, T3.54, T3.55, T3.61, T3.61a, T3.76, T3.76a (Firestore `ABORTED` retry) |
| NFR-6 | T1.4, T2.5, T2.10, T2.14, T2.24 |
| NFR-7 | T1.15, T2.57, T2.58, T2.59; Phase 3: T3.96 |
| NFR-8 | T1.1, T1.10, T1.11, T2.10, T2.36 |
| NFR-9 | T2.25, T2.26, T2.27, T2.28, T2.28a, T2.38, T2.40, T2.41, T2.42, T2.43a, T2.60a-T2.60c, T2.69 |
| AC-1 | T1.4 |
| AC-2 | T1.5 |
| AC-3 | T1.6 |
| AC-4 | T1.13 |
| AC-5 | T1.7, T1.8, T1.9 |
| AC-6 | T1.2, T1.3, T2.9 |
| AC-7 | T1.12 |
| AC-8 | T2.39 |
| AC-9 | T2.44 |
| AC-10 | T2.19 |
| AC-11 | T2.18, T2.67 |
| AC-12 | T2.23, T2.39d |
| AC-13 | T2.20, T2.39d |
| AC-14 | T2.21, T2.39d |
| AC-15 | T2.22, T2.39d |
| AC-16 | T2.49, T2.50, T2.52 |
| AC-17 | T2.27, T2.40 |
| AC-18 | T2.28 |
| AC-19 | T2.25, T2.44 |
| AC-20 | T2.29 |
| AC-21 | T2.30, T2.30a, T2.30b, T2.55a |
| AC-22 | T2.33 |
| AC-23 | T2.34, T2.40, T2.55 |
| AC-24 | T2.46 |
| AC-25 | T2.48 |
| AC-26 | T2.52, T2.53 |
| AC-27 | T2.54 |
| AC-28 | T2.55, T2.56b |
| AC-29 | T2.35, T2.56 |
| AC-30 | T2.10, T2.11, T2.39 |
| AC-31 | T1.15, T2.69 |
| AC-32 | T2.24 |
| AC-33 | T2.57, T2.57a, T2.58, T2.58a, T2.59, T2.59a, T2.66 |
| AC-34 | T2.70, T2.71 |
| AC-35 | T2.72 |
| AC-36 | T2.12, T2.39a, T2.47 |
| AC-37 | T1.11, T2.36 |
| AC-39 | T2.41 |
| AC-40 | T2.13, T2.45 |
| AC-41 | T2.43 |
| AC-42 | T2.14, T2.15, T2.16 |
| AC-43 | T2.39c |
| AC-44 | T2.38 |
| FR-4.4 (Phase 3: the document-store TTL exception) | T3.47, T3.48, T3.49-T3.51, T3.63-T3.67, T3.73, T3.78, T3.79, T3.83-T3.86, T3.93 (amendment), T3.94 (release notes); the exactly-once Reset parts held by T3.9, T3.10, T3.53, T3.54, T3.61a |
| FR-9 (Phase 3 records) | T3.93, T3.94, T3.95 |
| FR-9.1 (Phase 3) | T3.93 |
| FR-9.2 (Phase 3) | T3.94 |
| FR-9.3 (Phase 3) | T3.95 |
| FR-10 | T3.22, T3.35, T3.45, T3.61, T3.76, T3.76b, T3.80, T3.81 |
| FR-10.1 | T3.22, T3.35, T3.45, T3.61, T3.71, T3.76, T3.92, T3.96 |
| FR-10.2 | T3.22, T3.26, T3.35, T3.42, T3.45, T3.61, T3.75, T3.76, T3.32, T3.96 |
| FR-10.3 | T3.11, T3.22, T3.26, T3.35, T3.45, T3.61, T3.76 |
| FR-10.4 | T3.20, T3.22, T3.24, T3.25, T3.33, T3.34a, T3.35, T3.36 |
| FR-10.5 | T3.13, T3.21, T3.22, T3.23, T3.23a, T3.35 (partly: not-held branch), T3.44, T3.45 (partly: not-held branch), T3.60, T3.61 and T3.71 (partly: not-held branch), T3.61a, T3.76 (partly: not-held branch) |
| FR-10.6 | T3.10, T3.27, T3.37, T3.47-T3.52, T3.56, T3.63-T3.67, T3.70, T3.73, T3.78, T3.79, T3.83-T3.87 |
| FR-10.7 | T3.12, T3.53, T3.68, T3.72, T3.76, T3.76b, T3.82 |
| FR-10.8 | T3.60, T3.71, T3.72, T3.73, T3.74 |
| FR-10.9 | T3.30, T3.40, T3.48, T3.61, T3.75 |
| FR-10.10 | T3.11 (compile-time `StoreType` check), T3.91, T3.92 |
| FR-10A | T3.30, T3.40, T3.42, T3.61, T3.75 |
| FR-10A.1 | T3.30, T3.31, T3.40 |
| FR-10A.2 | T3.42, T3.44, T3.46, T3.48, T3.58 |
| FR-10A.3 | T3.61, T3.71 |
| FR-10A.4 | T3.75, T3.77, T3.88 |
| FR-10A.5 | T3.29, T3.39, T3.43, T3.52, T3.57, T3.69, T3.72 |
| FR-10A.6 | T3.28, T3.38, T3.46, T3.62, T3.72, T3.77 |
| NFR-10 | T3.1-T3.19, T3.22, T3.35, T3.45, T3.61, T3.71, T3.76, T3.89, T3.90 |
| NFR-11 | T3.7-T3.13, T3.16, T3.34, T3.34a, T3.41, T3.96 |
| NFR-12 | T3.16, T3.32, T3.35, T3.41, T3.59, T3.74, T3.88, T3.96 |
| AC-45 | T3.91, T3.92 |
| AC-46 | T3.2, T3.7-T3.13, T3.14, T3.15 |
| AC-47 | T3.3, T3.6, T3.14, T3.16, T3.22, T3.32, T3.35, T3.41, T3.45, T3.59, T3.61, T3.71, T3.74, T3.76, T3.88, T3.89, T3.96 |
| AC-48 | T3.7, T3.8, T3.9, T3.10, T3.22, T3.35, T3.45, T3.61, T3.61a, T3.72, T3.76, T3.81 |
| AC-49 | T3.11, T3.22, T3.26, T3.35, T3.45, T3.61, T3.76 |
| AC-50 | T3.12, T3.68, T3.72, T3.82; T3.22, T3.35, T3.45, T3.61, T3.76 (each store passes the generated read-cost case) |
| AC-51 | T3.13 (held branch on MsSql, PostgreSql, MySql: the call ends with the cancellation and starts no further operation), T3.22 (held branch on Sqlite), T3.23a (a cancelled Sqlite call blocked on the lock), T3.35, T3.45, T3.61 and T3.71 (the not-held branch on Spanner, MongoDb, DynamoDB V3 and V4, which Phase 3i replaces with the held branch), T3.105 and T3.106 (held branch on DynamoDB V3 and V4), T3.107 and T3.108 (held branch on MongoDb), T3.109 and T3.110 (held branch on Spanner), T3.76 (the not-held branch only: partly covered; #4812 holds the held-backend case on Firestore) |
| AC-52 | T3.30, T3.31, T3.40 |
| AC-53 | T3.43, T3.57, T3.58, T3.61, T3.71, T3.72, T3.74, T3.88 |
| AC-54 | T3.29, T3.39, T3.57, T3.69, T3.72 (the named error reaches the fallback on each backend); the sweep and publish continuing are held store-independently by the Phase 2 Core tests T3.29 cites |
| AC-55 | T3.68, T3.82, T3.93, T3.94 |
| Additional Context, Phase 3 design hand-offs (Sqlite upsert and busy; Spanner `THEN RETURN` and `ABORTED`; DynamoDB key and Scan; MongoDb pipeline and claim token; Firestore index and 500 cap; order of work) | T3.20, T3.22, T3.24, T3.25 (Sqlite); T3.33, T3.35, T3.36 (Spanner); T3.61, T3.68 (DynamoDB); T3.45, T3.53, T3.59 (MongoDb); T3.76, T3.76b, T3.82, T3.88 (Firestore); sub-phase order 3b-3f |

Every requirement and acceptance criterion maps to at least one task. Phase 3 requirements included.

### 2. ADR 0089 decisions to tasks

| ADR decision | Tasks |
| --- | --- |
| Decision: every trip ends after a fixed elapsed time; two phases, Phase 1 mergeable alone | T1.4, T2.20, T1.15 |
| Phase 1 table rows 1-5 and the three invariants | T1.4 (row 1), T1.5 (row 2), T1.8 (row 3), T1.6 (row 4), T1.10 and T1.11 (invariants), T1.9 (time wins) |
| Phase 2 sequence diagram and its six invariants | T2.13, T2.12, T2.14, T2.20, T2.6 and T2.20 (one Reset), T2.35 |
| *How a write is announced*, rows 1-7 and the pre-check | T2.15 (1), T2.28 (2), T2.14 (3, 5), T2.16 (4, 6, pre-check), T2.16a (1, 3-6, sync/callback path), T2.33 (7) |
| *How a read ends trips* (mark, never delete, race) | T2.6, T2.20, T2.36 |
| *Refresh on every running sweeper* (tick, overrun timer, request guard, in-flight guard, Task.Run) | T2.29, T2.26, T2.49, T2.50, T2.51 |
| Health ladder rows 1-8, sequence numbers, `LastFailure`, merge, stale reads, ended rows, recently written, recovery write | T2.52-T2.55, T2.30, T2.31, T2.32, T2.34 |
| Roles: `IAmAnOutboxCircuitBreakerAsync`, `IAmATripBatch`, `IAmASharedOutboxCircuitBreaker`, `IAmATrippedTopicStore` | T2.1, T2.4, T2.10, T2.12, T2.19, T2.25, T2.29 |
| `OutboxCircuitBreakerOptions` table and validation | T1.2, T1.3, T2.3, T2.9 |
| `InMemoryOutboxCircuitBreaker` signature, monotonic clock, `{ResetCause}` | T1.1, T1.4, T1.7 |
| `DistributedOutboxCircuitBreaker` members, lock off I/O, not `IDisposable`, span `CooldownDuration` attribute | T2.9, T2.10, T2.33, T2.17 |
| Timeout through `CreateCancellationTokenSource` and `WaitAsync`; abandoned task observed | T2.25, T2.26 |
| Trip table schema, SQL operations, ordinal order, deadlock retry, `GetDDL`, `GetPurgeSql`, no `DELETE` | T2.57-T2.59b, T2.60, T2.60a-T2.60c |
| Split read (`EndExpiredAsync`, `ReadLiveAsync`), one `StoreTimeout`, ended rows announced when the live read fails, alternative 16 | T2.60d-T2.60k |
| Provisioning (`BoxType.TrippedTopics`, ordering, `TrippedTopicsProvisioner`, catalogs, extensions, `DiscriminatorFor`) | T2.61-T2.65 |
| Constructing and registering (no extension; same table name; `commandTimeout` = `StoreTimeout`) | T2.48, T2.57b, T2.72 |
| OQ-1 store | T2.57-T2.59b, T2.61 |
| OQ-2 default D | T1.2 |
| OQ-3 opt in | T2.48 |
| OQ-4 leeway | T2.3, T2.24 |
| OQ-5 recovery writes | T2.32 |
| OQ-6 store timeout | T2.3, T2.9, T2.25 |
| OQ-7 interfaces | T2.1, T2.12 |
| OQ-8 keep gating | T2.54 |
| OQ-9 mark-ended update and later-of upsert | T2.4, T2.6 |
| OQ-10 names | T1.2, T2.3, T2.9, T2.55 |
| OQ-11 amend ADR 0028 | T2.70 |
| OQ-12 refresh from the tick plus an overrun timer | T2.29, T2.49, T2.50 |
| OQ-13 one spec, two phases | T1.15 |
| OQ-14 no second announcement; write ignores the token; no overlapping calls | T2.33, T2.25, T2.26 |
| Step 1 | T1.1 |
| Step 2 | T1.2, T1.3 |
| Step 3 | T1.4-T1.12 |
| Step 4 | T1.13 |
| Step 5 | T1.14 |
| Step 6 | T2.1 |
| Step 7 | T2.2-T2.8 |
| Step 8 | T2.9-T2.24 |
| Step 9 | T2.25-T2.36, T2.38 (T2.28a, T2.30a, T2.30b included), T2.39c (AC-43) |
| Step 10 | T2.39-T2.48, T2.39a, T2.39c, T2.39d, T2.43a |
| Step 11 | T2.49-T2.51 |
| Step 12 | T2.52-T2.56 (T2.55a, T2.56a, T2.56b included) |
| Step 13 | T2.57-T2.59e, T2.74, T2.75 |
| Step 14 | T2.61-T2.65 |
| Step 15 | T2.57-T2.60c, T2.63-T2.67 |
| Step 16 | T1.14a, T2.70, T2.71, T2.72 |
| Amend ADR 0028 | T1.14a, T2.70 (notes); behaviour in T1.4, T2.20 |
| Amend ADR 0058 | T1.7, T1.14a, T2.17, T2.33, T2.70 |
| Amend ADR 0085 | T2.49, T2.52, T2.56a, T2.70 |
| Amend ADR 0086 | T2.53, T2.55, T2.56a, T2.70 |
| ADR 0088 not amended | T2.55, T2.70 (confirmation) |
| Risks and Mitigations table | T2.26 (cancellation), T2.60, T2.60a-T2.60c (deadlock), T2.67 (double insert), T2.31 (stale refresh), T2.50 (late timer), T2.63 (DDL drift), T2.72 (singleton, NTP) |

### 2a. ADR 0093 decisions to tasks

| ADR 0093 decision | Tasks |
| --- | --- |
| Decision: every outbox backend gets a trip store in its own package, provisioned by its outbox's route, tested by one generated suite; one trip table per database whatever the payload mode; the suite runs on the three existing stores first | T3.22, T3.35, T3.45, T3.61, T3.71, T3.76 (stores); T3.30, T3.40, T3.42, T3.61, T3.75 (provisioning); T3.6, T3.22, T3.35 (one entry per table); T3.7-T3.16 (proven first) |
| Properties 1-3, Sqlite row (upsert `RETURNING` with `PriorTripTime`; `UPDATE ... RETURNING`; one `SELECT`) | T3.20, T3.22 |
| Properties 1-3, Spanner row (one read-write transaction, `UPDATE ... THEN RETURN` then `INSERT ... THEN RETURN`; end in a RW transaction; single-use `SELECT`) | T3.33, T3.35 |
| Properties 1-3, MongoDb row (`FindOneAndUpdateAsync` pipeline upsert; `UpdateManyAsync` with claim token then `FindAsync`; one `FindAsync`) | T3.45, T3.49, T3.53 |
| Properties 1-3, DynamoDB and V4 row (conditional `UpdateItem` with `ALL_OLD` and `ReturnValuesOnConditionCheckFailure`; consistent Scan then per-row conditional update; consistent Scan) | T3.60, T3.61, T3.61a (a lost end is skipped), T3.64, T3.67, T3.71, T3.72 |
| Properties 1-3, Firestore row (a transaction per 500 topics, later-of in the store; `RunQuery` then batched transactions with one `ABORTED` retry; one `RunQuery`, filtering in the store) | T3.76, T3.76a (`ABORTED` retry), T3.76b (500-topic write batches), T3.81, T3.82 |
| Property 5, stamp storage (UTC ticks: Sqlite, MongoDb, DynamoDB; `TIMESTAMP` on Spanner; `Timestamp` on Firestore; MongoDb `TimeStamp` date) | T3.22, T3.35, T3.45, T3.49, T3.61, T3.76 |
| Property 5, read cost (one statement on Sqlite and Spanner; MongoDb one and two commands plus `getMore`; DynamoDB P pages and P pages plus k with P growing over ended rows; Firestore one query plus one commit per batch of up to 500 expired topics when uncontended) | T3.12, T3.53, T3.68, T3.72, T3.82 |
| Property 5, cancellation (Sqlite always on the thread pool, including the always-offload of an uncancellable token, waits behind an abandoned call, blocked step ends at the command timeout; Spanner token and timeout on gRPC; MongoDb async calls and async first resolution; DynamoDB SDK token; Firestore `CallSettings.FromCancellationToken`) | T3.13, T3.21, T3.23, T3.23a, T3.25, T3.35, T3.44, T3.45, T3.61, T3.76 |
| Property 5, missing table or collection (Sqlite `no such table`; Spanner `SpannerException`; MongoDb Validate, Assume and CreateIfNotExists; DynamoDB `ConfigurationException` wrapping `ResourceNotFoundException`; Firestore cannot be missing; a hand-written breaker-level case per store) | T3.29, T3.39, T3.43, T3.57, T3.58, T3.69, T3.72 |
| Property 5, purge column | T3.27, T3.37, T3.56, T3.70, T3.87 |
| *How trip rows are removed*, table columns (TTL setting; expiry written; who switches TTL on; changing or removing; purge with no TTL) for Sqlite and Spanner, MongoDb, DynamoDB and V4, Firestore | T3.27, T3.37 (no TTL); T3.47, T3.48, T3.49, T3.52, T3.56 (MongoDb); T3.63, T3.64, T3.67, T3.70, T3.73 (DynamoDB); T3.78, T3.83, T3.86, T3.87 (Firestore); T3.94, T3.95 (who switches it on) |
| Rule 1: the TTL is the trip store's own value (MongoDb and Firestore on the collection configuration, DynamoDB as a constructor argument) | T3.47, T3.63, T3.78 |
| Rule 2: every kept write sets the expiry from the stamp, nothing else changes it, with its five cases per document store | T3.49, T3.50, T3.51 (MongoDb); T3.64, T3.65, T3.66, T3.73 (DynamoDB); T3.83, T3.84, T3.85 (Firestore) |
| Rule 3: a TTL under 7 days is rejected | T3.47, T3.63, T3.72, T3.78, T3.79 |
| Rule 4: the database may delete a run-out row never marked ended (the FR-4.4 exception) | T3.47, T3.63, T3.78 (the floor that bounds it); T3.93, T3.94 (recorded) |
| Rule 5: deletion lags expiry, and on DynamoDB the row counts in P | T3.68 (P counts every row); T3.94 |
| Rule 6: a TTL set but not switched on removes nothing | T3.94, T3.95 |
| Rule 7: with no TTL rows are kept; purge deletes only rows marked ended before its cutoff and re-checks `EndedAt`; MongoDb cutoff at least a day old | T3.27, T3.37, T3.56, T3.70, T3.87 |
| Rule 8: changing or removing a TTL never deletes a live trip (MongoDb drop the index first; DynamoDB removes `ExpiresAt`; Firestore writes `Ttl` null) | T3.52, T3.67, T3.86 |
| Provisioning: Sqlite (`AddSqliteTrippedTopics`, `SqliteBoxMigrationRunner`, `SqliteTrippedTopicsMigrationCatalog`, `DiscriminatorFor` gains `TripTime`) | T3.30, T3.31 |
| Provisioning: Spanner (`AddSpannerTrippedTopics`, runner `TrippedTopics` arm, version 1, no catalog) | T3.40 |
| Provisioning: MongoDb (`IAmAMongoDbConfiguration.TrippedTopics`, the outbox's resolution rule, topic as `_id`) | T3.42, T3.44, T3.58 |
| Provisioning: DynamoDB (`TrippedTopicItem` through `DynamoDbTableFactory` and `DynamoDbTableBuilder`) | T3.61, T3.71 |
| Provisioning: Firestore (`FirestoreConfiguration.TrippedTopics`; single-field query, no composite index) | T3.75, T3.76, T3.88 |
| Generated suite: one entry per trip table, `CircuitBreaker/Generated/TrippedTopics` and named `CircuitBreaker/{name}/Generated/TrippedTopics`, namespaces | T3.2, T3.3, T3.6, T3.22, T3.35, T3.76 |
| Gap marks render `[Fact(Skip = "Deferred: #n ...")]` | T3.14, T3.35, T3.89 |
| The audit: every `src/Paramore.Brighter.Outbox.*` except Hosting, exact namespace match, fails on none or two | T3.91, T3.92 |
| The restart case's `StoreType` assertion and compile-time assignment to `IAmATrippedTopicStore` | T3.11 |
| The retirement rule (retire only when green on that backend and asserting the same; keep the backend-specific cases; Core in-memory cases stay) | T3.17, T3.18, T3.19, T3.90 |
| Key Components: the roles table | T3.1, T3.2, T3.22, T3.30, T3.35, T3.40, T3.42, T3.44, T3.45, T3.61, T3.75, T3.76, T3.91 |
| Key Components: `SqliteTrippedTopicStore` and `SpannerTrippedTopicStore` table (constructors, `GetDDL`, `GetIndexDDL`, `GetPurgeSql`, `IsDeadlock`; Topic column types; stamp overrides; plain `SQLITE_BUSY` not retried) | T3.22, T3.24, T3.25, T3.26, T3.27, T3.28, T3.35, T3.36, T3.37, T3.38 |
| Key Components: provisioning extensions and the Sqlite catalog table | T3.30, T3.40 |
| Key Components: `MongoDbTrippedTopicStore` table, `TrippedTopicDocument` fields, `$toDate` expression, revive between commands, 4.2 retry and duplicate-key retry | T3.45, T3.46, T3.47, T3.49, T3.54, T3.55, T3.57 |
| Key Components: `DynamoDbTrippedTopicStore` table and `TrippedTopicItem` attributes (`ExpiresAt` Unix seconds rounded up; no `PriorTripTime`) | T3.61, T3.62, T3.63, T3.64, T3.69 |
| Key Components: `FirestoreTrippedTopicStore` table and fields (`EndedAt` always present; `Ttl` from the stamp; zero rejected; base64url ID) | T3.76, T3.77, T3.79, T3.80, T3.81, T3.83, T3.86 |
| Key Components: `IAmATrippedTopicStoreProvider` table and the two Base.Test helpers | T3.1, T3.2, T3.6 |
| Key Components: `TrippedTopicStoreGenerator`, its eight templates and `TrippedTopicStoreConfiguration` (seven gap marks, `MemberwiseClone`) | T3.2, T3.3, T3.7-T3.13, T3.14 |
| Key Components: test projects and provider classes table | T3.6, T3.22, T3.35, T3.45, T3.61, T3.71, T3.76 |
| *Where each type is touched* and the "stay unchanged" list | T3.21 (`SqliteOutbox` guard), T3.96 (unchanged list) |
| Technology Choice: a store per outbox, not per lock provider | T3.22, T3.26, T3.35 |
| Technology Choice: the Sqlite upsert needs no probe (SQLite ≥ 3.35, no `BEGIN IMMEDIATE`) | T3.20, T3.22 |
| Technology Choice: Sqlite work runs on the thread pool, always offloaded | T3.21, T3.23 |
| Technology Choice: Spanner uses `UPDATE ... THEN RETURN`; `ABORTED` retried once | T3.33, T3.35, T3.36 |
| Technology Choice: UTC ticks where the native type is not exact | T3.22, T3.45, T3.61 |
| Technology Choice: MongoDb ends rows with a claim token | T3.45, T3.53, T3.54 |
| Technology Choice: DynamoDB scans rather than querying a sparse index | T3.61, T3.68 |
| Technology Choice: Firestore queries one field | T3.76, T3.88 |
| Technology Choice: document stores remove trips with their outbox's TTL mechanism; Brighter switches TTL on only where the outbox does | T3.48, T3.64, T3.83, T3.94, T3.95 |
| Technology Choice: a new generator rather than another `OutboxGenerator` suite | T3.2, T3.3 |
| Technology Choice: the suite is proven on the existing stores first | T3.7-T3.13, T3.16 |
| Step 1 | T3.1 |
| Step 2 | T3.2, T3.3, T3.4, T3.5, T3.14 |
| Step 3 | T3.2 (interface template), T3.7-T3.13, T3.15 |
| Step 4 | T3.6, T3.7-T3.13, T3.16 |
| Step 5 | T3.17, T3.18, T3.19 |
| Step 6 | T3.21 |
| Step 7 | T3.20, T3.22, T3.23, T3.24, T3.25, T3.26, T3.27, T3.28, T3.29 |
| Step 8 | T3.30, T3.31 |
| Step 9 | T3.33, T3.35, T3.36, T3.37, T3.38, T3.39 |
| Step 10 | T3.40 |
| Step 11 | T3.34, T3.34a |
| Step 12 | T3.42 |
| Step 13 | T3.43, T3.44 |
| Step 14 | T3.45-T3.58 |
| Step 15 | T3.60, T3.61-T3.70 |
| Step 16 | T3.71, T3.72, T3.73, T3.74 |
| Step 17 | T3.75 |
| Step 18 | T3.76-T3.87 |
| Step 19 | T3.89 |
| Step 20 | T3.90 |
| Step 21 | T3.91, T3.92 |
| Step 22 | T3.93, T3.94, T3.95 |
| Risk: a template defect read as a store defect | T3.7-T3.13 (fix in the template), T3.16 |
| Risk: the Spanner emulator runs one RW transaction at a time | T3.9 (a thrower counts as nothing), T3.35 (gap mark if needed) |
| Risk: Spanner trip tests run in no CI job | T3.41, T3.34a, T3.96 |
| Risk: DynamoDB Local lacks `ReturnValuesOnConditionCheckFailure` | T3.60, T3.61 |
| Risk: a V3 or V4 fix lands in one copy only | T3.71, T3.72, T3.73, T3.74 |
| Risk: a user sets a short TTL | T3.47, T3.63, T3.78, T3.79 |
| Risk: a TTL set and never switched on (DynamoDB, Firestore) | T3.94, T3.95; T3.70, T3.87 (the purge still works) |
| Risk: a Firestore topic is not a legal document ID | T3.80 |
| Risk: Spanner `SET` reads assigned values | T3.33, T3.7, T3.8 (as rendered for Spanner in T3.35) |
| Risk: a first MongoDb resolution blocks the sweeper | T3.44, T3.45 |
| Risk: a provider counts at the wrong boundary | T3.12 |
| Amends ADR 0089: Status note rewrite and *Where this ADR sits* | T3.93 |
| Amends ADR 0089: *Scope* Out of scope bullet removed; FR-7.4 bullet | T3.93 |
| Amends ADR 0089: *Why the outbox database* (three shipped first; DynamoDB bound; Firestore bound) | T3.93 |
| Amends ADR 0089: *How a read ends trips* (TTL deletes rows) | T3.93 |
| Amends ADR 0089: *Ended rows are always announced* (FR-4.4 TTL case) | T3.93 |
| Amends ADR 0089: *`IAmATrippedTopicStore`* atomicity per store kind | T3.93 |
| Amends ADR 0089: *Ending a trip marks a row*, *A Reset has exactly one announcer*, the purge-script Negative bullet | T3.93 |
| Amends ADR 0089: *Terms* trip table widened | T3.93 |
| Amends ADR 0089: *Technology Choices*, OQ-1 row, *Testing strategy* | T3.93 |
| Amends ADR 0089: *Consequences* Negative bullet removed | T3.93 |
| Scope: FR-9 for these stores (release notes and amendments) | T3.93, T3.94, T3.95 |

### Verification level

AC-12 to AC-15 and AC-19 part 1 are verified at breaker level (T2.20-T2.23, T2.25). The mediator hands `ReadTrippedTopicsAsync` straight to `OutstandingMessagesAsync`, and T2.39d spot-checks that pass-through with a sweep. Testing the elapsed-time rules again through a sweeper would repeat them without adding a failure mode.

### 3. Scope-creep check

No task lacks a trace to a requirement or an ADR decision. Several tasks trace to the ADR rather than to a single FR, and are kept on purpose:

- **T2.2** (test project package references for T2.66 and T2.67): the SQL test projects need them to assert the breaker's telemetry.
- **T2.59c-T2.59e**: the shared `RelationDatabaseTrippedTopicStore` and test setup, found by the Phase 2h smells review. They carry no new requirement; they remove the duplication across the three SQL stores and put the deadlock retry in one place (T2.60a).
- **T2.26, T2.28a, T2.31, T2.60, T2.60a-T2.60c**: risk mitigations named in ADR 0089 *Risks and Mitigations* and *How the remaining small points are settled*.
- **T2.17**: the `circuit_breaker.cooldown_duration` span attribute is an ADR 0058 extension that ADR 0089 decides. It is not in the requirements.

No speculative tasks were added.

Phase 3. Several tasks trace to ADR 0093 rather than to a single FR, and are kept on purpose:

- **T3.1** (test helpers), **T3.2-T3.5** and **T3.14** (the generator, its plan and gap marks): ADR 0093 steps 1-2. They are the mechanism NFR-10 asks for, and carry no requirement of their own.
- **T3.6** (the SQL providers and entries) and **T3.17-T3.19**, **T3.89**, **T3.90** (retiring duplicates, removing gap marks): ADR 0093 steps 4, 5, 19 and 20. NFR-10 leaves retirement as a task decision.
- **T3.20, T3.33, T3.34, T3.34a, T3.60**: the facts ADR 0093 calls unverified and its *Risks and Mitigations* (SQLite ≥ 3.35 for `RETURNING`, the Spanner emulator's `THEN RETURN` and old-row `SET`, `SpannerParameter` with `DbType.String`, DynamoDB Local's `ReturnValuesOnConditionCheckFailure`). They are checked before the store that relies on them.
- **T3.21** (the shared Sqlite guard) and **T3.23** (its always-offload option): ADR 0093 step 6 and *Why Sqlite work runs on the thread pool*.
- **T3.24, T3.25, T3.36, T3.55**: the retry rules the ADR's Key Components state (`SQLITE_BUSY_SNAPSHOT`, a plain `SQLITE_BUSY` not retried, `ABORTED`, a MongoDb duplicate key). They serve FR-10.4, NFR-5 and, for T3.55, FR-3.3, but are decided by the ADR.
- **T3.43, T3.44**: the `BaseMongoDb<T>` changes (the `Validate` message, async resolution) that ADR 0093 step 13 requires so the MongoDb store meets FR-10.5 and FR-10A.5.
- **T3.53, T3.54, T3.80, T3.81, T3.82**: backend mechanisms ADR 0093 chose (the claim token, the revive between its two commands, base64url document IDs, an explicit null `EndedAt`, 500-row batches).
- **T3.72-T3.74**: V3 and V4 parity copies that hold FR-10.8 together, per ADR 0093 step 16 and its V3/V4 risk.
- **T3.15, T3.32, T3.41, T3.59, T3.74, T3.88, T3.96**: documentation of the generator and per-backend and final verification (NFR-12, NFR-11).

No Phase 3 task lacks a trace to a requirement or an ADR 0093 decision, and no speculative Phase 3 task was added.
