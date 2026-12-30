# Bugfix: Kafka partial revoke (CooperativeSticky) skips committing acknowledged offsets

**Linked Issue**: #4948
**Status**: Verified

## Symptom
**What happens:** with `PartitionAssignmentStrategy.CooperativeSticky`, a rebalance can take some but not all of a consumer's partitions. When it does, the revoke handler may commit nothing for the revoked partitions, even though their messages were acknowledged. The new owner starts from the last committed offset, so it receives those messages again. The uncommitted offsets also stay in the old owner's in-memory store.

**What should happen:** every acknowledged offset for a revoked partition is committed before the revoke finishes. Offsets for kept partitions stay in the store.

**Not affected:** the default, `RoundRobin`. An eager rebalance revokes every partition, so no offset is ever put back.

**Reproduction (from the issue, not yet re-run here):**
- A real `KafkaMessageConsumer` runs against librdkafka's mock cluster (`test.mock.num.brokers`).
- The topic has 4 partitions with 3 messages each, and all 12 are acknowledged.
- Batch and sweep commits are turned off: `commitBatchSize` is 1000 and the sweep interval is 10 minutes.
- A second consumer joins, and partitions 0 and 1 are revoked from the first.
- Committed offsets are read before either consumer closes.

| Acknowledged last | Committed for P0, P1 | Redelivered |
|---|---|---|
| P0, P1 (the revoked ones), control | 3, 3 | 0 |
| P2, P3 (the kept ones) | 0, 0 | 6 |

The mock cluster rejects commits during an eager rebalance, so `RoundRobin` cannot be checked with it.

## Suspected Location
- `src/Paramore.Brighter.MessagingGateway.Kafka/KafkaMessageConsumer.cs:64` declares `_offsetStorage` as a `ConcurrentBag<TopicPartitionOffset>`.
- `KafkaMessageConsumer.cs:947-996` is `CommitOffsetsFor(List<TopicPartitionOffset>)`. The suspect loop is at `:965-975`:
  ```csharp
  var currentOffsetsInBag = _offsetStorage.Count;
  for (int i = 0; i < currentOffsetsInBag; i++)
  {
      if (!_offsetStorage.TryTake(out var offset))
          break;

      if (revokedTopicPartitions.Contains(offset.TopicPartition))
          toCommit.Add(offset);
      else
          _offsetStorage.Add(offset);
  }
  ```
  This is the same code as `:966-975` at cb69e90, one line lower.
- `KafkaMessageConsumer.cs:268-278` is the partitions-revoked handler. It calls `CommitOffsetsFor(list)` at `:271`, then removes the revoked partitions from `_partitions` at `:277`.
- These also read or write `_offsetStorage`. None of them puts offsets back, so none has the same loop, but they are relevant to the after-effects:
  - `Acknowledge`, `:335-338`, adds the offset and may call `FlushOffsets`.
  - `AcknowledgeOffset`, `:1126-1129`, does the same.
  - `CommitOffsets` (the batch path), `:903-941`, takes up to `_maxBatchSize` offsets and commits them all.
  - `CommitAllOffsets` (used by the sweep and `Close`), `:1010-1045`, takes `Count` offsets and commits them all.
  - `Close`, `:420-448`, calls `CommitAllOffsets` at `:431`.
  - `FlushOffsets` is at `:1203-1220` and `SweepOffsets` at `:1223-1252`.
- The partitions-lost handler, `KafkaMessageConsumer.cs:279-286`, only updates `_partitions`. It does not touch `_offsetStorage`, so offsets for lost partitions also stay in the store.
- Tests in `tests/Paramore.Brighter.Kafka.Tests/MessagingGateway/Reactor/`:
  - `When_partitions_are_revoked_stored_offsets_are_committed_before_close.cs` (class `KafkaMessageConsumerCommitsRevokedOffsetsBeforeClose`) is marked `[Property("Fragile","CI")]` at `:35`. Its `CreateConsumer` (`:159-179`) does not set a strategy, so it uses the default `RoundRobin` (`KafkaSubscription.cs:251`, `KafkaMessageConsumer.cs:139`). It does check before `Close()` (`:127-136`). The issue's claim holds.
  - `When_revoked_partitions_offsets_are_committed.cs` (class `KafkaMessageConsumerCommitOnRevoke`) is marked `Fragile=CI` at `:12` and runs with both `RoundRobin` and `CooperativeSticky` (`:56-57`). It closes `consumerA` and `consumerB` at `:140-141` before checking for replays with `consumerC` (`:147-175`). `Close()` flushes the store, which would hide this bug. The issue's claim holds.
  - `When_committing_offsets_during_revoke_should_not_race.cs` (marked `Fragile=CI` at `:11`, both strategies) only asserts that no exception is thrown (`:138`), so it would not see this bug.

## Root-Cause Hypothesis
**Hypothesis:** in `CommitOffsetsFor` (`KafkaMessageConsumer.cs:965-975`), the first offset the loop takes that belongs to a kept partition is `Add`ed back. On the same thread, the next `TryTake` returns that same offset. Every remaining pass of the loop then takes and re-adds that one item, so no offset behind it is ever looked at.

**Why the same item comes back:**
- `ConcurrentBag<T>` keeps a list per thread. `TryTake` first pops the most recent item from the calling thread's own list, and only takes from other threads' lists when its own is empty.
- The revoke handler runs inside `_consumer.Consume()`, on the message pump thread. `Acknowledge` also runs on the pump thread, so the acknowledged offsets are probably in that thread's own list.
- The `Add` back at `:974` happens on that same thread, so the offset goes to the top of that list.
- The result is that only revoked offsets added *after* the newest kept-partition offset get committed. That matches the issue's table: the control row commits everything, and the failing row commits nothing.

**Other effects to check in /bugfix:confirm:**
- **Concurrent adds:** with the usual single pump thread, nothing calls `Acknowledge` while the revoke handler runs, because it runs inside `Consume`. The background batch and sweep paths are kept out by `_flushToken`. So the `Count` snapshot at `:965` is probably not racing anything. The bug should show up deterministically without any concurrency.
- **Kept-partition offsets:** they stay in the store and should be committed later by a batch commit, the sweep or `Close()`. They are not lost.
- **Revoked offsets left in the store:** they would later be committed by `CommitOffsets` or `CommitAllOffsets` (sweep or `Close`) for partitions this consumer no longer owns. That commit might fail or be rejected. Or, if the broker accepts it from a current group member, it could move the new owner's committed offset backwards, causing another redelivery. Either is a second possible symptom. The same applies to offsets left over after partitions are lost (`:279-286`).
- **Weaker per-partition offsets:** if the loop gets stuck partway, `ReduceToHighestOffsetPerPartition` only sees the revoked offsets taken before the stuck point. Those may not be the highest per partition, but since later acknowledgements have higher offsets and are added later, that is unlikely.

**What would falsify it:**
- A unit-level run (the same thread adds a mix of kept and revoked offsets, kept ones last, then runs the loop's logic) that shows every revoked offset is still taken. That would mean the bag does not return the item just put back.
- Or the issue's mock-cluster reproduction committing the revoked partitions' offsets in the "kept acknowledged last" case.
- Or offsets that were added from a different thread than the revoke handler's, and still get skipped in the same way. That would point to a cause other than per-thread LIFO.

**Suggested fix from the issue:** take everything out of the store first, then put the kept offsets back after the loop. **UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

## Confirmed Root Cause
**Verdict: CONFIRMED.** `CommitOffsetsFor` (`src/Paramore.Brighter.MessagingGateway.Kafka/KafkaMessageConsumer.cs:965-975`) takes items from a `ConcurrentBag<TopicPartitionOffset>` (`:64`) and puts kept-partition items straight back inside the same loop.

- `ConcurrentBag<T>.Add` always pushes onto the calling thread's own work-stealing queue, at the tail.
- `TryTake` first pops from the tail of the calling thread's own queue (LIFO). It steals from other threads' queues (from the head, FIFO) only when its own queue is empty.
- So once the loop re-adds its first kept-partition offset, that offset sits at the tail of the revoke thread's local queue. Every remaining pass pops and re-adds that same item.
- The loop ends when the `Count` snapshot (`:965`) runs out. Revoked offsets behind the stuck item are never looked at, never committed (`:977-985`), and stay in the store.

**The bug does not depend on threads.** Only which revoked offsets slip through changes:
- **Reactor** (the same thread adds and revokes): only revoked offsets acked *after* the newest kept offset are committed.
- **Proactor** (they are added on the pump thread and revoked on a thread-pool thread inside `Task.Run`): only revoked offsets acked *before* the oldest kept offset are committed.

This holds on .NET Core / .NET 5+ (net10.0, net11.0). .NET Framework's `ThreadLocalList` is also LIFO for a local add and take.

## Evidence
- [x] Code-trace:
  1. **Store type.** `KafkaMessageConsumer.cs:64` declares the `ConcurrentBag`. It is the only `ConcurrentBag`/`TryTake` user in the Kafka gateway.
  2. **Revoke handler.** It is registered at `:268-278` and calls `CommitOffsetsFor(list)` at `:271`. Confluent.Kafka runs rebalance callbacks synchronously inside `Consume()`/`Close()`, on the calling thread.
  3. **Where `Consume` runs.** `Receive` calls `_consumer.Consume` at `:524`.
     - Reactor: `Reactor.cs:123` (Receive) and `Reactor.cs:422` (Acknowledge) both run on the pump's LongRunning thread (`Performer.cs:68-78`).
     - Proactor: `ReceiveAsync` wraps `Receive` in `Task.Run` (`:584-595`), so the revoke runs on a pool thread. `AcknowledgeAsync` (`:364-368`) runs on the pump's `BrighterAsyncContext` thread (`Proactor.cs:99`, `:108`).
  4. **Loop.** `:965` snapshots `Count = N`, then `:966-975` makes N passes of `TryTake`, each followed by either `toCommit.Add` or a re-add to the store.
  5. **Same thread.** Items come out newest-first until the first kept item K, which is re-added and then popped on every later pass. This matches the issue's table: "revoked acked last" commits 3,3, and "kept acked last" commits nothing and redelivers 6 messages.
  6. **Cross thread.** The first kept item K is stolen and then re-added into the revoke thread's own local queue. The next `TryTake` pops K locally, so the loop never steals again and is stuck the same way. If an earlier revoke left a stuck item in that pool thread's local queue, even the first pop can return that stale item.
  7. **Leftovers.** The revoked offsets the loop never reached stay in `_offsetStorage`. The handler then drops those partitions from `_partitions` (`:277`).
  8. **Why the tests miss it.**
     - `When_revoked_partitions_offsets_are_committed.cs:140-141` closes both consumers before checking for replays. `Close` calls `CommitAllOffsets` (`:431`, `:1010-1045`), which flushes the leftovers.
     - The "before close" test uses the default `RoundRobin`, so nothing is ever re-added.
- [ ] Red repro (described, not yet run; `/bugfix:test` writes it). It needs no broker.
  - On one thread, add revoked offsets R1 and R2, then kept offset K, and run the loop's logic with the revoked set `{R.TopicPartition}`.
  - Expected: `toCommit` = {R1, R2}. Today: `toCommit` is empty, and the bag still holds R1, R2 and K.
  - Cross-thread variant: add K, R1 and R2 on thread A and run the loop on thread B. `toCommit` is also empty.

**Suggested-fix assessment: CONFIRMED, with two conditions.**
- **Why it works.** Draining until `TryTake` returns false, splitting the offsets into revoked and kept lists, then re-adding the kept list means no item is taken twice. This holds whatever the bag order or thread.
- **Concurrency.**
  - `_flushToken` (`:952`) keeps out the batch, sweep and `Close` paths.
  - `Acknowledge` cannot run during a revoke. On the Reactor the handler runs inside `Consume`. On the Proactor the pump awaits the receive task (`:597-598`).
  - Even if an `Add` did race, draining to empty would just include it. So the `Count` snapshot is no longer needed.
- **Order.** The order of the re-adds doesn't matter, because `ReduceToHighestOffsetPerPartition` (`:890-896`) picks the highest offset per partition.
- **Condition 1.** Re-add the kept offsets *before* `_consumer.Commit` (`:984`), or in a `finally`. Otherwise a `KafkaException` from `Commit` (caught at `:992`) loses the kept-partition offsets.
- **Condition 2.** Re-add them before `_flushToken.Release` (`:989`), so a sweep never sees a half-drained store.
- **Alternative (not needed).** Switching to a `ConcurrentQueue` would also fix the loop, but it is a bigger change.

## Scope Notes
- **In scope: revoked offsets left in the store.**
  - `CommitOffsets` (`:903-941`) and `CommitAllOffsets` (`:1010-1045`, reached from the sweep at `:1241` and from `Close` at `:431`) commit everything they take, with no check of the current assignment.
  - Under the classic protocol, the broker checks the generation and member, not the assignment. So leftover revoked offsets can later be committed with the current generation and move the new owner's committed offset backwards, causing a second redelivery.
  - The fix removes every revoked offset at revoke time, so this follows from the same bug.
  - The regression test should also assert that `StoredOffsets()` (`:879-882`) equals the number of kept offsets after the revoke.
- **Out of scope, separate issue: lost partitions** (filed as #4960, which also covers the timeout path below).
  - The partitions-lost handler (`:279-286`) never touches `_offsetStorage`. Offsets for lost partitions stay in the store, and once the consumer rejoins they can be committed and move another owner's offset backwards.
  - The trigger is different (session timeout or fencing, not a cooperative revoke), and so is the fix: discard the offsets, don't commit them.
- **Out of scope, existing behaviour: the timeout path.** When `CommitOffsetsFor` returns early because `_flushToken` timed out (`:952-956`), every revoked offset stays in the store, with the same after-effect. Note it in the lost-partitions issue.
- **No defect: the other store consumers.**
  - `CommitOffsets` (`:908-916`) and `CommitAllOffsets` (`:1015-1024`) only take offsets, never re-add them.
  - The `Count` snapshot in `CommitAllOffsets` can miss a concurrent add. That is harmless, because the add is picked up next time.
  - No other Kafka consumer class has this loop.
- **Testability.**
  - No test uses librdkafka's mock cluster today. `CommitOffsetsFor` is private and needs a live `_consumer`, and the repo uses no `InternalsVisibleTo`.
  - Broker-free option: move the drain-and-split logic into a small pure helper and unit-test it with same-thread and cross-thread adds.
  - Integration option: set `test.mock.num.brokers` through the consumer's `configHook` (`:143`, `:228-229`). Use CooperativeSticky, ack the kept partitions last, and check committed offsets before `Close()`.
  - `When_revoked_partitions_offsets_are_committed.cs` should check before `Close` (`:140-141`).

## Regression Test
`tests/Paramore.Brighter.Kafka.Tests/MessagingGateway/Reactor/When_partitions_are_partially_revoked_after_acknowledging_kept_partitions_last_should_commit_every_revoked_offset.cs` (class `CooperativeRevokeCommitTests`). Approved by the owner on 2026-12-29.

- **Setup:** it runs against librdkafka's in-process mock cluster (`test.mock.num.brokers`), so it needs no broker and is not marked `Fragile`. The topic has 4 partitions with 3 messages each.
- **Consumer A** is a real `KafkaMessageConsumer` using `CooperativeSticky`, with batch and sweep commits effectively off. It acknowledges every message in partition order, so the partitions it keeps go last.
- **Consumer B** is a raw Confluent consumer with auto-commit off. It joins the group and takes some of the partitions.
- **Checks, before either consumer closes:**
  - every partition B took has committed offset 3;
  - only the kept partitions' offsets (6) are left in A's store.
- **Precondition:** B must not take partition 3, the last one acknowledged.
- **RED:** `Expected to be 3 but found -1001`, so the revoked partitions have no committed offset at all.
- **Control:** a temporary run with the order reversed, so the revoked partitions were acknowledged last, passed. Partitions 0 and 1 were revoked, 3,3 was committed and 6 offsets were left. So the test can see commits made during a revoke. The control was reverted.

## Fix
Changed `src/Paramore.Brighter.MessagingGateway.Kafka/KafkaMessageConsumer.cs` only.

- `CommitOffsetsFor` now calls a new private method, `TakeStoredOffsetsFor`, in place of the loop. That method takes every offset out of the store, splits them into revoked and kept, then puts the kept ones back and returns the revoked ones. No offset can be taken twice.
- The kept offsets go back before `_consumer.Commit` and before `_flushToken` is released, as the two conditions from Confirm require. The `Count` snapshot is gone.
- The old comment above the loop said kept offsets were "put straight back", which described the bug, so it was removed.
- **Results:** the regression test is green on net10.0 and net11.0, and passed 3 more runs on net10.0 (about 22 s each).

## Verification
- **Kafka suite with CI's filter** (`Category!=Confluent`, `Fragile!=CI`) against a local broker:
  - **net11.0:** 275/275.
  - **net10.0:** 274/275. The one failure was `KafkaMessageProducerHeaderBytesSendTestsAsync`, which got an HTTP error from the schema registry on `localhost:8081`. The registry had only just started. That test sends through a producer and never touches the consumer, and it passed on a rerun.
- **The three existing `Fragile=CI` revoke tests,** run locally on net10.0 because CI skips them: all 5 cases passed.
  - `KafkaMessageConsumerCommitsRevokedOffsetsBeforeClose`: 1/1.
  - `KafkaMessageConsumerCommitOnRevoke`: 2/2, for both strategies.
  - `KafkaMessageConsumerCommitRevokeConcurrency`: 2/2.
- **Comment tidy:** two comments in the test body were replaced with a helper method and a named variable, leaving only `//Arrange` `//Act` `//Assert`. The assertions are unchanged, and the regression test still passes on net10.0 and net11.0.
