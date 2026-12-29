# Bugfix: CausationReplayMaxAgeTests flakes when the background expiry scan evicts the replayed message

**Linked Issue**: none
**Status**: Verified

## Symptom

`CausationReplayMaxAgeTests.When_a_causation_replay_restores_a_message_older_than_its_max_age_should_leave_it_out_of_the_sweep`
failed once on a GitHub-hosted runner, in mutato's baseline pass (the unmutated suite, run in-process with other
tests in parallel) on fork CI run 50188049024, attempt 1:

```
Assert.Equal() Failure: Values differ
Expected: 2026-12-04T12:00:00.0000000+00:00
Actual:   2026-12-18T00:00:34.7970648+00:00
```

Expected is the fake-clock start. Actual is the runner's real wall-clock time, unrounded. The failing assertion is
the first one (test line 58), so the later assertions never ran. The test passed on the rerun of the same job and
in two fresh local baseline runs. There is no known way to reproduce it on demand.

What the test does, on a fake clock starting at 12:00:00:

1. Builds the outbox, so `_lastScanAt` is 12:00:00.
2. Adds `m1` at 12:00:00 with a causation id in the context.
3. Sets the clock to 12:10:00 (`start + maxAge`) and calls `MarkDispatched(m1, 12:10:00)`.
4. Advances the clock by one second.
5. Calls `ReplayCausation`, which resets `TimeFlushed` to `MinValue`.
6. Reads `Get(m1).Header.TimeStamp` and asserts it equals `start`.

## Suspected Location

- `tests/Paramore.Brighter.Core.Tests/OutboxMaxAge/When_a_causation_replay_restores_a_message_older_than_its_max_age_should_leave_it_out_of_the_sweep.cs:48-49`
  sets the clock to exactly `start + 10 min`, then calls `MarkDispatched`.
- Same file, `:53-54`: `ReplayCausation`, then `Get(...).Header.TimeStamp`, asserted at `:58`.
- `src/Paramore.Brighter/InMemoryBox.cs:106-123` `ClearExpiredMessages`: the scan fires when the time since the last
  scan is at least `ExpirationScanInterval` (10 min), so a gap of exactly 10:00 fires it. It records `now` and hands
  the work to the cleanup worker.
- `src/Paramore.Brighter/InMemoryBox.cs:162-196` `EnsureCleanupWorker` / `RunCleanupWorker`: the worker runs on a
  thread-pool thread, concurrently with the caller, and calls `RemoveExpiredMessages(expiryRequestedAt)`.
- `src/Paramore.Brighter/InMemoryOutbox.cs:512-528` `MarkDispatched`: calls `ClearExpiredMessages()` (`:515`), so it
  starts the worker before it sets `entry.TimeFlushed` (`:527`).
- `src/Paramore.Brighter/InMemoryOutbox.cs:746-760` `RemoveExpiredMessages`: the filter reads `entry.Value.TimeFlushed`
  twice, at `:751` (`!= MinValue`) and `:752` (`now - TimeFlushed >= EntryTimeToLive`), then removes the matching keys
  at `:758`.
- `src/Paramore.Brighter/InMemoryOutbox.cs:804-818` `ReplayCausation`: writes `entry.TimeFlushed = MinValue` (`:817`)
  with no coordination with the worker.
- `src/Paramore.Brighter/InMemoryOutbox.cs:366` `Get`: returns `new Message()` for a missing id.
- `src/Paramore.Brighter/Message.cs:141-143` and `src/Paramore.Brighter/MessageHeader.cs:439`: a new message's header
  time stamp falls back to `DateTimeOffset.UtcNow`, the real clock.

## Root-Cause Hypothesis

The Actual value can only come from `Get` not finding `m1` and returning `new Message()`, whose time stamp is the
real `UtcNow`. The stored message cannot be re-stamped: `Message.Header` and `MessageHeader.TimeStamp` are init-only,
and nothing copies or replaces the stored message. So `m1` was removed from `Requests` before test line 54. Of the
three removal paths, `Delete` is never called and `Compact` needs at least 2048 entries, which leaves
`RemoveExpiredMessages`.

The reporter's mechanism is only partly right. The exact 10-minute gap does start a background scan with
`now` = 12:10:00. But by the clock the entry is never past its 5-minute time-to-live: `TimeFlushed` is either
12:10:00 (age 0) or `MinValue` (excluded by the first check), and no later call starts another scan.

**Hypothesis (falsifiable):** the filter in `RemoveExpiredMessages` reads `TimeFlushed` twice, and `ReplayCausation`
can change it between the two reads:

1. `MarkDispatched` starts the worker (`InMemoryBox.cs:172`), then the test thread sets
   `TimeFlushed = 12:10:00` (`InMemoryOutbox.cs:527`).
2. The worker reads `TimeFlushed` at `:751`, sees 12:10:00 and passes the `!= MinValue` check.
3. The test thread runs `ReplayCausation` and sets `TimeFlushed = MinValue` (`:817`).
4. The worker reads `TimeFlushed` again at `:752`. `12:10:00 - MinValue` is far more than 5 minutes, so the entry is
   selected.
5. The worker's `TryRemove("m1")` (`:758`) runs before the test thread's `Get`, which returns `new Message()`.

A related, wider window: the filter is lazy and the removal is a separate step, so a replay that lands after a
correct "expired" decision but before `TryRemove` also deletes a message that is no longer dispatched. That path
cannot fire in this test, because an age of 0 never passes the time-to-live check.

**Why it is rare:** the worker must be inside the filter while the test thread runs lines 49-53, a window of
microseconds, and must do its first read after `:527` and its second after `:817`. Running early or late, it sees
`MinValue` and skips the entry. A busy thread pool on a small CI runner, with mutato running many tests in one
process, makes the interleaving reachable.

Reporter's suggested explanation, restated: "the fake-clock advance past `ExpirationScanInterval` starts a background
`ClearExpiredMessages` that evicts the message, and `Get` returns `new Message()` stamped with the real `UtcNow`."
The trigger, the eviction and the fallback stamp match the code; the claim that the entry is evicted for being past
its time-to-live does not. **UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

## Confirmed Root Cause

**Verdict: CONFIRMED.** `InMemoryOutbox.RemoveExpiredMessages` (`src/Paramore.Brighter/InMemoryOutbox.cs:746-760`) runs
on a thread-pool worker at the same time as the caller, and its filter reads `entry.Value.TimeFlushed` twice with no
synchronisation: at `:751` (`!= MinValue`) and at `:752` (`now - TimeFlushed >= EntryTimeToLive`). `OutboxEntry` is a
class (`:45`) with a plain mutable auto-property (`:55`), and `ConcurrentDictionary` stores the reference, so both
reads see the same live object that `ReplayCausation` writes at `:817`.

When the first read sees 12:10:00 (written by `MarkDispatched` at `:527`) and the second sees `MinValue` (written by
the replay), the age is `12:10:00 - 0001-01-01`, far above 5 minutes. The worker selects `m1`, and `TryRemove` at
`:758` runs before the test's `Get`. `Get` misses at `:366` and returns `new Message()`, stamped with the real
`DateTimeOffset.UtcNow` (`MessageHeader.cs:439`).

A second defect sits on top of the first: selection (lazy `Where`) and removal (`TryRemove(key)`) are a non-atomic
check-then-act. A replay that lands after a correct "expired" decision still deletes a message that is no longer
dispatched. That breaks the documented rule (`InMemoryOutbox.cs:76-79`) that undispatched messages are never removed
by compaction or expiry.

## Evidence

- [x] Code-trace:
  1. **Fake clock throughout.** The outbox passes its `TimeProvider` to `InMemoryBox` (`InMemoryOutbox.cs:99-100`).
     `_lastScanAt` starts at the fake 12:00:00 (`InMemoryBox.cs:50,53`), and `ClearExpiredMessages` uses the same
     provider (`InMemoryBox.cs:108`).
  2. **Nothing fires before test line 49.**
     - `Add` calls `ClearExpiredMessages` with 0 elapsed, so it returns (`InMemoryBox.cs:110-112`).
     - The count is below 2048, so nothing is compacted (`InMemoryBox.cs:137-140`).
     - The new entry's `TimeFlushed` is `MinValue` (`InMemoryOutbox.cs:147`).
  3. **The scan fires at exactly 10:00.** `MarkDispatched` calls `ClearExpiredMessages()` first (`InMemoryOutbox.cs:515`).
     Elapsed is exactly 10 min, the guard is strict `<` (`InMemoryBox.cs:111`), and the interval defaults to 10 min
     (`:76`). It records `_expiryRequestedAt = 12:10:00` (`:119`) and starts `RunCleanupWorker` on the thread pool
     (`:172-176`), which calls `RemoveExpiredMessages(12:10:00)` (`:189`). Only then does `MarkDispatched` write
     `TimeFlushed = 12:10:00` (`InMemoryOutbox.cs:525-527`).
  4. **The time-to-live is 5 min.** The test does not set `EntryTimeToLive`, so the default applies (`InMemoryBox.cs:68`).
  5. **No single consistent read can select `m1`.**
     - Reading `MinValue` before `:527` excludes it at `:751`.
     - Reading 12:10:00 gives age 0, so `:752` excludes it.
     - Reading `MinValue` after `:817` excludes it at `:751`.
     - Only the split read (12:10:00 at `:751`, `MinValue` at `:752`) selects it. `now - MinValue` does not throw: it
       is about 6.4e17 ticks, within `TimeSpan` range.
  6. **No second scan.**
     - `Advance(1s)` moves the clock to 12:10:01.
     - `ReplayCausation` does not call `ClearExpiredMessages` (`:804-827`).
     - `Get`'s own call (`:356`) sees 1 s elapsed.
  7. **No other route gives a real-clock time stamp.**
     - The only `TryRemove` sites are expiry `:758`, compaction `:774` (needs at least 2048 entries) and `Delete`
       `:788` (never called).
     - `TryAdd` never overwrites.
     - `Message.Header` (`Message.cs:75`) and `MessageHeader.TimeStamp` (`MessageHeader.cs:329`) are `init`-only.
     - The outbox and the clock are created per test.
     - So the value can only come from `new Message()` → `Message.cs:143` → `MessageHeader.cs:439`.
  8. **The window.** The worker must evaluate `:751` after `:527`, be descheduled while the test runs lines 50-53, then
     evaluate `:752` and reach `:758` before `Get`'s `TryGetValue` (`:366`). This is sub-microsecond, which fits "once
     on a 2-vCPU hosted runner under parallel in-process load, never locally".
- [ ] Red repro: there is no cheap deterministic seam. The reads sit in a lambda over a non-virtual property, and the
  worker never calls `TimeProvider`, so a test cannot hold the worker between them. Only a probabilistic stress loop is
  possible, and it is not a reliable red test.

**Suggested-fix assessment: PARTIAL.** The reporter is right about three things: the trigger (the 10-minute fake-clock
advance starts a background scan), the eviction, and the `new Message()` fallback stamped with the real `UtcNow`. They
are wrong about the cause: `m1` is never past its time-to-live. Changing the test's clock values or the scan interval
would hide the flake and leave the production race in place.

## Scope Notes

- **Minimal fix at `InMemoryOutbox.cs:746-760`.**
  - Reading `TimeFlushed` once into a local fixes this test's flake.
  - That leaves the check-then-act gap. Re-check the condition atomically with the removal, either:
    - with a per-entry lock taken by the sweep (re-check plus `TryRemove`) and by the writers at `:527` and `:817`; or
    - with copy-on-write replay (`TryUpdate(key, newEntry, oldEntry)`) plus compare-and-remove in the sweeps
      (`TryRemove(KeyValuePair)`).
  - `TryRemove(KeyValuePair)` alone does not help, because replay mutates the same object in place.
- **`Compact` has the same check-then-act** (`InMemoryOutbox.cs:762-776`).
  - `:766` filters on `TimeFlushed != MinValue`, `:767` re-reads it as the sort key, and `:774` removes.
  - A replay in between gives a `MinValue` sort key, so the just-replayed, undispatched message sorts *first* and is
    removed preferentially. That is message loss under load at 2048 or more entries.
  - The fix should cover `Compact` too.
- **`DispatchedMessages` double-reads** (`InMemoryOutbox.cs:307`: `TimeFlushed != MinValue && TimeFlushed <= age`).
  - It is read-only, so the worst case is an inconsistent result, not data loss.
  - Reading the field once fixes it.
- **`TryRemove(key)` at `:758` and `:774` can remove a re-added entry.** If the id is deleted and re-added between
  selection and removal, the new entry goes. This is an edge case; compare-and-remove closes it.
- **`InMemoryInbox` is not affected.** Its `RemoveExpiredMessages` / `Compact` (`InMemoryInbox.cs:328-355`) read the
  get-only `WriteTime` (`:81`), and entries are only `TryAdd`ed.
- **Database-backed outboxes** have no background worker; their delete is a single SQL statement. They are out of scope.
- **Doc nit (not part of this fix):** `InMemoryBox.cs:72` says `ExpirationScanInterval` "defaults to 5 mins", but
  `:76` sets 10 min.
- **Process:** the fix touches `src/`, so it belongs on its own branch off `master`, not on the mutation-testing PR.

## Regression Test

All three tests are stress loops: a test cannot hold the background worker between the two reads, because they sit
in a lambda over a non-virtual property. The clock never moves and every dispatch is stamped "now", so correct code
never removes or reports a message in any of them. They cannot fail by chance once the double reads are gone.

- `tests/Paramore.Brighter.InMemory.Tests/Outbox/When_a_causation_replay_races_an_expiry_sweep_should_keep_every_replayed_message.cs`
  - **Scenario:** 1000 messages under one causation, `ExpirationScanInterval = 0`. 1000 rounds of "mark all
    dispatched, replay the causation".
  - **Expected:** `EntryCount == 1000`. **Actual today:** typically 700–995.
- `tests/Paramore.Brighter.InMemory.Tests/Outbox/When_a_causation_replay_races_a_compaction_should_keep_every_replayed_message.cs`
  - **Scenario:** 1000 older dispatched messages and 500 replayed ones, with `EntryLimit = 1500`,
    `CompactionPercentage = 1.0` and `EntryTimeToLive = TimeSpan.MaxValue` (so expiry cannot interfere). Each of 500
    rounds dispatches the 500, adds one new message (so one older message is compacted), then replays.
  - **Expected:** all 500 replayed messages survive. **Actual today:** 120–280.
  - **Why so many are lost:** `OrderBy` computes its keys only after the `Where` has buffered the whole dictionary, so
    a replay anywhere in that pass gives the message a `MinValue` key, and it is removed first.
- `tests/Paramore.Brighter.InMemory.Tests/Outbox/When_a_causation_replay_races_a_dispatched_messages_read_should_not_report_the_replayed_messages.cs`
  - **Scenario:** a dedicated thread loops "dispatch now, replay" while the test calls
    `DispatchedMessages(dispatchedSince: 1 min)` 1000 times.
  - **Expected:** nothing reported. **Actual today:** replayed messages are reported.

**RED observed:** every run, on 16, 4 and 2 cores and on net9.0 and net10.0. On 1 core, only some runs.

**Right reason:** temporarily reading `TimeFlushed` once in each method turned the matching test green on every run.
`src/` was then reverted.

**Thread pool:** the contending loop runs on a dedicated thread (`TaskCreationOptions.LongRunning`). On a test-thread
loop with 2 pool threads, the outbox's cleanup worker is not scheduled until the loop ends, and the tests pass without
ever racing.

**Not covered (out of scope, user decision at the test gate):**
- **Check-then-delete.** The sweep or compaction correctly selects an entry, then a replay lands before `TryRemove`.
  The window is a few instructions, and holding the sweep there would need a new `src/` seam. Record it as a known
  follow-up.
- **`TryRemove(key)` removing a re-added entry.** This is the same compare-and-remove family, also deferred.

## Fix

**File changed:** `src/Paramore.Brighter/InMemoryOutbox.cs`. Each predicate now reads `OutboxEntry.TimeFlushed` once
per entry, so a concurrent `ReplayCausation` cannot split one decision across two values.

- **`RemoveExpiredMessages`:** the filter passes `entry.Value.TimeFlushed` once into `HasExpired(timeFlushed, now)`.
- **`Compact`:** projects `(Key, TimeFlushed)` first, then filters and orders on that one snapshot. A replay during
  the pass can no longer give a dispatched-looking entry a `MinValue` sort key.
- **`DispatchedMessages`:** the filter passes `oe.TimeFlushed` once into `WasDispatchedBy(timeFlushed, cutoff)`.

**Results:**
- All three regression tests pass in every run: 5 runs each on 1, 2, 4 and 16 cores, on net9.0 and net10.0.
- `InMemory.Tests` Outbox namespace: 67 passed.
- `Core.Tests` OutboxMaxAge / CausationReplay: 23 passed.

**Left out of scope:** the check-then-delete gap and `TryRemove(key)` removing a re-added entry, as recorded under
Regression Test.
