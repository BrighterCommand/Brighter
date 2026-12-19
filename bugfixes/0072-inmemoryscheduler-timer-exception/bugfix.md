# Bugfix: InMemoryScheduler timer callback lets fire exceptions escape and crash the process

**Linked Issue**: #4841
**Status**: Verified

## Symptom

**Observed.** When an `InMemoryScheduler` job fires and the command processor call throws, nothing
catches the exception. On `TimeProvider.System` the callback runs on a `System.Threading.Timer`
thread-pool thread, the exception goes unhandled at `TimerQueueTimer.Fire`, and the host process
aborts (exit code 134).

The call can throw because:
- the scheduled request's own handler throws;
- for a Post fire, the outbox write fails or no producer is registered for the topic (a producer
  *send* failure is retried, logged and swallowed by `OutboxProducerMediator` and never reaches the
  scheduler — `OutboxProducerMediator.cs:1571-1576`);
- the request type cannot be resolved or deserialised.

**Expected.** A failed fire must not kill the process. It should be contained and reported. Whether
it is retried or dropped is a design question for Confirm.

**Reproduction.** Guest `~/.cache/pawprint-brighter/asyncctx/Program.cs` builds
`new InMemoryScheduler(p, TimeProvider.System, _ => "req", _ => "job1", Overwrite)` around a
`FakeProcessor` whose `SendAsync` throws `InvalidOperationException("handler failed")`.
- `sched-throw` (`Program.cs:331-339`): `Schedule(msg, 1ms)`, sleep 200 ms. On CoreCLR the process
  aborts with exit code 134 every run; "process still alive" is never printed.
- `sched-resched-throw` (`Program.cs:362-378`): `Schedule(msg, 5ms)`, then after 5 ms
  `ReScheduler("job1", 1h)` from another thread. Either the exception goes unhandled on the timer
  thread (PawPrint, seed 27), or `ReScheduler` itself throws the handler's exception on the caller's
  thread (exit 62). Both come from the same missing catch; they differ only in which thread runs the
  callback.

**Exposure.** `InMemorySchedulerFactory` is the DI default scheduler
(`src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:210-212`), the
control-bus default (`src/Paramore.Brighter/ControlBusSenderFactory.cs:80`,
`src/Paramore.Brighter.ServiceActivator/ControlBus/ControlBusReceiverBuilder.cs:199`), and carries
`InMemoryMessageProducer` delayed sends and requeues (`src/Paramore.Brighter/InMemoryMessageProducer.cs:334`,
`:364`, per ADR 0037).

## Suspected Location

References checked against `24c57e63c`.

**`src/Paramore.Brighter/InMemoryScheduler.cs`**
- `:262-280` `ScheduleTimer`: creates `new InMemoryScheduledTimer(timeProvider, Execute, (state, generation))`
  (`:265`). Its try/catch (`:268-277`) cleans up, disposes and rethrows anything thrown out of
  `timer.Start(...)`.
- `:306-335` `Execute`: the timer callback, a plain synchronous `void` method.
  - `:316`, `:327`: `CleanupTimer` removes the entry and disposes the timer *before* the send.
  - `:318` `BrighterAsyncContext.Run(() => processor.SendAsync(message))` and `:329`
    `BrighterAsyncContext.Run(() => processor.SendAsync(request))`: no try/catch.
  - `:334`: the only log call, for invalid state.
- `:60`: `private static readonly ILogger s_logger = ApplicationLogging.CreateLogger<InMemoryScheduler>();`
  — the only diagnostic channel. No `IAmABrighterTracer`; `InMemorySchedulerFactory` passes none
  (`src/Paramore.Brighter/InMemorySchedulerFactory.cs:82`). The class is not `partial` (`:50`), so the
  `[LoggerMessage] Log` pattern used elsewhere in core (`InMemoryMessageProducer.cs:371-374`,
  `OutboxArchiver.cs:197-206`) would need it made `partial`.
- `:145-158` `ReScheduler`: `entry.Timer.Change(...)` at `:154`.

**`src/Paramore.Brighter/InMemoryScheduledTimer.cs`**
- `:43`: `timeProvider.CreateTimer(OnElapsed, ...)`; `OnElapsed` is the real (synchronous) timer callback.
- `:93-104` `OnElapsed`: captures `ExecutionContext`, stores `_pendingCallback`, and calls
  `DispatchPending()` unless the thread already holds `_gate`. No catch.
- `:107-128` `DispatchPending`: `callback?.Invoke()` at `:126`, no catch. A throw also abandons the
  do/while loop.
- `:46-60` `Start`, `:62-75` `Change`: each calls `DispatchPending()` in a `finally` (`:58`, `:73`), so
  a callback that becomes pending while `Schedule` or `ReScheduler` holds the gate runs on the
  caller's thread.

**`src/Paramore.Brighter/Tasks/BrighterAsyncContext.cs:237-271`** `Run(Func<Task>)`:
`task.WaitAndUnwrapException()` (`:270`) rethrows the fault on the calling thread.

**`src/Paramore.Brighter/Scheduler/Handlers/FireSchedulerMessageHandler.cs:13-25`**: no catch;
`processor.PostAsync(command)` (`:17`) or `processor.Post(command)` (`:21`) — outbox then producer.

**`src/Paramore.Brighter/Scheduler/Handlers/FireSchedulerRequestHandler.cs:32-39`, `:69-113`**: no
catch. `LoadType` throws when the type is missing (`:65`); deserialises at `:72`; dispatches
`SendAsync`/`Send` (`:91`/`:95`), `PublishAsync`/`Publish` (`:99`/`:103`), `PostAsync`/`Post`
(`:107`/`:111`). A Send/Publish fire propagates the target handler's own exception.

Both fire handlers are registered by assembly scanning (`ServiceCollectionExtensions.cs:198-204`) with
no retry or fallback policy attributes.

### Call path (timer fire to processor)

1. Timer elapses → `InMemoryScheduledTimer.OnElapsed` (`:93`): thread-pool thread for
   `TimeProvider.System`, the `Advance` caller for `FakeTimeProvider`.
2. `DispatchPending` (`:107`) runs on that thread, or on the `Schedule` caller via `Start`'s `finally`
   (`:58`), or on the `ReScheduler` caller via `Change`'s `finally` (`:73`).
3. `ExecutionContext.Run(...)` → `InMemoryScheduler.Execute(state)` (`InMemoryScheduler.cs:306`).
4. `CleanupTimer(id, generation)`; if true, `BrighterAsyncContext.Run(() => processor.SendAsync(Fire…))`.
5. `FireSchedulerMessageHandler` / `FireSchedulerRequestHandler` → Post / Send / Publish, sync or
   async per the `Async` flag (`Schedule` sets false at `:82`, `:124`; `ScheduleAsync` true at
   `:191`, `:234`).

No catch exists anywhere on this path. The only nearby try/catch blocks are `TryChange`
(`ObjectDisposedException` only, `InMemoryScheduledTimer.cs:83-90`) and `ScheduleTimer`'s
cleanup-and-rethrow (`InMemoryScheduler.cs:272-277`).

## Root-Cause Hypothesis

**Hypothesis.** `InMemoryScheduler.Execute` (`InMemoryScheduler.cs:306-335`) is the callback handed to
`InMemoryScheduledTimer`. It calls `BrighterAsyncContext.Run(() => processor.SendAsync(...))` with no
try/catch; `Run` rethrows the fault synchronously (`BrighterAsyncContext.cs:270`), and neither
`DispatchPending` nor `OnElapsed` catches it. Any exception from the fire pipeline therefore leaves
the timer callback; on a thread-pool timer thread the CLR treats it as unhandled and terminates the
process.

Falsifiable test: a processor whose `SendAsync` throws, scheduled with a short delay on
`TimeProvider.System`, should leave the process alive. If the hypothesis holds, the process terminates.

**Corollary (same cause, different thread).** When the callback runs inside `Start`'s or `Change`'s
`finally`, the exception surfaces on the caller instead of crashing:
- **`ReScheduler`** (outcome 62 of `sched-resched-throw`): the caller receives the scheduled
  handler's exception.
- **`Schedule` / `ScheduleAsync`**: the exception passes through `ScheduleTimer`'s catch
  (`:272-277`), where `CleanupTimer` returns false (`Execute` already removed the entry), the timer is
  disposed and the exception rethrown. The caller sees `Schedule` throw although the fire was
  attempted. This is the zero/very-short-delay case that overlaps #4852.

**Secondary observation (relevant to retry vs drop).** `Execute` removes the registry entry and
disposes the timer *before* sending (`:316-318`, `:327-329`). A failed fire leaves no trace; `Cancel`
and `ReScheduler` for that id do nothing afterwards. A retry design would have to re-arm.

**Suggested fix from the issue — UNVERIFIED, to be proven or refuted in /bugfix:confirm.** Wrap the
body of `Execute` in try/catch, log the failure, consider surfacing it through observability, and
decide whether a failed fire is retried or dropped.

Where the catch goes changes behaviour:
- **Inside `Execute`**: covers all three dispatch threads (timer, `Start` finally, `Change` finally);
  also stops handler exceptions surfacing from `Schedule` and `ReScheduler`.
- **Only in `OnElapsed`**: the `Start` and `Change` paths would still propagate.

### Precedent for a failed fire (input to the Confirm design decision)

- **Quartz** — `src/Paramore.Brighter.MessageScheduler.Quartz/QuartzBrighterJob.cs:14-32`: no catch;
  awaits `processor.SendAsync(...)` (`:19`, `:26`), throws for a malformed job (`:30`). Exceptions go
  to Quartz; no `JobExecutionException`/`RefireImmediately` is used, so Quartz's default applies
  (believed: log, no refire — not verified in repo).
- **Hangfire** — `src/Paramore.Brighter.MessageScheduler.Hangfire/BrighterHangfireSchedulerJob.cs:16-23`,
  `:30-34`: no catch; no `AutomaticRetry` attribute, so Hangfire's global retry filter applies
  (believed: 10 attempts, then failed — not verified in repo).
- **TickerQ** — `src/Paramore.Brighter.MessageScheduler.TickerQ/TickerQBrighterJob.cs:39-44`, `:47-52`:
  no catch; no retry count configured.
- **AWS / Azure** — `src/Paramore.Brighter.MessageScheduler.AWS/AwsSchedulerFiredHandler.cs:12-41`,
  `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsSchedulerFiredHandler.cs:12-41`,
  `src/Paramore.Brighter.MessageScheduler.Azure/AzureSchedulerFiredHandler.cs:12-41`: the cloud
  scheduler delivers a message consumed by a Brighter pump; the handlers have no catch, so failures go
  to the pump's handler-failure handling (reject/requeue/DLQ per subscription).
- **Common thread**: every external scheduler rethrows to a host framework or pump that owns retry and
  failure logging. `InMemoryScheduler` has no such host; the thread-pool timer is the "framework", and
  its policy for an unhandled exception is process termination.
- **In-core containment precedent**: `InMemoryMessageProducer` catches confirmation-callback faults,
  logs a `Warning` via source-generated `Log.ConfirmationCallbackFault`, and continues
  (`src/Paramore.Brighter/InMemoryMessageProducer.cs:286-295`, `:303-310`, `:371-374`).
  `OutboxArchiver` logs, adds the exception to the span, and rethrows to its caller
  (`src/Paramore.Brighter/OutboxArchiver.cs:126-131`) — but that relies on a tracer
  `InMemoryScheduler` does not have.
- **ADRs**: `docs/adr/0024-scheduling-requests-and-messages.md:180-182` describes the in-memory
  scheduler as test/demo, with no persistence on application failure;
  `docs/adr/0039-transport-scheduler-wiring.md:61`, `:201`, `:205-206` make it the DI default,
  "best-effort/in-process"; `docs/adr/0037-universal-scheduler-delay.md:32`, `:85-97` route delayed
  requeue through it. No ADR says what happens when a fire fails.

### Related issues touching the same code (out of scope; do not worsen)

- **#4843 (ReScheduler returns true while the job still fires)**: same mechanism as the corollary —
  `Change`'s `finally` runs `DispatchPending`, so a pending fire can run on the rescheduling thread
  after `TryChange` returned true. A catch in `Execute` stops the exception escaping from
  `ReScheduler` but does not fix the true-but-fired result. This fix must not move dispatch out of
  `Start`/`Change` or alter generation/`CleanupTimer` semantics.
- **#4852 (zero-delay Schedule runs inline)**: `Start`'s `finally` → `DispatchPending`
  (`InMemoryScheduledTimer.cs:56-59`) can run the job on the `Schedule` caller's thread. Today a
  failing inline fire is thrown from `Schedule`/`ScheduleAsync` (rethrow at `InMemoryScheduler.cs:276`).
  A catch in `Execute` would make that a logged failure with `Schedule` returning the id — the same
  behaviour #4852 would produce once the job no longer runs inline, but a visible change for callers
  today. The `ScheduleTimer` catch must keep rethrowing the `OnSchedulerConflict.Throw`
  `InvalidOperationException` from `InstallTimer` (`InMemoryScheduler.cs:288-291`); any new catch must
  not cover `install()`.

## Confirmed Root Cause

**Verdict: CONFIRMED.** `InMemoryScheduler.Execute` (`src/Paramore.Brighter/InMemoryScheduler.cs:306-335`)
is the callback passed to `InMemoryScheduledTimer` (`:265`). It calls
`BrighterAsyncContext.Run(() => processor.SendAsync(...))` at `:318` and `:329` with no try/catch.
`Run` rethrows the fault synchronously and unwrapped (`Tasks/BrighterAsyncContext.cs:257`, `:270`).
Nothing above it catches: `DispatchPending` (`InMemoryScheduledTimer.cs:126`), `OnElapsed` (`:93-104`,
`ExecutionContext.Run` propagates), the CLR timer queue. On `TimeProvider.System` the process
terminates. When the callback is dispatched from the `finally` of `Start` or `Change`
(`InMemoryScheduledTimer.cs:56-59`, `:71-74`), the same exception surfaces from
`Schedule`/`ScheduleAsync` (via the rethrow at `InMemoryScheduler.cs:272-277`) or from `ReScheduler`.

## Evidence

- [x] **Red repro (executable, CoreCLR).** `dotnet ~/.cache/pawprint-brighter/asyncctx/bin/.../Guest.dll sched-throw`
  aborts with exit 134: `Unhandled exception. System.InvalidOperationException: handler failed` at
  `FakeProcessor.SendAsync` ← `InMemoryScheduler.Execute` (`InMemoryScheduler.cs:318`) ←
  `BrighterAsyncContext.Run` (`:270`) ← `InMemoryScheduledTimer.OnElapsed` (`:98`) on the timer thread.
- [x] **Code trace.**
  1. Timer created with `OnElapsed` (`InMemoryScheduledTimer.cs:43`); `OnElapsed` wraps the callback
     in `ExecutionContext.Run` (`:98`), which does not swallow.
  2. `DispatchPending` (`:107-128`): try/finally only around the `Interlocked.Exchange`; `callback?.Invoke()`
     at `:126` is unguarded. The file's only catch is `TryChange`'s `ObjectDisposedException` (`:87`).
  3. `Execute` → `CleanupTimer` (`:337-345`, removes entry, disposes timer) → unguarded `Run`.
  4. `CommandProcessor.SendAsync` (`CommandProcessor.cs:390-393`) records the exception on its span
     (if it has a tracer) and rethrows.
  5. No global exception policy: `PipelineBuilder` adds only global inbox attributes (`:346`, `:389`);
     the fire handlers have no catch and no policy attributes.
- [x] **Unit-test observability.** `FakeTimeProvider` (Microsoft.Extensions.TimeProvider.Testing
  10.x) invokes callbacks from `Advance()` → `WakeWaiters()` with no catch, so the exception escapes
  `Advance()`. Cheapest red test (Core.Tests, which references `Paramore.Brighter.Testing` and
  `FakeTimeProvider`): `InMemorySchedulerFactory { TimeProvider = fake }`, a `SpyCommandProcessor`
  subclass whose `SendAsync` throws, `Schedule(message, 10s)` (returns normally), then
  `Assert.Null(Record.Exception(() => fake.Advance(11s)))` — fails today with the spy's
  `InvalidOperationException`. Same-cause deterministic variants: `Schedule(message, TimeSpan.Zero)`
  and `ReScheduler(id, TimeSpan.Zero)` throw today. Caveat: after a callback throws, that
  `FakeTimeProvider` instance never fires another timer (its `_wakeWaitersGate` stays set) — a quirk
  of the double, so "a second job still fires" is only a valid assertion once the fix is in.
- [x] **State after a failure.** Entry removed and timer disposed before the send (`:316`, `:327`),
  so `Cancel`/`ReScheduler` for that id do nothing afterwards. A throw at `DispatchPending:126` can
  strand a duplicate pending callback for the same timer, but it would carry the same generation and
  `CleanupTimer` would return false — no fire is lost. Other ids use separate timers and are unaffected.

### Suggested-fix assessment: CONFIRMED, with placement fixed

- The catch belongs in `Execute`, around the `BrighterAsyncContext.Run` calls only (after
  `CleanupTimer`). That is where all three dispatch threads converge, and the only place that knows
  the scheduler id and fire type for a useful log.
- A catch only in `OnElapsed` would be **wrong**: the `Start`/`Change` paths would still propagate.
- A catch in `DispatchPending` would cover all threads but has no scheduler context to log.
- `ScheduleTimer`'s catch (`:272-277`) stays as is: the `OnSchedulerConflict.Throw` exception comes
  from `install()` inside `Start`, before any dispatch, so a catch in `Execute` cannot swallow it
  (guarded by the existing `When_rejecting_a_duplicate_with_zero_delay_should_not_dispatch_it` test).

### Approved failed-fire policy

**Log at Error and drop.** Catch in `Execute` around the `BrighterAsyncContext.Run` calls only
(after `CleanupTimer`); log through a source-generated `Log` at Error with the scheduler id, the
fire's type, and the exception; no retry; no new tracer or public API (span recording already
happens in `CommandProcessor.SendAsync` when a tracer is configured). Diagnosis and policy approved
by the user at the Confirm gate.

### Design facts for the failed-fire decision

- **No state to retry from.** Entry and timer are gone before the send; ADR 0024 (`:180-182`) says
  the in-memory scheduler has no persistence.
- **Send fires** re-throw the target handler's exception *after* its own resilience attributes have
  run; a scheduler retry repeats partial side effects. **Publish fires** throw an `AggregateException`
  after every handler ran (`CommandProcessor.cs:481`, `:570`); a retry re-runs the ones that succeeded.
- **Type-load / deserialisation failures** (`FireSchedulerRequestHandler.cs:65`, `:72`) are
  deterministic; retry never helps.
- **Post fires:** producer failures are already retried by the outbox producer pipeline, then logged;
  the message stays in the outbox for a sweeper. Only outbox-write and producer-lookup failures reach
  `Execute`.
- **Delayed requeue (ADR 0037):** `InMemoryMessageConsumer.Requeue` removes the message from
  `_lockedMessages` and returns true once `Schedule` returns (`InMemoryMessageConsumer.cs:293`, `:334`).
  A failure at fire time loses it — today by crashing the process. The consumer's rollback catch
  (`:300`, `:341`) only covers a failure thrown synchronously out of `Schedule`, i.e. the inline path.
- **Observability:** `CommandProcessor.SendAsync` already records the exception on the Send span
  when the processor has a tracer. The scheduler has no tracer; adding one changes the public
  `InMemorySchedulerFactory`/constructor surface.

## Scope Notes

- **Same bug, in scope:** both branches of `InMemoryScheduler.Execute` (`:318`, `:329`). This is the
  only callback `InMemoryScheduler` feeds; `InMemoryMessageProducer` has no timers of its own (its
  delayed sends go through the scheduler, `:332-334`, `:362-364`).
- **Similar shape, out of scope (separate issue):** `HeartbeatHostedService`
  (`src/Paramore.Brighter.ServiceActivator.Control/Hosting/HeartbeatHostedService.cs:25`, `:48-55`)
  calls `commandProcessor.Post` from a `System.Threading.Timer` with no catch.
- **Checked, not affected:** `InMemoryMessageConsumer._lockTimer`, `TimeoutPolicyHandler` timer,
  `TimedOutboxArchiver` (has a catch), `TimedOutboxSweeper` and stale-message monitor timers (signal only).
- **#4843:** with the catch in `Execute`, `ReScheduler` stops throwing the handler's exception but
  still returns true after an inline fire. Not made worse. Dispatch-in-`finally`, generations and
  `CleanupTimer` stay unchanged.
- **#4852:** an inline zero/very-short-delay failure changes from "`Schedule` throws" to "logged,
  returns id" — what #4852 would produce anyway once fires stop running inline. It is a visible
  change for callers, including the consumer requeue rollback above (which only matters on the
  inline path; zero-delay requeue bypasses the scheduler via `RequeueNoDelay`).
- **Triage correction:** a producer *send* failure on a Post fire does not reach the scheduler; the
  exposed Post failures are outbox-write and producer-lookup.

## Regression Test

Approved at the test-first gate. Both are red today for the right reason (the fire's exception
escapes `FakeTimeProvider.Advance` from `InMemoryScheduler.Execute`):

- `tests/Paramore.Brighter.InMemory.Tests/Scheduler/When_a_scheduled_request_handler_throws_should_contain_the_failure_and_not_retry.cs`
  — request branch (`InMemoryScheduler.cs:329`): a scheduled Send whose handler throws. Asserts
  nothing escapes `Advance`, and the handler was attempted exactly once after a further hour
  (dropped, not retried). Fails today with `InvalidOperationException: The scheduled handler failed`.
- `tests/Paramore.Brighter.InMemory.Tests/Scheduler/When_a_scheduled_message_has_no_producer_should_contain_the_failure.cs`
  — message branch (`InMemoryScheduler.cs:318`): a scheduled `Message` for a topic with no
  producer, so the fire's `Post` throws from `LookupProducer`. Asserts nothing escapes `Advance`.
  Fails today with `ConfigurationException: No matching producers found in the registry`.
- Test doubles: `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/MyFailingCommand.cs`,
  `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/MyFailingCommandHandler.cs`.

## Fix

`src/Paramore.Brighter/InMemoryScheduler.cs` — both branches of `Execute` now send through
`FireAndLogFailure`, which runs `BrighterAsyncContext.Run(send)` in a try/catch and logs any
exception at Error via a source-generated `Log.ScheduledFireFailed` (fire type, scheduler id,
exception). The failed fire is dropped; no retry. The class is now `partial` for the generated logger.

Unchanged by design: `ScheduleTimer`'s cleanup-and-rethrow (the `OnSchedulerConflict.Throw`
exception from `install()` is still thrown to the caller), `CleanupTimer`/generation semantics,
and dispatch from the `Start`/`Change` `finally` blocks (#4843, #4852).

Both regression tests pass on net9.0 and net10.0; `Paramore.Brighter` builds with 0 warnings.

### Verification

- `Paramore.Brighter.InMemory.Tests`: 247/247 passed (net9.0, net10.0).
- `Paramore.Brighter.Core.Tests`: 2189 passed, 7 skipped (pre-existing), 0 failed (net9.0, net10.0).
- CoreCLR repro against the branch build (`~/.cache/pawprint-brighter/fix4841-asyncctx`):
  `sched-throw` and `sched-resched-throw` exit 0 in 20/20 runs each (baseline: `sched-throw` 134).
- PawPrint, seeds 0–29: `sched-resched-throw` 30/30 exit 0 (baseline: seed 27 → 134);
  `sched-throw` 30/30 exit 0.

