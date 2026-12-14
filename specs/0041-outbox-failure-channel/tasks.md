# Tasks: Outbox notification channel and message max age

**Specification:** `specs/0041-outbox-failure-channel/requirements.md` (issue #4489)
**Design:** `docs/adr/0093-outbox-failure-channel.md` (Accepted)

**Ordering constraint.**
- Dependencies come first. Each STRUCTURAL task comes before the slice that needs it, and STRUCTURAL tasks 1 to 3 come before all behaviour, as the ADR's Implementation Approach asks. Tasks 36C, 36D and 37A come after the merge of master that brought PR #4817's lookup by producer type.
- The registry comes before the mediator, and the mediator's raise sites come before the channel's delivery rules.
- The max age on the sweep comes before the stores. The stores come before the archiver, and the archiver before DI. Documentation comes last.
- Task 29 runs before task 28, because task 28 writes the CI index from the query task 29 builds. Task 28 alone may wait for PR #4790, as it says.

**What a task is.**
- Each TEST + IMPLEMENT task is one slice of behaviour. Most slices hold more than one test.
- Each test in a slice is written and seen failing one at a time, through its own `/tdd:test-first`. Only then is the production code for that test written.
- The test files of a slice are listed in the order they are written. Each one fails before its own production code exists.
- No slice test is known in advance to be green on arrival. A test that the code already written will make pass belongs to its phase's CHARACTERISE task. Phase 7 had none when task 24 ran, so task 24 test 2, which test 1's code makes pass, stays out of the slice's commit: task 24 writes it after that code, with the RED mutation it names, and commits it alone as `test:` after the slice's `feat:`. Phase 7's CHARACTERISE task, 29B, was added after its slices, for lines they left without a failing test. Tasks 7, 17, 20, 21, 31 and 38 name the slice tests that may still turn out green on arrival. Each such test leaves its slice and moves to its phase's CHARACTERISE task with the RED mutation its task names. Its file is deleted before the slice's commit, and the CHARACTERISE task writes it again as its last item, or as its last items in slice order. The item counts below leave these fallback items out. If any other slice test turns out green on arrival, it has no named RED mutation, so stop and ask, as `.agent_instructions/testing.md` says.
- Generated store tests are the other exception. A template cannot be written through `/tdd:test-first`. Its generated tests are seen failing on every store in the GENERATE task, and each store slice then makes them pass. Until a store's new generated max-age tests pass, every full-suite run leaves them out, because they are known to fail. The run filters them by name, with `--filter "FullyQualifiedName!~It_Should_Exclude_Expired_Messages&FullyQualifiedName!~It_Should_Return_Only_A_Topics_Expired_Messages"` on the projects of the stores not yet done. `Paramore.Brighter.Gcp.Tests` holds Spanner and Firestore, so once Spanner is done and until Firestore is, it runs with `--filter "(FullyQualifiedName!~It_Should_Exclude_Expired_Messages|FullyQualifiedName!~Outbox.Firestore)&(FullyQualifiedName!~It_Should_Return_Only_A_Topics_Expired_Messages|FullyQualifiedName!~Outbox.Firestore)"`. Task 25 counts each of its four dialects as done once that dialect's tests pass. Task 29 counts Firestore as done once its tests pass against the Firestore emulator, and the filter ends there. In a full-suite run, `Paramore.Brighter.Gcp.Tests` runs only its outbox suites, with `FullyQualifiedName~Paramore.Brighter.Gcp.Tests.Outbox` as its filter, joined with `&` to a filter above while one still applies. It runs against the Spanner and Firestore emulators, with `GOOGLE_CLOUD_PROJECT=brighter-tests`. Any task that runs those suites starts the Spanner emulator (`docker compose -f docker-compose-spanner.yaml up -d --wait`, with `SPANNER_EMULATOR_HOST=localhost:9010`) and the Firestore emulator (as in task 23) first, and stops both afterwards. Its other tests need the GCP project the CI uses: spec 0038 saw the Firestore inbox tests fail with `Unauthenticated` against the emulator, because only `CreateOutbox()` points at it. Every other test must pass.

**Points this list follows from ADR 0093-outbox-failure-channel.** Q-6 and Q-8 are still marked Open there. The list follows the ADR's reading of both.
- Only three failure kinds raise: `SendFailed`, `ConfirmationFailed` and `MarkDispatchedFailed` (Q-6). `Expired` comes only from the archiver.
- A `Call`'s confirmation notifies like any other (Q-8).
- A replayed causation message keeps its `MessageHeader.TimeStamp`.
- No `ValidatePipelines()` finding is added. An invalid option fails at construction.
- The ADR's testing strategy runs the Firestore store queries against the GCP project the CI uses. A fork cannot reach it, so this list proves their logic on the Firestore emulator and the index on the first `gcp-ci` run on master after the merge.

**Standing obligations.**
- Test only public exports. No `InternalsVisibleTo`.
- One test class per file. Test names follow `When_..._should_...`.
- Test doubles go in the `TestDoubles` folder beside the slice that first uses them.
- Reuse what already exists:
  - `FakeTimeProvider` (Microsoft.Extensions.TimeProvider.Testing);
  - the `CapturingLoggerProvider`/`CapturingLogger`/`CapturedLogEntry` family in `tests/Paramore.Brighter.Core.Tests/Observability/StaleMessages/TestDoubles`;
  - `SyncOnlyOutboxWrapper` and `AsyncOnlyOutboxWrapper` in `tests/Paramore.Brighter.Core.Tests/Archiving/TestDoubles`;
  - the existing producer and outbox doubles named in each task.
- Every Core test that captures log entries joins `[Collection(StaleMessageLoggingCollection.Name)]`, because `ApplicationLogging.LoggerFactory` is process-wide. `Paramore.Brighter.Extensions.AspNetCore.Tests` already turns off test parallelisation for the whole assembly.
- A reader in a test always waits with a bounded timeout (5 seconds unless a criterion sets another).
- No generated file is written or edited by hand (`.agent_instructions/generated_tests.md`).

**CHARACTERISE rules.** Each phase that has born-green tests ends in one CHARACTERISE task that holds them (phase 11 has one after each slice that needs it), numbered `N.1`, `N.2` and so on. Tasks 36A and 36B, at the end of phase 9, also hold tests for lines that phases 8 and 9 left without a failing test. Each of those tests is known in advance to pass on its first run, apart from a fallback item, which is known to have passed on arrival in its slice. For each test, in order:
1. Write the test through its own `/tdd:test-first` and run it. It passes.
2. Apply the named temporary RED mutation to production code. Confirm the test fails on the assertion the test names.
3. Revert the mutation, and stop at the test's own approval gate.
4. Run the full suite.

An item that lists several test files runs these steps once per file: one `/tdd:test-first`, one mutation and one gate each.

When every test in the task has been through these steps, commit the task once, with `test:` only.

A CHARACTERISE test is never rewritten to fail, and is never returned as `ALREADY_COMPLETE`. Its checkbox is ticked in the `docs:` commit after its `test:`, like any task. If a test fails on its first run, it has found a gap: write the production code for it, as in a slice.

**Task labels.**
- `TEST + IMPLEMENT`: a slice of behaviour.
- `STRUCTURAL`: a `refactor:` change with no change of behaviour, kept green by the existing suite.
- `CHARACTERISE`: the born-green tests of a phase, committed together as one `test:`.
- `GENERATE`: generator templates plus the regenerated tests.
- `PROJECT`: work outside the code that a later task needs. It commits as `ci:` when it changes a workflow.
- `DOC`: documentation.

**Left to code review.** These ADR points have no test of their own:
- the NULL-safe expiry fragment of each relational dialect. A message header always carries a topic and a timestamp, so only a row written outside Brighter can hold a null, and the generated suites write rows only through the outbox's `Add`;
- a container without `IServiceProviderIsService`, which counts as having no archiver. Microsoft's container always provides the service, and the DI tests use only that container;
- the unchanged order of the sweep's read on MsSql, PostgreSql, MySql, Spanner, MongoDb and `InMemoryOutbox` (AC-61). Task 41A.4 pins it on Sqlite. No task edits `PagedOutstandingCommand` or the sweep's read of MongoDb and `InMemoryOutbox`.

The rule that `Attach` is atomic is tested in tasks 8 and 17. The rule that an unattached registry still warns about drops, with `TimeProvider.System`, is tested in task 31.

**Paths.**
- New Core tests go in `tests/Paramore.Brighter.Core.Tests/OutboxNotifications` (raising and delivery), `tests/Paramore.Brighter.Core.Tests/OutboxMaxAge` (sweep and `InMemoryOutbox` queries), and the existing `tests/Paramore.Brighter.Core.Tests/Archiving`.
- New DI tests go in `tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications`, apart from 36B.2, which goes in `tests/Paramore.Brighter.Extensions.Tests/Outbox`.
- The hand-written tests of task 24 go in `tests/Paramore.Brighter.Extensions.Tests/Outbox`, and those of task 25 in `tests/Paramore.Brighter.MSSQL.Tests/Outbox` and `tests/Paramore.Brighter.MySQL.Tests/Outbox`, and those of task 26 in `tests/Paramore.Brighter.DynamoDB.Tests/Outbox` and `tests/Paramore.Brighter.DynamoDB.V4.Tests/Outbox`, and the one of task 27 in `tests/Paramore.Brighter.MongoDb.Tests/Outbox`.
- Generated store tests are cited by their parent folder. They land in the folders where each store's generated outbox tests already live, for example `Sqlite.Tests/Outbox/Binary/Generated`, `DynamoDB.Tests/Outbox/Generated` and `Gcp.Tests/Outbox/Firestore/Generated`.
- The tests of tasks 39 and 39A go in `tests/Paramore.Brighter.Core.Tests/Sweeping`. The hand-written store tests of tasks 41 and 41A go where each task says.

---

## Phase 1: Structural preparation
ADR: Implementation Approach steps 1-3

- [x] **STRUCTURAL: 1 — Move the producer lookup topic onto the message**
  - Depends on: none
  - Needed by: 31 (archiver routing of `Expired`)
  - Move the private static `GetProducerLookupTopic` in `OutboxProducerMediator<TMessage, TTransaction>` to an internal `Message.ProducerLookupTopic()`. Every call site in the mediator then calls the message's method.
  - No new test. The existing dispatch tests stay green. Commit as `refactor:`.

- [x] **STRUCTURAL: 2 — Let the resilience helpers return the exception they caught**
  - Depends on: none
  - Needed by: 7 and every raise-site slice
  - Move the bodies of `ExecuteWithResiliencePipeline` and `ExecuteWithResiliencePipelineAsync` into new private `TryExecuteWithResiliencePipeline` and `TryExecuteWithResiliencePipelineAsync`. Each returns `Exception?`: null on success, the caught exception on failure.
  - The bool helpers stay as wrappers that return `exception is null`. The async wrapper awaits with `ConfigureAwait(continueOnCapturedContext)`.
  - The `GetPipeline` lookup stays outside the helper's `try`, as it is today.
  - No new test. Commit as `refactor:`.

- [x] **STRUCTURAL: 3 — Extract the archiver's dispatched pass**
  - Depends on: none
  - Needed by: 30
  - In `OutboxArchiver<TMessage, TTransaction>`, extract the dispatched pass of `Archive` and `ArchiveAsync` into private methods. The early `return` on an empty page in `Archive` then ends only that pass.
  - The existing tests in `tests/Paramore.Brighter.Core.Tests/Archiving` stay green. Commit as `refactor:`.

## Phase 2: Options and registry
ADR: step 4; Key Components `OutboxNotificationKind`, `OutboxNotification`, `OutboxNotificationOptions`, `IAmAnOutboxNotificationRegistry`, `OutboxNotificationRegistry`, `IAmAnOutboxNotificationChannel`, `OutboxNotificationChannel`

- [x] **TEST + IMPLEMENT: 4 — Notification options reject an out-of-range capacity and an empty or undefined set of kinds**
  - Depends on: none
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_notification_options_have_a_capacity_out_of_range_should_throw_naming_the_setting_and_value.cs` (AC-2, direct path; a theory over 0, -1 and `MaxCapacity + 1`)
       - **USE COMMAND**: `/tdd:test-first when notification options have a capacity out of range should throw naming the setting and value`
    2. `When_notification_options_choose_no_kind_or_an_undefined_kind_should_throw_naming_the_setting.cs` (AC-55, second part; a theory over `None` and an undefined bit)
       - **USE COMMAND**: `/tdd:test-first when notification options choose no kind or an undefined kind should throw naming the setting`
  - Test should verify:
    - `new OutboxNotificationRegistry(producerRegistry, options)` throws `ConfigurationException`, and the message names `Capacity` or `Kinds` and the value given.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `[Flags] OutboxNotificationKind` (None=0, SendFailed=1, ConfirmationFailed=2, MarkDispatchedFailed=4, Expired=8, All).
    - Add `OutboxNotificationOptions`:
      - `DefaultCapacity = 1024`, `MaxCapacity = 1_048_576`;
      - `Capacity` and `Kinds = All`;
      - `Validate()`, which throws `ConfigurationException` naming the setting and value.
    - Add the `OutboxNotificationRegistry` public constructor, which calls `Validate()` before anything else.

- [x] **TEST + IMPLEMENT: 5 — The registry keys one channel per publication and finds it by topic and type**
  - Depends on: 4
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_a_registry_is_built_should_list_one_key_per_publication.cs` (FR-14)
       - **USE COMMAND**: `/tdd:test-first when a registry is built should list one key per publication`
    2. `When_a_registry_keyed_by_routing_key_holds_a_typed_publication_should_list_its_key_with_an_empty_type.cs` (FR-14)
       - **USE COMMAND**: `/tdd:test-first when a registry keyed by routing key holds a typed publication should list its key with an empty type`
    3. `When_a_producer_registry_cannot_find_its_own_producer_should_throw_from_the_constructor.cs` (FR-14; new double `ForgetfulProducerRegistry`)
       - **USE COMMAND**: `/tdd:test-first when a producer registry cannot find its own producer should throw from the constructor`
    4. `When_looking_up_an_unknown_key_should_throw_a_configuration_exception_naming_topic_and_type.cs` (ADR further test 1, first part)
       - **USE COMMAND**: `/tdd:test-first when looking up an unknown key should throw a configuration exception naming topic and type`
    5. `When_an_unattached_registry_is_disposed_should_end_a_waiting_read.cs` (ADR further test 4)
       - **USE COMMAND**: `/tdd:test-first when an unattached registry is disposed should end a waiting read`
    6. `When_a_producer_registry_is_null_should_throw_an_argument_null_exception.cs` (ADR constructor row; added after review)
       - **USE COMMAND**: `/tdd:test-first when a producer registry is null should throw an argument null exception`
  - Test should verify:
    - `Keys` holds one `ProducerKey` per producer, and each key's channel has that key and `Capacity`.
    - A `Dictionary<RoutingKey, …>` `ProducerRegistry` yields `CloudEventsType.Empty` in the key.
    - A third-party registry that returns no producer for both probes makes the constructor throw.
    - `LookupBy` with an unknown key throws `ConfigurationException`.
    - A `ReadAllAsync` waiting on an unattached registry ends after `Dispose`, without throwing.
    - A null producer registry makes the constructor throw `ArgumentNullException` naming `producerRegistry`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `IAmAnOutboxNotificationRegistry` (`Keys`, `LookupBy(RoutingKey, CloudEventsType? = null)`) and `IAmAnOutboxNotificationChannel` (`Key`, `ReadAllAsync(CancellationToken)`; `DroppedCount` comes with the test of task 11).
    - Add `OutboxNotificationChannel` with public `Capacity` and an internal constructor and `Close`. Its `ReadAllAsync` delegates to the buffer's reader, which is enough for test 5. Task 15 replaces it with its own iterator. It holds a `Channel.CreateBounded` buffer with `AllowSynchronousContinuations = false` and `SingleReader`/`SingleWriter` false.
    - Add the registry's constructor:
      - probe each producer by (topic, type), then by topic alone, comparing by reference;
      - throw when neither probe finds the producer;
      - throw `ArgumentNullException` for a null producer registry, after `Validate`;
      - keep the keys in a dictionary, so lookups do not depend on the producer registry later.
    - Add `Dispose`, which closes every channel.
    - Add `OutboxNotification` as `(Id, Topic, Kind, Exception, OccurredAt)`.

- [x] **CHARACTERISE: 6 — Born-green tests for the options and registry**
  - Depends on: 5
  - 2 items, in order. Each item goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **6.1 — A capacity of 1 is accepted**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_notification_options_have_a_capacity_of_one_should_build_the_registry.cs` (AC-3, second part)
    - **USE COMMAND**: `/tdd:test-first when notification options have a capacity of one should build the registry`
    - Test should verify: the registry constructs, and each channel's `Capacity` is 1.
    - 🔁 Characterisation — green on first run: task 4 rejects only values below 1. RED mutation: change the lower-bound check in `OutboxNotificationOptions.Validate` to `Capacity <= 1`. Confirm the test fails on construction throwing `ConfigurationException`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **6.2 — Typed publications on one topic each get their own key and channel**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_two_typed_publications_share_a_topic_should_give_each_its_own_key_and_channel.cs` (FR-14, AC-58)
    - **USE COMMAND**: `/tdd:test-first when two typed publications share a topic should give each its own key and channel`
    - Test should verify: typed publications on one topic give distinct channels.
    - 🔁 Characterisation — green on first run: task 5 keys each channel by publication. RED mutation: key the channels by topic alone. Confirm the test fails on the two keys sharing one channel.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 3: The mediator raises at each failure site
ADR: steps 5 and 6; raise-site table (13 rows); test groups "Each site raises once" and "Scope and routing"; further tests 1-3

- [x] **TEST + IMPLEMENT: 7 — A failed async send notifies on its own publication's channel**
  - Depends on: 2, 5
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_an_async_send_fails_should_notify_once_with_the_failure.cs` (AC-4; new doubles `ScriptedThrowingProducerAsync` and `RecordingSubscriber`)
       - **USE COMMAND**: `/tdd:test-first when an async send fails should notify once with the failure`
    2. `When_an_async_send_fails_on_one_of_two_publications_should_notify_only_on_that_publications_channel.cs` (FR-14)
       - **USE COMMAND**: `/tdd:test-first when an async send fails on one of two publications should notify only on that publication's channel`
  - Write test 1's code to raise on the registry's first channel, the least it needs, so test 2 is RED. Test 2 drives `ChannelFor`. If it is green on arrival, take it out of this slice and run it as the last item of CHARACTERISE 13, with the RED mutation "give every producer the first channel".
  - Test should verify:
    - With `FakeTimeProvider` at 12:00:00, `ClearOutboxAsync(["m1"])` returns. There is exactly one notification: (`m1`, `orders`, `SendFailed`, `E`, 12:00:00).
    - With publications on `orders` and `invoices`, a failure on `invoices` reaches only that channel.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the trailing optional `OutboxNotificationRegistry? notifications = null` after `outboxMeter` on the mediator's constructor, and a field beside `_outboxMeter`.
    - Add the registry's internal `ChannelFor`, keyed by a reference-equality comparer of its own, because netstandard2.0 lacks `ReferenceEqualityComparer`, and find the failing producer's channel through it, which test 2 needs.
    - Add the internal `OutboxNotificationChannel.Raise`.
    - At the `DispatchAsync` send site, raise from the exception that `TryExecuteWithResiliencePipelineAsync` returns. The raise goes directly after the helper returns, and before the untrack and `TripTopic` (raise-site row 4). The site first checks that it has a channel.
    - In `BuildOutBoxProducerMediator`, pass `null` for `notifications` after `OutboxMeter(serviceProvider)`. `Activator.CreateInstance` applies no constructor default, so without it every DI resolve of the mediator finds no constructor. Task 34 replaces the `null` with the container's registry. The existing suites of `Paramore.Brighter.Extensions.AspNetCore.Tests` and `Paramore.Brighter.Extensions.Tests`, which this task's full-suite run includes, pin it.
- [x] **TEST + IMPLEMENT: 8 — A registry attaches to exactly one mediator over its own producer registry**
  - Depends on: 7
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_a_second_mediator_attaches_to_a_registry_should_throw_and_add_no_handler_to_a_shared_producer.cs` (ADR further test 2)
       - **USE COMMAND**: `/tdd:test-first when a second mediator attaches to a registry should throw and add no handler to a shared producer`
    2. `When_a_registry_built_from_another_producer_registry_is_attached_should_throw.cs` (ADR further test 3)
       - **USE COMMAND**: `/tdd:test-first when a registry built from another producer registry is attached should throw`
  - Test should verify:
    - The second mediator's constructor throws `ConfigurationException`. The shared producer, a new double `HandlerCountingConfirmingProducer` that counts the handlers added to its confirmation event, still holds exactly one handler, the first mediator's.
    - A mediator given a registry built over a different producer registry throws from its constructor, and the same registry then attaches to a mediator over its own producer registry, so the failed attach changed no state.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the internal `Attach(IAmAProducerRegistry)` to the registry. Task 17 adds the `TimeProvider` parameter the ADR names.
    - Make `Attach` throw on a second call without changing any state.
    - Make `Attach` check that every producer of the mediator's registry has a channel.
    - Call `Attach` in the mediator's constructor before `ConfigureCallbacks`.

- [x] **TEST + IMPLEMENT: 9 — A failed sync send, confirming sync send and bulk send each notify**
  - Depends on: 7
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_a_sync_send_fails_should_notify_send_failed.cs` (AC-5; reuse `FakeErroringMessageProducerSync`)
       - **USE COMMAND**: `/tdd:test-first when a sync send fails should notify send failed`
    2. `When_a_confirming_sync_send_fails_should_notify_send_failed_with_the_exception.cs` (AC-6; new double `SyncConfirmingProducer`, which can throw from `Send`)
       - **USE COMMAND**: `/tdd:test-first when a confirming sync send fails should notify send failed with the exception`
    3. `When_a_bulk_send_fails_should_notify_once_per_id_with_the_same_exception.cs` (AC-7; new double `NonConfirmingBulkProducerAsync`, a bulk producer without publish confirmation. Its `CreateBatchesAsync` returns one batch of the messages it is given, through a factory the constructor may replace, and its `SendAsync(batch)` throws the scripted exception, or succeeds when none is scripted. Tasks 10 and 14.7 use it with nothing scripted)
       - **USE COMMAND**: `/tdd:test-first when a bulk send fails should notify once per id with the same exception`
  - Test should verify:
    - One `SendFailed` for `m1` on the sync paths. For AC-6 it carries the producer's exception.
    - Three notifications for `m1`, `m2` and `m3` on `orders`, each with the same exception object.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Switch `Dispatch`'s send and the confirming send to `TryExecuteWithResiliencePipeline`. Raise directly after the first returns an exception (raise-site row 2), and directly after the second, before the untrack (row 1).
    - In `BulkDispatchAsync`, switch the batch send to `TryExecuteWithResiliencePipelineAsync`. When it returns an exception, and before the untrack loop and `TripTopic`, raise one notification per `batch.Ids()` with `batch.RoutingKey` and that exception (row 6). Do this through one small mediator method. Task 17 wraps it in its own guard.

- [x] **TEST + IMPLEMENT: 10 — A failed mark dispatched notifies on the sync, async and bulk paths**
  - Depends on: 9
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_marking_dispatched_fails_after_a_sync_send_should_notify_mark_dispatched_failed.cs` (AC-12, sync; new double `FailingOutbox`, a wrapper over `InMemoryOutbox` that throws a set exception from chosen methods)
       - **USE COMMAND**: `/tdd:test-first when marking dispatched fails after a sync send should notify mark dispatched failed`
    2. `When_marking_dispatched_fails_after_an_async_send_should_notify_mark_dispatched_failed.cs` (AC-12, async)
       - **USE COMMAND**: `/tdd:test-first when marking dispatched fails after an async send should notify mark dispatched failed`
    3. `When_marking_dispatched_fails_after_a_bulk_send_should_notify_once_per_id.cs` (AC-12, bulk; reuse `NonConfirmingBulkProducerAsync` from task 9 with nothing scripted)
       - **USE COMMAND**: `/tdd:test-first when marking dispatched fails after a bulk send should notify once per id`
  - Test should verify: one `MarkDispatchedFailed` with `E` per message, and each message is still undispatched.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Switch the mark call in `Dispatch` and `DispatchAsync` to `TryExecuteWithResiliencePipeline(Async)`, and raise directly after it returns an exception (rows 3 and 5).
    - Switch the per-id mark in `BulkDispatchAsync` to `TryExecuteWithResiliencePipelineAsync`, and raise per id with the stored topic when it returns an exception (row 7).

- [x] **TEST + IMPLEMENT: 11 — A failed confirmation notifies, unless its kind is not chosen**
  - Depends on: 9
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_an_async_confirmation_fails_should_notify_confirmation_failed_without_an_exception.cs` (AC-10; `InMemoryMessageProducer` with `UseAsyncPublishConfirmation = true` and a predicate that fails `m1`)
       - **USE COMMAND**: `/tdd:test-first when an async confirmation fails should notify confirmation failed without an exception`
    2. `When_a_sync_confirmation_fails_with_an_empty_result_should_notify_with_an_empty_id_and_topic.cs` (AC-11, first part; reuse `SyncConfirmingProducer` from task 9)
       - **USE COMMAND**: `/tdd:test-first when a sync confirmation fails with an empty result should notify with an empty id and topic`
    3. `When_confirmation_failures_are_not_chosen_should_raise_nothing_for_a_failed_confirmation.cs` (FR-22)
       - **USE COMMAND**: `/tdd:test-first when confirmation failures are not chosen should raise nothing for a failed confirmation`
  - Test should verify:
    - AC-10 gives (`m1`, `orders`, `ConfirmationFailed`, null). It is read after `ClearOutboxAsync` has returned.
    - `(false, Id.Empty, null, null)` gives (`Id.Empty`, `RoutingKey.Empty`, `ConfirmationFailed`), and nothing throws on the raising thread.
    - With `Kinds = SendFailed`, a failed confirmation gives no notification and `DroppedCount` stays 0.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `ConfigureCallbacks`, capture each producer's channel in its handlers.
    - Raise as the first statement of the `else` in `HandleAsyncPublishConfirmation` (row 8) and in `ConfigurePublisherCallbackMaybe` (row 11).
    - Make `Raise` skip a kind that is not in `Kinds`, before it counts or writes anything.

- [x] **TEST + IMPLEMENT: 12 — A failed mark after a successful confirmation notifies, including when the pipeline is missing**
  - Depends on: 10, 11
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_marking_dispatched_fails_after_an_async_callback_confirmation_should_notify_mark_dispatched_failed.cs` (AC-13, first two parts; a theory over `m1` and `Id.Empty`; new double `AsyncCallbackConfirmingProducer`, with sync and async producer roles and `UseAsyncPublishConfirmation = true`, which raises a scripted result. Task 13.8 reuses it, because `CallViaExternalBus` looks the producer up through `LookupSyncBy`, and `StubConfirmingProducerAsync` has no sync role)
       - **USE COMMAND**: `/tdd:test-first when marking dispatched fails after an async callback confirmation should notify mark dispatched failed`
    2. `When_marking_dispatched_fails_after_a_sync_confirmation_should_notify_mark_dispatched_failed.cs` (AC-13, sync)
       - **USE COMMAND**: `/tdd:test-first when marking dispatched fails after a sync confirmation should notify mark dispatched failed`
    3. `When_an_async_callback_confirmation_finds_no_outbox_pipeline_should_notify_with_the_lookup_exception.cs` (AC-13, third part, async)
       - **USE COMMAND**: `/tdd:test-first when an async callback confirmation finds no outbox pipeline should notify with the lookup exception`
    4. `When_a_sync_confirmation_finds_no_outbox_pipeline_should_notify_with_the_lookup_exception.cs` (AC-13, third part, sync)
       - **USE COMMAND**: `/tdd:test-first when a sync confirmation finds no outbox pipeline should notify with the lookup exception`
  - Test should verify:
    - One `MarkDispatchedFailed` with `E`, with id `m1` or `Id.Empty`.
    - With no `CommandProcessor.OutboxProducer` pipeline, one `MarkDispatchedFailed` with the `KeyNotFoundException`, and nothing throws on the raising thread.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Switch both confirmation mark calls to `TryExecuteWithResiliencePipeline(Async)`, and raise when the returned exception is not null.
    - Raise as the last statement of the `else` of `marked`, after the untrack, in `HandleAsyncPublishConfirmation` (row 9) and `ConfigurePublisherCallbackMaybe` (row 12).
    - Raise as the first statement of each catch, only when `result.Success` (rows 10 and 13).

- [x] **CHARACTERISE: 13 — Born-green tests for the raise sites**
  - Depends on: 7, 11, 12
  - 11 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **13.1 — A non-bulk sweep notifies once per failed message**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_non_bulk_sweep_fails_for_two_messages_should_notify_once_per_id.cs` (AC-8)
    - **USE COMMAND**: `/tdd:test-first when a non bulk sweep fails for two messages should notify once per id`
    - Test should verify: `ClearOutstandingFromOutboxAsync` with `useBulk` false gives two `SendFailed`, one each for `m1` and `m2`.
    - 🔁 Characterisation — green on first run: the sweep calls `DispatchAsync`, which task 7 changed. RED mutation: skip the raise in `DispatchAsync` when it is called from `BackgroundDispatchUsingAsync`. Confirm the test fails on the count of notifications.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.2 — A cancelled send notifies with the cancellation**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_send_is_cancelled_should_notify_send_failed_with_the_cancellation.cs` (AC-9; new double `TokenWaitingProducerAsync`)
    - **USE COMMAND**: `/tdd:test-first when a send is cancelled should notify send failed with the cancellation`
    - Test should verify: one `SendFailed` whose exception is an `OperationCanceledException`.
    - 🔁 Characterisation — green on first run: the helper returns every exception it catches. RED mutation: skip the raise when the exception is an `OperationCanceledException`. Confirm the test fails on the notification count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.3 — Retries inside the pipeline notify once, with the last exception**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_send_fails_after_three_retries_should_notify_once_with_the_last_exception.cs` (AC-18)
    - **USE COMMAND**: `/tdd:test-first when a send fails after three retries should notify once with the last exception`
    - Test should verify: four sends, one notification, and its exception is `E4`.
    - 🔁 Characterisation — green on first run: the raise sits after the helper returns. RED mutation: move the raise from after the helper into the pipeline's per-attempt delegate, as a catch that raises and rethrows, so each of the four failed tries raises and the site after the helper does not. Confirm the test fails on the count (4, not 1).
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.4 — A retried message notifies again for each failed sweep**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_message_fails_twice_and_then_succeeds_should_notify_twice.cs` (AC-19)
    - **USE COMMAND**: `/tdd:test-first when a message fails twice and then succeeds should notify twice`
    - Test should verify: across three sweeps there are two notifications, both for `m1`, and none for the third sweep.
    - 🔁 Characterisation — green on first run: the raise keeps no state between dispatches. RED mutation: keep a set of ids already notified and skip a repeat. Confirm the test fails on the count (1, not 2).
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.5 — A failed confirmation for a `Call` notifies**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_call_confirmation_fails_on_a_sync_confirming_producer_should_notify_confirmation_failed.cs` (AC-11, second part; Q-8)
    - **USE COMMAND**: `/tdd:test-first when a call confirmation fails on a sync confirming producer should notify confirmation failed`
    - Test should verify: `CallViaExternalBus`, followed by a failed result for that message, gives one `ConfirmationFailed`.
    - 🔁 Characterisation — green on first run: the callback raises from the result alone. RED mutation: raise only when the outbox holds the result's id. Confirm the test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.6 — A confirmation with no topic still reaches its producer's channel**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_sync_confirming_producer_for_invoices_raises_an_empty_result_should_reach_the_invoices_channel.cs` (AC-57, second part)
    - **USE COMMAND**: `/tdd:test-first when a sync confirming producer for invoices raises an empty result should reach the invoices channel`
    - Test should verify: on a fresh mediator, the `invoices` channel returns the notification.
    - 🔁 Characterisation — green on first run: the handler captured the producer's channel. RED mutation: look the channel up with `LookupBy(result.Topic)` instead of using the captured channel. Confirm the test fails because the `invoices` channel returns nothing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.7 — A typed publication's send failure reaches only its own channel**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_send_fails_for_a_typed_publication_should_reach_only_that_types_channel.cs` (AC-58, first part)
    - **USE COMMAND**: `/tdd:test-first when a send fails for a typed publication should reach only that type's channel`
    - Test should verify: a failed `ClearOutboxAsync(["m1"])` for type `A`, on a producer that is not a bulk producer, reaches `A`'s channel, and `B`'s channel stays empty.
    - 🔁 Characterisation — green on first run: the send site uses the channel of the producer it looked up. RED mutation: make `ChannelFor` look up by topic only, returning the first channel on `orders`. Confirm the test fails on the channel that receives it.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.8 — A `Call`'s successful confirmation notifies when the store cannot mark it**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_call_is_confirmed_and_the_outbox_cannot_mark_it_should_notify_mark_dispatched_failed.cs` (AC-13, fourth part; Q-8)
    - **USE COMMAND**: `/tdd:test-first when a call is confirmed and the outbox cannot mark it should notify mark dispatched failed`
    - Test should verify: `CallViaExternalBus` on the async-callback producer, then success, with `FailingOutbox` throwing `E` from `MarkDispatchedAsync`, gives one `MarkDispatchedFailed` with `E`.
    - 🔁 Characterisation — green on first run: the else of `marked` raises from the exception alone. RED mutation: raise only when the outbox holds the id. Confirm the test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.9 — Two mediators keep their notifications apart**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_two_mediators_have_their_own_registries_should_notify_only_the_failing_mediators_subscriber.cs` (AC-32)
    - **USE COMMAND**: `/tdd:test-first when two mediators have their own registries should notify only the failing mediator's subscriber`
    - Test should verify: only the first subscriber receives anything, and the second channel's `DroppedCount` is 0.
    - 🔁 Characterisation — green on first run: each registry holds its own channels. RED mutation: make the key-to-channel dictionary that `LookupBy` reads `static`, and clear it at the start of the constructor, so the second registry replaces the first one's entries. Confirm the test fails on the first subscriber receiving nothing, because its `LookupBy` now returns the second registry's channel.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.10 — Lookups still work after the mediator is disposed**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_the_mediator_is_disposed_should_still_look_up_each_key.cs` (ADR further test 1, second part)
    - **USE COMMAND**: `/tdd:test-first when the mediator is disposed should still look up each key`
    - Test should verify: `LookupBy` returns the same channel before and after the mediator's `Dispose`.
    - 🔁 Characterisation — green on first run: the registry keeps its own keys. RED mutation: resolve `LookupBy` through the producer registry at call time, which `CloseAll` has cleared. Confirm the test fails on `LookupBy` throwing after the dispose.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **13.11 — A producer shared by two mediators raises on both registries' channels**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_producer_shared_by_two_mediators_reports_a_failed_confirmation_should_notify_both_registries.cs` (FR-14; reuse `SyncConfirmingProducer` from task 9, one instance in two producer registries, each with its own registry and mediator)
    - **USE COMMAND**: `/tdd:test-first when a producer shared by two mediators reports a failed confirmation should notify both registries`
    - Test should verify: one failed result for `m1` gives one `ConfirmationFailed` for `m1` on each registry's `orders` channel.
    - 🔁 Characterisation — green on first run: each mediator's handler captured its own registry's channel. RED mutation: keep the captured channels in a `static` dictionary keyed by producer, and have each handler read its channel from that dictionary when it fires, so the second mediator's `ConfigureCallbacks` replaces the first one's channel. Confirm the test fails on the first registry's channel receiving nothing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 4: Nothing else raises, and behaviour is unchanged
ADR: test groups "Nothing else raises", "Behaviour unchanged", "Success raises nothing", "Scope and routing" (AC-33); raise-site table reading notes 1-4

- [x] **CHARACTERISE: 14 — Nothing else raises, and behaviour is unchanged**
  - Depends on: 9, 10, 12
  - 8 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **14.1 — A missing id raises nothing**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files: `When_clearing_a_missing_id_should_log_and_raise_nothing.cs` and `When_clearing_a_missing_id_async_should_log_and_raise_nothing.cs` (AC-14; join the log collection)
    - **USE COMMAND**: `/tdd:test-first when clearing a missing id should log and raise nothing` (once per file)
    - Test should verify: `m1` is dispatched, nothing throws, the existing `Error` entry is written, and no notification is raised.
    - 🔁 Characterisation — green on first run: the missing-id branch has no raise. RED mutation: beside the existing `Error` log, raise `SendFailed` with the missing id, a null topic and no exception on the channel of the registry's first key. The test has one publication and reads that channel. Confirm each test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.2 — A missing producer and a failed batch creation raise nothing**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-15):
      - `When_clearing_a_message_with_no_producer_should_throw_as_before_and_raise_nothing.cs`
      - `When_sweeping_a_message_with_no_producer_should_throw_as_before_and_raise_nothing.cs`
      - `When_batch_creation_throws_during_a_bulk_sweep_should_throw_as_before_and_raise_nothing.cs`
      - `When_a_bulk_sweep_meets_a_producer_that_is_not_a_bulk_producer_should_throw_as_before_and_raise_nothing.cs`
    - **USE COMMAND**: `/tdd:test-first when clearing a message with no producer should throw as before and raise nothing` (and the matching phrase per file)
    - Test should verify: the same exception type as today reaches the caller, and no notification is raised. In the two files with no producer, `m2` is not attempted. In the two bulk files, `m1` and `m2` form one batch and the exception ends the sweep, so there is no second send to observe.
    - 🔁 Characterisation — green on first run: these throw before any helper runs. RED mutations, per file:
      - wrap the producer lookup in a try/catch that raises `SendFailed` with the message's id and topic and the caught exception, and rethrows;
      - the same, on the sweep path;
      - wrap `CreateBatchesAsync` the same way, raising for the first message of the page;
      - in the `else` branch taken when the producer is not a bulk producer, raise `SendFailed` for the first message of the page with the `InvalidOperationException`, just before it is thrown.
      Each mutation raises on the channel of the registry's first key, because the first two paths have no producer to find a channel by. Each test has one publication and reads that channel. Confirm each fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.3 — An outbox read that throws raises nothing**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-16; reuse `FailingOutbox`):
      - `When_the_outbox_get_throws_during_a_clear_should_propagate_and_raise_nothing.cs`
      - `When_the_outbox_get_async_throws_during_a_clear_should_propagate_and_raise_nothing.cs`
      - `When_the_outstanding_fetch_throws_during_a_sweep_should_propagate_and_raise_nothing.cs`
    - **USE COMMAND**: `/tdd:test-first when the outbox get throws during a clear should propagate and raise nothing` (and the matching phrase per file)
    - Test should verify: the outbox's exception propagates unchanged, and no notification is raised.
    - 🔁 Characterisation — green on first run: no raise surrounds the reads. RED mutation: wrap each read in a try/catch that raises `SendFailed` with the requested id, or `Id.Empty` for the outstanding fetch, a null topic and the caught exception, on the channel of the registry's first key, and rethrows. Each test has one publication and reads that channel. Confirm each test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.4 — The nine FR-4 cases raise nothing**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-17, one per case, each with its RED mutation):
      - `When_every_message_of_a_clear_succeeds_should_raise_nothing.cs`. Mutation: raise when the helper returns null.
      - `When_a_sweep_cannot_take_the_semaphore_should_raise_nothing.cs`. Mutation: raise one `SendFailed` with `Id.Empty` on the channel of the registry's first key when the semaphore is not acquired. The test has one publication and reads that channel.
      - `When_a_sweep_skips_a_tripped_topic_should_raise_nothing.cs` (reuse `ListedTopicsCircuitBreaker`). Mutation: when the breaker filters a topic out, raise one `SendFailed` with `Id.Empty` and that topic on the channel of the registry's first key. The test has one publication, on the tripped topic, and reads that channel.
      - `When_adding_to_the_outbox_fails_should_throw_channel_failure_and_raise_nothing.cs`. Mutation: in the `AddToOutboxAsync` failure path, raise `SendFailed` for the message being added on the channel of the registry's first key. The test has one publication and reads that channel.
      - `When_a_call_fails_on_a_non_confirming_producer_should_raise_nothing.cs`. Mutation: switch `CallViaExternalBus` to the `TryExecute` helper and raise.
      - `When_a_confirming_producer_never_raises_a_result_should_raise_nothing.cs`. Mutation: raise `ConfirmationFailed` after a confirming send returns.
      - `When_in_memory_producer_reports_success_to_a_sync_only_outbox_should_raise_nothing.cs` (reuse `SyncOnlyOutboxWrapper`). Mutation: raise `MarkDispatchedFailed` when the async outbox is absent.
      - `When_a_clear_has_no_outbox_pipeline_should_throw_the_lookup_exception_and_raise_nothing.cs`. Mutation: catch the pipeline lookup exception, raise `SendFailed` with it for the message being sent on the channel of the registry's first key, then rethrow it. The exception still escapes, so the test fails on the count. The test has one publication and reads that channel.
      - `When_the_logger_throws_inside_the_send_helpers_catch_should_propagate_and_raise_nothing.cs` (join the log collection; `CapturingLoggerProvider.ThrowOnce`). Mutation: catch the logger's exception at the `DispatchAsync` send site and raise `SendFailed` from it.
    - **USE COMMAND**: `/tdd:test-first when every message of a clear succeeds should raise nothing` (and the matching phrase per file)
    - Test should verify: in each case, no notification and the same caller-visible outcome as today.
    - 🔁 Characterisation — green on first run: none of these paths reaches a raise site. Confirm each mutation fails its own test on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.5 — The breaker and the meter see the same calls with and without the feature**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_the_same_failures_run_with_and_without_notifications_should_make_identical_breaker_and_meter_calls.cs` (AC-20, first part; reuse `SpyOutboxMeter` from `Observability/TestDoubles`, `NonConfirmingBulkProducerAsync` from task 9 for the failed batch, `SyncConfirmingProducer` and `AsyncCallbackConfirmingProducer` for the failed confirmations, and `FailingOutbox` for the failed marks; new double `CountingOutboxCircuitBreaker`, in `OutboxNotifications/TestDoubles`, that records each call with its topic; join the log collection)
    - **USE COMMAND**: `/tdd:test-first when the same failures run with and without notifications should make identical breaker and meter calls`
    - Test should verify:
      - The `TripTopic` and meter calls are identical over a failed sync send, a failed async send, a failed batch, a failed sync confirmation, a failed async confirmation, a failed sync mark, a failed async mark and a success. The two confirmations cover the failed-confirmation branch of the sync and the async handler, and the two marks cover a failed mark in `Dispatch` and in `DispatchAsync`. A failed mark inside a confirmation handler or in a bulk sweep is not scripted.
      - The failed sync send makes no `TripTopic` call.
    - 🔁 Characterisation — green on first run: the raise touches neither the breaker nor the meter. RED mutation: at the `DispatchAsync` send site, call `RecordCleared` beside the raise, so the meter records a clear the run without notifications does not. Confirm the test fails on the meter comparison. Also confirm it fails under two more mutations: in `HandleAsyncPublishConfirmation`, call `TripTopic` only when there is no channel (fails on the breaker comparison); in `Dispatch`, record a clear beside the raise when the sync mark fails, only when there are notifications (fails on the meter comparison).
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.6 — A breaker or a logger that throws runs after the raise, and a catch does not raise twice**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-21 for the four `TripTopic` files; the four logger files pin ADR 0093's rule that a throwing logger cannot suppress the notification, with no AC of its own; reuse `ThrowingOutboxCircuitBreaker` from `Confirmation/TestDoubles`, and `NonConfirmingBulkProducerAsync` from task 9 for the bulk file):
      - `When_trip_topic_throws_after_an_async_send_fails_should_propagate_and_still_notify.cs`. Mutation: move the raise after `TripTopic`.
      - `When_trip_topic_throws_after_a_bulk_send_fails_should_propagate_and_notify_once_per_id.cs`. Mutation: move the raise after `TripTopic`.
      - `When_trip_topic_throws_after_an_async_confirmation_fails_should_notify_once.cs`. Mutation: drop the `result.Success` guard in the catch.
      - `When_trip_topic_throws_after_a_sync_confirmation_fails_should_notify_once.cs`. Mutation: drop the `result.Success` guard in the catch.
      - `When_the_logger_throws_after_an_async_confirmation_fails_should_still_notify.cs` (join the log collection; `CapturingLoggerProvider.ThrowOnce` on the `ConfirmationFailed` entry); mutation: move the raise after `Log.ConfirmationFailed` in `HandleAsyncPublishConfirmation`.
      - `When_the_logger_throws_after_a_sync_confirmation_fails_should_still_notify.cs` (join the log collection; `CapturingLoggerProvider.ThrowOnce` on the `ConfirmationFailed` entry); mutation: move the raise after `Log.ConfirmationFailed` in `ConfigurePublisherCallbackMaybe`.
      - `When_the_logger_throws_in_an_async_confirmation_catch_should_still_notify.cs` (join the log collection; no `CommandProcessor.OutboxProducer` pipeline; `CapturingLoggerProvider.ThrowOnce` on the `ConfirmationDispatchError` entry); mutation: move the raise after `Log.ConfirmationDispatchError` in the catch of `HandleAsyncPublishConfirmation`.
      - `When_the_logger_throws_in_a_sync_confirmation_catch_should_still_notify.cs` (join the log collection; no `CommandProcessor.OutboxProducer` pipeline; `CapturingLoggerProvider.ThrowOnce` on the `ConfirmationDispatchError` entry); mutation: move the raise after `Log.ConfirmationDispatchError` in the catch of `ConfigurePublisherCallbackMaybe`.
    - **USE COMMAND**: `/tdd:test-first when trip topic throws after an async send fails should propagate and still notify` (and the matching phrase per file)
    - Test should verify: the breaker's or the logger's exception propagates, or reaches the confirmation catch, as it does today, and the count is exactly one per message.
    - 🔁 Characterisation — green on first run: every raise precedes `TripTopic`, the raise at a failed confirmation precedes `Log.ConfirmationFailed`, the raise in each confirmation catch precedes `Log.ConfirmationDispatchError`, and the catch guards on `result.Success`. Confirm each mutation fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.7 — Success raises nothing, and `InMemoryOutbox` marks a `Call` without a notification**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files:
      - `When_sends_and_a_call_succeed_should_raise_nothing.cs` (AC-43, first part; sync, async and `CallViaExternalBus`; reuse `NonConfirmingProducerSync`/`NonConfirmingProducerAsync`)
      - `When_a_confirming_producer_confirms_a_swept_message_should_raise_nothing.cs` (AC-43, second part)
      - `When_a_sweep_sends_two_messages_without_an_exception_should_raise_nothing.cs` (AC-44 direct path; a theory over `useBulk`, with `NonConfirmingBulkProducerAsync` from task 9, nothing scripted, for the bulk case)
      - `When_a_call_is_confirmed_on_in_memory_outbox_should_raise_nothing.cs` (AC-13, last part)
      - `When_a_call_is_confirmed_by_a_sync_confirming_producer_on_in_memory_outbox_should_raise_nothing.cs` (reuse `SucceedingSyncConfirmingProducer` from task 13; only a sync-only producer reaches the sync confirmation handler, so this file pins that a successful confirmation through that handler raises nothing)
    - **USE COMMAND**: `/tdd:test-first when sends and a call succeed should raise nothing` (and the matching phrase per file)
    - Test should verify: no notification in any case and, in the files that put rows in the outbox, nothing is left outstanding.
    - 🔁 Characterisation — green on first run: each site raises only on a returned exception. RED mutation: invert the check at each site to raise when the helper returns null, with a stand-in exception. The sites are the send and the mark in `Dispatch` and in `DispatchAsync`, the batch send and the per-message mark in `BulkDispatchAsync`, and both confirmation handlers, where the raise sits in the `else` of the mark guard, so both checks are inverted. `CallViaExternalBus` has no helper: switch it to `TryExecuteWithResiliencePipeline` and raise when it returns null. The confirming send in `Dispatch` is on no path of these files; confirm that 14.4's `When_a_confirming_producer_never_raises_a_result_should_raise_nothing` fails under the same inversion. Confirm each test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **14.8 — Every outbox shape gives the same notifications and no extra outbox calls**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-33; new doubles `CallRecordingSyncOutbox` and `CallRecordingAsyncOutbox`, which wrap a single-role outbox interface, and `CallRecordingOutbox<TOutbox>`, which has both roles and stands in for `InMemoryOutbox`, since that class has no virtual members. All three record each call into a shared list. The plain steps run over `InMemoryOutbox` or the Archiving single-role wrappers; the mark-failure steps run over `FailingOutbox` under the same recorder):
      - `When_failures_run_against_in_memory_outbox_should_notify_without_extra_outbox_calls.cs`
      - `When_failures_run_against_an_async_only_outbox_should_notify_without_extra_outbox_calls.cs`
      - `When_failures_run_against_a_sync_only_outbox_should_notify_without_extra_outbox_calls.cs`
    - **USE COMMAND**: `/tdd:test-first when failures run against in memory outbox should notify without extra outbox calls` (and the matching phrase per file)
    - Steps per shape, each run once with notifications off and once on, one mediator per step:
      - `InMemoryOutbox` (11): sync send, async send, batch, sync confirmation, async confirmation, sync mark, async mark, mark after a sync confirmation, mark after an async confirmation, confirming sync send, mark after a batch
      - async-only (7): async send, batch, sync confirmation, async confirmation, async mark, mark after an async confirmation, mark after a batch
      - sync-only (6): sync send, sync confirmation, async confirmation, sync mark, mark after a sync confirmation, confirming sync send
      - Both failed confirmations run in every shape because the confirmation callback is wired by the producer, not the outbox; a mark after a confirmation runs only where the outbox has the matching role.
    - Test should verify: the exact outbox calls of the run with notifications off (retries included), that the run with notifications on makes the same calls, and the exact notifications of that run, for the paths each shape supports.
    - 🔁 Characterisation — green on first run: a raise reads only what the site already holds. RED mutation: read the message by id from the outbox inside the raise, in turn in each of `RaiseBatchSendFailed`, `RaiseSendFailed`, `RaiseConfirmationFailed` and both `RaiseMarkDispatchedFailed` overloads; also at the call sites of the confirming sync send and of the per-message mark after a batch. Confirm that each read, guarded by notifications being on, fails at least one test on the recorded calls, and that an unguarded read at the top of `RaiseSendFailed` fails on the exact calls of the run with notifications off. Not scripted: the `Call` path (no helper, see 14.7), the non-bulk sweep (it shares the `DispatchAsync` call site), and the raises in the confirmation catches (covered at the method level and by 14.6).
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 5: Delivery, the full buffer and shutdown
ADR: steps 5 (close) and 7; sections "How the drop warning stays limited" and "How FR-12 and the close hold"; test groups "Delivery, order, full buffer", "Never blocks, shutdown", "Content and documents" (AC-39); further test 5

- [x] **TEST + IMPLEMENT: 15 — The stream ends cleanly on dispose and honours its token on every item**
  - Depends on: 11
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_the_mediator_is_disposed_with_buffered_notifications_should_deliver_them_and_end_the_stream.cs` (AC-30)
       - **USE COMMAND**: `/tdd:test-first when the mediator is disposed with buffered notifications should deliver them and end the stream`
    2. `When_a_reader_is_cancelled_after_its_first_read_of_a_full_buffer_should_throw_before_the_next_notification.cs` (ADR further test 5)
       - **USE COMMAND**: `/tdd:test-first when a reader is cancelled after its first read of a full buffer should throw before the next notification`
  - Test should verify:
    - `Dispose` returns while a reader is blocked. Once released, the reader gets two notifications and the enumeration ends.
    - A reader that first arrives after `Dispose` reads the same way, and nothing throws.
    - Cancelling after the first item throws `OperationCanceledException` before a second item is taken.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Call the registry's internal `Close` in a `finally` on the `try` around `CloseAll` in `Dispose(bool)`. `Close` is `TryComplete` per channel.
    - Make `ReadAllAsync` its own iterator over `WaitToReadAsync`/`TryRead` that calls `ThrowIfCancellationRequested` before each item.

- [x] **TEST + IMPLEMENT: 16 — A full or closed channel drops and counts**
  - Depends on: 15
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_a_channel_of_capacity_two_receives_three_notifications_should_keep_the_newest_two_and_count_one_dropped.cs` (AC-23)
       - **USE COMMAND**: `/tdd:test-first when a channel of capacity two receives three notifications should keep the newest two and count one dropped`
    2. `When_a_confirmation_fails_after_dispose_should_count_it_dropped_and_log_nothing.cs` (AC-31, second part; join the log collection)
       - **USE COMMAND**: `/tdd:test-first when a confirmation fails after dispose should count it dropped and log nothing`
  - Test should verify:
    - The reader gets n2 then n3, and `DroppedCount` is 1.
    - After `Dispose`, a raise throws nothing, `DroppedCount` goes up by 1, and the feature writes no log entry.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Use `BoundedChannelFullMode.DropOldest`, with the `itemDropped` delegate doing `Interlocked.Increment`.
    - Count a `TryWrite` that returns false as dropped, with no log.
    - Make `DroppedCount` read through `Interlocked.Read`.
    - Once the counter is in, run task 11 test 3 under the mutation "count a kind that is not chosen as dropped", and confirm it fails on `DroppedCount`.
    - Once the counter is in, run test 13.9 under the mutation "when a registry raises, also count a drop on every other registry's channel for the same key", and confirm it fails on the second channel's `DroppedCount`.

- [x] **TEST + IMPLEMENT: 17 — Drops are warned about at most once a minute, and a fault in the feature never reaches the publish path**
  - Depends on: 8, 14, 16
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications" (every file joins `[Collection(StaleMessageLoggingCollection.Name)]`)
  - Test files, in order:
    1. `When_drops_continue_across_the_log_interval_should_warn_once_per_interval.cs` (AC-24; `FakeTimeProvider` at T, T + 59 s and T + 60 s)
       - **USE COMMAND**: `/tdd:test-first when drops continue across the log interval should warn once per interval`
    2. `When_the_drop_warning_logger_throws_should_return_from_each_clear_and_keep_accepting_notifications.cs` (AC-35; `CapturingLoggerProvider.ThrowOnce`)
       - **USE COMMAND**: `/tdd:test-first when the drop warning logger throws should return from each clear and keep accepting notifications`
    3. `When_raising_a_notification_faults_should_log_only_the_exception_type.cs` (AC-39, first part; the fault is inside `Raise`: `CapturingLoggerProvider.ThrowOnce` makes the drop warning throw on a channel of capacity 1, as in test 2, and the test reads the entry `Raise`'s catch writes. Test 2's code may swallow the fault without logging it, so this test is RED on that entry)
       - **USE COMMAND**: `/tdd:test-first when raising a notification faults should log only the exception type`
    4. `When_a_batch_throws_while_its_ids_are_read_should_log_only_the_exception_type_and_return.cs` (AC-39, batch guard; new double `ThrowingIdsBatch`, whose `Ids()` throws on its first enumeration only and returns its ids after that, returned by the batch factory of task 9's `NonConfirmingBulkProducerAsync`, with `CountingOutboxCircuitBreaker` from 14.5 recording the trips, so the first enumeration is the guard's and the untrack loop after it still reads the ids. A producer that does not confirm fails the send without reading `batch.Ids()`. With no guard yet, the fault escapes `BulkDispatchAsync`, so this test is RED on the call returning until this task adds the guard)
       - **USE COMMAND**: `/tdd:test-first when a batch throws while its ids are read should log only the exception type and return`
    5. `When_a_second_mediator_with_another_clock_is_rejected_should_keep_warning_on_the_first_clock.cs` (ADR: `Attach` is atomic; two `FakeTimeProvider`s, capacity 1)
       - **USE COMMAND**: `/tdd:test-first when a second mediator with another clock is rejected should keep warning on the first clock`
    6. `When_the_logger_throws_on_every_channel_entry_should_return_from_each_clear.cs` (NFR-2, AC-35; the arrangement of test 2, with a new `CapturingLoggerProvider.ThrowAlways` that throws on every channel entry, added beside `ThrowOnce` and cleared by `Reset`. Test 3's code logs the fault through the same logger, so this test is RED on the second clear until the fault log has its own guard)
       - **USE COMMAND**: `/tdd:test-first when the logger throws on every channel entry should return from each clear`
    7. `When_the_batch_guards_log_throws_should_return_from_the_batch_call.cs` (NFR-2, AC-39 batch guard; the arrangement of test 4, with `CapturingLoggerProvider.ThrowOnce` matching the batch guard's entry only. Test 4's code logs through the same logger, so this test is RED on the batch call returning until the guard's log has its own guard)
       - **USE COMMAND**: `/tdd:test-first when the batch guard's log throws should return from the batch call`
  - Test 5 is RED if test 1's code stores the clock before the checks of task 8. If it is green on arrival, take it out of this slice and run it as the last item of CHARACTERISE 18, with the RED mutation "store the clock before the checks".
  - Test should verify:
    - Exactly two `Warning` entries, at T and T + 60 s, each naming the key and the dropped count at that time. No such entry when nothing drops.
    - Each clear returns as with the feature off, and a later notification is read.
    - A fault entry names the exception type, has a null `Exception`, and contains no message body.
    - In test 4 the batch call returns, and the counting breaker records a `TripTopic` call for the batch's topic.
    - In test 5, both clocks start at the same instant. A drop at T writes the first `Warning`. A second mediator with the second clock is then rejected. A drop once only the second clock has advanced 60 s writes no new `Warning`, and a drop once the first clock has advanced 60 s writes one.
    - In test 6 each clear returns with no exception. In test 7 the batch call returns, and the counting breaker records a `TripTopic` call for the batch's topic.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `LoggerMessage` entries in `OutboxNotificationChannel`, with the logger from `ApplicationLogging.CreateLogger<OutboxNotificationChannel>()`.
    - Add the `TimeProvider` parameter to `Attach`, which hands the mediator's clock to every channel for the interval and the drop warnings. Test 1 needs it. Store the clock only after both checks of task 8 pass, so a rejected second mediator leaves the first one's clock in place. Test 5 needs it. A channel's clock field is null until `Attach`. Task 31 adds the default.
    - Make the `itemDropped` delegate compare the `TimeProvider` ticks with the next permitted time and claim the slot with `Interlocked.CompareExchange`. The interval is 60 s and the first drop always logs.
    - Catch every exception in `Raise` and swallow it, which is all test 2 needs. Test 3 then makes the catch log the exception type only.
    - Wrap the batch-raise method that task 9 added in its own guard, which catches every exception and logs the exception type only.
    - Give the fault log in `Raise`'s catch, and the batch guard's log, each its own catch that swallows, so a logger that throws again goes no further. Tests 6 and 7 need it.

- [x] **CHARACTERISE: 18 — Born-green tests for delivery, the full buffer and shutdown**
  - Depends on: 11, 15, 16, 17
  - 13 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **18.1 — A confirmation raised while producers are disposed is delivered**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_producer_raises_a_failed_confirmation_from_dispose_should_deliver_it.cs` (AC-31, first part; new double `DisposeRaisingConfirmingProducer`)
    - **USE COMMAND**: `/tdd:test-first when a producer raises a failed confirmation from dispose should deliver it`
    - Test should verify: the notification raised during the mediator's `Dispose` is read.
    - 🔁 Characterisation — green on first run: `Close` runs after `CloseAll`. RED mutation: call `Close` before `CloseAll`. Confirm the test fails on the reader receiving nothing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.2 — The default capacity is 1,024**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_no_capacity_is_set_should_drop_one_after_the_default_capacity.cs` (AC-3, first part; the registry is built with `options: null`)
    - **USE COMMAND**: `/tdd:test-first when no capacity is set should drop one after the default capacity`
    - Test should verify: 1,025 undelivered notifications give `DroppedCount` 1.
    - 🔁 Characterisation — green on first run: options default to `DefaultCapacity`. RED mutation: build channels at `MaxCapacity` when the options are null. Confirm the test fails on `DroppedCount` 0.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.3 — The channel holds at most its capacity, and a notification holds no message**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_thousand_notifications_reach_a_channel_of_ten_should_hold_ten_and_drop_the_rest.cs` (AC-36)
    - **USE COMMAND**: `/tdd:test-first when a thousand notifications reach a channel of ten should hold ten and drop the rest`
    - Test should verify:
      - A later read returns exactly 10, and `DroppedCount` is 990.
      - By reflection, `OutboxNotification` has no member of type `Message` or `MessageBody`.
    - 🔁 Characterisation — green on first run: the buffer is bounded. RED mutation: use `Channel.CreateUnbounded`. Confirm the test fails on the count read.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.4 — Each publication drops on its own**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_two_publications_fill_their_channels_should_count_drops_per_publication.cs` (AC-57, first part)
    - **USE COMMAND**: `/tdd:test-first when two publications fill their channels should count drops per publication`
    - Test should verify:
      - The `invoices` channel holds only `m3`, and the `orders` channel holds one notification.
      - The dropped counts are 1 for `orders` and 0 for `invoices`.
    - 🔁 Characterisation — green on first run: each channel has its own counter. RED mutation: make the dropped counter a `static` field shared by every channel. Confirm the test fails on the `invoices` dropped count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.5 — A read notification is consumed**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_subscriber_reads_again_with_no_further_failure_should_not_receive_the_notification_again.cs` (AC-22)
    - **USE COMMAND**: `/tdd:test-first when a subscriber reads again with no further failure should not receive the notification again`
    - Test should verify: a second bounded read gets nothing, and `m1` is still returned by `OutstandingMessagesAsync`.
    - 🔁 Characterisation — green on first run: `TryRead` removes the item. RED mutation: use `TryPeek` in the iterator. Confirm the test fails on the second read.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.6 — Order follows raising**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_three_messages_fail_in_turn_should_deliver_them_in_that_order.cs` (AC-25)
    - **USE COMMAND**: `/tdd:test-first when three messages fail in turn should deliver them in that order`
    - Test should verify: the reader gets `m1`, `m2`, `m3`.
    - 🔁 Characterisation — green on first run: the channel is first in, first out. RED mutation: yield the buffered items newest first. Confirm the test fails on the order.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.7 — A late subscriber receives what was buffered**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_subscriber_starts_after_two_failures_should_receive_both.cs` (AC-26)
    - **USE COMMAND**: `/tdd:test-first when a subscriber starts after two failures should receive both`
    - Test should verify: both notifications are read.
    - 🔁 Characterisation — green on first run: the buffer holds items until read. RED mutation: drain the buffer when the first `ReadAllAsync` starts. Confirm the test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.8 — A subscriber that throws and ends leaves the channel as if absent**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_subscribers_read_loop_throws_and_ends_should_leave_clears_unaffected.cs` (AC-27)
    - **USE COMMAND**: `/tdd:test-first when a subscriber's read loop throws and ends should leave clears unaffected`
    - Test should verify: a further failed clear returns, and a new reader gets it, with drops as in AC-23.
    - 🔁 Characterisation — green on first run: the iterator holds no state that ends the channel. RED mutation: complete the channel when an enumerator is disposed. Confirm the test fails on the new reader getting nothing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.9 — Raising never blocks on a stuck subscriber**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_thousand_clears_fail_with_a_blocked_subscriber_should_all_return_within_thirty_seconds.cs` (AC-28)
    - **USE COMMAND**: `/tdd:test-first when a thousand clears fail with a blocked subscriber should all return within thirty seconds`
    - Test should verify: with the channel at capacity 1, as AC-28 says, all 1,000 return within 30 s of wall-clock time, and `DroppedCount` is at least 998.
    - 🔁 Characterisation — green on first run: drop-oldest never waits. RED mutation: use `BoundedChannelFullMode.Wait` with a blocking `WriteAsync(...).AsTask().Wait()`. Confirm the test fails on its time bound.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.10 — Subscriber code never runs on the raising thread**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test files (AC-29):
      - `When_a_waiting_subscriber_blocks_after_its_read_should_let_the_clear_return.cs`
      - `When_a_waiting_subscriber_blocks_after_its_read_should_let_a_confirming_producer_regain_control.cs`
    - **USE COMMAND**: `/tdd:test-first when a waiting subscriber blocks after its read should let the clear return` (and the matching phrase for the second file)
    - Test should verify: the clear, or the producer's raising call, returns while the subscriber is still blocked.
    - 🔁 Characterisation — green on first run: `AllowSynchronousContinuations` is false. RED mutation: set it to true. Confirm each test fails on its bounded wait.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.11 — The channel is safe under concurrent raising**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_eight_threads_each_raise_a_thousand_failures_should_deliver_eight_thousand_distinct_ids.cs` (AC-37)
    - **USE COMMAND**: `/tdd:test-first when eight threads each raise a thousand failures should deliver eight thousand distinct ids`
    - Test setup: `Capacity` 8,000, as AC-37 says. The reader starts only after all eight writers have finished.
    - Test should verify: 8,000 distinct ids are read, and `DroppedCount` is 0.
    - 🔁 Characterisation — green on first run: the bounded channel locks its writes. RED mutation: cap the buffer at 4,096 whatever `Capacity` is set to. Because nothing is read until the writers finish, 8,000 raises must drop. Confirm the test fails on the count of distinct ids. The mutation pins the "nothing lost" assertion. The concurrency itself is exercised by the eight writers on every run.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.12 — A notification is available without the clock advancing**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_a_clear_fails_with_a_subscriber_waiting_should_deliver_without_the_clock_advancing.cs` (AC-38)
    - **USE COMMAND**: `/tdd:test-first when a clear fails with a subscriber waiting should deliver without the clock advancing`
    - Test should verify: the notification arrives within 5 s of wall-clock time, with `FakeTimeProvider` never advanced.
    - 🔁 Characterisation — green on first run: the reader wakes on the write. RED mutation: make the iterator poll with `Task.Delay` on the `TimeProvider`. Confirm the test fails on its time bound.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **18.13 — Two readers of one channel compete, and neither is rejected**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxNotifications"
    - Test file: `When_two_readers_read_one_channel_should_deliver_each_notification_to_one_of_them.cs` (P-5)
    - **USE COMMAND**: `/tdd:test-first when two readers read one channel should deliver each notification to one of them`
    - Test should verify: with two readers on `orders` and three failures, the readers receive three notifications between them, each id once, and neither read throws.
    - 🔁 Characterisation — green on first run: the buffer allows several readers. RED mutation: make `ReadAllAsync` throw `InvalidOperationException` while another enumeration of the channel is active. Confirm the test fails on the second reader throwing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 6: Max age on the sweep and in `InMemoryOutbox`
ADR: steps 8, 9 and 10; Key Components `Publication.MaxAge` and `OutboxMaxAges`; test group "Max age on the sweep"; further test 8

- [x] **TEST + IMPLEMENT: 19 — Max ages are grouped per topic, smallest first, and non-positive ages mean no limit**
  - Depends on: none
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
  - Test files, in order:
    1. `When_two_publications_on_a_topic_set_max_ages_should_take_the_smallest.cs` (FR-17)
       - **USE COMMAND**: `/tdd:test-first when two publications on a topic set max ages should take the smallest`
    2. `When_max_ages_are_null_zero_or_negative_should_be_empty.cs` (FR-17)
       - **USE COMMAND**: `/tdd:test-first when max ages are null zero or negative should be empty`
  - Test should verify:
    - `OutboxMaxAges.From` gives one entry per `Publication.Topic`, with the smallest positive age.
    - Null, zero and negative ages give `IsEmpty`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `TimeSpan? MaxAge` beside `StaleMessageAge` in `Publication`.
    - Add `OutboxMaxAges` with:
      - `ExcludeExpiredArgsKey` and `OnlyExpiredArgsKey`;
      - `From`, `ByTopic` and `IsEmpty`.
    - Group as `TimedOutboxStaleMessageMonitor.BuildTopicAges` does.

- [x] **TEST + IMPLEMENT: 20 — A sweep leaves out messages past their topic's max age**
  - Depends on: 19, 7
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
  - Test files, in order:
    1. `When_a_sweep_runs_after_a_messages_max_age_should_not_send_it_and_keep_counting_it_outstanding.cs` (AC-46: `useBulk` false at 12:10:01, then 12:10:06)
       - **USE COMMAND**: `/tdd:test-first when a sweep runs after a message's max age should not send it and keep counting it outstanding`
    2. `When_a_message_is_written_late_with_an_old_stamp_should_expire_by_its_stamp.cs` (FR-17)
       - **USE COMMAND**: `/tdd:test-first when a message is written late with an old stamp should expire by its stamp`
    3. `When_a_sweep_runs_without_a_registry_after_a_messages_max_age_should_not_send_it.cs` (FR-17, with the feature off)
       - **USE COMMAND**: `/tdd:test-first when a sweep runs without a registry after a message's max age should not send it`
  - Test 2 is RED if test 1's code filters on the time the outbox wrote the entry. Test 2 drives the filter on `MessageHeader.TimeStamp`. If it is green on arrival, take it out of this slice and run it with any other fallback from tasks 20 and 21 as the last items of CHARACTERISE 22, in slice order, with the RED mutation "filter on the time the outbox wrote the entry".
  - Test 3 is RED if test 1's code reads the ages only when a registry is given. If it is green on arrival, take it out of this slice and run it with any other fallback from tasks 20 and 21 as the last items of CHARACTERISE 22, in slice order, with the RED mutation "read the ages only when a registry is given".
  - Test should verify:
    - `m1` is not sent, is still undispatched, and raises no notification.
    - The 12:10:06 sweep again does not send it, and the outbox's outstanding count still includes it.
    - Expiry follows `MessageHeader.TimeStamp`, not the time of the write.
    - With no registry, `m1` is still left out of the sweep.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Have the mediator read `OutboxMaxAges.From` once, at construction, whether or not a registry is given, which test 3 needs.
    - In `BackgroundDispatchUsingAsync`, when the ages are not empty, copy `args` and add `ExcludeExpiredArgsKey` before the `OutstandingMessagesAsync` fetch.
    - In `InMemoryOutbox.OutstandingMessages`, read the key and filter on `MessageHeader.TimeStamp < now − age`, strictly, and not on the time of the write, which test 2 needs. The async method keeps delegating to the sync one.

- [x] **TEST + IMPLEMENT: 21 — `InMemoryOutbox` returns only one topic's expired messages on request**
  - Depends on: 20
  - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
  - Test files, in order:
    1. `When_in_memory_outbox_is_asked_for_only_expired_messages_should_return_only_that_topics_expired_messages.cs` (FR-19)
       - **USE COMMAND**: `/tdd:test-first when in memory outbox is asked for only expired messages should return only that topic's expired messages`
    2. `When_in_memory_outbox_is_asked_for_only_expired_messages_of_two_topics_should_throw.cs`
       - **USE COMMAND**: `/tdd:test-first when in memory outbox is asked for only expired messages of two topics should throw`
    3. `When_in_memory_outbox_is_asked_for_only_expired_messages_with_a_huge_age_should_return_an_empty_page.cs`
       - **USE COMMAND**: `/tdd:test-first when in memory outbox is asked for only expired messages with a huge age should return an empty page`
    4. `When_in_memory_outbox_excludes_expired_messages_with_a_huge_age_should_add_no_bound_and_not_throw.cs`
       - **USE COMMAND**: `/tdd:test-first when in memory outbox excludes expired messages with a huge age should add no bound and not throw`
  - Test 4 is RED if test 3's code guards only the only-expired path. Test 4 drives the guard on the exclude path. If it is green on arrival, take it out of this slice and run it with any other fallback from tasks 20 and 21 as the last items of CHARACTERISE 22, in slice order, with the RED mutation "drop the guard from the exclude path only".
  - Test should verify:
    - Only expired messages of the named topic come back.
    - More than one topic under `OnlyExpiredArgsKey` throws `ArgumentException`.
    - An age whose cutoff falls before `DateTimeOffset.MinValue` gives an empty page for only-expired, and no bound and no exception for exclude.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Read `OnlyExpiredArgsKey` beside the exclude key in `InMemoryOutbox.OutstandingMessages`.
    - Compute the cutoff with a guard against underflow. The guard covers both keys, which test 4 needs.

- [x] **CHARACTERISE: 22 — Born-green tests for max age on the sweep and in `InMemoryOutbox`**
  - Depends on: 1, 14, 19, 20, 21
  - 13 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **22.1 — A message exactly at its max age is still sent**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_sweep_runs_exactly_at_a_messages_max_age_should_send_it.cs` (AC-46, first part)
    - **USE COMMAND**: `/tdd:test-first when a sweep runs exactly at a message's max age should send it`
    - Test should verify: at 12:10:00, `m1` is sent.
    - 🔁 Characterisation — green on first run: the comparison is strict. RED mutation: use `<=`. Confirm the test fails on `m1` not sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.2 — A bulk sweep leaves out expired messages too**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_bulk_sweep_runs_after_a_messages_max_age_should_not_send_it.cs` (AC-46, `useBulk` true)
    - **USE COMMAND**: `/tdd:test-first when a bulk sweep runs after a message's max age should not send it`
    - Test should verify: `m1` is not sent and is still undispatched.
    - 🔁 Characterisation — green on first run: the key is added before the shared fetch. RED mutation: add the key only on the non-bulk path. Confirm the test fails on `m1` sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.3 — An expired backlog does not hide an unexpired message from the page**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_an_expired_backlog_fills_a_sweep_page_should_still_send_the_unexpired_message.cs` (AC-56, `InMemoryOutbox`)
    - **USE COMMAND**: `/tdd:test-first when an expired backlog fills a sweep page should still send the unexpired message`
    - Test should verify: with batch size 10, `m1` is sent and none of the 20 expired messages is.
    - 🔁 Characterisation — green on first run: the store filters before paging (D-22). RED mutation: filter the page in memory after the store returns it. Confirm the test fails on `m1` not sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.4 — A topic uses the smallest age of its publications**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_typed_publications_on_a_topic_have_different_max_ages_should_apply_the_smallest_to_both.cs` (AC-47, first part)
    - **USE COMMAND**: `/tdd:test-first when typed publications on a topic have different max ages should apply the smallest to both`
    - Test should verify: at 12:10:01, neither `m1` (type `A`) nor `m2` (type `B`) is sent.
    - 🔁 Characterisation — green on first run: ages are grouped by topic. RED mutation: key ages per publication key (topic and type). Confirm the test fails on `m2` sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.5 — A mapper's new topic decides the max age**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_mapper_moves_a_message_to_a_topic_with_no_max_age_should_still_sweep_it.cs` (AC-47, second part, sweep)
    - **USE COMMAND**: `/tdd:test-first when a mapper moves a message to a topic with no max age should still sweep it`
    - Test should verify: `m3` on `orders.eu` is sent through the producer of `orders`.
    - 🔁 Characterisation — green on first run: ages apply by stored topic. RED mutation: apply ages by `Message.ProducerLookupTopic()`. Confirm the test fails on `m3` not sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.6 — An explicit clear sends whatever the age**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test files: `When_clearing_an_expired_message_explicitly_should_send_it.cs` and `When_clearing_an_expired_message_explicitly_async_should_send_it.cs` (AC-48)
    - **USE COMMAND**: `/tdd:test-first when clearing an expired message explicitly should send it` (once per file)
    - Test should verify: at 12:10:01, `m1` is sent each time.
    - 🔁 Characterisation — green on first run: only the sweep adds the key. RED mutation: filter expired ids out in the explicit clear. Confirm each test fails on `m1` not sent.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.7 — A sweep leaves the caller's arguments unchanged**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_sweep_is_given_caller_args_should_leave_the_callers_dictionary_unchanged.cs` (ADR further test 8)
    - **USE COMMAND**: `/tdd:test-first when a sweep is given caller args should leave the caller's dictionary unchanged`
    - Test should verify: the caller's dictionary has the same keys and values after the sweep.
    - 🔁 Characterisation — green on first run: the sweep copies `args`. RED mutation: add the key to the caller's dictionary in place. Confirm the test fails on the extra key.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.8 — A replayed causation message keeps its stamp, so an old one is left out of sweeps**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_causation_replay_restores_a_message_older_than_its_max_age_should_leave_it_out_of_the_sweep.cs` (release-notes behaviour line; `InMemoryOutbox` implements `IAmACausationTrackingOutbox`)
    - **USE COMMAND**: `/tdd:test-first when a causation replay restores a message older than its max age should leave it out of the sweep`
    - Test should verify: after `ReplayCausation`, the replayed message keeps its `MessageHeader.TimeStamp`, and the sweep does not send it.
    - 🔁 Characterisation — green on first run: replay does not touch the stamp. RED mutation: in `InMemoryOutbox.ReplayCausation`, replace the replayed entry with a new `OutboxEntry` over a message whose header has `TimeStamp = now`, keeping the entry's `WriteTime`. The header is `init`-only, so it cannot be assigned. Confirm the test fails on the stamp assertion.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.9 — A max age of zero changes nothing on the publish path**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_max_age_of_zero_is_set_should_make_identical_breaker_and_meter_calls.cs` (AC-20, last part; join the log collection)
    - **USE COMMAND**: `/tdd:test-first when a max age of zero is set should make identical breaker and meter calls`
    - Test should verify: the breaker and meter comparison of task 14.5, with a zero age on every publication of the script. The runs of 14.5 that send through the async paths (async send, batch, async mark and success) run as sweeps with a `minimumAge` of zero: the batch run as a bulk sweep, the others as non-bulk sweeps. The failed sync send and the failed sync mark stay an explicit `ClearOutbox`, because there is no sync sweep and a max age never applies to an explicit clear (22.6). The two failed confirmations raise their result straight from the producer, with no send, so they run as in 14.5. The outbox is an `InMemoryOutbox` on the same `FakeTimeProvider` as the mediator, and each message carries an explicit `MessageHeader.TimeStamp` one second before its now, because the header defaults to `UtcNow`.
    - 🔁 Characterisation — green on first run: only positive ages count. RED mutation: count any age with `HasValue`. The sweeps then skip the stamped messages as expired. Confirm the test fails on the breaker and meter calls of the zero-age run differing from those of a run with no max age.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.10 — Max ages built from null publications throw**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_max_ages_are_built_from_null_publications_should_throw.cs`
    - **USE COMMAND**: `/tdd:test-first when max ages are built from null publications should throw`
    - Test should verify: null publications throw `ArgumentNullException`.
    - 🔁 Characterisation — green on first run: the grouping of task 19, modelled on `BuildTopicAges`, starts with a LINQ `Where`, which already throws `ArgumentNullException` for a null source. RED mutation: skip a null publications argument and return an empty `OutboxMaxAges`. Confirm the test fails on nothing being thrown.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.11 — A publication with no limit does not lift its topic's age**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_topic_mixes_a_positive_max_age_with_no_limit_should_keep_the_positive_age.cs` (FR-17)
    - **USE COMMAND**: `/tdd:test-first when a topic mixes a positive max age with no limit should keep the positive age`
    - Test should verify: with three publications on `orders`, whose `MaxAge` is 10 minutes, zero and null, `ByTopic` holds `orders` at 10 minutes and `IsEmpty` is false.
    - 🔁 Characterisation — green on first run: the grouping of task 19 drops ages that are not positive before it takes the smallest. Three RED mutations, applied one at a time. Under the first two, confirm the test fails on `orders` missing from `ByTopic`: take the smallest of the ages that have a value, then drop a topic whose smallest age is not positive; and drop a topic when any of its publications has a null `MaxAge`. Under the third, make `IsEmpty` always true, and confirm the test fails on `IsEmpty`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.12 — A publication with an empty topic sets no max age**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_a_publication_with_an_empty_topic_sets_a_max_age_should_leave_it_out.cs` (FR-17)
    - **USE COMMAND**: `/tdd:test-first when a publication with an empty topic sets a max age should leave it out`
    - Test should verify: with a publication on `RoutingKey.Empty` whose `MaxAge` is 5 minutes and one on `orders` at 10 minutes, `ByTopic` holds only `orders` at 10 minutes.
    - 🔁 Characterisation — green on first run: the grouping of task 19, modelled on `BuildTopicAges`, skips a publication whose topic is null or empty. RED mutation: drop the topic check. Confirm the test fails on the extra entry for the empty topic in `ByTopic`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **22.13 — Only-expired messages follow their stamp, not the time of the write**
    - Test location: "tests/Paramore.Brighter.Core.Tests/OutboxMaxAge"
    - Test file: `When_in_memory_outbox_is_asked_for_only_expired_messages_written_late_should_return_them_by_their_stamp.cs` (FR-19)
    - **USE COMMAND**: `/tdd:test-first when in memory outbox is asked for only expired messages written late should return them by their stamp`
    - Test should verify: with `orders` at a max age of 10 minutes and the clock at 12:10:01, `m1`, stamped 12:00:00 and written at 12:10:01, comes back from `OutstandingMessages` with a `dispatchedSince` of zero, as the archiver passes, under `OnlyExpiredArgsKey`.
    - 🔁 Characterisation — green on first run: the code of task 21 reads `OnlyExpiredArgsKey` through the same check on `MessageHeader.TimeStamp` as the exclude key, but the only task 21 test that gets messages back under that key writes each one at its stamp, so the tests pass whichever time the only-expired path reads. RED mutation: filter the only-expired path on the time the outbox wrote the entry. Confirm the test fails on `m1` missing from the page.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 7: Store queries
ADR: steps 11, 12 and 13; Key Component `IRelationalDatabaseOutboxExpiryQueries`; test group "Store queries"; P-7; FR-18 departure on DynamoDB

- [x] **GENERATE: 23 — Two outbox templates for the max-age bounds, seen failing on every store**
  - Depends on: 21
  - GENERATED TEST — do NOT use `/tdd:test-first`.
  - This is the first task that touches a real backend:
    - every store suite runs against its real backend in Docker, through the repository's compose files (`docker-compose-mssql.yaml`, `-mysql`, `-postgres`, `-mongodb`, `-dynamodb`, `-spanner`);
    - Sqlite runs on a local file;
    - Firestore runs against the Firestore emulator, through `FIRESTORE_EMULATOR_HOST`. `gcp-ci` skips pull requests from forks, `gcp-emulator-ci` does not run the Firestore tests, and the author has no credentials for the GCP project the CI uses. The emulator needs no composite index, so it proves the query logic and not the index.
  - Before the templates, merge `origin/master` into this branch with the default merge message, then run the full suite. On a conflict, stop and ask. Master has since changed the generated-tree audit (`CanonicalSuitePresence`), the OutstandingCount template and the Firestore test configuration, and this task regenerates and audits.
  - This task departs from the GENERATE prompt of `/spec:implement`, which asks whether the generated tests pass. Here they are committed failing. Do not run it under `/spec:ralph-implement`.
  - Template location: `tools/Paramore.Brighter.Test.Generator/Templates/Outbox/Sync` and `Async`, beside `When_Retrieving_Outstanding_Messages_It_Should_Filter_By_Age`
  - Template files (they follow the generator's existing naming):
    - `When_Retrieving_Outstanding_Messages_It_Should_Exclude_Expired_Messages.cs.liquid` and `_Async.cs.liquid` (FR-18, AC-56)
    - `When_Retrieving_Outstanding_Messages_For_Expiry_It_Should_Return_Only_A_Topics_Expired_Messages.cs.liquid` and `_Async.cs.liquid` (FR-19, AC-50)
  - Cases each template holds:
    - Two topics of different ages. An expired backlog on one must not hide the other's unexpired message from a page (AC-56).
    - A huge age.
    - In the only-expired template, two topics under `OnlyExpiredArgsKey` throw `ArgumentException` (ADR, `OnlyExpiredArgsKey` row).
    - In the exclude template, with `"Topic"`, every topic seeded for the case has a max age shorter than the minimum age, and its messages are older than the minimum age. The page holds none of the case's messages, and nothing throws. On DynamoDB the cutoff is then not earlier than now minus the minimum age, so the store must answer without a query (ADR, DynamoDB per-topic path).
    - An expired message whose partition key hashes to a negative shard at the default three shards.
    - The only-expired template passes `"Topic"` as the archiver does. The exclude template has a case with `"Topic"`, so DynamoDB and MongoDb run their per-topic path.
    - Stamps are relative to the time the test runs, with the criteria's intervals.
  - Then:
    - Build the generator and regenerate from each test-project directory, or run `./generate-test.sh`.
    - Check the base classes in `tests/Paramore.Brighter.Base.Test/Outbox/OutboxTest.cs` and `OutboxAsyncTest.cs`.
    - Keep the generated-tree audit green.
    - For Firestore, start the emulator from the `gcr.io/google.com/cloudsdktool/cloud-sdk:emulators` image, as spec 0038 did (`docker run --rm -d --name firestore-emulator -p 8080:8080 gcr.io/google.com/cloudsdktool/cloud-sdk:emulators gcloud emulators firestore start --host-port=0.0.0.0:8080`), and set `FIRESTORE_EMULATOR_HOST=localhost:8080` and `GOOGLE_CLOUD_PROJECT=brighter-tests` in the shell that runs `dotnet test`. Run the Gcp project with `-f net10.0`, the framework `gcp-ci` uses. If the emulator rejects the database `brighter-firestore-database`, stop and ask. For the Spanner suites, start `docker compose -f docker-compose-spanner.yaml up -d --wait` and set `SPANNER_EMULATOR_HOST=localhost:9010`. Stop both afterwards with `docker stop firestore-emulator` and `docker compose -f docker-compose-spanner.yaml down`.
    - Run each store suite. Every new generated test fails because no store reads the keys yet. Each template holds one test method that asserts all its cases together, as the existing Sync and Async outbox templates do, so the huge-age case of the exclude template cannot pass alone.
    - Commit the templates and the regenerated files as `test:`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once the generated tests are seen failing, before committing them** *(fires in the `review-before` gear, which is the default)*

- [x] **TEST + IMPLEMENT: 24 — Relational outboxes compose the expiry role, and Sqlite applies it**
  - Depends on: 23
  - Runs against: Sqlite on a local file.
  - Test location: "tests/Paramore.Brighter.Extensions.Tests/Outbox" for the hand-written tests (test 1 reuses `StubSqlOutbox` and `StubRelationDatabaseOutboxQueries` from `TestDoubles`; the stub queries lack the role. Test 2 adds two doubles to `TestDoubles`, one class per file: a connection provider that counts its `GetConnection` calls and then throws, and queries without the role whose `PagedOutstandingCommand` is SQL text with `{1}`. `StubRelationDatabaseOutboxQueries` stays as it is)
  - Test files, in order:
    1. `When_a_relational_dialect_lacks_the_expiry_role_should_throw_not_supported_for_an_expiry_key.cs` (release-notes behaviour line, third-party dialect)
       - **USE COMMAND**: `/tdd:test-first when a relational dialect lacks the expiry role should throw not supported for an expiry key`
    2. `When_a_relational_dialect_lacks_the_expiry_role_should_read_the_store_without_an_expiry_key.cs` (release-notes behaviour line, "once a max age is set")
       - **USE COMMAND**: `/tdd:test-first when a relational dialect lacks the expiry role should read the store without an expiry key`
       - 🔁 Characterisation — green on first run: test 1's code checks the role only when `args` carries an expiry key, and no other test holds that, because every dialect in the repository has the role after tasks 24 and 25. RED mutation: check the role without looking at the keys. Confirm the test fails because the store is never asked, revert the mutation, and confirm green.
       - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed under the mutation, before committing** *(fires in the `review-before` gear, which is the default)*
    3. Sqlite generated files from task 23, in `tests/Paramore.Brighter.Sqlite.Tests/Outbox/Binary` and `Text` (AC-50, AC-56). GENERATED, so no `/tdd:test-first`; RED was seen in task 23.
  - Test should verify:
    - With either key and no role, `OutstandingMessages` and `OutstandingMessagesAsync` throw `NotSupportedException` before touching the store.
    - With `args` that carry no expiry key, a dialect without the role reads the store on both paths, as before.
    - The generated Sqlite tests pass.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `IRelationalDatabaseOutboxExpiryQueries` (`ExpiredMessageFragment`, `EarliestTimestamp`), following `IRelationalDatabaseOutboxTopicCountQueries`.
    - In `RelationDatabaseOutbox`, compose the fragments next to `GeneratePagedOutstandingCommandInStatementAndAddParameters`, into the same `{1}` slot:
      - join with OR as `AND NOT(...)` for exclude and `AND (...)` for only-expired, NULL-safe;
      - take the cutoff from `DateTimeOffset.UtcNow`, as `CreatePagedOutstandingParameters` does;
      - create the cutoff with `CreateSqlParameter(name, DbType.DateTimeOffset, cutoff)` and the topic with `DbType.String`;
      - a cutoff before `EarliestTimestamp` adds no fragment for exclude and gives an empty page for only-expired;
      - with no fragments the command gains no clause;
      - throw `ArgumentException` when `OnlyExpiredArgsKey` holds more than one topic, after the role check.
    - Throw `NotSupportedException` without the role, as `GetOutstandingMessageCountsByTopicAsync` does. Check the role at the top of `OutstandingMessages` and `OutstandingMessagesAsync`, before `ReadFromStore`, so the stub's connection provider and `CreateSqlParameter` are never called. Check it only when `args` carries either expiry key (the ADR's "given a bound"), so callers without a key are unchanged.
    - Implement the role in `SqliteQueries`.

- [x] **TEST + IMPLEMENT: 25 — MsSql, MySql, PostgreSql and Spanner apply the expiry role**
  - Depends on: 24
  - Runs against: the real backends in Docker (`docker-compose-mssql.yaml`, `docker-compose-mysql.yaml`, `docker-compose-postgres.yaml`, `docker-compose-spanner.yaml`).
  - Test location: "tests/Paramore.Brighter.MSSQL.Tests/Outbox" and "tests/Paramore.Brighter.MySQL.Tests/Outbox" for the hand-written tests, beside each dialect's `When_<dialect>_counts_by_topic_should_match_the_topic_exactly`, set up as that test is, each with its own table
  - Test files, in order:
    1. The generated files from task 23 (AC-50, AC-56) in:
       - `tests/Paramore.Brighter.MSSQL.Tests/Outbox/Binary` and `Text`;
       - `tests/Paramore.Brighter.MySQL.Tests/Outbox/Binary` and `Text`;
       - `tests/Paramore.Brighter.PostgresSQL.Tests/Outbox/Binary` and `Text`;
       - `tests/Paramore.Brighter.Gcp.Tests/Outbox/SpannerBinary` and `SpannerText`.

       GENERATED, so no `/tdd:test-first`; RED was seen in task 23. Make them pass one dialect at a time, MsSql first. Their topics differ in more than case, so they pass with a plain `=` on the topic.
    2. `When_mssql_reads_only_a_topics_expired_messages_should_match_the_topic_exactly.cs` (the topic matches exactly, as `RoutingKey` equality does)
       - **USE COMMAND**: `/tdd:test-first when mssql reads only a topics expired messages should match the topic exactly`
    3. `When_mysql_reads_only_a_topics_expired_messages_should_match_the_topic_exactly.cs` (the topic matches exactly, as `RoutingKey` equality does)
       - **USE COMMAND**: `/tdd:test-first when mysql reads only a topics expired messages should match the topic exactly`

    Each hand-written test is written once its dialect's fragment, with a plain `=` on the topic, makes the generated files pass. It fails at that point, because the default collation of each Docker backend ignores case.
  - Test should verify:
    - Every generated test passes on each dialect.
    - With an expired message on `orders` and one on `Orders`, reading only the expired messages of `orders` returns only the first, on MsSql and on MySql.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Implement `IRelationalDatabaseOutboxExpiryQueries` in `MsSqlQueries`, `MySqlQueries`, `PostgreSqlQueries` and `SpannerQueries`.
    - In MsSql compare the topic with `COLLATE Latin1_General_100_BIN2`, and in MySql with `CAST(... AS BINARY)`, as each dialect's outstanding count by topic does. PostgreSql and Spanner compare text exactly already.
    - MsSql's paged command holds `{1}` twice, so its fragment appears twice and one cutoff parameter serves both.

- [x] **TEST + IMPLEMENT: 26 — DynamoDB and DynamoDB.V4 apply both bounds**
  - Depends on: 23
  - Runs against: DynamoDB Local in Docker (`docker-compose-dynamodb.yaml`).
  - Test location: "tests/Paramore.Brighter.DynamoDB.Tests/Outbox" and "tests/Paramore.Brighter.DynamoDB.V4.Tests/Outbox" for the hand-written tests, beside each package's `When_a_topic_message_hashes_to_a_negative_shard_should_count_it`, set up as that test is, each with its own table and a `FakeTimeProvider`
  - Test files, in order:
    1. The generated files from task 23 in `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/Generated` and the matching folder of `tests/Paramore.Brighter.DynamoDB.V4.Tests` (AC-50, AC-56, the negative-shard case). GENERATED, so no `/tdd:test-first`; RED was seen in task 23. They pass `"Topic"` whenever they ask for only the expired messages, and no message is stamped exactly at a cutoff.
    2. `When_dynamodb_reads_only_expired_messages_without_a_topic_arg_should_return_those_before_the_cutoff.cs` in `tests/Paramore.Brighter.DynamoDB.Tests/Outbox` (without `"Topic"`, the read uses the topic of `OnlyExpiredArgsKey`; the cutoff stays strict)
       - **USE COMMAND**: `/tdd:test-first when dynamodb reads only expired messages without a topic arg should return those before the cutoff`
    3. `When_dynamodb_reads_only_expired_messages_without_a_topic_arg_should_return_those_before_the_cutoff.cs` in `tests/Paramore.Brighter.DynamoDB.V4.Tests/Outbox` (the same on DynamoDB.V4)
       - **USE COMMAND**: `/tdd:test-first when dynamodb reads only expired messages without a topic arg should return those before the cutoff`
    4. `When_dynamodb_reads_only_expired_messages_with_no_topic_should_return_an_empty_page.cs` in `tests/Paramore.Brighter.DynamoDB.Tests/Outbox` (an `OnlyExpiredArgsKey` value that holds no topic, without `"Topic"`, gives an empty page, as on the relational stores and `InMemoryOutbox`)
       - **USE COMMAND**: `/tdd:test-first when dynamodb reads only expired messages with no topic should return an empty page`
    5. `When_dynamodb_reads_only_expired_messages_with_no_topic_should_return_an_empty_page.cs` in `tests/Paramore.Brighter.DynamoDB.V4.Tests/Outbox` (the same on DynamoDB.V4)
       - **USE COMMAND**: `/tdd:test-first when dynamodb reads only expired messages with no topic should return an empty page`

    Each hand-written test is written once the generated files pass on its package. Tests 2 and 3 fail at that point, because without `"Topic"` the read takes the scan. Once the read takes the key's topic, they still fail until the upper bound sits one tick below the cutoff, because `BETWEEN` includes both ends. Tests 4 and 5 are written once tests 2 and 3 pass. They fail at that point, because a key with no topic leaves the read without a topic, so it still takes the scan and returns every outstanding message.
  - Test should verify:
    - Every generated test passes on both packages. The existing `When_retrieving_outstanding_messages_should_exclude_tripped_topics` stays green.
    - With `OnlyExpiredArgsKey` and no `"Topic"`, a message stamped one tick before the cutoff is returned and one stamped exactly at the cutoff is not, on both packages.
    - With an `OnlyExpiredArgsKey` value that holds no topic and no `"Topic"`, the page is empty on both packages.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Read both keys beside the `"Topic"` read in `OutstandingMessagesAsync` of each `DynamoDbOutbox`.
    - On the per-topic path (`OutstandingMessagesForTopicAsync`), put the bound in the key condition: a `BETWEEN` beside `KeyTopicOutstandingCreatedTimeExpression`, from the cutoff to one tick below now minus the minimum age, so the upper bound stays strict. With `OnlyExpiredArgsKey` the upper bound is one tick below the cutoff.
    - With `OnlyExpiredArgsKey`, read the shards from `-(NumberOfShards - 1)`.
    - With `OnlyExpiredArgsKey` and no `"Topic"`, take the per-topic path with the key's topic. When the key holds no topic, return an empty page without a query.
    - Throw `ArgumentException` when `OnlyExpiredArgsKey` holds more than one topic.
    - With `ExcludeExpiredArgsKey` on the per-topic path, when the cutoff is not earlier than now minus the minimum age, return an empty page for the topic without a query.
    - On the scan (`ScanOutstandingIndexSegmentForMessages`), apply the bound in the same `Where` as the tripped-topic filter. The short page while a topic is tripped is the accepted departure from FR-18.

- [x] **TEST + IMPLEMENT: 27 — MongoDb applies both bounds**
  - Depends on: 23
  - Runs against: MongoDb in Docker (`docker-compose-mongodb.yaml`).
  - Test location: "tests/Paramore.Brighter.MongoDb.Tests/Outbox" for the hand-written test, beside `When_counting_outstanding_messages_should_count_on_the_server`, with its own collection and a `FakeTimeProvider` whose local time zone is behind UTC
  - Test files, in order:
    1. The generated files from task 23 in `tests/Paramore.Brighter.MongoDb.Tests/Outbox/Generated` (AC-50, AC-56). GENERATED, so no `/tdd:test-first`; RED was seen in task 23.
    2. `When_mongodb_reads_only_expired_messages_behind_utc_with_an_age_near_the_limit_should_return_an_empty_page.cs` in `tests/Paramore.Brighter.MongoDb.Tests/Outbox` (with the local time zone behind UTC, a max age whose cutoff falls just after `DateTimeOffset.MinValue` gives an empty page)
       - **USE COMMAND**: `/tdd:test-first when mongodb reads only expired messages behind utc with an age near the limit should return an empty page`

    The hand-written test is written once the generated files pass. It fails at that point, because the cutoff is the local time minus the age, and behind UTC that falls before `DateTimeOffset.MinValue`, so the read throws `ArgumentOutOfRangeException`.
  - Test should verify:
    - Every generated test passes, sync and async.
    - With the local time zone behind UTC, reading only the expired messages with a max age a minute short of now minus `DateTimeOffset.MinValue` returns an empty page.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: read both keys beside the `"Topic"` read in `OutstandingMessages` and `OutstandingMessagesAsync` of `MongoDbOutbox`, add the bound to the server-side filter, and throw `ArgumentException` when `OnlyExpiredArgsKey` holds more than one topic. Take the cutoff from the same `TimeProvider` reading as the minimum age, in UTC.

- [x] **PROJECT: 28 — The gcp-ci job creates the Firestore composite index**
  - Depends on: 29, and PR #4790, the separate `ci:` pull request that adds the step "Create the Firestore indexes the tests need" to `gcp-ci`
  - Brighter has no box provisioning for Firestore, so the index is created by the CI job that runs the Firestore tests.
  - In that step of `.github/workflows/ci.yml`, add a `create_index` call for collection group `outbox` in database `brighter-firestore-database`, with the fields of the query task 29 built. The expected fields are `IsDispatched` ascending, `Topic` ascending and `TimeStamp` descending, matching the store's existing order by `TimeStamp`.
  - While that pull request is open, skip this task and go on with task 30. Come back when it has merged, and merge `origin/master` into this branch before this task starts.
  - Commit it as `ci:`.
  - If the `ci:` pull request is declined, or is still open when task 36 is done, this task does not wait for it. It asks the maintainer to create the index by hand in the GCP project the CI uses, with the same fields, and commits nothing. Its box is then ticked in a `docs:` commit, with a note that the index was requested by hand. If PR #4790 merges later, add the call in this PR while it is open, or else in a follow-up `ci:` pull request, and say so on this PR.
  - Mitigates: the only-expired query failing in CI for a missing index, and not for a defect.

- [x] **TEST + IMPLEMENT: 29 — Firestore applies both bounds**
  - Depends on: 23
  - Needed by: 28
  - Runs against: the Firestore emulator, started as in task 23. This task is done when the generated tests pass there, and the header's filter for Firestore ends. `gcp-ci` skips pull requests from forks and the emulator needs no composite index, so the index is proven by the first `gcp-ci` run on master after the merge, which task 37's PR checklist tracks. It is not this task's done criterion.
  - Test files: the generated files from task 23 in `tests/Paramore.Brighter.Gcp.Tests/Outbox/Firestore` (AC-50, AC-56). GENERATED, so no `/tdd:test-first`; RED was seen in task 23.
  - Test should verify: every generated test passes.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - In `FirestoreOutbox.OutstandingMessagesAsync`, query by topic and stamp for `OnlyExpiredArgsKey`, and throw `ArgumentException` when it holds more than one topic.
    - For `ExcludeExpiredArgsKey`, filter the page in memory and read further pages until it is full or the store is exhausted (P-7 as changed).

- [x] **GENERATE: 29A — The exclude template's cases that read every topic ignore what other tests leave in a shared store**
  - Depends on: 24, 25, 26, 27 and 29, because the regenerated tests must pass on every store.
  - GENERATED TEST — do NOT use `/tdd:test-first`. It is numbered 29A so that the tasks after it keep their numbers.
  - Why: the first two cases of `When_Retrieving_Outstanding_Messages_It_Should_Exclude_Expired_Messages` (sync and async) read every topic. The first asks for a page of 6, newest first on Firestore. Firestore and DynamoDB keep every test's messages in one fixed collection or table, and the generated `CausationTrackingOutboxTests` leave outstanding messages there, because they call `DeleteStore([])`. Once those messages are older than the case's minimum age and newer than its oldest message, they fill the page and the case fails. Task 29 saw this on the Firestore emulator, and task 26 on DynamoDB Local. `gcp-ci` runs against a Firestore database that keeps its data between runs.
  - Template change, in `When_Retrieving_Outstanding_Messages_It_Should_Exclude_Expired_Messages.cs.liquid` and `_Async.cs.liquid`, in those two cases only: the minimum age becomes 3650 days, and every stamp of the two cases moves back by the same 3650 days, so the intervals between them stay the criteria's. The first case's max ages move back with them. The second case's max ages, `TimeSpan.MaxValue` and a thousand years, stay as they are, since both already reach past every stamp. A message another test left is younger than the minimum age, so it cannot enter the page. The two cases that pass `"Topic"` do not change.
  - RED for this task: on a store that holds leftovers, the old cases fail and the new ones pass. On the Firestore emulator, run the generated causation tests, wait more than a minute, then run the exclude tests before and after the template change.
  - Then regenerate as task 23 did, keep the generated-tree audit green, run each store suite on net10.0 and net9.0, and commit the templates and the regenerated files as `test:`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once the changed cases are seen failing and passing as above, before committing them** *(fires in the `review-before` gear, which is the default)*

- [x] **CHARACTERISE: 29B — Born-green tests for store-query lines that no test fails without**
  - Depends on: 24, 27 and 29
  - Runs against: Sqlite on a local file, MongoDb in Docker (`docker-compose-mongodb.yaml`), and the Firestore emulator, started as in task 23.
  - Why: the slices of this phase left some production lines that no test fails without. Each item pins one of them with its RED mutation.
  - 3 items, in order. Each item goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. An item with several mutations applies and reverts each one on its own. The task ends in one `test:` commit.
  - **29B.1 — An only-expired key with no topic gives an empty page on the relational stores**
    - Test location: "tests/Paramore.Brighter.Sqlite.Tests/Outbox", with its own table through `SqliteTextOutboxProvider`
    - Test file: `When_sqlite_reads_only_expired_messages_with_no_topic_should_return_an_empty_page.cs`
    - **USE COMMAND**: `/tdd:test-first when sqlite reads only expired messages with no topic should return an empty page`
    - Test should verify: with an outstanding message stamped an hour ago, `OutstandingMessagesAsync` with an `OnlyExpiredArgsKey` value that holds no topic returns an empty page.
    - 🔁 Characterisation — green on first run: `RelationDatabaseOutbox` gives an empty page when the key holds no topic. RED mutation: drop `OnlyExpired.ByTopic.Count == 0 ||` from `ExpiryBounds.GiveAnEmptyPage`. Confirm the test fails on the empty page, because the read then has no clause and returns the message.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **29B.2 — The sync MongoDb read takes its cutoff in UTC**
    - Test location: "tests/Paramore.Brighter.MongoDb.Tests/Outbox", beside task 27's test and set up as that test is
    - Test file: `When_mongodb_reads_only_expired_messages_synchronously_behind_utc_with_an_age_near_the_limit_should_return_an_empty_page.cs`
    - **USE COMMAND**: `/tdd:test-first when mongodb reads only expired messages synchronously behind utc with an age near the limit should return an empty page`
    - Test should verify: what task 27's test verifies, through `OutstandingMessages`.
    - 🔁 Characterisation — green on first run: `OutstandingMessages` takes the cutoff from `now.ToUniversalTime()`. RED mutation: drop `.ToUniversalTime()` from the cutoff in `OutstandingMessages`. Confirm the test fails with the `ArgumentOutOfRangeException` that task 27 saw on the async read.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **29B.3 — A Firestore page that expired messages leave short is filled from further reads, once each**
    - Test location: "tests/Paramore.Brighter.Gcp.Tests/Outbox/Firestore", in the `FirestoreOutbox` xUnit collection, on the `outbox_outstanding_count` collection, which `FirestoreOutboxProvider` clears before and after the test. No other test's messages reach the page, and the index `gcp-ci` creates on that collection serves the query.
    - Test file: `When_expired_messages_leave_a_firestore_page_short_should_fill_it_from_further_reads.cs`
    - **USE COMMAND**: `/tdd:test-first when expired messages leave a firestore page short should fill it from further reads`
    - Test should verify: with a page of 3 and, newest first, `k1` on a kept topic a minute old, `e1` on an expiring topic two hours old with a max age of one hour, then `k2` to `k5` on the kept topic three to six hours old, `OutstandingMessagesAsync` with `ExcludeExpiredArgsKey` returns `k1`, `k2` and `k3`, in that order.
    - 🔁 Characterisation — green on first run: a further read starts after the last document of the read before, and takes only what the page still lacks. RED mutations: start the further read after the first document of the read before, which repeats `k2`; set the cursor's `Before` to true, which repeats `k2`; drop `.Take(pageSize - messages.Count)`, which returns five messages. Confirm the test fails on the page's ids under each.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 8: The archiver moves expired messages and raises `Expired`
ADR: step 14; Key Component `Message.ExpiredAtHeaderName`; section "Fallback channel"; open item "Changed max age"; test group "Archiver"; further tests 9 and 10

- [x] **TEST + IMPLEMENT: 30 — The archiver marks and moves expired messages after the dispatched pass**
  - Depends on: 3, 21
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test files, in order:
    1. `When_archiving_with_a_max_age_async_should_move_expired_messages_marked_as_expired.cs` (AC-49, async; reuse `InMemoryArchiveProvider`, which keeps each archived `Message`, bag included, in `ArchivedMessages`)
       - **USE COMMAND**: `/tdd:test-first when archiving with a max age async should move expired messages marked as expired`
    2. `When_archiving_with_a_max_age_should_move_expired_messages_marked_as_expired.cs` (AC-49, sync)
       - **USE COMMAND**: `/tdd:test-first when archiving with a max age should move expired messages marked as expired`
    3. `When_a_store_ignores_the_only_expired_key_async_should_move_and_delete_nothing_that_is_not_expired.cs` (ADR further test 9, async; new double `ExpiryIgnoringOutbox`)
       - **USE COMMAND**: `/tdd:test-first when a store ignores the only expired key async should move and delete nothing that is not expired`
    4. `When_a_store_ignores_the_only_expired_key_should_move_and_delete_nothing_that_is_not_expired.cs` (ADR further test 9, sync; new double `SyncExpiryIgnoringOutbox`)
       - **USE COMMAND**: `/tdd:test-first when a store ignores the only expired key should move and delete nothing that is not expired`
  - Test should verify:
    - The provider receives `m1` with `Message.ExpiredAtHeaderName` in the bag, formatted "O", and `d1` without it.
    - `m1` and `d1` leave the outbox, and `m2`, `a1` and `b1` stay undispatched.
    - With a store that ignores the key, nothing unexpired is moved or deleted, on `ArchiveAsync` and on `Archive`. A message exactly at its max age is not expired.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `Message.ExpiredAtHeaderName`.
    - Add two trailing optional parameters after `instrumentationOptions`: `IAmAProducerRegistry? producerRegistry` and `TimeProvider? timeProvider`. The ages come from the producer registry's publications. Task 31 adds `notifications` between them, so the tests of both tasks pass these parameters by name.
    - Add the expired pass after the dispatched pass. Per topic it queries with `OnlyExpiredArgsKey`, `dispatchedSince` zero, page 1 and `"Topic"` = `topic.Value`, then sets the bag entry and archives each message.
    - Write the first test's code to trust the page. The in-memory check of stored topic and age is the third test's code, on the async pass. The fourth test's code applies the same check to the sync pass.
    - Delete the archived ids in one call.

- [x] **TEST + IMPLEMENT: 31 — The archiver raises `Expired` on the channel that sent the message, with a fallback**
  - Depends on: 1, 17, 30
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test files, in order:
    1. `When_archiving_an_expired_message_async_should_raise_expired_on_its_publications_channel.cs` (AC-49 notification, FR-20)
       - **USE COMMAND**: `/tdd:test-first when archiving an expired message async should raise expired on its publication's channel`
    2. `When_archiving_an_expired_message_should_raise_expired_on_its_publications_channel.cs` (sync)
       - **USE COMMAND**: `/tdd:test-first when archiving an expired message should raise expired on its publication's channel`
    3. `When_archiving_an_expired_message_of_a_typed_publication_should_raise_expired_on_that_types_channel.cs` (AC-58, second part)
       - **USE COMMAND**: `/tdd:test-first when archiving an expired message of a typed publication should raise expired on that type's channel`
    4. `When_an_expired_messages_key_has_no_publication_should_raise_on_the_publication_with_the_applied_age.cs` (fallback rule)
       - **USE COMMAND**: `/tdd:test-first when an expired message's key has no publication should raise on the publication with the applied age`
    5. `When_an_unattached_registry_drops_expired_notifications_should_still_warn.cs` (ADR: drop warnings use `TimeProvider.System` before `Attach`; join the log collection; the async archiver over a registry that no mediator has attached, capacity 1, two expired messages. With no clock on the channel, the drop delegate faults inside `Raise`, whose catch logs the exception type only, so this test is RED on the drop warning)
       - **USE COMMAND**: `/tdd:test-first when an unattached registry drops expired notifications should still warn`
    6. `When_the_notification_registry_has_no_channel_for_an_expired_message_should_raise_nothing.cs` (ADR: with another producer registry, step 2 finds no channel; the notification registry built from a producer registry whose only publication is on `payments`, the archiver given another whose only publication on `orders` sets the age; the test first asserts that the archiver run completes without an exception, then reads every channel from `Keys`)
       - **USE COMMAND**: `/tdd:test-first when the notification registry has no channel for an expired message should raise nothing`
  - Test 3 is RED if the code of tests 1 and 2 looks the channel up by topic alone. Test 3 drives the lookup by (`Message.ProducerLookupTopic()`, `MessageHeader.Type`). If it is green on arrival, take it out of this slice and run it, with any fallback of test 6, as the last items of CHARACTERISE 33, in slice order, with the RED mutation "look the channel up with an empty type, the key `orders:`, and raise nothing when that key has no publication".
  - Test 6 is RED if test 4's code looks the fallback's key up with `LookupBy`, which throws for a key it lacks. The archiver rethrows that, so the RED is the test's assertion that the run completes without an exception. Test 6 drives raising nothing when neither step finds a channel. If it is green on arrival, take it out of this slice and run it, after any fallback of test 3, as the last items of CHARACTERISE 33, in slice order, with the RED mutation "when neither step finds a channel, raise on the channel of the registry's first key".
  - Test should verify:
    - The only notification is (`m1`, `orders`, `Expired`, null, 12:30:00), from the archiver's `TimeProvider`.
    - A typed message reaches `A`'s channel.
    - A message whose key matches no publication reaches the first publication, in ordinal `topic:type` order, on its stored topic whose own age equals the applied age.
    - With an unattached registry, the second `Expired` drops the first, and one drop `Warning` names the key and a dropped count of 1.
    - With another producer registry, the archiver run completes, `m1` is moved and no notification is raised on any channel.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add the optional `OutboxNotificationRegistry? notifications` parameter between `producerRegistry` and `timeProvider`, as the ADR's constructor orders them, and store it.
    - Raise after each message the provider accepts.
    - Route by (`Message.ProducerLookupTopic()`, `MessageHeader.Type`) first, which test 3 needs, then by the fallback, which test 4 needs. When neither finds a channel, raise nothing, which test 6 needs.
    - Start each channel with `TimeProvider.System`, which `Attach` replaces. Test 5 needs it.

- [x] **TEST + IMPLEMENT: 32 — The archiver bounds each run and rotates its starting topic**
  - Depends on: 31
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test files, in order:
    1. `When_more_expired_messages_than_the_batch_size_exist_should_move_a_batch_per_run_and_leave_other_topics.cs` (AC-50, FR-19, `InMemoryOutbox`)
       - **USE COMMAND**: `/tdd:test-first when more expired messages than the batch size exist should move a batch per run and leave other topics`
    2. `When_more_expired_messages_than_the_batch_size_exist_on_a_sync_outbox_should_move_a_batch_per_run_and_leave_other_topics.cs` (AC-50, FR-19, sync: the same data through `Archive`)
       - **USE COMMAND**: `/tdd:test-first when more expired messages than the batch size exist on a sync outbox should move a batch per run and leave other topics`
    3. `When_several_topics_have_expired_messages_should_start_the_next_run_at_the_next_topic.cs` (ADR further test 10)
       - **USE COMMAND**: `/tdd:test-first when several topics have expired messages should start the next run at the next topic`
    4. `When_several_topics_have_expired_messages_on_a_sync_outbox_should_start_the_next_run_at_the_next_topic.cs` (ADR further test 10, sync: the same data through `Archive`)
       - **USE COMMAND**: `/tdd:test-first when several topics have expired messages on a sync outbox should start the next run at the next topic`
    5. `When_the_last_topic_has_fewer_expired_messages_than_the_batch_should_go_on_to_the_first_topic.cs` (FR-19, `InMemoryOutbox`)
       - **USE COMMAND**: `/tdd:test-first when the last topic has fewer expired messages than the batch should go on to the first topic`
    6. `When_the_last_topic_has_fewer_expired_messages_than_the_batch_on_a_sync_outbox_should_go_on_to_the_first_topic.cs` (FR-19, sync: the same data through `Archive`)
       - **USE COMMAND**: `/tdd:test-first when the last topic has fewer expired messages than the batch on a sync outbox should go on to the first topic`
  - Test should verify:
    - With batch size 10, 4 expired messages on `orders` and 15 on `payments`, both with a max age, undispatched messages on `audit`, which has no max age, and 3 dispatched messages, the first run moves 10 expired messages and the 3 dispatched ones, and no `audit` message. The next run moves the other 9. This holds on `ArchiveAsync` and on `Archive`.
    - With batch size 5 and 10, 20 and 10 expired messages on `orders`, `payments` and `billing`, registered in that order, the four runs move `billing`, `orders`, `payments` and `billing`: each run starts at the next topic in ordinal order. This holds on `ArchiveAsync` and on `Archive`.
    - With batch size 5 and 10, 2 and 10 expired messages on `orders`, `payments` and `billing`, the third run moves `payments` and then `billing`, and the fourth run starts at `billing` and moves `billing` and `orders`. This holds on `ArchiveAsync` and on `Archive`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Bound the expired messages moved per run by the batch size, across topics. The first test's code bounds the async pass, and the second test's code the sync pass.
    - Keep a rotating start index over the ordinal-sorted topics. The third test's code rotates the async pass, and the fourth test's code the sync pass.
    - Visit the topics after the start in ordinal order, going on from the first topic, until the batch is moved or every topic was asked. The fifth test's code does this on the async pass, and the sixth test's code on the sync pass.

- [x] **TEST + IMPLEMENT: 32A — The archiver and the registry read each publication's max age once**
  - Depends on: 31, 32
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test files, in order:
    1. `When_a_max_age_changes_after_the_archiver_is_built_should_still_move_a_message_past_the_age_it_was_built_with.cs` (ADR: the archiver reads `Publication.MaxAge` once, when it is constructed; `InMemoryOutbox`, which reads the ages in `OnlyExpiredArgsKey`. Both passes build these args with the same method, so one async file covers them)
       - **USE COMMAND**: `/tdd:test-first when a max age changes after the archiver is built should still move a message past the age it was built with`
    2. `When_a_max_age_changes_after_the_registry_is_built_should_raise_expired_on_the_fallback_channel.cs` (ADR: the registry reads `Publication.MaxAge` once, when it is constructed; section "Fallback channel")
       - **USE COMMAND**: `/tdd:test-first when a max age changes after the registry is built should raise expired on the fallback channel`
  - Test 1 is RED because the expired query builds its `OnlyExpiredArgsKey` value from the publications on each run, so it asks the store for the changed age. Test 2 is RED once test 1's code is in, because the fallback compares the applied age with each publication's current `MaxAge`.
  - Test should verify:
    - With `orders` given a max age of 10 minutes, `m1` on `orders` stamped 30 minutes before the run, and the max age changed to 60 minutes after the archiver is built, an `ArchiveAsync` run moves `m1`.
    - With the same data, `m1` of the type `order.shipped`, which no publication has, and the max age changed after the registry and the archiver are built, the only notification is `Expired` for `m1` on the channel of `orders`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Build each topic's `OnlyExpiredArgsKey` value in the archiver's constructor, from the ages read there. Test 1 needs it.
    - Keep each channel's max age as the registry's constructor reads it, and compare the applied age with that in the fallback. Test 2 needs it.

- [x] **CHARACTERISE: 33 — Born-green tests for the archiver's expired pass**
  - Depends on: 10-12, 16, 30, 31, 32, 32A
  - 12 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **33.1 — No positive max age means the archiver works as today**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_no_positive_max_age_is_set_should_archive_as_today_and_let_the_sweep_send.cs` (AC-45; a theory over none, zero and -1 minute; reuse the public `CountingOutbox` in `tests/Paramore.Brighter.Core.Tests/Observability/TestDoubles`, which counts the outbox calls)
    - **USE COMMAND**: `/tdd:test-first when no positive max age is set should archive as today and let the sweep send`
    - Setup: `m1` carries a `MessageHeader.TimeStamp` one second before the fake now, and the outbox, the archiver and the sweep share one `FakeTimeProvider`, so an age of zero would make `m1` expired.
    - Test should verify: `m1` stays, the `OutstandingMessages` and `MarkDispatched` counts match a run with no `MaxAge` set, the sweep sends `m1`, and no `Expired` is raised.
    - 🔁 Characterisation — green on first run: `OutboxMaxAges.From` drops zero and negative ages, so the expired pass has no topic to query. RED mutation: keep zero and negative ages as entries in `OutboxMaxAges.From`. Confirm the zero and -1 rows fail on `m1` being moved. The "none" row has no age to keep, so it gets its own RED mutation, applied after the first is reverted: in `OutboxMaxAges.From`, give a topic whose publication has no `MaxAge` an entry with an age of zero. Confirm the "none" row fails on `m1` being moved.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.2 — The archiver judges by stored topic**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_a_mapper_moves_a_message_to_a_topic_with_no_max_age_should_not_archive_it.cs` (AC-47, second part, archiver)
    - **USE COMMAND**: `/tdd:test-first when a mapper moves a message to a topic with no max age should not archive it`
    - Test should verify: `m3` on `orders.eu` stays in the outbox.
    - 🔁 Characterisation — green on first run: the pass groups ages by `Publication.Topic`. RED mutation: apply ages by `Message.ProducerLookupTopic()`. Confirm the test fails on `m3` moved.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.3 — `Expired` is raised for each accepted message, even if a later one fails**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_the_archive_provider_fails_on_the_second_message_should_raise_expired_for_the_first_in_both_runs.cs` (AC-51; new double `ScriptedFailingArchiveProvider`, which keeps each message it accepts in a list, throws on a chosen message until the test turns the failure off, and accepts a message it already holds. `InMemoryArchiveProvider` does not fit, because its dictionary throws when the second run archives the first message again)
    - **USE COMMAND**: `/tdd:test-first when the archive provider fails on the second message should raise expired for the first in both runs`
    - Test should verify: `Expired` for the first in both runs and for the second once, and neither is in the outbox after the second run.
    - 🔁 Characterisation — green on first run: the raise follows each accepted archive. RED mutation: raise after the delete. Confirm the test fails on the first run's notifications. Then revert it and apply a second RED mutation: raise before the archive call. Confirm the test fails on the second message's notification count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.4 — With the feature off, or `Expired` not chosen, the archiver still moves expired messages**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test files:
      - `When_notifications_are_off_should_still_move_expired_messages.cs` (AC-52, first part). Mutation: skip the pass when `notifications` is null.
      - `When_expired_is_not_chosen_should_still_move_expired_messages_and_raise_nothing.cs` (FR-20, FR-22; `Kinds = SendFailed`, capacity 1, two expired messages). Mutation: skip the pass when `Kinds` leaves out `Expired`.
    - **USE COMMAND**: `/tdd:test-first when notifications are off should still move expired messages` (and the matching phrase for the second file)
    - Test should verify: `m1` is moved and nothing is raised. In the second file `DroppedCount` stays 0, which an archiver that raised the unchosen kind would break at capacity 1.
    - 🔁 Characterisation — green on first run: the pass depends on ages, not on the registry or the kinds. Confirm each mutation fails its test on `m1` still in the outbox.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.5 — A subscriber that does not read never holds up the archiver**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_a_subscriber_does_not_read_should_complete_the_archive_run_and_count_drops.cs` (AC-52, second part)
    - **USE COMMAND**: `/tdd:test-first when a subscriber does not read should complete the archive run and count drops`
    - Test should verify: with capacity 1, a run moving 3 completes within a bounded wait, and `DroppedCount` is 2.
    - 🔁 Characterisation — green on first run: `Raise` never waits. RED mutation: await `WriteAsync` with `BoundedChannelFullMode.Wait` in the archiver's raise. Confirm the test fails on its time bound.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.6 — A sweep racing the archiver notifies `Expired`, then `MarkDispatchedFailed`**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_the_archiver_moves_a_message_while_its_send_waits_should_raise_expired_then_mark_dispatched_failed.cs` (AC-53; reuse `FailingOutbox`, set to throw `E` from `MarkDispatchedAsync` as DynamoDB and Firestore do for a missing row, because `InMemoryOutbox` does not throw; reuse `GatedProducerAsync`, whose `SendAsync` waits until the test releases it and then succeeds)
    - **USE COMMAND**: `/tdd:test-first when the archiver moves a message while its send waits should raise expired then mark dispatched failed`
    - Setup: a max age of 10 minutes and `m1` stamped 12:00:00. A sweep, `ClearOutstandingFromOutboxAsync`, starts at 12:09:59, when `m1` is not yet expired, and its send of `m1` waits. The clock moves to 12:10:01, an archiver run moves `m1`, and then the test releases the send.
    - Test should verify: `Expired` then `MarkDispatchedFailed`, both for `m1`, and the producer received `m1`.
    - 🔁 Characterisation — green on first run: the mark site raises on any returned exception. RED mutation: skip the mark-site raise when the outbox no longer holds the id. Confirm the test fails on the second notification.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.7 — Only chosen kinds are raised, the archiver's included**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_only_expired_is_chosen_should_raise_only_expired_and_drop_nothing.cs` (AC-55, first part)
    - **USE COMMAND**: `/tdd:test-first when only expired is chosen should raise only expired and drop nothing`
    - Test should verify: the only notification is `Expired` for `m2`, and `DroppedCount` is 0.
    - 🔁 Characterisation — green on first run: `Raise` checks `Kinds`. RED mutation: remove the kinds check from `Raise`. Confirm the test fails on a `SendFailed` read.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.8 — The default kinds raise one notification of each kind**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_the_default_kinds_apply_should_raise_one_notification_of_each_kind.cs` (AC-55, third part)
    - **USE COMMAND**: `/tdd:test-first when the default kinds apply should raise one notification of each kind`
    - Test should verify: one each of `SendFailed`, `ConfirmationFailed`, `MarkDispatchedFailed` and `Expired`.
    - 🔁 Characterisation — green on first run: `Kinds` defaults to `All`. RED mutation: default `Kinds` to `All & ~Expired`. Confirm the test fails on the missing `Expired`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.9 — The archive provider receives a message already marked as expired**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test files (P-8; new double `BagCopyingArchiveProvider`, which copies the bag of each message when it receives it, as a provider that uploads the message would. `InMemoryArchiveProvider` keeps the message itself, so it also sees a marker set after it received the message):
      - `When_archiving_with_a_max_age_async_should_mark_a_message_before_the_provider_receives_it.cs`. Mutation: in the async pass, set the marker after `ArchiveMessageAsync`.
      - `When_archiving_with_a_max_age_should_mark_a_message_before_the_provider_receives_it.cs`. Mutation: in the sync pass, set the marker after `ArchiveMessage`.
    - **USE COMMAND**: `/tdd:test-first when archiving with a max age async should mark a message before the provider receives it` (and the matching phrase for the second file)
    - Test should verify: the bag the provider copied for `m1` holds `Message.ExpiredAtHeaderName`.
    - 🔁 Characterisation — green on first run: task 30 sets the marker before it archives the message. Confirm each mutation fails its test on the missing marker.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.10 — The expired query names its topic and asks only for expired messages**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_archiving_with_a_max_age_async_should_ask_the_store_for_only_that_topics_expired_messages.cs` (ADR step 14; new double `ArgsRecordingOutbox`, an async-only outbox over `InMemoryOutbox` that keeps the args of each `OutstandingMessagesAsync` call. `InMemoryOutbox` ignores `"Topic"`, and the archiver's own check of stored topic and age hides a missing `OnlyExpiredArgsKey`, so no other test checks these args. Both passes build these args with the same method, so one async file covers them)
    - **USE COMMAND**: `/tdd:test-first when archiving with a max age async should ask the store for only that topic's expired messages`
    - Test should verify: with `orders` and `audit` each given a max age, the expired query for `orders` carries the string `"orders"` under `"Topic"`, and its `OnlyExpiredArgsKey` value holds only `orders` and its age.
    - 🔁 Characterisation — green on first run: task 30 builds these args for each topic. RED mutation: leave `"Topic"` out of the args. Confirm the test fails on the missing `"Topic"`. Then revert it and apply a second RED mutation: leave `OnlyExpiredArgsKey` out of the args. Confirm the test fails on the missing key. Then revert it and apply a third RED mutation: pass `topic` instead of `topic.Value`. Confirm the test fails on the type of the `"Topic"` value.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.11 — `Expired` follows a reply's lookup topic, and its fallback the stored topic**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test files (FR-14; the ADR's `Expired` routing, steps 1 and 2. Each message is stored on `replies` and carries `orders` under `Message.ProducerTopicHeaderName`, as a reply does, and `replies` and `orders` each have an untyped publication with a max age of 10 minutes. No other test gives an expired message a lookup topic that differs from its stored topic):
      - `When_an_expired_reply_has_a_publication_for_its_lookup_topic_should_raise_on_that_publications_channel.cs`: the message has no type. Mutation: in step 1, look the channel up by `MessageHeader.Topic` instead of `Message.ProducerLookupTopic()`.
      - `When_an_expired_replys_key_has_no_publication_should_raise_on_its_stored_topics_publication.cs`: the message has the type `order.shipped`, which no publication has. Mutation: in step 2, look for publications on `Message.ProducerLookupTopic()` instead of `MessageHeader.Topic`.
    - **USE COMMAND**: `/tdd:test-first when an expired reply has a publication for its lookup topic should raise on that publication's channel` (and the matching phrase for the second file)
    - Test should verify: in the first file the only notification is on the channel of `orders`, and in the second it is on the channel of `replies`. In both, the other channel gets nothing.
    - 🔁 Characterisation — green on first run: task 31 routes by the lookup topic first and falls back to the stored topic's publications. Confirm each mutation fails its test on the expected channel getting nothing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **33.12 — A run asks no topic after its batch is moved, and asks each topic once**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test files (FR-19, AC-50; reuse the public `CountingOutbox` in `tests/Paramore.Brighter.Core.Tests/Observability/TestDoubles`, which counts the outstanding-message queries; in an archiver run only the expired pass makes them. Without the stop, a run asks a further topic for a page of 0, and a second visit finds a topic already emptied; both move nothing on `InMemoryOutbox`, so no test of task 32 sees them):
      - `When_a_run_moves_its_batch_or_asks_every_topic_should_ask_no_further_topic.cs`. Mutation: in the async pass, remove the check that stops the run once its batch is moved. Then revert it and apply a second mutation: in the async pass, visit the topics while `visited` is at most the topic count.
      - `When_a_run_moves_its_batch_or_asks_every_topic_on_a_sync_outbox_should_ask_no_further_topic.cs`. Mutations: the same two, in the sync pass.
    - **USE COMMAND**: `/tdd:test-first when a run moves its batch or asks every topic should ask no further topic` (and the matching phrase for the second file)
    - Test should verify: with batch size 5 and 10, 2 and 1 expired messages on `orders`, `payments` and `billing`, three runs make 2, 1 and 3 expired queries. The first run moves 1 message from `billing` and 4 from `orders`, the second moves 5 from `orders`, and the third asks `payments`, `billing` and `orders` once each.
    - 🔁 Characterisation — green on first run: task 32 stops a run once its batch is moved and asks each topic once. Confirm the first mutation fails each test on the first run's count, 3, and the second on the third run's count, 4.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 9: Dependency injection and hosting
ADR: steps 15 and 16; Key Component `UseOutboxNotifications` and the `OutboxNotifications(IServiceProvider)` helper; test groups "Off, options and kinds" (DI forms), "Hosted", "Success raises nothing" (DI); further tests 6, 7 and 11

- [x] **TEST + IMPLEMENT: 34 — The step turns the feature on, validates first, and keeps its first options**
  - Depends on: 12
  - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
  - Test files, in order:
    1. `When_the_step_is_used_and_a_post_fails_should_notify_a_hosted_subscriber.cs` (AC-34, first part)
       - **USE COMMAND**: `/tdd:test-first when the step is used and a post fails should notify a hosted subscriber`
    2. `When_the_step_is_given_a_capacity_of_zero_should_throw_before_registering_anything.cs` (AC-2, DI path)
       - **USE COMMAND**: `/tdd:test-first when the step is given a capacity of zero should throw before registering anything`
    3. `When_the_step_is_called_twice_should_keep_the_first_options.cs` (ADR further test 11)
       - **USE COMMAND**: `/tdd:test-first when the step is called twice should keep the first options`
    4. `When_another_registry_implementation_is_registered_should_make_the_helper_throw.cs`
       - **USE COMMAND**: `/tdd:test-first when another registry implementation is registered should make the helper throw`
  - Test 2 is RED on arrival, because test 1's code registers without validating. Test 3 is RED on arrival, because test 1's code registers with `AddSingleton`, so the second call's capacity wins. Test 4 is RED on arrival, because test 1's code makes the helper return null for another implementation.
  - Test should verify:
    - A `BackgroundService` reader receives one notification after `PostAsync` fails.
    - A capacity of 0 throws `ConfigurationException` from the step, and nothing is registered.
    - A second call's capacity is ignored.
    - `OutboxNotifications(provider)` throws `ConfigurationException` naming the other implementation when another `IAmAnOutboxNotificationRegistry` is registered.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - Add `UseOutboxNotifications(this IBrighterBuilder, Action<OutboxNotificationOptions>? = null)` beside `TransformFactory`. It registers only the interface, with `AddSingleton`, as a singleton factory over `IAmAProducerRegistry`. Test 2's code validates the options before anything is registered. Test 3's code switches the registration to `TryAdd`.
    - Add the public helper `OutboxNotifications(IServiceProvider)`. Test 1's code returns the registered `IAmAnOutboxNotificationRegistry` cast with `as` to the concrete registry, so it gives null when none is registered or another implementation is. Test 4's code throws `ConfigurationException` naming the other implementation.
    - In `BuildOutBoxProducerMediator`, replace the `null` that task 7 passes after `OutboxMeter(serviceProvider)` with the registry.

- [x] **TEST + IMPLEMENT: 35 — A max age without an archiver is warned about, and the archiver is wired to the registry**
  - Depends on: 34, 31
  - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications" (reuse this project's `CapturingLoggerProvider`)
  - Test files, in order:
    1. `When_a_max_age_is_set_without_the_archiver_should_warn_once_naming_the_topic.cs` (AC-54, first part)
       - **USE COMMAND**: `/tdd:test-first when a max age is set without the archiver should warn once naming the topic`
    2. `When_the_archiver_is_registered_with_notifications_should_not_warn_and_raise_expired_on_that_containers_channel.cs` (AC-54, second part; `NullOutboxArchiveProvider`)
       - **USE COMMAND**: `/tdd:test-first when the archiver is registered with notifications should not warn and raise expired on that container's channel`
  - Test should verify:
    - Resolving the mediator throws nothing and writes one `Warning` naming `orders`.
    - With `UseOutboxArchiver`, no warning is written. A run removes expired `m1` and raises `Expired` on that container's `orders` channel.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should:
    - After the mediator's construction in `BuildOutBoxProducerMediator`, ask `IServiceProviderIsService` whether `OutboxArchiver<Message, TTransaction>` is registered. If not, write one `Warning` per topic with a max age.
    - In `UseOutboxArchiver`, pass `GetService<IAmAProducerRegistry>()`, `OutboxNotifications(provider)` and `TimeProvider.System`.

- [x] **CHARACTERISE: 36 — Born-green tests for dependency injection and hosting**
  - Depends on: 34, 35
  - 8 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **36.1 — Off by default on the DI path**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_the_step_is_not_used_should_register_no_registry_and_clear_as_today.cs` (AC-1)
    - **USE COMMAND**: `/tdd:test-first when the step is not used should register no registry and clear as today`
    - Test should verify:
      - With `AddProducers`, `UseOutboxSweeper`, `UseOutboxStaleMessageMonitor` and `AddBrighterInstrumentation`, `ClearOutboxAsync(["m1"])` returns, `m1` is undispatched and nothing throws.
      - `GetService<IAmAnOutboxNotificationRegistry>()` is null.
    - 🔁 Characterisation — green on first run: only the step registers. RED mutation: register the registry unconditionally in `AddProducers`. Confirm the test fails on `GetService` not being null.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.2 — A reader that starts before the mediator is resolved still receives**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_a_subscriber_reads_before_the_mediator_is_resolved_should_receive_a_later_failure.cs` (AC-34, second part)
    - **USE COMMAND**: `/tdd:test-first when a subscriber reads before the mediator is resolved should receive a later failure`
    - Test should verify: the waiting reader receives the notification once the mediator is resolved and a clear fails.
    - 🔁 Characterisation — green on first run: the mediator takes the container's singleton. RED mutation: have `BuildOutBoxProducerMediator` build its own registry. Confirm the test fails on the reader's bounded wait.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.3 — An application's own producers configuration receives notifications**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_an_application_registers_its_own_producers_configuration_should_receive_notifications.cs` (ADR further test 6)
    - **USE COMMAND**: `/tdd:test-first when an application registers its own producers configuration should receive notifications`
    - Test should verify: one notification after a failed clear.
    - 🔁 Characterisation — green on first run: `BuildOutBoxProducerMediator` reads the registry on both paths. RED mutation: read the registry only in the `AddProducers` overload. Confirm the test fails on the bounded read.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.4 — Two containers get two registries**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_two_containers_are_built_from_one_collection_should_give_each_its_own_registry.cs` (ADR further test 7)
    - **USE COMMAND**: `/tdd:test-first when two containers are built from one collection should give each its own registry`
    - Test should verify: the two registries are different objects, and each mediator attaches without throwing.
    - 🔁 Characterisation — green on first run: the registration is a factory. RED mutation: register one instance. Confirm the test fails on the second mediator's `Attach` throwing.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.5 — Invalid options stop the host under `ValidatePipelines()`, with no new finding**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_validate_pipelines_runs_with_invalid_notification_options_should_not_start_the_host.cs` (AC-59; a theory over capacity 0 and no kinds, and `throwOnError` true and false)
    - **USE COMMAND**: `/tdd:test-first when validate pipelines runs with invalid notification options should not start the host`
    - Test should verify: in all four cases the host does not start, and the exception is the `ConfigurationException` of AC-2 or AC-55, or has it as an inner exception.
    - 🔁 Characterisation — green on first run: the step and the constructor validate. RED mutation: remove `Validate()` from both the step and the registry constructor. Confirm the capacity rows fail on the exception type, an `ArgumentOutOfRangeException` from the channel instead of the `ConfigurationException`, and the kinds rows fail on the host starting.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.6 — Success raises nothing on the DI path**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_a_sweep_succeeds_on_the_di_path_should_raise_nothing.cs` (AC-44, DI path; a theory over `useBulk`)
    - **USE COMMAND**: `/tdd:test-first when a sweep succeeds on the di path should raise nothing`
    - Test should verify: no notification.
    - 🔁 Characterisation — green on first run: the sites raise only on an exception. RED mutation: at the async send site and at the bulk send site, raise when the helper returns no exception, with a null exception. Confirm both rows fail on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.7 — Disposing the container ends a hosted reader and throws nothing (risk)**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_the_container_disposes_the_mediator_and_the_registry_should_end_the_reader_and_throw_nothing.cs`
    - **USE COMMAND**: `/tdd:test-first when the container disposes the mediator and the registry should end the reader and throw nothing`
    - Test should verify: whatever order the container disposes the two singletons in, `Dispose` throws nothing and the reader's enumeration ends.
    - 🔁 Characterisation — green on first run: closing is `TryComplete` and can repeat. RED mutation: use `Writer.Complete()` in `Close`, which throws on a second call. Confirm the test fails on the dispose throwing.
    - Mitigates: a double close between the mediator's `Dispose` and the container's disposal of the registry.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36.8 — Existing public interfaces keep every member (risk)**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests", beside `When_comparing_public_members_with_the_baseline_should_keep_every_existing_member.cs`
    - Test file: `When_comparing_notification_related_interfaces_with_the_baseline_should_add_no_member.cs` (NFR-8)
    - **USE COMMAND**: `/tdd:test-first when comparing notification related interfaces with the baseline should add no member`
    - Test should verify: each interface NFR-8 names has exactly its recorded members:
      - `IAmAnOutbox`, `IAmAnOutboxSync<,>` and `IAmAnOutboxAsync<,>`;
      - `IAmAnOutboxProducerMediator` and `IAmAnOutboxProducerMediator<,>`;
      - `IAmAMessageProducer` and its sync, async and bulk roles;
      - `ISupportPublishConfirmation` and `ISupportPublishConfirmationAsync`;
      - `IAmAnOutboxCircuitBreaker`, `IAmABrighterOutboxMeter` and `IAmABrighterTracer`;
      - `IAmProducersConfiguration`.
    - The public properties of `PublishConfirmationResult` are exactly its recorded ones.
    - `IAmAProducerRegistry` and `IAmAnArchiveProvider` are also checked, because the ADR lists them as unchanged.
    - 🔁 Characterisation — green on first run: the feature adds only new types and trailing optional parameters. RED mutation: add a member to `IAmAnOutboxProducerMediator`, with stub implementations on `OutboxProducerMediator` and `SweepOnlyOutboxProducerMediator` so the build still passes. Confirm the test fails on the member list.
    - Mitigates: a source-breaking interface change, which C-2 rules out.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

- [x] **CHARACTERISE: 36A — Born-green tests for lines of phases 8 and 9 that no test fails without**
  - Depends on: 33, 36
  - Why: phases 8 and 9 left some production lines that no test fails without. Each item pins one of them with its RED mutation.
  - 5 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **36A.1 — The expired pass runs after the dispatched pass**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving", with `ScriptedFailingArchiveProvider`
    - Test files:
      - `When_the_expired_pass_fails_should_have_moved_the_dispatched_messages.cs` (ADR: step 14, and the dialect without the role in Consequences)
        - **USE COMMAND**: `/tdd:test-first when the expired pass fails should have moved the dispatched messages`
      - `When_the_expired_pass_fails_async_should_have_moved_the_dispatched_messages.cs` (the same, through `ArchiveAsync`)
        - **USE COMMAND**: `/tdd:test-first when the expired pass fails async should have moved the dispatched messages`
    - Test should verify: with `m1` dispatched an hour ago and `e1` undispatched two hours ago on `orders`, which has a max age of 10 minutes, and a provider that fails on `e1`, a run throws. `m1` is archived and gone from the outbox, and `e1` is still in it.
    - 🔁 Characterisation — green on first run: each run calls the dispatched pass first. RED mutation: call the expired pass before the dispatched pass, in `Archive` for the first file and in `ArchiveAsync` for the second. Confirm each test fails on `m1` being archived.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36A.2 — The async expired pass gets the caller's token**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving", with a new double `TokenObservingArchiveProvider` in `Archiving/TestDoubles`, which calls `ThrowIfCancellationRequested` on its token and otherwise keeps the message
    - Test file: `When_the_token_is_cancelled_before_an_archive_run_async_should_move_no_expired_message.cs`
    - **USE COMMAND**: `/tdd:test-first when the token is cancelled before an archive run async should move no expired message`
    - Test should verify: with no dispatched message and `e1`, added before the token is cancelled, undispatched two hours ago on `orders`, which has a max age of 10 minutes, `ArchiveAsync` with a cancelled token throws `OperationCanceledException`. `InMemoryOutbox` ignores the token on its reads, so the exception comes from the provider. `e1` is not archived and is still in the outbox.
    - 🔁 Characterisation — green on first run: `ArchiveAsync` hands its token to the expired pass. RED mutation: pass `CancellationToken.None` from `ArchiveAsync` to the expired pass. Confirm the test fails on the `OperationCanceledException`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36A.3 — The topics are ordered ordinally**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
    - Test file: `When_an_upper_case_topic_and_a_lower_case_topic_have_expired_messages_should_start_at_the_first_in_ordinal_order.cs` (ADR: section "How the archiver finds expired messages")
    - **USE COMMAND**: `/tdd:test-first when an upper case topic and a lower case topic have expired messages should start at the first in ordinal order`
    - Test should verify: with `Orders` and `billing`, each with a max age of 10 minutes and one expired message, and a batch size of 1, the first run moves the message on `Orders`.
    - 🔁 Characterisation — green on first run: the constructor sorts the topics with `StringComparer.Ordinal`, which puts upper case first. RED mutation: sort them with `StringComparer.InvariantCultureIgnoreCase`. Confirm the test fails on the first run's topic.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36A.4 — One warning for each topic with a max age**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications", set up as task 35's first test
    - Test file: `When_max_ages_are_set_on_two_topics_without_the_archiver_should_warn_once_for_each.cs` (FR-21)
    - **USE COMMAND**: `/tdd:test-first when max ages are set on two topics without the archiver should warn once for each`
    - Test should verify: with `orders` and `payments`, each with a max age of 10 minutes, and no `UseOutboxArchiver`, resolving the mediator writes exactly two `Warning` entries, one naming `orders` and one naming `payments`.
    - 🔁 Characterisation — green on first run: the check writes a warning for each topic of `OutboxMaxAges`. RED mutation: `break` after the first warning. Confirm the test fails on the count.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36A.5 — The step throws for a null builder**
    - Test location: "tests/Paramore.Brighter.Extensions.AspNetCore.Tests/OutboxNotifications"
    - Test file: `When_the_step_is_given_a_null_builder_should_throw_an_argument_null_exception.cs` (ADR: Key Component `UseOutboxNotifications`)
    - **USE COMMAND**: `/tdd:test-first when the step is given a null builder should throw an argument null exception`
    - Test should verify: `UseOutboxNotifications` on a null `IBrighterBuilder` throws `ArgumentNullException` naming `brighterBuilder`.
    - 🔁 Characterisation — green on first run: the step checks its builder first. RED mutation: remove that check. Confirm the test fails on the exception, because reading `Services` then throws `NullReferenceException`.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

- [x] **CHARACTERISE: 36B — Born-green tests for the rotation after a failed run and the transaction type of the archiver lookup**
  - Depends on: 36A
  - Why: two things the code of phases 8 and 9 already does have no test that fails if they are lost: after a run that fails, the next run starts at the next topic, and the max age check finds an archiver registered for a transaction type other than `CommittableTransaction`.
  - 2 items, in order. Each item, and each file of an item that lists several, goes through its own `/tdd:test-first`, its own RED mutation and its own approval gate, as the CHARACTERISE rules in the header say. The task ends in one `test:` commit.
  - **36B.1 — The start topic moves on after a run that fails**
    - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving", with `ScriptedFailingArchiveProvider`
    - Test files:
      - `When_a_topic_fails_in_a_run_should_start_the_next_run_at_the_next_topic.cs` (ADR: section "How the archiver finds expired messages")
        - **USE COMMAND**: `/tdd:test-first when a topic fails in a run should start the next run at the next topic`
      - `When_a_topic_fails_in_a_run_async_should_start_the_next_run_at_the_next_topic.cs` (the same, through `ArchiveAsync`)
        - **USE COMMAND**: `/tdd:test-first when a topic fails in a run async should start the next run at the next topic`
    - Test should verify: with `billing` and `orders`, each with a max age of 10 minutes and one expired message (`b1` and `o1`), a batch size of 1, and a provider that fails on `b1`, the first run throws. The second run does not throw: it archives `o1`, which is gone from the outbox, and `b1` is still in it.
    - 🔁 Characterisation — green on first run: each run sets `_nextExpiredStart` before it reads any topic. RED mutation: move that assignment after the loop, in `ArchiveExpired` for the first file and in `ArchiveExpiredAsync` for the second. Confirm each test fails because the second run throws, as it starts at `billing` again.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - **36B.2 — The max age check looks for the archiver of the outbox's transaction type**
    - Test location: "tests/Paramore.Brighter.Extensions.Tests/Outbox", because CI runs this project. `AddProducers` gets a `SqliteOutbox` on `Data Source=:memory:` and `typeof(SqliteTransactionProvider)` as its transaction provider, so that the transaction type is `DbTransaction`. `AddLogging` gets this project's `CapturingLoggerProvider`. The outbox is never read or written.
    - Test file: `When_the_archiver_is_registered_for_a_db_transaction_outbox_should_not_warn.cs` (FR-21; ADR: section "How FR-21 sees the archiver")
    - **USE COMMAND**: `/tdd:test-first when the archiver is registered for a db transaction outbox should not warn`
    - Test should verify: with `orders`, which has a max age of 10 minutes, and `UseOutboxArchiver<DbTransaction>` with `NullOutboxArchiveProvider`, resolving the mediator writes no `Warning` entry.
    - 🔁 Characterisation — green on first run: the check builds the archiver type from the outbox's transaction type. RED mutation: build it from `CommittableTransaction`. Confirm the test fails on the warning.
    - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*

## Phase 9A: The producer type a message names
ADR: steps 1 and 14; the `Expired` routing table, step 1; FR-14, FR-20

- [x] **STRUCTURAL: 36C — Move the producer type lookup to `Message`**
  - Depends on: 1
  - Needed by: 36D
  - Why: master's PR #4817 added `Message.PRODUCER_TYPE_HEADER_NAME`. The mediator's `Dispatch`, `DispatchAsync` and bulk grouping now look a producer up by that bag entry when a message has one, through a private `GetProducerLookupType` in `OutboxProducerMediator`. The archiver's `Expired` routing needs the same rule, so the method moves to `Message`, beside `ProducerLookupTopic()`, as task 1 did for the topic.
  - Change: add `internal CloudEventsType? ProducerLookupType()` to `Message`, with the body of `GetProducerLookupType`: the bag entry as a `CloudEventsType` when it is a string, otherwise null. `LookupProducer` and the bulk grouping key call it, and `GetProducerLookupType` is removed.
  - No behaviour change, so no new test. The existing suites stay green. In this repository only the `RMQNativeDelay` tests of `Paramore.Brighter.RMQ.Async.Tests` and `Paramore.Brighter.RMQ.Sync.Tests` reach the lookup by type, through `DispatchAsync`, so the task runs them against the broker of `docker-compose-rmq-native-delay.yaml` as well as the full suite.
  - Commit as `refactor:`.

- [x] **TEST + IMPLEMENT: 36D — `Expired` follows the producer type a message names**
  - Depends on: 31, 36C
  - Why: step 1 of the ADR's `Expired` routing sends it to the channel of the publication `Dispatch` would send the message through. `RaiseExpired` still takes that key's type from `MessageHeader.Type`, so, for a message that names a producer type, `Expired` can reach the channel of a publication that would never send it. A RabbitMQ retry of a message that has a type, kept in the outbox by `UseRequeueOutbox`, is one: it keeps that type and names the empty producer type, so `Dispatch` sends it through the untyped replay publication, while its `Expired` takes step 2 to a publication on the retried message's topic.
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test file: `When_an_expired_message_names_a_producer_type_should_raise_on_the_channel_dispatch_would_use.cs` (FR-14, FR-20; ADR: `Expired` routing, step 1, as task 37A amends it)
    - **USE COMMAND**: `/tdd:test-first when an expired message names a producer type should raise on the channel dispatch would use`
  - Test should verify: there are two publications, the untyped replay publication `replays` that `UseRequeueOutbox` asks for, and `orders` with the type `order.created` and a max age of 10 minutes. `m1` is stored on `orders` with the type `order.created`, is 15 minutes old, and carries `replays` under `Message.ProducerTopicHeaderName` and an empty string under `Message.PRODUCER_TYPE_HEADER_NAME`, as such a retry does. After `ArchiveAsync`, the only notification is (`m1`, `orders`, `Expired`, null, the archiver's time), on the `replays` channel. The `orders` channel gets nothing.
  - RED before the change: step 1 looks for the key (`replays`, `order.created`), which has no publication, so step 2 raises on the `orders` channel and the `replays` channel gets nothing.
  - One file: the sync and async archiver paths raise through the same `RaiseExpired`, so a sync twin would be green on arrival.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: build step 1's key from `Message.ProducerLookupTopic()` and `Message.ProducerLookupType()`, falling back to `MessageHeader.Type` when the message names no producer type. Step 2 is unchanged.

## Phase 10: Documentation
ADR: step 17; NFR-11; AC-40

- [x] **DOC: 37 — XML documentation, release notes and the documentation points**
  - Depends on: 1-36, with task 28 done or under its fallback
  - XML documentation, following `.agent_instructions/documentation.md`, on every new public type and member:
    - `OutboxNotification`, `OutboxNotificationKind` and its members, `OutboxNotificationOptions`;
    - `IAmAnOutboxNotificationChannel`, `OutboxNotificationChannel`, `IAmAnOutboxNotificationRegistry`, `OutboxNotificationRegistry`;
    - `UseOutboxNotifications` and `OutboxNotifications(IServiceProvider)`;
    - `Publication.MaxAge`, `OutboxMaxAges` and its keys, `IRelationalDatabaseOutboxExpiryQueries`, `Message.ExpiredAtHeaderName`;
    - the new constructor parameters of the mediator and `OutboxArchiver`.
  - `release_notes.md`, under `## Master`:
    - A `###` section for the feature.
    - The change of behaviour a max age brings: sweeps leave expired messages out, and the archiver moves them and raises `Expired`.
    - Under `#### Breaking changes`:
      - *(binary)* the mediator's constructor gains a trailing optional parameter;
      - *(binary)* `OutboxArchiver`'s constructor gains three trailing optional parameters;
      - behaviour: once a max age is set, a third-party relational dialect without `IRelationalDatabaseOutboxExpiryQueries` makes every sweep throw `NotSupportedException`, and every archiver run fail in its expired pass, after the dispatched pass;
      - behaviour: a third-party outbox that ignores `ExcludeExpiredArgsKey` keeps sending expired messages from sweeps;
      - behaviour: a replayed causation message older than its max age is left out of sweeps and archived as expired.
    - Name the Firestore composite index: on the application's own outbox collection, query scope collection, with `IsDispatched` ascending, `Topic` ascending and `TimeStamp` descending.
  - In the PR description, add a checklist item for after the merge: check the first `gcp-ci` run on master. If the Firestore tests fail there for the index, open a follow-up `ci:` or fix pull request and say so on this PR.
  - The documentation points for the BrighterCommand/Docs page: write each NFR-11 bullet as a checklist in the PR description, for the Docs PR to cover. Each covers one point:
    - turning the feature on, and a publication's own channel, capacity and dropped count;
    - the meaning of each kind;
    - that a notification is not final;
    - removing duplicates by id;
    - a clear on every notification repeating without end;
    - what is lost;
    - the Firestore index, on the application's own outbox collection: `IsDispatched` ascending, `Topic` ascending, `TimeStamp` descending;
    - passing the stopping token;
    - an exception escaping a `BackgroundService` reader stopping the host;
    - what FR-4 leaves out;
    - reading the dropped count;
    - a batch's notifications sharing one exception;
    - `Call` confirmations and `MarkDispatchedFailed` on stores that throw for a missing row;
    - an empty id or topic;
    - running the archiver as well as the sweeper (also on the archiver page and in the sweeper section);
    - setting a max age, `TimeStamp`, and `NullOutboxArchiveProvider`;
    - explicit clears and `Post`;
    - `Expired` being at least once;
    - the `ExpiredAt` mark;
    - per-topic smallest age and D-20;
    - the batch size bound;
    - choosing kinds;
    - `ValidatePipelines()` stopping the host;
    - a consumer comparing `TimeStamp` with the age.
  - Also add to the checklist the ADR's own documentation commitments beyond NFR-11, each noted with its ADR section:
    - `AzureBlobArchiveProvider` with a `TagsFunc` that copies the `ExpiredAt` entry into a tag (Decision, and the risks table);
    - a store TTL longer than the largest max age on DynamoDB, Firestore and MongoDb (risks table);
    - the backlog drain rate, about 400 a minute at the defaults, and how to raise the batch size (risks table);
    - a changed max age takes effect per instance at restart (risks table);
    - a max age well above the send time, retries included (risks table);
    - an archiver built without a producer registry moves no expired message (Consequences);
    - the `InMemoryOutbox` clean-up that it calls "expired" is not the `Expired` notification (Decision).
  - Why no test of its own: AC-40 is checked by a person reading the PR and the Docs page. The Docs page lives outside this repository.

- [x] **DOC: 37A — The producer type in the ADR and the release notes**
  - Depends on: 36D
  - ADR 0093-outbox-failure-channel:
    - Under Terms, beside the lookup topic, a fifth term, the lookup type: the type `Dispatch` uses to find a producer, `Message.ProducerLookupType()` when the message names one, otherwise `MessageHeader.Type`. The sentence before the list then says it adds five terms.
    - In the `Expired` routing table, step 1 looks for the key of the message's lookup topic and lookup type.
    - In "Where each type is touched", the `Message` row also names the internal `ProducerLookupType`, moved from the mediator beside `ProducerLookupTopic`.
    - Under Consequences, beside causation replay: a RabbitMQ retry that `UseRequeueOutbox` keeps in the outbox has the topic and `TimeStamp` of the message it retries, so the max age of that topic applies to it, counted from that `TimeStamp`. A max age on the replay publication applies to it only when the replay topic is that same topic. Its notifications, `Expired` included, arrive on the replay publication's channel.
  - `release_notes.md`, in the spec's `#### Max age` section, the same about such a retry: the max age that applies to it, counted from the original `TimeStamp`, and the replay publication's channel for its notifications. It goes there, not under `#### Breaking changes`, because neither the retries nor the max age has been released.
  - In the PR description, add to the Docs checklist: a RabbitMQ retry kept in the outbox, the max age of its topic, its `TimeStamp`, and the replay publication's channel.
  - Why no test of its own: these are statements about the code of 36D and of PR #4817, read by a person.

## Phase 11: Review amendments
ADR: "How the archiver finds expired messages", "How a max age too short for the sweeper is warned about"; FR-19 to FR-21

- [x] **TEST + IMPLEMENT: 38 — A message the archive provider rejects does not stop the run**
  - Depends on: 37A
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - Test files, in this order (AC-51, AC-60):
    - `When_the_archive_provider_rejects_a_message_async_should_raise_expired_once_for_each.cs`: takes the place of `When_the_archive_provider_fails_on_the_second_message_should_raise_expired_for_the_first_in_both_runs.cs`. `m2` of `m1`, `m2` and `m3` is rejected. The first run throws the provider's exception and leaves only `m2` in the outbox. After the second run, with the provider working, `Expired` was raised once for each message. RED: the first run leaves all three, and the second raises `m1` again.
    - `When_the_archive_provider_rejects_a_message_should_raise_expired_once_for_each.cs`: the same through `Archive`.
    - `When_the_archive_provider_rejects_a_message_async_should_log_it.cs`: one `Error` entry names `m2`.
    - `When_the_archive_provider_rejects_a_message_should_log_it.cs`: the same through `Archive`.
    - `When_a_rejected_message_async_should_not_count_against_the_batch.cs`: with a batch size of 1, a message rejected on one topic and a message on the next, the run moves the second topic's message.
    - `When_a_rejected_message_should_not_count_against_the_batch.cs`: the same through `Archive`.
    - `When_the_run_is_cancelled_while_the_provider_holds_a_message_should_give_it_no_other.cs`: a second topic has an expired message too. The provider cancels the token while it holds `m1` and throws `OperationCanceledException`. The run ends with that exception and the provider receives nothing more.
    - `When_reading_a_topics_expired_messages_fails_async_should_still_move_the_next_topic.cs`: one `Error` entry names the topic that failed.
    - `When_reading_a_topics_expired_messages_fails_should_still_move_the_next_topic.cs`: the same through `Archive`.
    - `When_deleting_a_topics_expired_messages_fails_async_should_still_move_the_next_topic.cs`: with a batch size of 3, two expired messages on a topic whose delete throws and two on the topic after it in ordinal order. The run moves one of the two, so both messages whose delete failed still count against the batch, and ends with that exception. After a second run with the delete working, `Expired` was raised twice for a message whose delete failed. The outbox double that fails the delete is new, in `TestDoubles`.
    - `When_deleting_a_topics_expired_messages_fails_should_still_move_the_next_topic.cs`: the same through `Archive`.
    - `When_the_dispatched_pass_fails_async_should_still_move_the_expired_messages.cs`: the provider rejects a dispatched message. The expired message is moved, and the run ends with that exception.
    - `When_the_dispatched_pass_fails_should_still_move_the_expired_messages.cs`: the same through `Archive`.
    - **USE COMMAND**: `/tdd:test-first when <the phrase of the file name>`, once per file
  - The two log files, the two batch files, the cancellation file and the two delete files are expected RED after the code of the files before them. Each one that is green on arrival moves to task 38A, with a RED mutation: remove the log of a rejected message, count it against the batch, catch the cancellation in the per-message `try`, or lose the count of a topic whose delete fails.
  - The tests that read the log filter it by the category of `OutboxArchiver` and join `[Collection(StaleMessageLoggingCollection.Name)]`.
  - Existing tests that change, in the same commit: the file that the first test replaces is deleted. The two `When_a_topic_fails_in_a_run_..._should_start_the_next_run_at_the_next_topic` files stay, each with a second message on the second topic, so that their second run fills the batch before it meets the rejected message again. If any other existing test fails, stop and ask.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in both expired passes, give each message its own `try`, delete only the accepted ids and count only those against the batch size, even where the delete then fails. Give each topic and each of the two passes its own `try`, keep the first exception and rethrow it with `ExceptionDispatchInfo`. Log a rejected message and a failed topic at `Error` where they are caught. A pass handler logs only a later exception, because the first one is logged where it is rethrown, as today. Say in the `<remarks>` of `Archive` and `ArchiveAsync` that a rejected expired message is skipped and a rejected dispatched one still stops its pass. A cancellation by the caller's token is not caught.

- [x] **CHARACTERISE: 38A — Born-green tests for the rejected message**
  - Depends on: 38
  - Test location: "tests/Paramore.Brighter.Core.Tests/Archiving"
  - **38A.1** `When_one_expired_message_is_always_rejected_async_should_move_the_others_and_the_other_topic.cs` (AC-60)
    - **USE COMMAND**: `/tdd:test-first when one expired message is always rejected async should move the others and the other topic`
    - Test should verify: with `m2` of `m1`, `m2` and `m3` always rejected and an expired message on a second topic, `ArchiveAsync` archives and deletes all but `m2`, and throws the provider's exception.
    - 🔁 Characterisation: green on first run after task 38. RED mutation: in the async expired pass, leave the loop over messages after the first rejected one.
  - **38A.2** `When_one_expired_message_is_always_rejected_should_move_the_others_and_the_other_topic.cs`
    - **USE COMMAND**: `/tdd:test-first when one expired message is always rejected should move the others and the other topic`
    - Test should verify: the same through `Archive`.
    - 🔁 Characterisation: green on first run after task 38. RED mutation: the same, in the sync pass.
  - **38A.3** `When_both_passes_have_a_rejected_message_should_end_with_the_first_exception_and_log_the_second.cs`
    - **USE COMMAND**: `/tdd:test-first when both passes have a rejected message should end with the first exception and log the second`
    - Test should verify: a provider rejects one dispatched and one expired message, each with its own exception. `ArchiveAsync` throws the one of the dispatched message, and an `Error` entry carries the other. The provider double that rejects several ids, each with its own exception, is new, in `TestDoubles`.
    - 🔁 Characterisation: green on first run after task 38. RED mutation: keep the last exception instead of the first.
  - **38A.4** `When_the_run_is_cancelled_in_the_dispatched_pass_should_not_read_expired_messages.cs`: the provider cancels the token while it holds a dispatched message and throws `OperationCanceledException`. The outbox is not asked for expired messages.
    - **USE COMMAND**: `/tdd:test-first when the run is cancelled in the dispatched pass should not read expired messages`
    - Test should verify: with a max age on the topic, `ArchiveAsync` throws `OperationCanceledException` and `ArgsRecordingOutbox` records no read of expired messages.
    - 🔁 Characterisation: green on first run after task 38. RED mutation: let the `try` of the dispatched pass catch the cancellation.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - Commit as `test:`.

- [x] **TEST + IMPLEMENT: 39 — A max age the sweeper cannot honour is warned about**
  - Depends on: 37A
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - Test files, in this order (FR-21, AC-62):
    - `When_a_max_age_is_at_or_below_the_minimum_message_age_should_warn_when_the_sweeper_starts.cs`: with a minimum message age of 5 seconds, `StartAsync` writes one `Warning` naming `orders` (3 seconds) and one naming `payments` (5 seconds), and none for `billing` (6 seconds).
    - `When_reading_the_producer_registry_fails_at_start_should_log_and_start_the_sweeper.cs`: the registry's factory throws. `StartAsync` does not throw and writes one `Error`.
    - **USE COMMAND**: `/tdd:test-first when <the phrase of the file name>`, once per file
  - Both tests stop the sweeper, filter the log by the category of `TimedOutboxSweeper` and join `[Collection(StaleMessageLoggingCollection.Name)]`.
  - Existing test that changes, in the same commit: `When_creating_the_sweep_scope_throws_should_release_the_lock_and_sweep_again.cs` fails the first scope the sweeper creates, which becomes the scope of `StartAsync`. Its factory fails the scope of the first sweep instead, and its assertions stay.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: in `StartAsync`, create a scope, resolve `IAmAProducerRegistry` if the container has one, build `OutboxMaxAges.From` its publications and write the warnings. Catch and log a failure of that check. Say the same in the XML documentation of `Publication.MaxAge`.

- [x] **CHARACTERISE: 39A — A sweeper with no producer registry starts quietly**
  - Depends on: 39
  - Test location: "tests/Paramore.Brighter.Core.Tests/Sweeping"
  - **39A.1** `When_there_is_no_producer_registry_should_start_the_sweeper_without_warning.cs`: no `Warning` and no `Error` from `TimedOutboxSweeper`.
    - **USE COMMAND**: `/tdd:test-first when there is no producer registry should start the sweeper without warning`
    - 🔁 Characterisation: green on first run if task 39 treats the registry as optional. RED mutation: require the registry with `GetRequiredService`.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - Commit as `test:`.

- [ ] **STRUCTURAL: 40 — A query of its own for expired messages**
  - Depends on: 37A
  - Needed by: 41
  - Change: add `PagedExpiredCommand` to `IRelationalDatabaseOutboxExpiryQueries`. Each of the five dialects returns the text of its `PagedOutstandingCommand`. `RelationDatabaseOutbox` uses it in place of that command when `OnlyExpiredArgsKey` is given, sync and async. The member has XML documentation, and the span attributes of `ReadOutstandingMessages` and `ReadOutstandingMessagesAsync` name the command that runs.
  - No behaviour change, so no new test. The existing suites stay green, the store suites included, in Docker and on the Spanner emulator.
  - Commit as `refactor:`.

- [ ] **TEST + IMPLEMENT: 41 — PostgreSql, MySql, Sqlite and Spanner read expired messages oldest first**
  - Depends on: 40
  - Test location: the `Outbox/Text` folder of the Sqlite, PostgresSQL and MySQL test projects, and `Outbox/SpannerText` of `Paramore.Brighter.Gcp.Tests`
  - Test files, one per store (AC-61): `When_reading_more_expired_messages_than_a_page_should_return_the_oldest.cs`
    - **USE COMMAND**: `/tdd:test-first when reading more expired messages than a page should return the oldest`, once per store
  - Test should verify: of three expired messages on one topic, stamped a minute apart, a page of 2 given `OnlyExpiredArgsKey` returns the two oldest, through the sync and the async read. RED on each of the four: the page holds the two newest.
  - Spanner does not run in CI, so it runs on the emulator.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE before implementing** *(fires in the `review-before` gear, which is the default)*
  - Implementation should: order `PagedExpiredCommand` ascending in the four dialects. `PagedOutstandingCommand` does not change.

- [ ] **CHARACTERISE: 41A — Stores that already read expired messages oldest first, and the sweep's order**
  - Depends on: 41
  - **41A.1** MsSql, `When_reading_more_expired_messages_than_a_page_should_return_the_oldest.cs`, in `tests/Paramore.Brighter.MSSQL.Tests/Outbox/Text`
    - **USE COMMAND**: `/tdd:test-first when reading more expired messages than a page should return the oldest`
    - Test should verify: a page of 2 of three expired messages, read with `OnlyExpiredArgsKey`, holds the two oldest, through the sync and the async read.
    - 🔁 Characterisation: green on first run. RED mutation: order descending inside the `ROW_NUMBER()` of the MsSql `PagedExpiredCommand`, which is what picks the page.
  - **41A.2** MongoDb, the same file name, in `tests/Paramore.Brighter.MongoDb.Tests/Outbox`, outside `Generated`
    - **USE COMMAND**: `/tdd:test-first when reading more expired messages than a page should return the oldest`
    - Test should verify: the same with `OnlyExpiredArgsKey`, sync and async, each of which sorts on its own line.
    - 🔁 Characterisation: green on first run. RED mutation: sort the MongoDb read descending.
  - **41A.3** Core, `When_the_expired_backlog_is_larger_than_the_batch_should_move_the_oldest.cs`, on `InMemoryOutbox`, in `tests/Paramore.Brighter.Core.Tests/Archiving`
    - **USE COMMAND**: `/tdd:test-first when the expired backlog is larger than the batch should move the oldest`
    - Test should verify: of three expired messages with a batch size of 2, the run moves the two oldest and leaves the newest.
    - 🔁 Characterisation: green on first run. RED mutation: reverse the order of the `InMemoryOutbox` read.
  - **41A.4** Sqlite, `When_sweeping_a_page_should_keep_the_order_it_had.cs`, on a table of its own, in `tests/Paramore.Brighter.Sqlite.Tests/Outbox/Text`: without an expiry key, a page of 2 of three outstanding messages is still the two newest
    - **USE COMMAND**: `/tdd:test-first when sweeping a page should keep the order it had`
    - Test should verify: the page holds the two newest of the three, through the sync and the async read.
    - 🔁 Characterisation: green on first run. RED mutation: order the Sqlite `PagedOutstandingCommand` ascending.
  - **⛔ APPROVAL GATE — STOP HERE and WAIT FOR USER APPROVAL in IDE once RED is observed — before committing if the test was green on arrival, before implementing if it was not** *(fires in the `review-before` gear, which is the default)*
  - Commit as `test:`.

- [ ] **DOC: 42 — Release notes and documentation points for the amendments**
  - Depends on: 38, 39, 41
  - `release_notes.md`, in the spec's max age section: what the archiver does with a message the provider rejects and its limit where such messages fill a batch, the warning of the sweeper, and the order in which each store drains expired messages.
  - In the PR description, add to the Docs checklist: that order, DynamoDB and Firestore included, the warning, the limit, and an index to consider for the read of expired messages. Read the query plan of that read on the relational stores first, and suggest only an index the plan uses.
  - Why no test of its own: these are statements read by a person.

---

## Coverage cross-reference

### Functional requirements → tasks

| FR | Tasks |
| --- | --- |
| FR-1 | 36.1, 34 |
| FR-2 | 4, 6.1, 18.2, 34, 36.5 |
| FR-3.1 | 7, 9, 13.1, 13.2, 13.3 |
| FR-3.2 | 11, 13.5, 13.6 |
| FR-3.3 | 10, 12, 13.8, 33.6 |
| FR-4 | 14.1, 14.2, 14.3, 14.4, 14.7 |
| FR-5 | 7, 9, 11, 12 |
| FR-6 | 9, 13.3, 13.4 |
| FR-7 | 14.1, 14.2, 14.5, 14.6, 22.9 |
| FR-8 | 18.5 |
| FR-9 | 16, 18.2, 18.4, 17 |
| FR-10 | 18.6 |
| FR-11 | 16, 18.7, 18.8, 18.9, 18.13, 34 |
| FR-12 | 18.9, 18.10 |
| FR-13 | 15, 18.1, 16 |
| FR-14 | 5, 6.2, 7, 8, 13.6, 13.7, 13.9, 13.11, 14.8, 18.4, 31, 32A, 33.11, 35, 36D |
| FR-15 | 34, 35, 36.2, 36.3 |
| FR-16 | Withdrawn |
| FR-17 | 19, 20, 22.4, 22.5, 22.11, 22.12, 33.1, 33.2 |
| FR-18 | 20, 22.1, 22.2, 22.3, 22.4, 22.5, 22.6, 23-29 |
| FR-19 | 21, 22.13, 23-30, 31, 32, 32A, 33.2, 33.9, 33.10, 33.12, 38, 38A, 40, 41, 41A |
| FR-20 | 31, 33.4, 33.5, 33.6, 36D, 38, 38A |
| FR-21 | 35, 36A.4, 36B.2, 37, 39, 39A |
| FR-22 | 4, 11, 33.4, 33.7, 33.8, 36.5 |

### Non-functional requirements → tasks

| NFR | Tasks |
| --- | --- |
| NFR-1 | 18.9, 33.5 |
| NFR-2 | 17 |
| NFR-3 | 14.4, 14.7, 33.1, 36.6 |
| NFR-4 | 36.1 |
| NFR-5 | 18.3 |
| NFR-6 | 18.11 |
| NFR-7 | 18.12 |
| NFR-8 | 36.8, and the build and existing suite throughout |
| NFR-9 | 17, 20, 22.1 (`FakeTimeProvider`) |
| NFR-10 | 17 |
| NFR-11 | 37, 42 |

### Acceptance criteria → tasks

| AC | Tasks | AC | Tasks |
| --- | --- | --- | --- |
| AC-1 | 36.1 | AC-31 | 18.1, 16 |
| AC-2 | 4, 34 | AC-32 | 13.9 |
| AC-3 | 18.2, 6.1 | AC-33 | 14.8 |
| AC-4 | 7 | AC-34 | 34, 36.2 |
| AC-5 | 9 | AC-35 | 17 |
| AC-6 | 9 | AC-36 | 18.3 |
| AC-7 | 9 | AC-37 | 18.11 |
| AC-8 | 13.1 | AC-38 | 18.12 |
| AC-9 | 13.2 | AC-39 | 17 |
| AC-10 | 11 | AC-40 | 37, 42 |
| AC-11 | 11, 13.5 | AC-41, AC-42 | Withdrawn |
| AC-12 | 10 | AC-43 | 14.7 |
| AC-13 | 12, 13.8, 14.7 | AC-44 | 14.7, 36.6 |
| AC-14 | 14.1 | AC-45 | 33.1 |
| AC-15 | 14.2 | AC-46 | 20, 22.1, 22.2 |
| AC-16 | 14.3 | AC-47 | 22.4, 22.5, 33.2 |
| AC-17 | 14.4 | AC-48 | 22.6 |
| AC-18 | 13.3 | AC-49 | 30, 31, 33.9 |
| AC-19 | 13.4 | AC-50 | 32, 23-29, 33.12 |
| AC-20 | 14.5, 22.9 | AC-51 | 38 |
| AC-21 | 14.6 | AC-52 | 33.4, 33.5 |
| AC-22 | 18.5 | AC-53 | 33.6 |
| AC-23 | 16 | AC-54 | 35 |
| AC-24 | 17 | AC-55 | 4, 33.7, 33.8 |
| AC-25 | 18.6 | AC-56 | 22.3, 23-29 |
| AC-26 | 18.7 | AC-57 | 18.4, 13.6 |
| AC-27 | 18.8 | AC-58 | 6.2, 13.7, 31 |
| AC-28 | 18.9 | AC-59 | 36.5 |
| AC-29 | 18.10 | | |
| AC-30 | 15 | AC-60 | 38, 38A |
| AC-61 | 41, 41A | AC-62 | 39 |

### ADR decisions → tasks

**Implementation Approach steps**

| Step | Tasks |
| --- | --- |
| 1 `Message.ProducerLookupTopic()` | 1 (used by 31 and 33.11), and 36C for the producer type (used by 36D) |
| 2 `TryExecute` helpers | 2 |
| 3 Archiver dispatched-pass extract | 3 |
| 4 Types, validation, keys, lookups, reads, close | 4, 5, 7, 15, 16 |
| 5 Mediator parameter, `Attach` before `ConfigureCallbacks`, captured channels, `Close` in `finally` | 7, 8, 11, 15, 17 |
| 6 Raise at send, mark and confirmation sites | 7, 9, 10, 11, 12 |
| 7 `itemDropped` count and rate-limited warning | 16, 17, 31 |
| 8 `Publication.MaxAge` and `OutboxMaxAges` | 19, 22.10, 22.11, 22.12 |
| 9 Sweep copies `args` and adds the exclude key | 20, 22.7 |
| 10 `InMemoryOutbox` reads both keys on `TimeStamp` | 20, 21, 22.13 |
| 11 Generated templates | 23 |
| 12 `IRelationalDatabaseOutboxExpiryQueries` and five dialects | 24, 25 |
| 13 DynamoDB, DynamoDB.V4, MongoDb, Firestore | 26, 27, 28, 29 |
| 14 Archiver parameters and expired pass | 30, 31, 32, 32A, 33.9, 33.10, 33.11, 33.12, 36A.1, 36A.2, 36A.3, 36D |
| 15 `UseOutboxNotifications`, helper, FR-21 check | 34, 35, 36A.4, 36A.5, 36B.2 |
| 16 `UseOutboxArchiver` wiring | 35 |
| 17 XML docs and release notes | 37, 37A |
| 18 Review amendments | 38, 38A, 39, 39A, 40, 41, 41A, 42 |

**Raise-site table**

| Row | Tasks |
| --- | --- |
| `Dispatch`, confirming send | 9 |
| `Dispatch`, send | 9 |
| `Dispatch`, mark | 10 |
| `DispatchAsync`, send | 7, 14.6 |
| `DispatchAsync`, mark | 10 |
| `BulkDispatchAsync`, send per id | 9, 14.6, 17 |
| `BulkDispatchAsync`, mark per id | 10 |
| `HandleAsyncPublishConfirmation`, failure | 11, 14.6 |
| `HandleAsyncPublishConfirmation`, mark | 12 |
| `HandleAsyncPublishConfirmation`, catch | 12, 14.6 |
| `ConfigurePublisherCallbackMaybe`, failure | 11, 14.6 |
| `ConfigurePublisherCallbackMaybe`, mark | 12 |
| `ConfigurePublisherCallbackMaybe`, catch | 12, 14.6 |

Reading notes:
- raise before `TripTopic`: 14.6;
- raise before the log entry at a confirmation failure or catch: 14.6;
- missing pipeline: 12, 14.4;
- `CallViaExternalBus` and outbox writes raise nothing: 14.4;
- batch guard: 17;
- channel check first: holds by construction, and the feature-off runs of 14.5 compare the calls;
- `Attach` is atomic, the clock included (ADR, "Why two mediators cannot share a registry"): 8, 17.

**Test-group table**

| Group | Tasks |
| --- | --- |
| Off, options and kinds | 4, 6.1, 18.2, 33.7, 33.8, 34, 36.1, 36.5 |
| Each site raises once | 7, 9, 13.1, 13.2, 13.3, 13.4, 10, 11, 13.5, 13.6, 13.7, 12, 13.8 |
| Nothing else raises | 14.1, 14.2, 14.3, 14.4 |
| Behaviour unchanged | 14.5, 14.6, 22.9 |
| Delivery, order, full buffer | 16, 18.3, 17, 18.5, 18.6, 18.7, 18.8, 18.12, 18.13 |
| Never blocks, shutdown | 15, 18.1, 16, 18.9, 18.10 |
| Scope and routing | 6.2, 13.6, 13.7, 13.9, 13.11, 14.8, 18.4, 18.11, 31, 32A, 33.11, 36D |
| Success raises nothing | 14.7, 36.6 |
| Hosted | 34, 35, 36.2 |
| Max age on the sweep | 20, 22.1, 22.2, 22.3, 22.4, 22.5, 22.6, 33.1 |
| Archiver | 30-32, 32A, 33.1, 33.2, 33.4, 33.5, 33.6, 33.7, 33.8, 33.9, 33.10, 33.11, 33.12, 36A.1, 36A.2, 36A.3, 36D, 38, 38A, 41A |
| Max age too short | 39, 39A |
| Store queries | 23-29, 29A, 29B, 40, 41, 41A |
| Content and documents | 18.3 (a notification holds no message), 17, 37, 37A |

**Further tests**

| Further test | Task |
| --- | --- |
| Unknown key throws; `LookupBy` after mediator `Dispose` | 5, 13.10 |
| Second mediator throws, adds no handler | 8 |
| Registry from another producer registry makes `Attach` throw | 8 |
| `Dispose` on an unattached registry ends a waiting read | 5 |
| Null producer registry makes the registry constructor throw | 5 |
| Cancelled after first read of a full buffer | 15 |
| Own `IAmProducersConfiguration` | 36.3 |
| Two containers, two registries | 36.4 |
| Caller `args` unchanged | 22.7 |
| Store ignoring `OnlyExpiredArgsKey` | 30 |
| Rotating start topic | 32, 33.12 |
| Second step call keeps first options | 34 |

**Key Components (public names)**

| Component | Tasks |
| --- | --- |
| `OutboxNotificationKind`, `OutboxNotificationOptions` | 4, 6.1, 11, 18.2, 33.8 |
| `OutboxNotification` | 5, 7, 18.3 |
| `IAmAnOutboxNotificationRegistry`, `OutboxNotificationRegistry` | 5, 6.2, 7, 8, 13.9, 13.10, 15, 17, 31 |
| `IAmAnOutboxNotificationChannel`, `OutboxNotificationChannel` | 5, 15, 16, 17 |
| `UseOutboxNotifications`, `OutboxNotifications(IServiceProvider)` | 34, 36.4, 36A.5 |
| `Publication.MaxAge`, `OutboxMaxAges` | 19, 20, 21, 22.10, 22.11, 22.12, 22.13, 23-27, 29, 32A, 39, 39A |
| `IRelationalDatabaseOutboxExpiryQueries` | 24, 25, 40, 41, 41A |
| `Message.ExpiredAtHeaderName` | 30, 33.9 |

**Open-item outcomes this list depends on**
- P-3 drop-oldest: 16.
- P-4 one warning per 60 s: 17.
- P-5 competing readers: 18.13.
- P-7 as changed: 26-29, 29B.3.
- P-8: 30, 33.9.
- P-9: 30.
- Fallback channel: 31, 32A, 33.11.
- No `Error` finding: 36.5.
- Q-6: header and 11.
- Q-8: 13.5, 13.8.
- FR-18 DynamoDB departure: 26.
- Changed max age: 32A, 37.
- Documentation commitments beyond NFR-11 (the `TagsFunc` tag, store TTL, drain rate, restart, send time, an archiver without a registry, `InMemoryOutbox` clean-up): 37.

**Amendments after the review**

| Decision | Tasks |
| --- | --- |
| A rejected message does not stop the run, and does not count against the batch | 38, 38A |
| The warning for a max age the sweeper cannot honour | 39, 39A |
| `PagedExpiredCommand` and the order of the read of expired messages | 40, 41, 41A |
| Release notes and documentation points | 42 |

### Scope creep

These tasks go beyond the criteria, each as risk mitigation:
- 36.7, disposal order: pins `TryComplete` against a double close between the mediator and the container.
- 36.8, NFR-8 baseline: NFR-8 maps to no AC. This makes C-2's ban on interface members executable.
- 22.8, causation replay keeps its stamp: pins the release-notes behaviour line on `InMemoryOutbox`, which implements causation tracking.
- 28, CI step for the Firestore index: the query of task 29 needs the index in the GCP project the CI uses (C-4).
- 29A, the exclude template's cases that read every topic move behind a large minimum age: a store shared between tests, or between CI runs, cannot fill their page.
- 36A.2, the token of the async expired pass: `ArchiveAsync` already hands its token to the dispatched pass, and this pins that the expired pass gets it too.
- 5 (constructor probe, test 3), 11 (kind filter, test 3), 13.11 (shared producer), 14.6 (the four logger files), 17 (atomic clock, test 5), 18.13 (competing readers), 20 (stamp not write time, test 2; no registry, test 3), 21 (four query edge cases), 23 (several topics throw; a max age shorter than the minimum age), 24 (`NotSupportedException`, test 1; the store still read without an expiry key, test 2), 25 (the topic matches exactly on MsSql and MySql, tests 2 and 3), 26 (an empty page without a query; the key's topic without `"Topic"` and the strict cutoff, tests 2 and 3; a key with no topic, tests 4 and 5), 27 (a max age near the limit behind UTC, test 2), 29B (a key with no topic on Sqlite; the sync MongoDb read behind UTC; a Firestore page filled from further reads), 31 (another producer registry, test 6), 32A (the archiver and the registry read the max age once), 33.4 (Expired not chosen, second file), 33.10 (the args of the expired query), 33.11 (a reply's lookup topic and stored topic), 33.12 (the stop once a batch is moved, and one visit per topic), 36A (the order of the passes, the ordinal order of the topics, and the null builder), 36D (the producer type a message names): each pins an ADR decision with no AC of its own.

Task 37A amends ADR 0093-outbox-failure-channel for the producer type, and the amendment after the review adds the decisions of tasks 38 to 41. Every decision maps to a task.

### Slice count

29 TEST + IMPLEMENT slices: 4, 5, 7, 8, 9, 10, 11, 12, 15, 16, 17, 19, 20, 21, 24, 25, 26, 27, 29, 30, 31, 32, 32A, 34, 35, 36D, 38, 39, 41.

The rest of the list:
- 5 STRUCTURAL, 1, 2, 3, 36C and 40;
- 13 CHARACTERISE, holding 86 items: one per phase that has born-green tests (6, 13, 14, 18, 22, 29B, 33 and 36), 36A, 36B, 38A, 39A and 41A. Seven slice tests, task 7 test 2, task 17 test 5, task 20 tests 2 and 3, task 21 test 4 and task 31 tests 3 and 6, are expected RED, with a fallback to their phase's CHARACTERISE task if they are green on arrival. Seven files of task 38, the two log files, the two batch files, the two delete files and the cancellation file, have the same fallback to 38A. Task 24 test 2 is green on first run and phase 7 had no CHARACTERISE task when task 24 ran, so task 24 commits it alone as `test:` after its `feat:`, with its RED mutation;
- 2 GENERATE, 23 and 29A;
- 1 PROJECT;
- 3 DOC, 37, 37A and 42.

The store slice 29 holds only generated tests, which were seen failing in task 23. Slices 25, 26 and 27 also hold hand-written tests: one for MsSql and one for MySql in 25, two for DynamoDB and two for DynamoDB.V4 in 26, and one for MongoDb in 27.
