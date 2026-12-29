# Bugfix: Sqlite trip store write fails with `database is locked` when many concurrent writers share one trip file

**Linked Issue**: #4939 (item 1)
**Status**: Verified

## Symptom

**Observed:** `SqliteTrippedTopicStoreConfigurationTests.When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file` fails now and then on sqlite-ci. It failed 3 times in 3 days: #4920 run 50720564225, and #4936 run 51967902137 attempts 1 and 2.

- **Exception:** `Microsoft.Data.Sqlite.SqliteException : SQLite Error 5: 'database is locked'`.
- **Thrown from:** `SqliteTrippedTopicStore.WriteCoreAsync` (`SqliteTrippedTopicStore.cs:176`), via `SqliteDataReader.NextResult` → `ThrowExceptionForRC`.
- **Call path:** through `SqliteAbandonOnCancelGuard.RunAsync` and `RelationDatabaseTrippedTopicStore.RunWithDeadlockRetryAsync`.
- **Duration:** xUnit reported the test at **[3 s]**.

**Expected:** two stores sharing one WAL trip file both write all 50 topics. A final read then sees 50 live trips, each stamped `s_stamp + 2s`.

**The failing CI runs used the default 2 s command timeout, not 30 s.** At the CI merge parent `6a47a0da6`, the test built both stores with no `commandTimeout` (lines 69–70). The stores therefore used the base default of 2 s (`RelationDatabaseTrippedTopicStore.cs:46`). The CI failures were at line 84, the second `Task.WhenAll` burst (run 51967902137 attempt 1, [3 s]), and at line 83, the first burst (attempt 2, [2 s]).

The 30 s `s_commandTimeout` (HEAD test line 43, used at lines 72–73) first appears in `613e06d39` ("test: migrate test suite to TUnit"), which is newer than the failing runs. Its comment says "the default timeout is too short when many of them run at once". That change may already hide the test failure. It does not change the production default. (Checked by the main agent: `git show 6a47a0da6:<test>` and `git log -S s_commandTimeout`.)

**Reproduction, as it ran in CI:**

1. Use a temp-file database with `Pooling=False` and `PRAGMA journal_mode=WAL`.
2. Create two `SqliteTrippedTopicStore`s over it, using the default timeout.
3. Fire 50 single-trip `WriteAsync` calls at once, split across the two stores.
4. Run on a loaded 2–4 vCPU runner, with other lock-heavy Sqlite tests in the same process: `SqliteRunnerLockTimeoutBoundsContentionTests`, `AsyncOutstandingSweepNoTimeoutTests` and `WaitOnAbandonedReadTests`.

## Suspected Location

Brighter:

- `src/Paramore.Brighter.Outbox.Sqlite/SqliteTrippedTopicStore.cs:164-181` (`WriteCoreAsync`):
  - :170 opens a new connection per call; the test turns pooling off.
  - :171 creates the command with the store's timeout.
  - :176 is the `ExecuteReaderAsync` that throws.
- `src/Paramore.Brighter.Outbox.Sqlite/SqliteTrippedTopicStore.cs:112-118` (`IsDeadlock`) retries only `SQLITE_BUSY_SNAPSHOT` (517). Its remark says plain `SQLITE_BUSY` is left to Microsoft.Data.Sqlite, which retries it until the command timeout.
- `src/Paramore.Brighter.Outbox.Sqlite/SqliteTrippedTopicStore.cs:50`, `:141-144`: every write goes through `SqliteAbandonOnCancelGuard`.
- `src/Paramore.Brighter.Outbox.Sqlite/SqliteAbandonOnCancelGuard.cs:38-58`: with `CancellationToken.None`, each call is a `Task.Run` (line 50). So 50 concurrent writes take 50 pool threads, each blocking in a synchronous busy loop.
- `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs`:
  - :46 sets the 2 s default command timeout.
  - :68 and :352 round it to whole seconds.
  - :179-184 `CreateCommand` sets `command.CommandTimeout`.
  - :152-162 `RunWithDeadlockRetryAsync` retries once, gated by `IsDeadlock`.
- `src/Paramore.Brighter.Sqlite/SqliteConnectionProvider.cs:70-76` creates and opens a new `SqliteConnection` per call. It sets no `busy_timeout` PRAGMA and no `Default Timeout`.
- Test (HEAD): `tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker/When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file.cs:43,49,72-73,86-87`.
- Production caller: `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs:300` calls `_store.WriteAsync`. Lines 304-309 catch the failure, call `RecordWriteFailure`, and fall back to an unshared, local-only trip (`AnnounceUnshared`).

Microsoft.Data.Sqlite (release/10.0):

- `SqliteDataReader.cs:158-174` (`NextResult`) loops `while (IsBusy(rc = sqlite3_step(stmt)))`. It stops once elapsed time reaches `CommandTimeout * 1000`; otherwise it calls `sqlite3_reset` and `Thread.Sleep(150)`. It throws at :174.
- `SqliteDataReader.cs:209-210`: `IsBusy` matches `SQLITE_LOCKED | SQLITE_BUSY | SQLITE_LOCKED_SHAREDCACHE`.
- `SqliteCommand.cs:481-495` has the same loop around `sqlite3_prepare_v2`. A failure there would show the `PrepareAndEnumerateStatements` iterator in the stack, and the CI stack does not show it.

## Root-Cause Hypothesis

**H1 (most likely): the 2 s default command timeout expires while writers poll for a contended, unfair WAL write lock.**

- In the failing runs, 50 concurrent upserts, each on a new unpooled connection, compete for the single WAL writer lock.
- Each `sqlite3_step` returns `SQLITE_BUSY` (rc 5) at once. Microsoft.Data.Sqlite then polls every 150 ms until `CommandTimeout`, which was 2 s.
  - From memory and unverified: Microsoft.Data.Sqlite does not install `sqlite3_busy_timeout`.
- Polling is not first-come-first-served, so one writer can lose ~13 polls in a row.
- Each lock hold covers the upsert and the WAL commit. CPU and IO pressure from parallel tests lengthen it, and 50 blocked pool threads add scheduling pressure.
- So a writer runs out its 2 s and the library throws rc 5. `IsDeadlock` rejects rc 5 on purpose, so the error reaches the caller.

This fits the evidence:

- The error code is 5, not 517, so it came from the `IsBusy` loop after the timeout.
- The test took 3 s: about 2 s of polling plus setup.
- It failed in the second burst, after the first burst had grown the table and the WAL.

**How to prove or refute H1 (in /bugfix:confirm):**

- (a) At `6a47a0da6`, or HEAD with the timeout argument removed, loop the test (e.g. 200×) under CPU stress or with a larger `WRITE_COUNT`, and get the failure. Then pass 30 s and see the failure rate drop to ~0.
- (b) Probe elapsed time around `ExecuteReaderAsync` (`SqliteTrippedTopicStore.cs:176`). Under H1, every failure takes about `CommandTimeout` (≥ 2.0 s, < 2.2 s).
- (c) Log `SqliteExtendedErrorCode` on failure. Under H1 it is 5, not 517 or 261.

H1 is refuted if failures come well under the timeout.

**H2 (the issue's hypothesis): "no busy timeout, so a colliding write fails at once; the store should set a busy timeout."** **UNVERIFIED — to be proven or refuted in /bugfix:confirm.**

- Half right: the store and the provider set no `PRAGMA busy_timeout`.
- The "fails at once" part conflicts with the library source. It retries rc 5 until `CommandTimeout`, which Brighter sets at `RelationDatabaseTrippedTopicStore.cs:182`.
- No path that skips the retry loop fits the stack and the error code:
  - An extended code such as 517 would not match `IsBusy`, but the error is rc 5.
  - The post-first-step loop (:186-187) applies only to statements with no result columns, and the upsert has RETURNING.
  - Connection open is not in the stack.
- A `busy_timeout` would replace polling with SQLite's own handler, but that handler is still bounded and still unfair.
- Probe (b) decides it: failures at ≪ 2 s support H2; failures at ≈ 2 s refute it.

**H3 (lower): another test in the same process holds this file's lock.**

- The database path is unique per test instance, so another test cannot hold this file's lock directly.
- Parallel tests can only add load, which amplifies H1.
- To check: loop the test alone and compare its failure rate with the full suite.

**Production impact (to confirm):**

- If H1 holds, this is not test-only. The production default is the same 2 s.
- The trip table sits in the outbox's Sqlite database (`SqliteTrippedTopicStore.cs:37`). So anything holding the write lock for more than ~2 s fails trip writes with `database is locked`: a second store or process, a burst of trips, or an outbox write or sweep on the same file.
- The failure is contained. `DistributedOutboxCircuitBreaker.cs:304-309` falls back to an unshared, local-only trip, so cross-instance sharing is lost for that trip, but nothing crashes.
- HEAD's 30 s in the test hides only the test symptom.

## Confirmed Root Cause

**Verdict:** H1 is CONFIRMED and reproduced. H2 is refuted ("fails at once" is false). H3 is refuted as a cause: other tests only add load.

**Correction to the triage:** the triage argued that "rc 5, not 517, proves the busy loop". That is wrong. Extended result codes are off, so a BUSY_SNAPSHOT condition also surfaces as rc 5 and goes through the same loop. What proves the loop is the failure duration, not the error code.

**Cause:**

1. At `6a47a0da6` both stores used the 2 s default command timeout (`RelationDatabaseTrippedTopicStore.cs:46,68`), stamped on each command at `:182`.
2. Each of the 50 concurrent writes runs on its own thread (`SqliteAbandonOnCancelGuard.cs:50`), opens its own unpooled connection, and runs an autocommit `INSERT … ON CONFLICT … RETURNING` (`SqliteTrippedTopicStore.cs:170-176`). All of them compete for the single WAL write lock.
3. Neither Microsoft.Data.Sqlite 10.0.16 nor Brighter installs a SQLite busy handler. So `sqlite3_step` returns `SQLITE_BUSY` at once to every writer that loses.
4. The driver then polls: reset, `Thread.Sleep(150)`, retry. It gives up only once elapsed ≥ `CommandTimeout * 1000` (`SqliteDataReader.cs:158-170`).
5. The polling is unfair, so one writer can lose every poll for the whole 2 s. It then throws rc 5 (`:174`). `IsDeadlock` rejects plain BUSY (`SqliteTrippedTopicStore.cs:117-118`), so the exception reaches the caller.

The defect is a fixed 2 s ceiling on an unfair, coarse polling wait for the write lock. It is not a missing retry.

## Evidence

- [x] **Code-trace.**
  - Microsoft.Data.Sqlite release/10.0 never calls `sqlite3_busy_timeout`, `sqlite3_busy_handler` or `sqlite3_extended_result_codes`.
  - Open (`SqliteConnectionInternal.cs:95-139`) only opens the database plus optional pragmas.
  - `SqliteCommand.cs:187`: `CommandTimeout => _commandTimeout ?? _connection?.DefaultTimeout ?? 30`.
  - In `NextResult`, a rc 5 thrown at `:174` can leave the loop only through the timeout break (`:160-163`). It therefore proves at least `CommandTimeout` had elapsed.
  - Other paths don't match the CI stack:
    - The `:184-187` loop is skipped, because the upsert has RETURNING.
    - `Read()` and prepare-time BUSY would show other frames.
    - Connection open is not in the stack.
  - The timer starts inside `NextResult`, so time spent queued for a thread-pool thread doesn't count.
  - The CI durations fit ~2 s of polling:
    - Failing at line 83 at [2 s] is what H1 predicts.
    - The 517 retry path would need two full timeouts (≥ 4 s).
- [x] **Red repro.** Scratch worktrees at `6a47a0da6` and HEAD, net10.0, 8-core Mac; both removed afterwards.

  | Commit | Conditions | Runs | Failures |
  |---|---|---|---|
  | `6a47a0da6` | no load | 40 | 0 |
  | `6a47a0da6` | 16 CPU hogs | 40 | 0 |
  | `6a47a0da6` | `DOTNET_PROCESSOR_COUNT=2` + hogs | 30 | 0 (faster: fewer concurrent pollers) |
  | `6a47a0da6` | `DOTNET_ThreadPool_ForceMinWorkerThreads=0x40` + hogs | 30 | **1** |
  | HEAD (30 s test timeout) | same `0x40` + hogs | 30 | 0 |

  - The one failure was rc 5 `database is locked` at line 84, test [3 s]: exactly CI log 1.
  - Passing runs under that load were [1 s]×7, [2 s]×18, [3 s]×4, so writes run close to the 2 s ceiling.
  - The forced minimum thread count stands in for CI, where blocking tests in the same process have already grown the thread pool.
  - The existing `When_a_sqlite_write_lock_is_held_past_the_command_timeout_should_fail_without_a_retry.cs:83-95` already pins the single-attempt, timeout-bounded BUSY behaviour.

**Suggested-fix assessment:**

- **The issue's "the store should set a busy timeout": PARTIAL.**
  - The premise is right: no busy handler is installed.
  - "Fails at once" is wrong.
  - A `PRAGMA busy_timeout` would give finer backoff and a better chance of winning the lock. But the wait would still be unfair and still bounded by about max(busy timeout, CommandTimeout). It removes the cause only if it also lengthens the wait.
  - `Default Timeout=` in the connection string does not reach trip-store commands, because Brighter sets `CommandTimeout` explicitly (`:182`).
- **HEAD's 30 s test timeout (`613e06d39`): masks the test only.**
  - The test still contends, but it no longer exercises the production 2 s default.
  - It passed 30/30 under the conditions that failed at `6a47a0da6`.
- **The production 2 s default is a real gap, but contained.**
  - The trip table shares the outbox's file (`SqliteTrippedTopicStore.cs:37`).
  - Outbox commands default to no timeout (`RelationDatabaseOutbox.cs:88` → `:1717` `CommandTimeout = 0`). So any outbox writer, sweep, other process or trip burst holding the lock for more than ~2 s fails trip writes with rc 5. `EndExpired` (UPDATE … RETURNING, `:146-152`) is exposed in the same way.
  - The failure is contained: `DistributedOutboxCircuitBreaker.cs:304-309` records the failure and announces the trip as unshared. Unshared trips are carried into the next write (`:292`, `:319-333`), so sharing is delayed, not lost.
- **Design constraint:** the breaker bounds each store call with `StoreTimeout`, which also defaults to 2 s (`OutboxCircuitBreakerOptions.cs:71`, range 1–60 s). Raising only the store's command timeout would turn a write failure into a breaker write timeout (`DistributedOutboxCircuitBreaker.cs:311-312`), and the abandoned write might still land. So the store default and `StoreTimeout` have to be weighed together.
- **Fix options, none chosen yet:**
  - raise or align the store default with `StoreTimeout`;
  - add a busy handler for finer polling;
  - serialise writes within one process with a per-store write semaphore. This removes the self-contention but not contention across processes;
  - accept and document the current behaviour, and leave the test at 30 s.

## Scope Notes

- **The 517 retry needs a full timeout first.** BUSY_SNAPSHOT also surfaces as rc 5, so it is polled until `CommandTimeout` before `IsDeadlock`'s 517 retry (`SqliteTrippedTopicStore.cs:117-118`) can fire.
  - The remark at `:113-115` implies otherwise.
  - The worst case is ~2 × CommandTimeout (4 s), which is past the breaker's 2 s `StoreTimeout`.
  - `When_the_sqlite_trip_store_meets_a_stale_wal_snapshot_should_retry_once_and_succeed.cs:40` uses a fake exception, so it never exercises the loop.
- **Wrong driver comment.** `src/Paramore.Brighter.BoxProvisioning.Sqlite/SqliteBoxMigrationRunner.cs:69-77` and `SqliteProvisioningUnitOfWork.cs:43,66-67` say Microsoft.Data.Sqlite drives `sqlite3_busy_timeout` from `DefaultTimeout` and overwrites `PRAGMA busy_timeout`. The release/10.0 source does neither.
  - The runner still works, because `DefaultTimeout` feeds `CommandTimeout`.
  - But the comment misstates the mechanism and rules out `PRAGMA busy_timeout` for the wrong reason.
- **Other backends.**
  - MsSql, PostgreSql, MySql and Spanner share the 2 s default (`MsSqlTrippedTopicStore.cs:63-64`, `PostgreSqlTrippedTopicStore.cs:62-63`, `MySqlTrippedTopicStore.cs:63-64`, `SpannerTrippedTopicStore.cs:61-62`).
  - Their servers queue lock waits rather than the client polling, so the unfair-polling starvation is Sqlite-specific. A 2 s ceiling on lock waits still applies to all of them.
  - Their retry predicates are deadlock-only, which is consistent with each other.
  - The Oracle trip store is on worktree `4895-oracle-trip-store` and was not checked.
- **Other Sqlite stores.** `SqliteOutbox` and `SqliteInbox` default to no timeout, so they don't share the risk. That asymmetry makes the trip store the side that always gives up.
- **The flake is hidden on HEAD.** No test on HEAD runs concurrent trip writes on the default timeout.

## Regression Test

- `tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker/When_writes_on_one_sqlite_trip_store_overlap_should_take_the_write_lock_one_at_a_time.cs` (`SqliteTrippedTopicStoreWriteSerialisationTests`).
  - Another connection holds the write lock (`BEGIN IMMEDIATE`) for 500 ms while one store starts 10 writes.
  - It asserts that all 10 complete, and that at most one of the store's connections was open at a time.
  - RED before the fix: `Expected to be 1 but found 10`.
- Helper: `tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker/OpenConnectionCountingProvider.cs` wraps the real provider and records the most connections open at once.
- Approved by the owner 2026-12-28. The test is deterministic: the held lock makes the writes overlap, and its 30 s command timeout means no timeout fires. The starvation itself reproduced only 1 time in 30.

## Fix

- `src/Paramore.Brighter.Outbox.Sqlite/SqliteTrippedTopicStore.cs`
  - A per-store `SemaphoreSlim _writeLock` (1, 1) now serialises `WriteCoreAsync`. The waits honour the call's token.
  - The upsert body moved, unchanged, into `UpsertAsync`.
  - The class `<remarks>` now say that writes through one store run one at a time, and that each command's timeout starts when its write reaches the database.
- With the fix, a store's writes no longer compete with each other for the WAL write lock. Only one write per store polls at a time, so a burst of trips from one instance can no longer starve a write past the 2 s default.
- Out of scope, as the owner chose (no default changes):
  - Contention across processes or between two stores is unchanged.
  - `EndExpiredAsync` (also a write) is not serialised.
  - The two wrong comments in Scope Notes are not changed.
- Results:
  - The regression test is green and passed 15/15 looped runs.
  - All 13 `SqliteTrippedTopicStore*` tests are green.
  - The full `Paramore.Brighter.Sqlite.Tests` suite is green: 559/559 on both net10.0 and net11.0.

**Fix direction (owner, 2026-12-28):** a per-store write semaphore that serialises trip writes within one store instance. It removes the self-contention that starves a writer, with no default changes. It does not address contention across processes.
