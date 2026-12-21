# Bugfix: BrighterSynchronizationContext.Send blocks forever after a posted callback throws

**Linked Issue**: #4851
**Status**: Verified

## Symptom
Inside `BrighterAsyncContext.Run(async () => await never)`, a foreign thread calls
`sc.Post(_ => throw ...)` and then `sc.Send(_ => {})`. `Send` never returns. The issue reports
27 of 30 seeds hanging under PawPrint and 20/20 on CoreCLR.

Expected: `Send` is documented (`BrighterSynchronizationContext.cs:138-145`) to throw
`ObjectDisposedException` rather than block once the pump has shut down. It should be released
(throw or fault) when the pump dies from a propagated exception.

## Suspected Location
- `src/Paramore.Brighter/Tasks/BrighterAsyncContext.cs:337-343`: the `Execute` drain loop. When
  `task.WaitAndUnwrapException()` rethrows for a `propagateExceptions` entry, the
  `foreach` over `GetConsumingEnumerable()` exits and every later queue entry is abandoned.
- `src/Paramore.Brighter/Tasks/BrighterAsyncContext.cs:105-111`: `Dispose` sets `_shutdown` and
  disposes the queue but never completes or cancels the abandoned tasks.
- `src/Paramore.Brighter/Tasks/BrighterAsyncContext.cs:124-157`: `Enqueue` has already queued
  the `Send` task and `OperationStarted()` was called, so the outstanding count stays above
  zero and `OperationCompleted` (line 160-179, the only other writer of `_shutdown`) never fires.
- `src/Paramore.Brighter/Tasks/BrighterSynchronizationContext.cs:168-181`: `Send` checks
  `IsShutDown` once, right after `Factory.Run`. It is false at that moment, so it falls into
  `task.WaitAndUnwrapException()` and waits on a task nothing will ever run.

## Root-Cause Hypothesis
The `Send` task is enqueued behind the faulting `Post` entry. The `Execute` loop exits by
exception on the `Post` entry, so the `Send` task is never pulled and never completes.
`Run`'s `using` then calls `Dispose`, which sets `_shutdown` and disposes the queue, but nothing
completes or cancels the stranded task. `Send`'s shutdown check ran too early (before shutdown),
so it blocks forever in `WaitAndUnwrapException`.

Falsifiable prediction: with the ordering Post(throw) then Send, the `Send` task is still
`!IsCompleted` after `Run` has thrown, and `IsShutDown` is true by then.

**Suggested fix from the issue (UNVERIFIED, to be proven or refuted in /bugfix:confirm):** when
`Execute` leaves through the propagate path, mark the context shut down and cancel or fault the
tasks still in the queue, which releases the `Send` waiters.

Open questions for confirm: (a) whether cancelling stranded tasks interacts with the
`OperationCompleted` continuation attached in `Enqueue` (double-decrement risk noted in the
`Enqueue` comment); (b) whether a `Send` arriving after the loop has exited but before `Dispose`
(queue still accepting) is also stranded.

## Confirmed Root Cause
`BrighterAsyncContext.Execute` abandons the queue when a `propagateExceptions` entry rethrows, and
nothing ever completes the abandoned entries. A `Send` whose task sits behind the faulting `Post`
waits on a task that no thread will run, and no shutdown path signals that waiter. `Send`'s one-off
`IsShutDown` check (`BrighterSynchronizationContext.cs:174`) cannot catch this, because shutdown
has not happened yet when the check runs.

## Evidence
- [x] Code-trace (hypothesis holds; the open question (b) in triage is answered below):
  1. `Post` enqueues its callback task twice. `Factory.Run` goes through `QueueTask` with
     `propagateExceptions:false` (`BrighterTaskScheduler.cs:54`), then `Post` enqueues the same
     task again with `propagateExceptions:true` (`BrighterSynchronizationContext.cs:134`).
  2. The pump runs the first entry, which faults the task (`BrighterAsyncContext.cs:339`). On the
     second entry `DoTryExecuteTask` no-ops, then `WaitAndUnwrapException` rethrows
     (`:341-342`, `TaskExtensions.cs:29`).
  3. The exception unwinds through `ApplyContext` (`BrighterSynchronizationContextScope.cs:82-83`,
     no catch) and `Execute`'s `finally` (`:346-349`, which only resets `_executing`), so the
     `foreach` over `GetConsumingEnumerable` is abandoned.
  4. A `Send` queued behind it (`BrighterSynchronizationContext.cs:168`) is an `Action` task
     started with `StartNew` (`TaskFactoryExtensions.cs:30-44`). It is never pulled, and
     `IsShutDown` was false at line 174, so line 181 blocks.
  5. `Run`'s `using` then calls `Dispose` (`BrighterAsyncContext.cs:105-111`). That sets
     `_shutdown` and disposes the queue but touches no queued task, so the waiter stays blocked.
  6. `CompleteAdding` is not reached via `OperationCompleted` either, because the stranded task
     and the outer `Run` proxy keep `_outstandingOperations` above zero.
- Red repro to write in `/bugfix:test`: on a foreign thread, `Post(_ => throw)` then
  `Send(_ => {})`, with a timeout. Today `Send` never returns; the expected behaviour is that it
  returns or throws `ObjectDisposedException` promptly.

## Scope Notes
- **Suggested fix: PARTIAL.** The cause matches, but "cancel or fault tasks still in the queue"
  is not implementable on the stranded task itself. `Send` waits on a delegate task made by
  `TaskFactory.StartNew(Action)`, and such a task cannot be completed from outside
  (no `TrySetCanceled`/`TrySetException`). The fix has to give `Send` a waiter that shutdown can
  signal, for example a completion source or event set when the pump dies or on `Dispose`, with
  `Send` waiting on either that or the task. The design choice belongs to the fix step.
- **TOCTOU in `Send` (`BrighterSynchronizationContext.cs:174-181`).** `Dispose` or pump death
  between the `IsShutDown` check and the wait hangs `Send` the same way, even with no throwing
  `Post`. The fix should cover this, so it should key off the waiter signal rather than the
  one-shot check.
- **Window between loop exit and `Dispose`.** The queue still accepts adds, so a `Send` arriving
  then is stranded too. A late `Post` is harmless; it is simply absorbed.
- Same stranding applies to any other waiter on a queued task, but I found no other
  `SynchronizationContext.Send` caller in Brighter (per the issue).
- The existing `Send` remarks (`:138-145`) should be updated to describe the new behaviour.

## Regression Test
`tests/Paramore.Brighter.Core.Tests/Tasks/When_a_posted_callback_throws_should_not_block_a_queued_send.cs`
(`BrighterSynchronizationContextSendTests`). Red on net10.0 and net11.0: the pump fault assertion
passes, then `Send` is still blocked after 5s. The `Post` callback is held on a gate until the
`Send` is queued behind it, which makes the ordering deterministic.

Not covered by a separate test: the `IsShutDown`-check race and the loop-exit-to-`Dispose` window
in the Scope Notes. The first is a timing race with no deterministic trigger; the second is the same
stranding the test already exercises. Both are fixed by the same change.

## Fix
- `src/Paramore.Brighter/Tasks/BrighterAsyncContext.cs`: a shutdown signal (a
  `TaskCompletionSource`) completed by a new `MarkShutDown()`. `MarkShutDown()` replaces the three
  places that set `_shutdown` (`Dispose`, the failed `TryAdd` in `Enqueue`, and the drain in
  `OperationCompleted`), and `Execute` now also calls it when the pump exits by exception.
- `src/Paramore.Brighter/Tasks/BrighterSynchronizationContext.cs`: `Send` waits on its task or the
  shutdown signal (`Task.WaitAny`) and throws `ObjectDisposedException` if shutdown wins. This
  replaces the one-off `IsShutDown` check, which also closes the check-then-wait race. `Send`
  remarks updated.

Result: regression test green on net10.0 and net11.0; all 42 `Tasks` tests pass.
