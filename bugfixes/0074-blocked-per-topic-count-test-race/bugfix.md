# Bugfix: BlockedPerTopicCountTests can record the first per-topic call one second late

**Status**: Verified

## Symptom

`BlockedPerTopicCountTests.When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count` failed once on the CI build of master at 548752c4b (run 48873524319, attempt 1, Core Tests on net10.0). It passed on net9.0 in the same job, passed on the re-run (attempt 2), and passes locally.

```
Assert.Equal() Failure: Collections differ
                                                                           ↓ (pos 0)
Expected: <generated>                                                     [2026-01-01T12:01:00.0000000+00:00, 2026-01-01T12:04:00.0000000+00:00]
Actual:   IEnumerableSelectIterator<StaleTopicCountCall, DateTimeOffset?> [2026-01-01T12:01:01.0000000+00:00, 2026-01-01T12:04:00.0000000+00:00]
   at ...When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count() in .../When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count.cs:line 151
```

Expected: the outbox sees the first per-topic call at the first due time, 12:01:00 on the fake clock. Observed: the outbox saw it at 12:01:01, one step of the test's clock later. The second call, at 12:04:00, was on time.

## Suspected Location

- The test: `tests/Paramore.Brighter.Core.Tests/Observability/StaleMessages/When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count.cs`. At each due time (`now.Second == 0`, `:103-109`) it waits only until the overall count has completed, then moves the fake clock on by one second (`:96-97`). At 12:04:00 it waits for a completed per-topic count (`:126-129`), but at 12:01:00 nothing waits for the per-topic call to reach the outbox. The assertion is at `:151` on master.
- The double: `tests/Paramore.Brighter.Core.Tests/Observability/StaleMessages/TestDoubles/StaleMessageTopicCountingOutbox.cs`, `GetOutstandingMessageCountsByTopicAsync`. It stamps `CalledAt` with `_clock?.GetUtcNow()` when the outbox method runs, not when the monitor decides to call it.
- The monitor: `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxStaleMessageMonitor.cs`. `MeasureAsync` (`:233-254`) starts both counts with `overall?.Start()` and `perTopic?.Start()`; each `CountCall` constructor (`:495-499`) runs the outbox call on the thread pool with `Task.Run(() => CallAsync(count))`. The two calls are independent: the overall count can complete, and be recorded in the readings, before the pool runs the per-topic call.

## Root-Cause Hypothesis

A race in the test, not in the monitor. At 12:01:00 the test waits for the overall count to complete and then advances the fake clock. The per-topic call runs on a separate thread-pool work item. When the pool is busy (the CI runner runs the net9.0 and net10.0 suites side by side), that work item can start after the test has already moved the clock to 12:01:01, so the double stamps the call 12:01:01.

The monitor's own timing does not depend on when the outbox method starts: it takes `started` from its clock before it starts the calls (`:244`) and measures the timeout from there (`:248`). So the measured behaviour is right; only the test's observation of `CalledAt` is unsynchronised.

Proposed fix (**UNVERIFIED, to be proven or refuted in /bugfix:confirm**): at 12:01:00, before the clock moves on, also wait until the double has recorded the per-topic call (`outbox.TopicCountCalls.Count >= 1`), as `When_the_overall_count_blocks_its_thread_should_still_record_the_per_topic_count` already does for its due time.

## Confirmed Root Cause

The test does not wait for the first per-topic call before it moves the clock on. At each due time `MeasureAsync` starts both counts from the loop (`TimedOutboxStaleMessageMonitor.cs:245-246`), and each `CountCall` only queues its outbox call with `Task.Run` (`:498`). The overall count is decided and recorded (`DecideAsync`, `:250`; `CompleteOverall`, `:354`) whether or not the per-topic work item has run yet. At 12:01:00 the test waits only for `Overall/Completed >= 1` (`When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count.cs:103-109`), then advances the clock (`:96-97`). When the pool picks up the per-topic work item after that, the double reads 12:01:01 or later for `CalledAt` (`StaleMessageTopicCountingOutbox.cs:113`).

No production defect: the monitor reads `started` before it starts the calls (`:244`) and measures the timeout and the abandon decision from it (`:248`, `:273`, `:505-506`). A call that starts late on a busy pool just has less of its timeout left. `CalledAt` exists only in the test double.

## Evidence

- [x] Code-trace: as above. Only the test thread moves the fake clock; the monitor's loop runs after `Advance` has returned (`Bell` uses `RunContinuationsAsynchronously`, `:626`, `:630`, and `WhenAnyThenYieldAsync` forces a yield, `:341`), so `started` is 12:01:00 and only the queued per-topic call body can run after the clock moves.
- [x] Red repro: with a 50 ms `Thread.Sleep` added at the start of `GetOutstandingMessageCountsByTopicAsync` for the blocked call (standing in for a slow thread pool), the test fails on net10.0 at the same assertion (`:151` on master), with `Actual: [12:01:03, 12:04:00]`. With the wait below added to the test and the sleep still in place, it passes.

## Scope Notes

- The proposed wait is enough: the double reads the clock before it enqueues the call, so once `TopicCountCalls.Count >= 1` the stamp is already taken, and the clock is still 12:01:00 because only the test moves it. Wrapping it in `Assert.True` makes a timeout fail at the wait instead of later with a misleading message, as `When_a_count_does_not_answer_within_the_timeout_should_abandon_it` does for its count call.
- The other observations in this test (`cancelledAt`, `overallByDueTime`, `whileBlocked`, `topicsBeforeTheNextTopicCall`, the 12:04:00 call) each wait for something that can only happen after what they read, so they do not share the race.
- No other test in `Observability/StaleMessages/` checks `CalledAt` of a call it does not wait for before moving the clock.
- The other `SpinWait.SpinUntil` results in this test are not checked either. That is not this failure, and is left as it is.

## Regression Test

The defect is in the test itself, so the regression test is the existing test,
`tests/Paramore.Brighter.Core.Tests/Observability/StaleMessages/When_the_per_topic_count_is_blocked_should_keep_measuring_the_overall_count.cs`.
It cannot be made to fail on demand without changing the double, so the red run is the one under Evidence: a 50 ms delay in the double's blocked per-topic call fails it at the same assertion, and with the fix the same delayed double passes.

## Fix

At 12:01:00 the test now waits, with `Assert.True(SpinWait.SpinUntil(...))`, until `outbox.TopicCountCalls.Count >= 1` before the clock moves on. No production code changes.
