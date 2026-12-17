# Bugfix: Intermittent NRE in FakeTimeProvider.Advance in ConcurrentSchedulerReplacementTests

**Linked Issue**: none
**Status**: Verified

## Symptom

In `tests/Paramore.Brighter.InMemory.Tests`, about 1 in 40–60 runs of `ConcurrentSchedulerReplacementTests` fails with:

    System.NullReferenceException : Object reference not set to an instance of an object.
      at Microsoft.Extensions.Time.Testing.Waiter.InvokeCallback()
      at Microsoft.Extensions.Time.Testing.FakeTimeProvider.WakeWaiters()
      at Microsoft.Extensions.Time.Testing.FakeTimeProvider.Advance(TimeSpan delta)
      at CoordinatedSchedulerTimeProvider.Advance  (CoordinatedSchedulerTimeProvider.cs:95)
      at ConcurrentSchedulerReplacementTests.<test>  (…should_deliver_only_one_replacement.cs:150 / :187)

- **Cases seen failing:** both methods that call `ReplaceConcurrently` and then `Advance`, across several parameter combinations:
  - `When_replacing_a_schedule_concurrently_should_deliver_only_one_replacement(False, True)`
  - `When_cancelling_concurrent_replacements_should_deliver_no_messages(True, True, True)`
  - `When_cancelling_concurrent_replacements_should_deliver_no_messages(True, True, False)`
- **Reproduction:** 1/40 in Release and 1/60 in Debug with a repeat loop (`dotnet test --filter FullyQualifiedName~ConcurrentSchedulerReplacementTests` run repeatedly). It also failed once on GitHub Actions in a mutato baseline run.
- **Stack shape:** even in Debug, the top frame is `Waiter.InvokeCallback`. No frame from the test double's callback lambda or from Brighter's `InMemoryScheduledTimer` / `InMemoryScheduler` appears above it, so the NRE is thrown when the waiter invokes its own delegate.
- **Earlier assertions pass:** the `ActiveTimerCount` assertions just before `Advance` (lines 149 and 186) pass. They count disposed wrapper timers, not the fake's internal waiters.

**Expected:** the tests pass every time.

## Suspected Location

### FakeTimeProvider (Microsoft.Extensions.TimeProvider.Testing 10.11.1)

Source: [dotnet/extensions](https://github.com/dotnet/extensions), `src/Libraries/Microsoft.Extensions.TimeProvider.Testing/`.

- **`Waiter.cs:30`:** `_callback(_state);` throws if the `Waiter` was constructed with a null callback (`Waiter.cs:21-26`). `readonly` only prevents later changes.
- **`Timer.cs` `Change` (about lines 62-102):**
  - Reads `_timeProvider` into a local as its "not disposed" check.
  - Removes any previous waiter.
  - Builds `new Waiter(_callback!, _state, period.Ticks)` from the timer's fields again.
  - Calls `timeProvider.AddWaiter(...)` on the local.
  - No lock is shared with `Dispose`.
- **`Timer.cs` `Dispose(bool)` (about lines 124-136):** removes `_waiter` only if it is set, then sets `_timeProvider` and `_callback` to null. It takes no lock.
- **`FakeTimeProvider.cs` `AddWaiter` / `WakeWaiters`:** adds whatever waiter it is given, then invokes expired waiters during `Advance`.
- **Version caveat:** the dotnet/extensions checkout used here doesn't contain the 10.11.1 source commit (`4ce23635`). That library directory hasn't changed since September 2025, so it is very likely identical, but confirm should check it against the binary.

### Brighter

- **`src/Paramore.Brighter/InMemoryScheduler.cs` `ScheduleTimer` / `InstallTimer` (about lines 262-304):**
  - On overwrite, `TryUpdate` swaps in the new timer, then `existing.Timer.Dispose()` disposes the old one.
  - The old timer can belong to another thread that is still inside its own `Start`.
- **`src/Paramore.Brighter/InMemoryScheduledTimer.cs`:**
  - `Start` (`:46-60`) runs `install()` and then `TryChange(delay, …)` under `_gate`.
  - `Dispose` / `DisposeAsync` (`:77`, `:79`) call `_timer.Dispose()` without taking `_gate`.
  - `TryChange` (`:81-91`) tolerates `ObjectDisposedException`.

### Test doubles

- **`tests/Paramore.Brighter.InMemory.Tests/TestDoubles/CoordinatedSchedulerTimeProvider.cs`:** `CreateTimer` (`:98-109`) holds the first two timer creations at a barrier, so both replacement threads continue into `Start` together. This widens the race on purpose. `Advance` is at `:95`.
- **`tests/Paramore.Brighter.InMemory.Tests/TestDoubles/TrackedSchedulerTimer.cs`:**
  - `Change` / `Dispose` pass calls through with no serialization.
  - Its `throwOnChangeAfterDisposal` check is time-of-check/time-of-use, and it is off in the failing tests.

## Root-Cause Hypothesis

**Primary, (a) a race inside FakeTimeProvider, triggered by Brighter's concurrent Dispose:** the fake's `Timer.Change` and `Timer.Dispose` are not thread-safe against each other. When thread B disposes a fake timer while thread A is inside `Change` on it, `Change` can build and register a `Waiter` whose callback `Dispose` has just set to null. Because the timer is already disposed, nothing removes that orphan waiter. The next `Advance` past its due time invokes it, and `Waiter.InvokeCallback` throws the NRE.

The interleaving (timer A = replacement 1's timer, B = replacement 2's):

1. Thread 1 runs `A.Start` → `InstallTimer` installs A → `TryChange(1 min)` → fake `Timer.Change`. It passes the "not disposed" read. A was created unarmed, so there is no waiter to remove.
2. Thread 2 runs `B.Start` → `InstallTimer` replaces A with B → `A.Dispose()`. This call is not under A's `_gate`. The fake `Dispose` finds no waiter and sets `_timeProvider` and `_callback` to null.
3. Thread 1 resumes, builds `new Waiter(null, …)` and adds it with a wake-up time one minute away.
4. `Advance(2 min)` wakes the orphan → NRE.

**Who is at fault, ranked:**

1. **(a) FakeTimeProvider: most likely.** A real `ITimer` serializes `Change` against `Dispose`; the fake does not.
2. **(b) The test double: contributing.** It deliberately makes `Change` and `Dispose` overlap on the same fake timer and passes the overlap straight through.
3. **(c) A Brighter race: unlikely to be harmful.** Brighter does dispose a timer that another thread is still arming. With a thread-safe `ITimer` that is harmless, and no Brighter frame is on the stack.

**What would disprove it:** in a failing run, no `Change` overlaps a `Dispose` on the same fake timer, or no waiter with a null callback exists before `Advance`.

**Checks for /bugfix:confirm:**

1. Just before `Advance`, read the fake's internal `Waiters` and each `Waiter._callback` by reflection. Failing iterations should show a null-callback waiter, and passing iterations should not.
2. Write a stress test against `FakeTimeProvider` alone: race `Change(1 min)` on one thread against `Dispose()` on another, then `Advance(2 min)`. An NRE with no Brighter code involved proves (a).
3. As a probe, serialize `Change` and `Dispose` inside `TrackedSchedulerTimer`. Zero failures in about 600 iterations means the overlap at the fake is the whole cause.
4. Check that the 10.11.1 binary's `Timer.Change` / `Dispose` match the cited source.

## Confirmed Root Cause

**Hypothesis (a) holds.** The fault is a check-then-act race between `Timer.Change` and `Timer.Dispose` in FakeTimeProvider (Microsoft.Extensions.TimeProvider.Testing 10.11.1).

- `Change` reads `_timeProvider` as its "not disposed" check (`Timer.cs:40-45`).
- Later it reads `_callback` again from the field to build the waiter: `new Waiter(_callback!, …)` (`Timer.cs:67`).
- It then registers that waiter on the provider it captured earlier (`Timer.cs:68`).
- `Dispose` shares no lock with `Change`. It removes `_waiter` only if one is already set (`Timer.cs:94-99`), then sets `_timeProvider`, `_callback` and `_state` to null (`Timer.cs:101-103`).

If `Dispose` runs to completion between `:40` and `:67`, `Change` registers a `Waiter` with a null callback, and nothing will ever remove it. The next `Advance` past its wake time runs `_callback(_state)` from `WakeWaiters`, outside the waiters lock and without a null check (`FakeTimeProvider.cs:284`), and throws the NRE.

**What upstream already fixed.** dotnet/extensions#5321 (fixing #5316, "NullReferenceException in Timer disposal") copied `_timeProvider` and `_waiter` into locals. It left the field read of `_callback` and the non-atomic sequence as they were.

**How Brighter triggers it.** Brighter disposes a replaced timer while another thread is still arming that timer:
- `InMemoryScheduler.InstallTimer` calls `TryUpdate` and then `existing.Timer.Dispose()` (`InMemoryScheduler.cs:293-295`).
- `InMemoryScheduledTimer.Dispose` does not take `_gate` (`InMemoryScheduledTimer.cs:77`).
- Meanwhile the owning thread is inside `Start` → `TryChange` → `Change` under its own `_gate` (`InMemoryScheduledTimer.cs:50-53`, `:85`).
- `CoordinatedSchedulerTimeProvider.CreateTimer` deliberately releases both replacement threads into `Start` together (`:98-109`).

**Brighter is safe with a thread-safe `ITimer`.** With a real `System.Threading.Timer`, a callback for a replaced or cancelled timer is rejected by `CleanupTimer`'s generation check (`InMemoryScheduler.cs:337-349`). Brighter's only assumption is that `ITimer.Change` and `ITimer.Dispose` are thread-safe with respect to each other. `System.Threading.Timer` meets that assumption and the fake does not.

**Fault ranking after confirm:**
1. (a) FakeTimeProvider: the cause.
2. (b) The test double passes the overlap straight through: the place to fix it on our side.
3. (c) Brighter: no defect.

## Evidence

- [x] **Red repro, FakeTimeProvider only, no Brighter code:**
  - Each iteration uses a new `FakeTimeProvider`, because after an NRE its `_wakeWaitersGate` stays stuck at 1 (`FakeTimeProvider.cs:233-310` has no try/finally).
  - The iteration creates a timer with `Infinite`/`Infinite`. One thread calls `Change(1 min, Infinite)` while another spins 0–8 iterations and then calls `Dispose()`. Then it calls `Advance(2 min)`.
  - Result against the 10.11.1 package binary: **149 NREs in 20,000 iterations (0.75%)**. The stack is identical to the CI failure: `Waiter.InvokeCallback` ← `FakeTimeProvider.WakeWaiters` ← `FakeTimeProvider.Advance`.
  - Source: the session scratchpad, `fakerace/Program.cs`.
- [x] **In-situ probe:**
  - `TrackedSchedulerTimer` was temporarily changed to lock around `inner.Change` and `inner.Dispose`, with `beforeChange` kept outside the lock.
  - `ConcurrentSchedulerReplacementTests` was then looped (Release, net10.0): **0 failures in 400 runs**. At the 1/60 baseline, 400 runs would be expected to fail about 7 times, and the chance of 0 failures by luck is about 0.1%.
  - The baseline without the probe was 1/40 in Release and 1/60 in Debug.
  - The probe has been reverted.
- [x] **Code trace** (sub-agent, opus): every step is cited above.
  - `Waiter` is constructed only at `Timer.cs:67`. A `Timer` is constructed only behind `Throw.IfNull(callback)`, at `FakeTimeProvider.cs:204`.
  - The finalizer cannot run in the middle of `Change`.
  - So a null `_callback` can only come from a `Dispose` that runs during `Change`.
  - The stack has no frame from the wrapper lambda (`CoordinatedSchedulerTimeProvider.cs:100`), which fits only a null delegate.
- **Version:** the local clone has not changed `Timer.cs` or `Waiter.cs` since #5321 (Aug 2024) up to its HEAD (Oct 2026). The repro above runs against the 10.11.1 binary itself.

## Scope Notes

- **The fix belongs on the test side, in `TrackedSchedulerTimer`:**
  - Serialise `inner.Change` against `inner.Dispose` / `inner.DisposeAsync`.
  - **`beforeChange(dueTime)` must stay outside the lock.** Otherwise the activation tests (test `:311-348`, `:355-386`, `:391-421`), which hold a paused activation while the test thread cancels or replaces it, would block until their 10 s timeout.
  - Moving the `throwOnChangeAfterDisposal` check inside the same lock also closes its own time-of-check/time-of-use gap.
- **Rejected: taking `_gate` in `InMemoryScheduledTimer.Dispose`.**
  - It would change production locking to work around a defect in a test library.
  - It would stall the dispose-during-activation behaviour that commit `982a44dd0` relies on.
- **Recommended: report it upstream to dotnet/extensions.** The real fix makes `Change` and `Dispose` atomic. Copying `_callback` into a local would still leak a non-null orphan waiter. Cite #5316 and #5321. This does not block our fix.
- **Same exposure, currently hidden:**
  - `Scheduler/When_scheduling_message_with_existing_id_should_atomically_replace_timer.cs:128-166` runs 100 concurrent `Schedule` calls against a raw `FakeTimeProvider`. That can create orphan waiters, but the test never calls `Advance`, so it cannot fail today.
  - The `TrackedSchedulerTimer` fix does not cover it.
  - Note it, but leave the test alone unless it starts advancing time.
- **A latent production overlap that is safe:** `ReScheduler` (`InMemoryScheduler.cs:152-154`, which calls `Change` under `_gate`) can run against `Cancel` / `CancelAsync` (`:161-166`, `:254-259`, which dispose without `_gate`). This is safe with real timers. In tests it goes through `TrackedSchedulerTimer`, so the same fix covers it.
- **Other `CreateTimer` users in `src` have a single owner and are not affected:**
  - `TimedOutboxStaleMessageMonitor`
  - `KafkaMessageConsumer._sweeperTimer`
  - `InMemoryMessageConsumer._lockTimer`

## Regression Test

- **Test:** `tests/Paramore.Brighter.InMemory.Tests/Scheduler/When_a_tracked_timer_is_disposed_while_it_is_changing_should_wait_for_the_change.cs` (`TrackedSchedulerTimerDisposalTests`). It is a Theory over sync `Dispose` and `DisposeAsync`.
- **Double:** `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/ChangeHoldingTimer.cs`, an inner `ITimer` that holds its `Change` open and records whether it was disposed during that change.
- **RED:** both cases fail with `Assert.False() Failure, Expected: False, Actual: True`. Today's wrapper lets `Dispose` reach the inner timer while `Change` is still in progress, which is the overlap FakeTimeProvider cannot survive.

## Fix

- **File:** `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/TrackedSchedulerTimer.cs`. This is a test-only change; no production code changed.
- **Change:** a per-timer lock now serialises `inner.Change` against `inner.Dispose` and `inner.DisposeAsync`, as a real timer does. Disposal therefore can no longer land partway through FakeTimeProvider's non-atomic `Change`.
- **Left outside the lock:** `beforeChange` and the `throwOnChangeAfterDisposal` check, so the paused-activation tests keep their dispose-during-activation behaviour.
