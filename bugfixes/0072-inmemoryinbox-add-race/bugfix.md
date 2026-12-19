# Bugfix: InMemoryInbox.Add throws a plain `Exception` on concurrent duplicate adds or when racing its own cleanup worker

**Linked Issue**: #4842
**Status**: Verified

## Symptom

**Observed:** `InMemoryInbox.Add` (and `AddAsync`, which calls it) sometimes throws an untyped `System.Exception` with one of two messages:
- `"Could not add command: {id} to the Inbox"`: when two or more threads `Add` the same id + contextKey at the same time.
- `"Could not find command: {id} in the Inbox"`: when an existing entry is removed by the `InMemoryBox` background cleanup worker (TTL expiry, or compaction at `EntryLimit`) while `Add` is running. One caller thread is enough.

**Expected:** Run one after another, a second `Add` of the same id + contextKey is an upsert. It overwrites `RequestBody` and `CausationId` and does not throw. Concurrent adds, and adds that overlap the cleanup worker, should do the same: no exception, and the entry is recorded. The class doc says the inbox "is intended to be thread-safe, so you can use one InMemoryInbox across multiple performers".

**Why it matters:** `UseInboxHandler` and `UseInboxHandlerAsync` call `Add` *after* the real handler has run. The handler's side effect has already happened when `Send`/`SendAsync` fails with a plain `Exception`. This happens with `onceOnly: false` (the default) too, where duplicates should be harmless. In the Reactor the exception lands in the generic `catch (Exception e)` and is counted by `IncrementUnacceptableMessageCount()`. A broker redelivery can then run the handler again.

**Reproduction** (PawPrint guest `~/.cache/pawprint-brighter/pipeline/guest/Program.cs`, outside the repo):
- `inbox-add-dup3`: `InMemoryInbox(TimeProvider.System)`, warmed with one `Add`. Three threads, released together, `Add` the same `MyCmd` with context `"k"`. Any exception gives rc=2. PawPrint fails on seed 13 of 0–39; CoreCLR fails 420/3000. The 2-thread variant `inbox-add-dup` is clean on 60 PawPrint seeds and fails 1/3000 on CoreCLR.
- `inbox-add-expiry`: a hand-advanced `TimeProvider` (`ManualTime`), `EntryTimeToLive = 1 min`, `ExpirationScanInterval = 1 min`. The test calls `Add(c)`, advances 2 minutes, then calls `Add(c)` again on one thread. The second `Add`'s `ClearExpiredMessages()` hands expiry to the worker. `ContainsKey` still sees the expired entry, the worker's `TryRemove` runs, then `TryGetValue` fails and the `Add` throws "Could not find command". PawPrint fails on seed 15 of 0–59; CoreCLR fails 56/2000.
- `send-record-only`: two threads `cp.Send(new MyCmd(sameId))` through one shared `CommandProcessor` with `[UseInbox(onceOnly: false)]`. Expected: both succeed and the handler runs twice. Observed: one `Send` sometimes throws the plain `Exception` (rc=2).
- `send-once-throw` / `send-once-throw-async`: the same with `onceOnly: true, OnceOnlyAction.Throw`, sync and async. Any exception other than `OnceOnlyException` gives rc=2. Handled count ≠ 1 gives rc=3, which is the separate #4846 problem (see below).

## Suspected Location

- `src/Paramore.Brighter/InMemoryInbox.cs:134-177`: `Add<T>`, which checks first and acts second.
  - `:144` `ClearExpiredMessages()` and `:145` `EnforceCapacityLimit()` can each start the background cleanup worker before the check.
  - `:151` `if (!ExistsInternal<T>(...))` is the check. It is a plain `ContainsKey` (`:362`).
  - `:153` `_timeProvider.GetUtcNow()` runs between the check and the `TryAdd`, in the add branch only.
  - `:157-160` `TryAdd` fails, then `throw new Exception("Could not add command ...")`. This is race 1.
  - `:164-167` `TryGetValue` fails, then `throw new Exception("Could not find command ...")`. This is race 2.
  - `:169-170` the update branch changes the existing `InboxItem` in place (`RequestBody`, `CausationId`). `WriteTime` is get-only (`:81`), so an upsert keeps the original write time.
- `src/Paramore.Brighter/InMemoryInbox.cs:189-206`: `AddAsync` delegates to `Add` at `:202`, so it has the same defect and the same fix applies.
- `src/Paramore.Brighter/InMemoryInbox.cs:358-363`: `ExistsInternal` calls `ClearExpiredMessages()` (`:360`) a second time, then `Requests.ContainsKey` (`:362`).
- `src/Paramore.Brighter/InMemoryInbox.cs:328-340` (`RemoveExpiredMessages`, unconditional `TryRemove(key)` at `:338`) and `:342-355` (`Compact`, unconditional `TryRemove(key)` at `:353`). These run on the worker thread and remove entries from under `Add`.
- `src/Paramore.Brighter/InMemoryInbox.cs:103-112`: the class doc that claims thread safety (`:106`).
- `src/Paramore.Brighter/InMemoryBox.cs`:
  - `:52` `protected readonly ConcurrentDictionary<string, T> Requests`
  - `:106-123` `ClearExpiredMessages`, which hands off to the worker at `:122`
  - `:127-154` `EnforceCapacityLimit`, compaction at `EntryLimit` (default 2048, `:59`)
  - `:162-177` `EnsureCleanupWorker`, which uses `Task.Factory.StartNew(..., TaskScheduler.Default)` at `:172`, so the worker is on the thread pool and not synchronous
  - `:182-196` `RunCleanupWorker`
  - `:229-239` `CompactIfStillOverLimit`
- Callers whose failure shows up as the symptom:
  - `src/Paramore.Brighter/Inbox/Handlers/UseInboxHandler.cs:130` `base.Handle(request)`, then `:134` `_inbox.Add(...)`. The exception propagates uncaught.
  - `src/Paramore.Brighter/Inbox/Handlers/UseInboxHandlerAsync.cs:141` `base.HandleAsync(...)`, then `:144` `_inbox.AddAsync(...)`.
  - `src/Paramore.Brighter.ServiceActivator/Reactor.cs:385-388` is the generic `catch (Exception e)` that calls `IncrementUnacceptableMessageCount()`.
- Reference for intended behaviour: `src/Paramore.Brighter/RelationalDatabaseInbox.cs:98-105` (`Add` logs "A duplicate command ... ignoring and continuing"), `:362-384` / `:386-420` (`WriteToStore`/`WriteToStoreAsync` swallow errors that match `IsExceptionUniqueOrDuplicateIssue`, declared at `:360`).

## Root-Cause Hypothesis

**Hypothesis:** `InMemoryInbox.Add` reads presence (`ContainsKey`, `InMemoryInbox.cs:362`) and then writes (`TryAdd` at `:157` or `TryGetValue` at `:164`) as two separate operations on `Requests`. Nothing protects the gap between them, and it treats a failed second operation as fatal. `ConcurrentDictionary` makes each operation atomic, but not the pair. Two things can change the dictionary inside the gap:

1. **Race 1 (concurrent duplicate add):** another `Add` of the same key. Both callers see `ContainsKey == false`, one `TryAdd` wins, and the loser throws at `:159`. The add branch only ever runs when the key looked absent, so a failed `TryAdd` always means "another writer got there first". Run sequentially, that case is an upsert.
2. **Race 2 (cleanup worker):** the `InMemoryBox` cleanup worker. `Add` itself can start it at `:144`/`:145`, and it runs on the thread pool (`InMemoryBox.cs:172`). It can run `TryRemove` (`InMemoryInbox.cs:338` for expiry, `:353` for compaction) after `ContainsKey` returned true and before `TryGetValue` at `:164`, so `Add` throws at `:166`. In the sequential case the entry would have been absent and `Add` would have taken the add branch.

The defect is local to `InMemoryInbox.Add`. `UseInboxHandler`/`UseInboxHandlerAsync` only make the failure costly, because they call `Add` after the handler has run. They do not cause it.

**Suggested fix (from the issue): UNVERIFIED, to be proven or refuted in /bugfix:confirm.** Replace the check-then-act with one atomic upsert, `Requests.AddOrUpdate(key, addFactory, updateFactory)`. That removes both throws, because there is no longer a separate read whose result can go stale. Points the confirm step must settle:
- **Does it fully close race 2?** It should remove the *exception*. If the worker removes the key before the `AddOrUpdate`, the add factory runs. If it removes it after, the update happens and then the entry disappears. Either way nothing throws. But `RemoveExpiredMessages`/`Compact` remove by key unconditionally (`:338`, `:353`), and the update branch keeps the old `WriteTime`. So an `Add` of an expired id can still return and have its entry vanish straight away. Today's sequential behaviour is the same: re-adding an expired id before the scan does not refresh its TTL. Confirm whether "the entry exists after `Add` returns" is part of the expected contract, or only "`Add` does not throw".
- **Upsert vs ignore semantics:** `AddOrUpdate` keeps the in-memory inbox's *sequential* last-writer-wins upsert (body and causation overwritten). The relational inboxes are first-writer-wins: they ignore the duplicate insert and keep the original row. Both stop the throw. Confirm which semantics this fix should keep. By default, keep current in-memory behaviour so non-racing callers see no change.
- **Factory side effects:** `AddOrUpdate`'s factories run outside the dictionary's lock and may run more than once. Changing the existing `InboxItem` in place inside `updateValueFactory` (as `:169-170` does today) can mix `RequestBody` and `CausationId` from different writers. Returning a new `InboxItem` (copying or refreshing `WriteTime`) avoids that. Serialization must stay *before* the dictionary write, to keep the #4669 guarantee tested by `When_serializing_an_inbox_request_should_publish_only_the_complete_entry`.
- **Target frameworks:** `Paramore.Brighter` targets `netstandard2.0;net8.0;net9.0;net10.0` (`src/Directory.Build.props:42`). The `AddOrUpdate<TArg>(key, add, update, factoryArgument)` overload is not available on `netstandard2.0`. Use the delegate-only overloads.

**Other methods in `InMemoryInbox` (same cause?):** `Get` (`:229`, a single `TryGetValue`), `Exists` (`:264` → `:362`, a single `ContainsKey`) and `GetCausationId` (`:378`, a single `TryGetValue`) each do one dictionary operation, so they have no check-then-act inside the method. `Add` is the only affected method. `ClearExpiredMessages` updates `_lastScanAt` without synchronization (`InMemoryBox.cs:110-114`). That can only schedule an extra or a coalesced scan, not cause this symptom, so it is out of scope.

**Adjacent code without this defect:** `InMemoryOutbox.Add` (`src/Paramore.Brighter/InMemoryOutbox.cs:147`) uses a bare `TryAdd` and ignores the result (first writer wins, no throw). `InMemoryOutbox.MarkDispatched` (`:525`) changes the entry it found with `TryGetValue` in place. A concurrent removal there is a silent no-op, not a throw. Neither is in scope.

**Related but out of scope:** with `onceOnly: true`, `UseInboxHandler` checks `Exists` (`UseInboxHandler.cs:105`), runs the handler (`:130`), then calls `Add` (`:134`). The async version is `:110`/`:141`/`:144`. Two concurrent deliveries can both pass the check and both run the handler. That check-then-handle-then-record design gap is tracked as **#4846** and needs an ADR. This fix must not change `UseInboxHandler` semantics. After this fix, `send-once-throw` and `send-once-throw-async` should stop returning rc=2 (plain `Exception`) but may still return rc=3 (handler ran twice). That remaining rc=3 is #4846, not this bug.

### How to falsify

1. **Race 1, deterministic, single thread:** use the TimeProvider seam below to make a competing `Add` of the same key run inside the outer `Add`'s `InMemoryInbox.cs:153` call. If the outer `Add` does *not* throw "Could not add command", the race-1 hypothesis is wrong.
2. **Race 2:** confirm by reading the code that no callout can stop a caller between `ContainsKey` (`:362`) and `TryGetValue` (`:164`). Then confirm the failure empirically with PawPrint `inbox-add-expiry`, seed 15. The issue reports it fails; record the exact message. If it fails with anything other than "Could not find command", the hypothesis is wrong.
3. **Compaction variant:** check that `EnforceCapacityLimit` (`:145`) can start a `Compact` that removes the key being re-added. That would be the oldest-by-`WriteTime` entry when `EntryCount >= EntryLimit` and the compaction cooldown has passed.
4. **Fix closes it:** with a prototype `AddOrUpdate`, re-run PawPrint `inbox-add-dup3` (seed 13), `inbox-add-expiry` (seed 15) and `send-record-only` and expect all green. Expect `send-once-throw*` to lose rc=2 but possibly keep rc=3 (#4846).
5. **No regression to sequential semantics:** check that a sequential second `Add` with a different body or causation id still overwrites `RequestBody` and `CausationId`. No existing test pins this (see below).
6. **Every `Add` path covered:** check that `AddAsync` has no separate path (`:202` delegates to `Add`).

### Test seams

- **TimeProvider injection:** passed through the primary constructor `InMemoryInbox(TimeProvider timeProvider, ...)` (`InMemoryInbox.cs:113`) to `InMemoryBox<T>(TimeProvider)` (`InMemoryBox.cs:50`). `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`) is already referenced by the test projects (`Directory.Packages.props:106`) and used throughout `tests/Paramore.Brighter.InMemory.Tests/Inbox/`.
- **GetUtcNow as a callout inside the race-1 gap:** in the add branch, `_timeProvider.GetUtcNow()` (`InMemoryInbox.cs:153`) runs after `ContainsKey` and before `TryAdd`. A custom `TimeProvider` subclass whose `GetUtcNow` re-entrantly performs a competing `inbox.Add(sameCommand, sameKey)` at that moment reproduces race 1 on one thread, with no timing involved. With `EntryLimit = -1`, the `GetUtcNow` calls during one `Add` are `InMemoryBox.cs:108` (via `:144`), `InMemoryBox.cs:108` (via `ExistsInternal` `:360`), then `InMemoryInbox.cs:153`. `EnforceCapacityLimit` returns before its own call at `InMemoryBox.cs:132`. The constructor also calls `GetUtcNow` (`InMemoryBox.cs:53`), so arm the callback after construction. Counting calls by position ties the test to the implementation; a guard such as "inject once, on the first call where the key is still absent and a flag is set" is more robust after the fix.
- **No seam exists in the race-2 gap.** Between `ContainsKey` (`:362`) and `TryGetValue` (`:164`) in the update branch there are no calls out of the method. Serialization (`:148`, which can be hooked through the `InboxSerializationCommand.OnSerializing` test double), the causation read (`:149`) and the `GetUtcNow` inside `ExistsInternal` (`:360` → `InMemoryBox.cs:108`) all run *before* the check. A deterministic red test for race 2 against the current code therefore needs either a new test-only/protected seam in `Add`, or the confirm step to accept the PawPrint seed as evidence and write the regression test against the post-fix contract. For example: "re-adding an expired id while the expiry worker is gated by a blocking `RemoveExpiredMessages` override does not throw".
- **Worker scheduling:** cleanup runs asynchronously on `TaskScheduler.Default` through `Task.Factory.StartNew` (`InMemoryBox.cs:172`). Requests are merged into one worker (`:162-177`, `:210-225`). Expiry runs only when `now - _lastScanAt >= ExpirationScanInterval` (`:110-112`). Compaction runs only when `EntryLimit != -1`, the cooldown has elapsed (`:133`) and `EntryCount >= EntryLimit` (`:140`). `EntryLimit = -1` disables compaction, and a frozen `FakeTimeProvider` stops expiry from running.
- **Overridable cleanup hooks:** `InMemoryInbox.RemoveExpiredMessages` (`:328`) and `Compact` (`:342`) are `protected override` and not sealed, and `InMemoryInbox` is not sealed. A subclass can gate or observe the worker. The existing double `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/BlockingExpiryInMemoryInbox.cs:34-53` does this with `ArmExpiryBlock` / `ExpiryEntered` / `ReleaseExpiry`.
- **`Requests` access:** `protected readonly ConcurrentDictionary<string, T>` (`InMemoryBox.cs:52`). A test subclass can insert or remove entries directly, for example inside a seam callback. The field cannot be swapped for an instrumented dictionary. `EntryCount` (`:81`) is public.
- **Existing tests to extend or mirror** (in `tests/Paramore.Brighter.InMemory.Tests/Inbox/`):
  - `When_storing_items_in_inbox.cs`
  - `When_expiring_messages_in_inbox.cs`
  - `When_inbox_expiry_removes_by_write_time.cs`
  - `When_inbox_compaction_removes_oldest_by_write_time.cs`
  - `When_inbox_entry_limit_is_minus_one_no_compaction.cs`
  - `When_inbox_compaction_contends_with_expiry_for_the_cleanup_lock_should_still_compact.cs`
  - `When_inbox_serialization_fails_should_leave_no_entry_and_allow_retry.cs`
  - `When_serializing_an_inbox_request_should_publish_only_the_complete_entry.cs`
  - `InMemoryCausationTrackingInboxTests.cs` (base class in `tests/Paramore.Brighter.Base.Test/Inbox/CausationTrackingInboxBaseTests.cs`)

  Pipeline-level `[UseInbox]` tests are in `tests/Paramore.Brighter.Core.Tests/OnceOnly/`. None of these tests pins sequential re-add (upsert) semantics. Consider a characterization test for that before the fix.

## Confirmed Root Cause

**Verdict: CONFIRMED.** Both races are real, and both come from the check-then-act pair in `InMemoryInbox.Add`.

`InMemoryInbox.Add` (`src/Paramore.Brighter/InMemoryInbox.cs:134-177`) chooses a branch from `Requests.ContainsKey` (`:362`, reached through `ExistsInternal` at `:151`). It then does a second, separate dictionary operation: `TryAdd` at `:157` or `TryGetValue` at `:164`. If that operation finds the dictionary changed since the check, `Add` throws a plain `System.Exception`.

`Add` takes no lock, and nothing in `InMemoryInbox` does. `_cleanupStateLock` guards only the worker's request flags and running flag (`InMemoryBox.cs:117-120`, `:147-150`, `:164-170`, `:212-224`). The removal methods `RemoveExpiredMessages` and `Compact` run outside it (`:186-193`).

There is exactly one insertion site in the class (`:157`, inside `Add`). There are exactly two removal sites (`:338` `RemoveExpiredMessages` and `:353` `Compact`), and both run only on the cleanup worker. So:

- **Race 1:** `TryAdd` at `:157` fails only if another `Add` inserted the same key after this `Add`'s `ContainsKey` returned false. The result is "Could not add command" (`:159`).
- **Race 2:** `TryGetValue` at `:164` fails only if the worker removed the key after `ContainsKey` returned true. The result is "Could not find command" (`:166`).
  - The worker runs on the thread pool (`InMemoryBox.cs:172-176`, `Task.Factory.StartNew` on `TaskScheduler.Default`). The same `Add` can start it at `:144` (expiry) or `:145` (compaction).
  - An upsert keeps the original `WriteTime` (get-only, `:81`), so an expired entry stays expired and `ContainsKey` still sees it.

`UseInboxHandler.cs:130→134` and `UseInboxHandlerAsync.cs:141→144` only make the failure expensive, because the handler has already run. The cause is local to `Add`.

## Evidence

- [x] **Code-trace.**
  - Sequential re-add is an upsert. A second `Add` finds `ContainsKey` and `TryGetValue` both true. It overwrites `RequestBody` and `CausationId` in place (`:169-170`; both are mutable, `:62`/`:68`). `RequestType` (`:74`) and `WriteTime` (`:81`) are get-only, so the first writer's values are kept.
  - `AddAsync` has no path of its own. It calls `Add` at `:202`.
  - Race 1: only `GetUtcNow()` (`:153`) and the object initialiser run between the check and `TryAdd`, and nothing else inserts into `Requests`. So a failed `TryAdd` always means a concurrent (or re-entrant) `Add` of the same key.
  - Race 2: nothing runs between `ContainsKey` (`:362`) and `TryGetValue` (`:164`). There is no virtual member, no `TimeProvider` call and no user code. `ClearExpiredMessages()` at `:360` is the last call before the check, and it is not virtual (`InMemoryBox.cs:106`). Serialization (`:148`) runs before the check.
  - Compaction variant, reachable. `_lastCompactionAttemptAt` starts at `MinValue` (`InMemoryBox.cs:54`), so the first attempt passes the cooldown (`:133`). At `EntryCount >= EntryLimit` (`:140`), re-adding an existing key queues a `Compact`. That removes the oldest-`WriteTime` entries (`InMemoryInbox.cs:344-353`). Because an upsert keeps `WriteTime`, an id that is re-added often stays the oldest entry.
- [x] **Red repro, run against this branch's own build.** This branch is master at `24c57e63c`. `src/Paramore.Brighter` was built for net10.0 into `~/.cache/pawprint-brighter/fix-4842/bin/`, and a private copy of the PawPrint guest was pointed at it.

  | Scenario | Runner | Result on this branch |
  |---|---|---|
  | `inbox-add-dup3` | CoreCLR, 3000 iterations | **521/3000 rc=2**: `Exception: Could not add command: … to the Inbox` |
  | `send-record-only` (`onceOnly: false`) | CoreCLR, 3000 iterations | **1/3000 rc=2**: `Exception: Could not add command …` escapes `Send` after `handled=2` |
  | `inbox-add-expiry` | CoreCLR, 2000 iterations | 0/2000 this run. Narrow window; the issue reports 56/2000. |
  | `inbox-add-expiry` | PawPrint seed 15 | **rc=2**: `Exception: Could not find command: 00000000-0001-7cb0-8989-142347031794 in the Inbox` |
  | `inbox-add-dup3` | PawPrint seed 13 | **rc=2**: `Exception: Could not add command: 00000000-01b9-7e78-84f8-e4c736561ef4 to the Inbox` |

  Correction to the issue text: `inbox-add-expiry` uses a 1-minute TTL with a 2-minute clock advance, not "TTL 0".

### Deterministic test plan

Project: `tests/Paramore.Brighter.InMemory.Tests/Inbox/`, using `FakeTimeProvider`.

0. **Characterization test, green today:** `When_adding_the_same_request_twice_should_overwrite_the_body_and_causation`.
   - Steps: `Add` with Value "first" and causation "c1", then re-`Add` with Value "second" and causation "c2".
   - Asserts: the body is "second", the causation id is "c2", and `EntryCount == 1`.
   - It pins the sequential upsert before `Add` changes, since no existing test covers it.
1. **Race 1, red today:** `When_the_same_request_is_added_while_another_add_of_it_is_in_flight_should_keep_the_later_write_without_throwing`.
   - **New double**, `TestDoubles/InterleavingTimeProvider`:
     - wraps a frozen `FakeTimeProvider` and counts `GetUtcNow` reads;
     - fires a one-shot `InterleaveOnRead(n, action)` that disarms itself before invoking.
   - **Calibration:** measure `readsPerAdd` with a throwaway `Add`, then arm the hook on the last clock read of the next `Add`. With `EntryLimit = -1` that read is `:153`, which sits inside the gap.
   - **Act:** the hook re-entrantly `Add`s the same command with causation "competing".
   - **Re-entrancy is safe:** the clock is frozen and `EntryLimit = -1`, so no worker starts.
   - **Fails today:** `Assert.Null(exception)` fails with "Could not add command" from `:159`.
   - **Also asserts:** the hook fired; the causation id is "outer" (last writer wins, as in sequential use); `EntryCount == 2`.
2. **Race 2, cannot be red today without a production seam.** There is no callout in the `:362`→`:164` gap. The `OnSerializing`-mutates-`command.Id` trick reaches `:166`, but it models key divergence, not removal by the worker, so it is rejected. Recommendation:
   - Accept the code trace and PawPrint seed 15 as the red evidence. Re-run `inbox-add-expiry` seed 15, plus a sweep of seeds 0–59, against the fixed build and expect all green.
   - Add the contract test `When_re_adding_an_expired_request_while_the_expiry_worker_is_running_should_not_throw`.
     - It uses `BlockingExpiryInMemoryInbox`, TTL = scan interval = 1 min, a 2-minute advance, and `EntryLimit = -1`.
     - The re-`Add` starts the worker, which is parked in the gate. The test then releases the worker and asserts there was no exception.
     - **This passes today.** It is a contract test, not a red test.

## Suggested-Fix Assessment

**CONFIRMED, with refinements.** Replace `:151-171` with one `Requests.AddOrUpdate(key, addFactory, updateFactory)`.

`AddOrUpdate` retries internally:
- If its `TryAdd` loses, it retries as an update.
- If its `TryUpdate` loses because the worker removed the entry, it retries and ends up adding.

Neither throw site exists afterwards. `UseInboxHandler` does not change, and #4846 is untouched.

Refinements:
- **The update factory returns a new `InboxItem` and does not change the existing one in place.** Factories run outside the dictionary's locks and can run more than once. In-place mutation can also tear `RequestBody`/`CausationId` against `Get` (`:229-231`) and `GetCausationId` (`:378-379`). `InboxItem` does not override `Equals`, so `TryUpdate` compares by reference, which is correct with a fresh object.
  - Use `new InboxItem(existing.RequestType, requestBody, existing.WriteTime, contextKey) { CausationId = causationId }`.
  - This keeps today's sequential semantics: the first writer's type and write time, the last writer's body and causation id.
- **Keep `WriteTime` on update.** This keeps the change minimal, and it stays consistent with the worker's unconditional `TryRemove(key)` of entries it has already judged expired. The contract is "`Add` does not throw", not "the entry exists after `Add` returns". The second guarantee does not hold sequentially today either.
- **Keep serialization (`:148`) and the causation read (`:149`) before the write.** The #4669 test `When_serializing_an_inbox_request_should_publish_only_the_complete_entry` and `When_inbox_serialization_fails_should_leave_no_entry_and_allow_retry` depend on this.
- **Compute the key once (`:147`) and drop `ExistsInternal` from `Add`.**
- **netstandard2.0:** use the delegate-only `AddOrUpdate(TKey, Func<TKey,TValue>, Func<TKey,TValue,TValue>)`. Do not use the `TArg` overload. Targets are listed at `src/Directory.Build.props:42`.

## Scope Notes

**No additional defects of the same shape.**
- The only `InMemoryBox<T>` subclasses are `InMemoryInbox` and `InMemoryOutbox`.
- `InMemoryInbox.Get` (`:229`), `Exists` (`:362`) and `GetCausationId` (`:378`) each make one dictionary call.
- `InMemoryOutbox.Add` (`InMemoryOutbox.cs:147`) calls `TryAdd` and ignores the result, so the first writer wins and nothing is thrown.
- The only "Could not add/find command" throws in `src/` are `:159` and `:166`.

The fix scope stays as the issue states: `InMemoryInbox.Add`, which covers `AddAsync` too.

**Cross-backend parity (information only; no backend throws on a duplicate):**
- First writer wins, duplicate ignored: Relational (`RelationalDatabaseInbox.cs:98-105`, `:360`), Spanner (inherits it), MongoDB (`MongoDbInbox.cs:71-76`) and Firestore (`FirestoreInbox.cs:102-113`).
- Last writer wins, with timestamp refresh: DynamoDB (`DynamoDbInbox.cs:147-148`).
- In-memory is last writer wins but keeps `WriteTime`. Aligning these semantics is out of scope.

**Out of scope, noted only:**
- **#4846:** the OnceOnly check, then handle, then record gap (`UseInboxHandler.cs:105/130/134`, `UseInboxHandlerAsync.cs:110/141/144`). After this fix, `send-once-throw*` should stop returning rc=2 but can still return rc=3.
- `_lastScanAt` and `_lastCompactionAttemptAt` are unsynchronised (`InMemoryBox.cs:110-114`, `:133`). That only causes extra or merged scans.
- Some comments claim expiry holds `_cleanupStateLock`, which it does not: `BlockingExpiryInMemoryInbox.cs:31-32`, and the name and comments of `When_inbox_compaction_contends_with_expiry_for_the_cleanup_lock_should_still_compact.cs` (`:61`, `:67`).
- `AddAsync` throws synchronously rather than returning a faulted task (`:202`).

## Regression Test

- `tests/Paramore.Brighter.InMemory.Tests/Inbox/When_the_same_request_is_added_while_another_add_of_it_is_in_flight_should_keep_the_later_write.cs` (`InMemoryInboxConcurrentAddTests`; a `[Theory]` over sync `Add` and `AddAsync`).
- New double: `tests/Paramore.Brighter.InMemory.Tests/TestDoubles/InterleavingTimeProvider.cs`. It is a frozen `FakeTimeProvider` that runs an action once, inside a chosen `GetUtcNow()` read. Clock reads made by that action do not trigger it again.
- **How it works:** a throwaway `Add` measures how many clock reads one `Add` makes. The hook is then armed on the last read of the next `Add` (`InMemoryInbox.cs:153`, inside the race-1 gap), where it re-entrantly `Add`s the same id with a competing body and causation id. The test uses one thread and no waits: the clock is frozen and `EntryLimit = -1`, so no cleanup worker starts.
- **Assertions:** the interleave ran; no exception; the stored body and causation id are the outer (later) write's.
- **Red today (both cases):** `Assert.Null() Failure … System.Exception: Could not add command: … to the Inbox at InMemoryInbox.Add … InMemoryInbox.cs:line 159` (and via `AddAsync` at `:202`).
- **Race 2:** no repo test, by agreement with the user. A deterministic test cannot fail on today's code, because nothing runs between `ContainsKey` and `TryGetValue`. A contract test with the worker parked would pass whether or not the check-then-act came back. The red evidence is PawPrint `inbox-add-expiry` seed 15 on this branch's build. After the fix, re-run seed 15 and sweep seeds 0–59.
- **No separate characterization test**, by agreement. The regression test's body and causation assertions pin the last-writer-wins upsert.

## Fix

- `src/Paramore.Brighter/InMemoryInbox.cs`, `Add<T>`: the `ExistsInternal` check followed by `TryAdd`/`TryGetValue`, and both plain-`Exception` throws, are replaced with one `Requests.AddOrUpdate(key, addFactory, updateFactory)`.
  - The add factory builds a new `InboxItem` stamped with `GetUtcNow()`.
  - The update factory returns a **new** `InboxItem` that keeps the existing `RequestType` and `WriteTime` and carries the new body and causation id. This is the same last-writer-wins result as a sequential re-add today, without changing the published item in place.
  - Serialization and the causation read still happen before the write.
  - It uses the delegate-only overload, so it builds for `netstandard2.0`.
  - `AddAsync` delegates to `Add`, so it is covered too.
- Targeted run (net10.0): the regression test passes (sync and async), and all 22 tests in `Paramore.Brighter.InMemory.Tests.Inbox` pass. `Paramore.Brighter` builds for `netstandard2.0` with 0 warnings.

### Verification

- **Suites (net10.0):**
  - `Paramore.Brighter.InMemory.Tests`: 247 passed, 0 failed.
  - `Paramore.Brighter.Core.Tests`: 2189 passed, 7 skipped, 0 failed.
- **Comment census** since the merge-base: 0 comments added, 0 issue references.
- **Fixed build against the PawPrint guest** (a private copy of the guest pointed at this branch's net10.0 `Paramore.Brighter.dll`):

  | Scenario | Before the fix | After the fix |
  |---|---|---|
  | `inbox-add-dup3`, PawPrint seeds 0–39 | seed 13 rc=2 | **40/40 rc=0** |
  | `inbox-add-expiry`, PawPrint seeds 0–59 | seed 15 rc=2 ("Could not find command") | **60/60 rc=0** |
  | `inbox-add-dup3`, CoreCLR ×3000 | 521 rc=2 | **3000 rc=0** |
  | `inbox-add-expiry`, CoreCLR ×3000 | 0/2000 rc=2 (the issue reports 56/2000) | **3000 rc=0** |
  | `send-record-only`, CoreCLR ×3000 | 1 rc=2 | **3000 rc=0** |
  | `send-once-throw`, CoreCLR ×3000 | (issue: plain `Exception`, rc=2) | rc=2: 0; rc=3: 5 |
  | `send-once-throw-async`, CoreCLR ×3000 | (issue: plain `Exception`, rc=2) | rc=2: 0; rc=3: 2233 |

  The remaining `send-once-throw*` rc=3 results are the handler running twice under OnceOnly. That is #4846, out of scope here.
