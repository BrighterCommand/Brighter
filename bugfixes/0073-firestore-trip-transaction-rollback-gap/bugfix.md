# Bugfix: Firestore trip transactions leak their read locks when a step other than an aborted commit fails

**Linked Issue**: none (related to #4812 but separate; see the hypothesis)
**Status**: Verified

## Symptom
Observed: `FirestoreTrippedTopicStore` runs each batch as BeginTransaction, then `BatchGetDocuments` inside the transaction (which takes read locks), then Commit. It rolls back only when `Commit` throws `RpcException` `Aborted`. Any other failure after `BeginTransaction` leaves the server-side transaction open, holding read locks on up to 500 topic documents until the server's lock timeout.

Expected: a transaction that will not be committed is rolled back, whatever the failure, so a later write, recovery write or `EndExpiredAsync` on the same topics is not blocked.

Effect: on the emulator, a later transaction on the same documents waits, then fails with `Aborted "Transaction lock timeout."`. Bug 0072 saw exactly this for the aborted-commit case. No trip is lost: the breaker turns each failure into fallback plus a recovery write. But one leaked lock can make the next calls on the same topics fail too, until the lock expires.

The most likely trigger in practice is a store call that runs past `StoreTimeout`. The breaker enforces the timeout by cancelling the token it gave the store, which reaches the store as a cancellation: a failure other than `Aborted`.

Origin: deferred from bug 0072's Scope Notes (owner decision 2026-12-06), and now asked for by the owner (2026-12-07).

## Suspected Location
Line numbers are for HEAD `baf7d84c0`.
- `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs:152-181` `WriteBatchAsync`. `BeginTransactionAsync` (:155) and `GetStoredAsync` (:156-157) sit outside any try. The building loop is at :161-168. Only `CommitAsync` is guarded (:170-178), and only for `Aborted` (:174).
- `:211-239` `EndBatchAsync`. Same shape: begin at :214, read at :215, build at :219-226, and only the commit guarded, for `Aborted` (:228-236).
- `:139-150` `WriteBatchRetryingOnceAsync` and `:198-209` `EndBatchRetryingOnceAsync` retry an `Aborted` raised anywhere in the batch, including one from `BatchGetDocuments`. Only the commit path rolls back first.
- `:241-252` `TryRollbackAsync` passes the caller's token (`CallSettings.FromCancellationToken(cancellationToken)`, :247) and catches only `RpcException` (:249).
- `:296-314` `GetStoredAsync`: `BatchGetDocuments` (:303), `WithCancellation(cancellationToken)` (:304), `ToStoredTrip(item.Found)` (:309).
- `:316-323` `CommitAsync`.
- `:347-357` `ToStoredTrip`: unguarded `document.Fields[TopicField]` (:354) and `document.Fields[TripTimeField].TimestampValue` (:355).
- `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs:175-193` `BeginStoreCall`: a timeout token (:177) is linked to the caller's token (:178) and passed to the store (:182). `:195-208` `WithinStoreTimeoutAsync`: `WaitAsync` on the linked token (:202). On a timeout it returns null (:204-207) and abandons the store task, which keeps running with the cancelled token.

## Root-Cause Hypothesis
The rollback added in T3.76a and extended in 0072 covers one failure only: an `Aborted` from `Commit`. Every other exit between `BeginTransactionAsync` and a successful `CommitAsync` skips it. No `finally` or catch-all covers the whole span, unlike the `using` transaction scope in the SQL and Spanner stores. On top of that, `TryRollbackAsync` uses the caller's token, so a rollback attempted after a cancellation would itself be cancelled at once.

Each failure point:
1. **Cancellation or failure during `GetStoredAsync` (:303-311): leaks.** Nothing catches it. Which exception type appears is UNVERIFIED: `OperationCanceledException` for a token cancelled before `MoveNext`, or `RpcException` `Cancelled` for a token cancelled mid-stream. 0062 probe F5 saw `RpcException(Cancelled)` on a Firestore streaming call (`bugfixes/0062-nosql-outstanding-count-timeout/bugfix.md:94`). It leaks either way. The type only shapes the fix.
2. **`Aborted` raised by `BatchGetDocuments` itself: may leak.** The retry wrapper retries it without a rollback. It leaks only if the server keeps the first transaction's locks after aborting the read. UNVERIFIED.
3. **Exception from `ToStoredTrip` on a malformed document (:309, :354-355): leaks.** A missing `Topic` or `TripTime` field throws `KeyNotFoundException`, and a `TripTime` that is not a timestamp throws `NullReferenceException`. Neither is an `RpcException`, so there is no retry and no rollback. The `using` at :303 ends the stream but not the transaction.
4. **A cancelled commit, or one that fails with a status other than `Aborted` (`DeadlineExceeded`, `Unavailable`, `Cancelled`): leaks if the commit did not land.** A rollback after an ambiguous failure should be harmless: if the commit landed, the server rejects the rollback and :249 swallows it. UNVERIFIED which status the emulator returns for rolling back a committed transaction. The 0072 rule stands: never *retry* after an ambiguous commit failure. A rollback is not a retry.
5. **`TryRollbackAsync` uses the caller's token (:247): makes the `StoreTimeout` case worse.** After a timeout every RPC on that token is cancelled, so a rollback with it cannot reach the server. If it throws `OperationCanceledException` rather than `RpcException(Cancelled)`, the exception escapes `TryRollbackAsync` and replaces the original error. UNVERIFIED: whether a pre-cancelled gRPC call sends anything, and which exception it throws (Google.Cloud.Firestore.V1 4.4.0 with Grpc.Net.Client).

**Suggested direction (UNVERIFIED — to be proven or refuted in /bugfix:confirm):** cover the whole span from `BeginTransaction` to `Commit`, so that any exit without a successful commit makes one rollback attempt. The rollback uses its own short deadline, not the caller's token, swallows every failure, and the original exception is rethrown. Retries stay `Aborted`-only.

**Tensions the owner must decide:**
- **AC-51** (`specs/0039-circuit-breaker-stale-tripped-topics/requirements.md:329`): "the call ends with the cancellation and starts no further operation". A cleanup rollback after cancellation is a further operation. The generated Firestore cancellation case would not break: its not-held branch fails at `ThrowIfCancellationRequested` before any RPC (`FirestoreTrippedTopicStoreProvider.cs:93-102`). The conflict is with the written AC, not the test.
- **Abandoned-call length:** an awaited rollback lengthens a call the breaker has already abandoned. The in-flight guard holds until the task completes or four times `StoreTimeout` has passed (ADR 0089 :686). Fire-and-forget avoids that but is harder to test.

**ADR and requirements.** Nothing specifies a rollback on a failure other than `Aborted`. ADR 0093 :156 says only "`CallSettings.FromCancellationToken` on every RPC", and :142 and :306 cover the `Aborted` retry. ADR 0089 :468 describes the linked timeout token. ADR 0089 :751 accepts abandoned calls that keep running, and limits the harm on SQL stores with command timeouts. Firestore has no such bound on a held lock. FR-10.5 (`requirements.md:153`) requires honouring the token. NFR-3 (:175) bounds the caller's wait. So this is a gap, not a decision.

**Comparison with other stores.** MsSql (`MsSqlTrippedTopicStore.cs:166-168`), MySql (`MySqlTrippedTopicStore.cs:142, :178`) and Spanner (`SpannerTrippedTopicStore.cs:145-147, :187-189`) open the transaction with `using`, so any exception disposes it, and disposal takes no token. That an ADO.NET transaction disposed uncommitted rolls back is standard, but I did not check it against these provider versions. Whether Spanner 5.12.0 disposal rolls back is UNVERIFIED. PostgreSql and Sqlite open no explicit transaction. MongoDb uses none, and DynamoDB uses per-item conditional writes. Firestore is the only store that manages its transaction lifetime by hand, and the only one with no cleanup on every exit.

**Relation to #4812.** #4812 is a test-coverage gap: the emulator cannot hold the backend, so the held branch of AC-51 is untested (`FirestoreTrippedTopicStoreProvider.cs:88-91`, `tasks.md:3051`, `:3635`). This bug is about what the store leaves behind after a call fails or is cancelled. They overlap in one place: a leaked lock creates exactly the held backend that #4812 cannot simulate. They are still separate defects. This is also separate from #4813.

**Cheapest observable failure per candidate** (all need the emulator; measure the emulator's lock timeout once to set the test's bounds):
- **Malformed document (point 3).** Plant raw documents with a non-transactional `CommitRequest`; the purge test already builds raw requests. Seed a valid topic A, and plant topic B with `EndedAt` set and no `TripTime`, so `ReadLiveAsync` and `EndExpiredAsync` skip it. Call `WriteAsync([A', B'])`: it throws, and its read has locked A. Then write A through a clean store and time it. A leak shows as a stall ending in "Transaction lock timeout". The follow-up must use A, because B would fail again on its own.
- **Cancellation during the read or the commit (points 1 and 4).** Use a handler that delays `BatchGetDocuments` or `Commit`, in the style of `ReviveBeforeFirstTransactionHandler`. Cancel during the delay, then time a clean write on the same topic.
- **`Aborted` from the read (point 2).** Use a variant of `AbortingCommitHandler` that targets `BatchGetDocuments`, and see whether the wrapper's retry stalls.
- **Rollback token (point 5).** Combine the cancellation probe with a counting handler, and check whether a `Rollback` request reaches the server after the cancellation.

## Confirmed Root Cause
**Verdict: CONFIRMED** by code trace and by emulator probes.

`WriteBatchAsync` and `EndBatchAsync` guard only the commit (`FirestoreTrippedTopicStore.cs:170-178`, `:228-236`), and only `when (StatusCode == Aborted)`. The read (`:156`, `:215`), the build loop (`:161-168`, `:219-226`, including `tripTime + _timeToLive` at `:335`, which could overflow) and every other commit failure have no cleanup. Unlike the SQL and Spanner stores, nothing here works like a `using` transaction scope. `TryRollbackAsync` (`:241-252`) also passes the caller's token (`:247`). After a cancellation that token is already cancelled, so the rollback never reaches the server and its `RpcException(Cancelled)` is swallowed at `:249`. If a user's `Configure` sets `ThrowOperationCanceledOnCancellation`, the rollback throws `OperationCanceledException` instead, which escapes `:249` and replaces the original error.

Per failure point:
1. Cancellation or failure during the read, after the read reached the server: **leaks** (probe P5).
2. `Aborted` from the server: **does not leak.** A transaction the server aborted holds no lock (probe P8). A guard over the whole span still rolls it back harmlessly before the retry.
3. A malformed document (`ToStoredTrip` `:354-355`, `KeyNotFoundException` or `NullReferenceException`): **leaks.** Shown by code trace; the locking side is the same as probe P1.
4. A commit that is cancelled or fails with a status other than `Aborted` and does not land: **leaks** (probe P6).
5. A rollback with the caller's token after a cancellation: **does nothing** (probe P3).

**Suggested-fix assessment: CONFIRMED, with refinements.** Once `BeginTransactionAsync` has returned, wrap the read, build and commit in one `try`. In `catch (Exception)`, `await TryRollbackAsync(...)` and then `throw;`. No rollback can follow a successful commit, because after it the method only returns. The guard sits inside the batch method, so the rollback finishes before the `Aborted`-only retry wrapper sees the exception. `TryRollbackAsync` uses no caller token: `CallSettings.FromExpiration(Expiration.FromTimeout(...))`, which is an overall bound that includes Gax's own retries, and it catches `Exception`, not `RpcException`, so a rollback failure can never mask the original error. Retries stay `Aborted`-only, and an ambiguous commit is rolled back, never retried. A failed `BeginTransactionAsync` needs nothing: there is no id, and a transaction with no reads holds no locks (probe P4). The store does not know `StoreTimeout` and has no suitable configured timeout (`OutstandingCountTimeout` is for the count only), so use a private constant of about 2 s.

**Timing:** the breaker swallows an abandoned task's exception unlogged (`DistributedOutboxCircuitBreaker.cs:191`, `:169-171`). It waits on that task through the in-flight guard for up to 4 × `StoreTimeout` (`:47`, `:159-173`). `StoreTimeout` is at least 1 s and defaults to 2 s (`OutboxCircuitBreakerOptions.cs:71`). So an awaited rollback with a deadline of 2 s or less never trips the `InFlightGuardReleased` Warning. Await it, don't fire and forget. The generated cancellation case's held branch asserts "the call should start no further operation once it has ended" (`When_a_trip_store_call_is_cancelled_should_end_the_call.cs:95`) and bounds the call. An awaited rollback inside the call meets both, and a fire-and-forget one would break them. The not-held branch fails before any RPC, so it is unaffected.

## Evidence
- [x] Code-trace (sub-agent, HEAD `baf7d84c0`), per failure point, as summarised above.
- [x] Emulator probes (throwaway console app in the session scratchpad, not in the repo; Google.Cloud.Firestore.V1 4.4.0 against `localhost:8086`, 2026-12-07). The emulator's lock timeout is about 2 s.
  - P1: read in a transaction, then neither commit nor roll back. The follow-up transaction on the same document **fails after 2123 ms with `Aborted "Transaction lock timeout."`**
  - P2: the same, rolled back. Follow-up OK in 65 ms.
  - P3: `Rollback` with a pre-cancelled token. `RpcException Cancelled "Call canceled by the client."`, **no request reached the handler**, and the follow-up fails after 2037 ms (lock still held).
  - P3b: `Rollback` with `CallSettings.FromExpiration(Expiration.FromTimeout(2 s))` and no token. Follow-up OK in 52 ms.
  - P4: pre-cancelled read (only `BeginTransaction` reached the server). `RpcException Cancelled`. Follow-up OK in 20 ms: a transaction with no reads holds no lock.
  - P5: read cancelled mid-stream. `RpcException Cancelled`. Follow-up **fails after 2031 ms**.
  - P6: commit cancelled before it was sent. `RpcException Cancelled`. Follow-up **fails after 2036 ms**.
  - P7: `Rollback` after a successful commit. No error: harmless.
  - P8: a transaction the server aborted with lock timeout. Once the other holder rolled back, the follow-up was OK in 35 ms: the aborted transaction kept no lock.
  - Every cancellation surfaced as `RpcException(Cancelled)` with default channel options, never `OperationCanceledException`.
- [ ] Red repro in the repo: written by `/bugfix:test`.

## Scope Notes
- **Owner decisions (2026-12-07):** (1) diagnosis approved; (2) AC-51 is amended by an owner-approved edit to `requirements.md:329`, adding "...starts no further operation after it ends. A store may roll back its own open transaction, under its own short deadline, before it ends."; (3) ADR 0093 :156 gets an owner-approved edit: every RPC takes the caller's token except the rollback, which runs under its own short deadline. Both edits go in a `docs:` commit.
- **In scope:** `WriteBatchAsync`, `EndBatchAsync` and `TryRollbackAsync` in `FirestoreTrippedTopicStore.cs`.
- **AC-51 (`requirements.md:329`), owner decision needed:** it says "starts no further operation". The recommended reading matches the generated test's wording, "no further operation once it has ended". The suggested amendment: "...and starts no further operation after it ends. A store may roll back its own open transaction, under its own short deadline, before it ends." SQL stores already do cleanup after a cancellation: `await using` transaction disposal rolls back without the caller's token. This is standard ADO.NET behaviour, not checked against the pinned provider versions.
- **ADR 0093 :156** ("`CallSettings.FromCancellationToken` on every RPC") needs an owner-approved edit, because the rollback deliberately uses its own deadline and no caller token.
- **Out of scope, possible follow-ups:**
  - `FirestoreUnitOfWork.RollbackAsync` (`src/Paramore.Brighter.Firestore/FirestoreUnitOfWork.cs:118`) also uses the caller's token. It does no transactional reads, so it takes no read locks, and the user owns its lifetime.
  - One malformed unmarked document makes every `ReadLiveAsync` and `EndExpiredAsync` fail (`QueryUnmarkedAsync` `:280` → `ToStoredTrip`). That is a robustness question, not a leak. Do not make `ToStoredTrip` tolerant here.
- **No parity gap:** SQL and Spanner use `using` transactions. PostgreSql and Sqlite open no explicit transaction. MongoDb and DynamoDB have no transactions. `FirestoreOutbox` and `FirestoreInbox` use plain commits.
- **#4812:** separate. The fix removes the leaked-lock way of holding the backend, but does not help simulate a held backend for that issue.
- **Production:** whether Google's servers hold an abandoned transaction's locks as long as the emulator does is unverified. Their documented lock expiry is longer than the emulator's 2 s, so the harm is likely the same or worse.

## Regression Test
All three need the emulator (`Category=Firestore`) and were approved by the owner one by one (2026-12-07). Each fails today on its follow-up call with `RpcException Aborted "Transaction lock timeout."` after about 4 s (two 2 s lock timeouts, because of the 0072 retry).
- `tests/Paramore.Brighter.Gcp.Tests/Firestore/CircuitBreaker/When_a_firestore_trip_write_fails_on_a_malformed_document_should_release_its_locks.cs` (`FirestoreMalformedDocumentRollbackTests`), point 3. A write of [healthy, malformed-without-TripTime] throws. A clean follow-up write of the healthy topic must succeed with `PriorTripTime` = the first stamp.
- `.../When_a_firestore_trip_write_is_cancelled_during_its_read_should_release_its_locks.cs` (`FirestoreCancelledReadRollbackTests`), points 1 and 5. The new double `TestDoubles/CancelDuringReadHandler.cs` lets the first `BatchGetDocuments` reach the emulator, then cancels the caller. A clean follow-up write must succeed. It also pins the rollback's own deadline: a rollback with the caller's token sends nothing (probe P3).
- `.../When_a_firestore_end_expired_commit_is_cancelled_should_release_its_locks.cs` (`FirestoreCancelledEndExpiredCommitRollbackTests`), point 4 on the end path. The new double `TestDoubles/CancelBeforeCommitHandler.cs` cancels the caller at the first `Commit` and never sends it. A clean `EndExpiredAsync` must end the trip.

## Fix
- `d20e70c75` refactor (no behaviour change): `WriteBatchAsync` and `EndBatchAsync` begin the transaction and hand it to `WriteInTransactionAsync` and `EndInTransactionAsync`.
- fix, `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs`: each batch method wraps its in-transaction call in `try { ... } catch { await TryRollbackAsync(...); throw; }`, so any exit without a successful commit rolls back once and rethrows the original exception. The per-commit `Aborted` guards are gone, because the whole-span guard covers them. `TryRollbackAsync` no longer takes the caller's token. It runs under `CallSettings.FromExpiration(Expiration.FromTimeout(s_rollbackTimeout))` (2 s) and swallows any `Exception`. Retries stay `Aborted`-only (0072).
- Mutation check: giving the rollback a pre-cancelled token turns all three regression tests red (net10.0), so they pin the rollback's own deadline. Reverted.
- Docs (owner-approved, `docs:` commit): AC-51 in `requirements.md` now says "...starts no further operation after it ends. A store may roll back its own open transaction, under its own short deadline, before it ends." ADR 0093's Firestore cancellation cell now says the caller's token is used on every RPC except `Rollback`, which runs under its own two-second deadline.
- Verified 2026-12-07: the Firestore breaker tests (`Firestore.CircuitBreaker` and `CircuitBreaker.Firestore`) pass 50/50 with 1 skip (#4813) on both net9.0 and net10.0. `Category=Firestore` is 107 total, 91 pass, 1 skip, 15 fail on both frameworks: the baseline plus the three new tests, where the 15 are the known Inbox `PermissionDenied` failures. One `//` above `TryRollbackAsync` names the trap it guards against, as documentation.md allows.
