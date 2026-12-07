# Bugfix: Firestore trip write neither retries nor rolls back an ABORTED commit

**Linked Issue**: none (related to #4813 only in that it shares the emulator's lock behaviour; the write path does not contribute to it, see below)
**Status**: Verified

## Symptom
Observed: `FirestoreTrippedTopicStore.WriteAsync` runs each batch of up to 500 topics in a read-write transaction. If that transaction's `Commit` fails with `RpcException` `StatusCode.Aborted`, the exception goes straight to the caller. The store does not retry, and it does not roll back the open transaction. `EndExpiredAsync` does both: it retries an aborted batch once, and it rolls back the aborted transaction first.

Expected: ADR 0093 says the Firestore store retries `ABORTED` for all three contract members, and that only a second `ABORTED` is a store failure. The relational base and the Spanner store already retry the write path once. So one `ABORTED` on a trip write should be retried once, and the aborted transaction should be rolled back so it does not hold the documents' locks until the emulator times it out.

What the breaker sees today: it catches the aborted write as a store write failure. The batch's topics become "unshared" and the instance falls back to its local trips. `StoreStatus` reports the fallback with failure type `RpcException`. A recovery write runs after the next successful read. The trip is not lost, but other instances do not see it until the recovery write succeeds.

Reproduction (not yet run): build the store over `AbortingCommitHandler(abortedCommits: 1)` with `FirestoreTrippedTopicStoreProvider.CreateStoreOver(handler)`, as the T3.76a test does. Call `WriteAsync([trip])`. Today it throws `RpcException` Aborted after 1 commit. Per the ADR it should succeed after 2 commits and store the trip. A real-world trigger is lock contention on one topic document: two instances tripping the same topic at the same moment (AC-11), or a re-trip racing another instance's end-expired transaction (NFR-5).

## Suspected Location
- `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:124-137` `WriteAsync`. It loops `InBatches` and calls `WriteBatchAsync` directly at :133, with no retry wrapper.
- `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:139-159` `WriteBatchAsync`. It is a real transaction, not a plain batched write: `BeginTransactionAsync` (:142), `GetStoredAsync` with `BatchGetDocuments` inside the transaction (:143-144, :274-292, transaction set at :277), then `CommitAsync` (:157). There is no `catch` for `Aborted` and no `TryRollbackAsync`.
- For contrast, the end path: `EndBatchRetryingOnceAsync` at :176-187 (catches `Aborted` at :183 and retries at :185). `EndBatchAsync` at :189-217 rolls back on `Aborted` at :210-213. `TryRollbackAsync` is at :219-230.
- The class remarks at :47-48: "A write and the ending of expired trips each run in transactions that read the documents they change before they commit."
- How the breaker handles a write failure: `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs:298-309` (catch and `RecordWriteFailure`), :128-132, `FallbackState.RecordWriteFailure` :729-736, `StoreStatus` :119, and the recovery write `StartRecoveryWrite` :495 and :507-514.
- How other stores behave: `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs:114-119` (`WriteAsync` goes through `RunWithDeadlockRetryAsync`) and :151-161. `src/Paramore.Brighter.Outbox.Spanner/SpannerTrippedTopicStore.cs:125-126` (`IsDeadlock` is true for `Aborted`, so Spanner retries its write once). `src/Paramore.Brighter.Outbox.MongoDb/MongoDbTrippedTopicStore.cs:134, :146-170` (the write retries once on a duplicate key).
- Tests and test double: `tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker/When_a_firestore_end_expired_transaction_is_aborted_should_retry_once.cs` covers only `EndExpiredAsync`. `tests/Paramore.Brighter.Gcp.Tests/TestDoubles/AbortingCommitHandler.cs:33-60` fails the first N `Commit` calls whatever the caller, so it can be used on the write path too. No Firestore test covers concurrent writes or an aborted write.

## Root-Cause Hypothesis
T3.76a added the `ABORTED` retry and the rollback only to the end-expired path, because that is how its task text scoped the work. The write path also runs a transaction that reads before it commits (`WriteBatchAsync` :142-157), so lock contention can abort it too. It got neither change.

How to test it: a `WriteAsync` over `AbortingCommitHandler(1)` will throw `Aborted` after exactly one `Commit`. If the store commits a second time, or the write succeeds, the hypothesis is wrong. A second check: on the emulator, a write transaction whose commit is faked as aborted keeps its read lock on the document until the lock times out. That behaviour is what led T3.76a to add the rollback. While the lock is held, a following `EndExpiredAsync` or `WriteAsync` on the same topic will stall or abort.

### Is the asymmetry a recorded decision?
The documents disagree. The ADR's general statements cover the write path. The narrower texts (the per-path table cell, the task and the commit) cover only the end path. No text says the write path should *not* retry.

- **ADR 0093, properties table, Firestore row** (`docs/adr/0093-trip-stores-for-every-outbox.md:142`). The write cell ("One transaction per 500 topics: `BatchGetDocuments` in the transaction, the later-of rule in the store, then `Commit`") does not mention retry. The end-expired cell says "`ABORTED` is retried once". So the write cell leaves out the retry but does not exclude it.
- **ADR 0093, roles table** (:306). `FirestoreTrippedTopicStore`: "Transactions in batches of 500; ... retries `ABORTED`". This applies to the store as a whole.
- **ADR 0093, `FirestoreTrippedTopicStore` error conditions** (:386). "the three contract members | ... | An `RpcException` from the client. A second `ABORTED` is a store failure". This covers `WriteAsync` explicitly.
- **ADR 0093, Spanner** (:295, :321). Spanner "retries `ABORTED`" through `IsDeadlock` on every member, including the write.
- **ADR 0089** (`docs/adr/0089-distributed-outbox-circuit-breaker.md:752`). Risk row: "Two instances' batches deadlock on overlapping topics ... A store retries once on a deadlock error ... A second failure is a store failure". This row is about two writes contending, which is the write path. Also :239 ("The write fails or times out | ... The topic becomes unshared") and :685 (nothing is lost).
- **Requirements NFR-5** (`specs/0039-circuit-breaker-stale-tripped-topics/requirements.md:179`). "A trip or re-trip that races the marking as ended of an ended trip leaves the topic tripped ... A fresh trip is never lost." It does not mention retry, but it names exactly the write-versus-end race that can abort a Firestore write.
- **Task T3.76** (`specs/0039-circuit-breaker-stale-tripped-topics/tasks.md:3060-3061`). "The `ABORTED` retry arrives in T3.76a." That promise is under the end-expired bullet only.
- **Task T3.76a** (`tasks.md:3069-3082`). The title and Implementation say end-expired only ("Retry an `ABORTED` end-expired transaction once"). Yet its Covers line cites the ADR's store-wide texts ("A second `ABORTED` is a store failure", "retries `ABORTED`"). The traceability rows at `tasks.md:3555` and :3710 repeat the end-only scope.
- **Commits.** `944288b70` (T3.76a) does not say why the write was left out. `ce357c97d` (T3.76b) only adds the 500-topic write batches. `73db6a628` gap-marks the racing case to #4813.

Reading: this is a gap in how the task was scoped, not a decision. The ADR's store-wide statements (0093 :306, :386) and ADR 0089's deadlock row (:752) cover the write. The task and the end-path table cell narrowed the work, and nothing records why.

### Impact
A failed trip write does no real harm. The breaker catches it (`DistributedOutboxCircuitBreaker.cs:304-309`), keeps the trip locally as unshared, reports fallback through `StoreStatus`, and retries through a recovery write (:495, :507-514). The later-of rule makes that rewrite safe to repeat. The cost is that the trip is not shared for a while and operators see a fallback status. No trip is lost.

The missing rollback matters more on the emulator. The aborted write transaction keeps its `BatchGetDocuments` lock on each topic's document (up to 500 per batch) until the lock times out. Until then the recovery write, another instance's write, or an `EndExpiredAsync` on the same topics can stall or abort.

Side note for confirm (not the main hypothesis): neither `WriteBatchAsync` nor `EndBatchAsync` rolls back when a failure other than `Aborted` happens (for example cancellation or a timeout) between `BeginTransaction` and `Commit`. `EndBatchAsync`'s rollback covers only `Aborted`.

### Could this not be a bug?
Possibly, in two ways.
1. **`ABORTED` cannot happen on the write path.** Unlikely. `WriteBatchAsync` is a real transaction that reads before it commits. The T3.76a task text (`tasks.md:3075`) says the server SDK takes pessimistic locks and that `ABORTED` comes from lock contention. Two writers on one topic, or a writer racing an end-expired transaction, cause exactly that.
2. **It is an accepted design choice:** falling back is good enough for an aborted write. Nothing records that choice, and ADR 0093:386 says the opposite. Only the owner can decide this.

What would decide it in /bugfix:confirm:
- Run `WriteAsync` over `AbortingCommitHandler(1)` against the emulator. Expect one `Commit`, then `RpcException` Aborted. That confirms there is no retry.
- After a faked abort on a write, immediately run `EndExpiredAsync` or `WriteAsync` on the same topic through a normal client, and time it. A stall or abort shows the lock is still held, so the rollback matters.
- Optionally, race 2 or more `WriteAsync` callers on one topic against the emulator and check for a real `Aborted`. That shows the failure happens without the test double.
- Ask the owner whether ADR 0093:386 is meant to cover `WriteAsync`.

### Owner's #4813 hypothesis
Hypothesis: the write path's missing retry and rollback is related to #4813, where 8 racing `EndExpiredAsync` callers all abort with "Transaction lock timeout" on the emulator and none wins. **UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

Assessment: unlikely to be related. In the generated racing case (`tests/Paramore.Brighter.Gcp.Tests/CircuitBreaker/Firestore/Generated/TrippedTopics/When_readers_race_over_an_expired_trip_should_end_it_for_exactly_one_caller.cs`), `WriteAsync` seeds the row once per repetition (:64). It is awaited before the 8 callers start (:67-75), so its transaction has committed and released its locks. Each repetition also uses a new topic (:62), so a lock left by one repetition could not block the next one's document. The racing callers call only `EndExpiredAsync` (:90). The write path could only matter if the seeding write itself failed, and that would show up as a failed seed, not as 0 winners.

Related: #4813 was gap-marked (`73db6a628`, T3.76) before T3.76a added the end-path rollback (`944288b70`). The case is still skipped. Confirm may want to re-run it to see whether the rollback changed #4813, but that is a separate question.

## Confirmed Root Cause
**Verdict: CONFIRMED.** T3.76a (`944288b70`) added the `ABORTED` retry and the rollback only to the end-expired path, because that is how its task text scoped it (`tasks.md:3069-3082`). `WriteBatchAsync` runs the same kind of read-then-commit transaction and got neither. Neither the client library nor Brighter's configuration retries `ABORTED`. ADR 0093 :306 and :386 cover the write path, and nothing records a decision to leave it out.

**Suggested-fix assessment: CONFIRMED.** Retry a write batch once on `Aborted` (a per-batch wrapper, so batches that already committed are not redone), and roll back an aborted write commit, as `EndBatchAsync` does. The retry is safe: `results` is rebuilt from a fresh transactional read, and the later-of rule is idempotent. Retry `Aborted` only. `ABORTED` means nothing was committed. After an ambiguous failure such as `Unavailable` or `DeadlineExceeded`, the commit may have landed, so a retry would read back the caller's own stamp as `PriorTripTime`, and the breaker could read that as a re-trip.

**The owner's #4813 sub-hypothesis: REFUTED as a cause.** The seed write in the racing case is awaited and commits for real, each repetition uses a new topic, and the racing callers call only `EndExpiredAsync`.

## Evidence
- [x] Code-trace
  1. `FirestoreTrippedTopicStore.cs:131-134`: `WriteAsync` calls `WriteBatchAsync` once per batch, with no try/catch and no retry.
  2. `:139-159` `WriteBatchAsync`: `BeginTransactionAsync` (:142), `GetStoredAsync` with `Transaction = transaction` on `BatchGetDocuments` (:277, so the read takes locks), then `CommitAsync` (:157). There is no `catch` and no `TryRollbackAsync`, so an `Aborted` commit reaches the caller and the server-side transaction is left open.
  3. The end path for comparison: `EndBatchRetryingOnceAsync` (:176-187) retries on `Aborted`, and `EndBatchAsync` rolls back (:210-213) through `TryRollbackAsync` (:219-230).
  4. No library retry. I checked this myself: `src/Paramore.Brighter.Firestore/FirestoreConnectionProvider.cs` builds a plain `FirestoreClientBuilder` with only `Credential` and `Configure`, and there is no `RetrySettings`, `FirestoreSettings` or `CommitSettings` under `src/Paramore.Brighter.Firestore` or `src/Paramore.Brighter.Outbox.Firestore`. The store passes only `CallSettings.FromCancellationToken` (:300). The Google.Cloud.Firestore.V1 4.4.0 defaults (`Directory.Packages.props:62`) retry `Commit` only on `ResourceExhausted` and `Unavailable`, never on `Aborted`.
  5. Reachable. The write is a read-write transaction, and Firestore aborts a transaction that loses lock contention, for example two instances tripping one topic, or a write racing `EndBatchAsync`. T3.76a's own reasoning (`tasks.md:3075`) applies to it.
  6. No trip is lost. `DistributedOutboxCircuitBreaker.cs:298-309` catches the failure and calls `RecordWriteFailure` (:729-736), which marks every topic in the call unshared and reports `RpcException` through `StoreStatus` (:119). `ApplyRead` (:488-496) then calls `StartRecoveryWrite` (:507-514), which rewrites the trip under the later-of rule. The cost is that sharing is delayed and operators see a fallback status.
- [ ] Red repro: described here, not yet run (needs the emulator). Use `new AbortingCommitHandler(abortedCommits: 1)` and `_provider.CreateStoreOver(handler)` (`FirestoreTrippedTopicStoreProvider.cs:68-73`), then call `store.WriteAsync([new TopicTrip(topic, stamp)])`. Today it throws `RpcException` Aborted and `handler.Commits == 1`. The test expects success, `Commits == 2`, and the row stored with the stamp. With `abortedCommits: 2` it expects `RpcException` Aborted, `Commits == 2`, and no row.
  - The double works on the write path. I checked this myself: `AbortingCommitHandler.cs:44-45` matches only the `Commit` path, so `BeginTransaction` and `BatchGetDocuments` reach the emulator. A faked abort returns without calling `base.SendAsync`, so the emulator keeps the transaction open with its read locks. The missing rollback can therefore be observed: a retry without the rollback is blocked or aborted by the leaked lock, which is what the T3.76a commit message describes.

## Scope Notes
- **Main fix:** a write-path `ABORTED` retry once per batch, plus a rollback on an aborted write commit. Regression tests go beside the T3.76a test: (a) one abort: success, `Commits == 2`, row stored; (b) two aborts: `RpcException` Aborted, `Commits == 2`, no row.
- **Related gap, needs an owner decision (in scope or follow-up):** neither path rolls back on any other failure between `BeginTransaction` and `Commit`. Examples: cancellation during `GetStoredAsync` (:282), a cancelled or failed commit, an exception from `ToStoredTrip` (:325-335) on a malformed document. An `ABORTED` raised by `BatchGetDocuments` itself is retried on the end path but not rolled back. In each case the transaction holds its read locks until the server times it out.
- **ADR 0093 :142:** the Firestore write cell leaves out "`ABORTED` is retried once", while the end-expired cell has it. It needs amending for consistency with :306 and :386, through `/adr` or an owner-approved edit.
- **ADR 0093 :386 wording:** "the three contract members" includes `ReadLiveAsync`, which is a non-transactional `RunQuery` and does not retry. That is harmless, because a query outside a transaction does not get `ABORTED` from lock contention. The wording could be narrowed to `WriteAsync` and `EndExpiredAsync`.
- **ADR 0089 :752:** the general rule. No change needed.
- **User docs and release notes:** make no claim about Firestore retries. No correction needed.
- **Other backends: no gap.** Relational stores go through `RunWithDeadlockRetryAsync`. Spanner's `IsDeadlock` treats `Aborted` as a deadlock (`SpannerTrippedTopicStore.cs:125-126`). MongoDb retries a duplicate key (`MongoDbTrippedTopicStore.cs:153`). DynamoDB and DynamoDB.V4 use per-item conditional updates with no locks (`DynamoDbTrippedTopicStore.cs:172, :207`).
- **Owner decisions (2026-12-06):** (1) diagnosis approved. (2) The general rollback gap on failures other than `ABORTED` is a FOLLOW-UP, not part of this fix. (3) ADR 0093 gets an owner-approved edit: add "`ABORTED` is retried once" to the :142 write cell and narrow :386 to `WriteAsync` and `EndExpiredAsync`, committed separately as `docs:`.
- **Process:** this is a behaviour change on an approved spec. Any `tasks.md` task needs the owner's approval (CLAUDE.md, *Spec Workflow*).

## Regression Test
`tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker/When_a_firestore_trip_write_transaction_is_aborted_should_retry_it_once.cs` (`FirestoreWriteAbortRetryTests`, `Category=Firestore`, needs the emulator). Approved by the owner 2026-12-06.
- `When_a_firestore_trip_write_transaction_is_aborted_should_retry_it_once`: `AbortingCommitHandler(1)`, then expects one `TripWriteResult` (`PriorTripTime` null, stamp stored), `Commits == 2`, and the trip read back live through a clean store. RED: `RpcException` Aborted thrown out of `WriteAsync`.
- `When_a_firestore_trip_write_transaction_is_aborted_twice_should_fail_and_store_nothing`: `AbortingCommitHandler(2)`, then expects `RpcException` Aborted, `Commits == 2`, nothing live. RED: `Commits` was 1.
- The rollback is pinned indirectly: the double never forwards a faked commit, so the emulator keeps the first transaction's locks, and the retry needs the rollback to get through.

## Fix
`src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs`: `WriteAsync` now calls a new `WriteBatchRetryingOnceAsync`, which retries a batch once on `RpcException` `Aborted`. `WriteBatchAsync` rolls back an aborted commit (`TryRollbackAsync`) before rethrowing. Both mirror the end-expired path.
- Evidence that the rollback is needed: with the retry alone, the one-abort test failed with `Aborted "Transaction lock timeout."`, because the emulator still held the first transaction's lock. With the rollback, both new tests and the T3.76a end-path tests pass on net9.0 and net10.0 (4/4 each).
- `docs/adr/0093-trip-stores-for-every-outbox.md` (owner-approved edit, separate `docs:` commit): the Firestore write cell now says "`ABORTED` is retried once", and the error-conditions row narrows "a second `ABORTED`" to `WriteAsync` and `EndExpiredAsync`.
- Verified 2026-12-07: `Category=Firestore` against the emulator is 104 total, 88 pass, 1 skip, 15 fail on both net9.0 and net10.0, which is the baseline plus the two new tests. The 15 are the known Firestore Inbox `PermissionDenied` failures, outside this fix. The fix adds no comments.
