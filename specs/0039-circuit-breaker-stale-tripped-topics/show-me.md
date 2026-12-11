# Show me — 0039-circuit-breaker-stale-tripped-topics

- **Generated:** 2026-12-09
- **Spec:** specs/0039-circuit-breaker-stale-tripped-topics/
- **Issue:** 4628
- **Spec branch:** HEAD
- **Measured head:** 62eb5af0f
- **Base ref:** origin/master
- **Merge base:** e92c4aca8
- **PR:** none found

## What changed and why

An outbox sweeper instance that stopped obtaining the distributed lock kept its circuit-broken topics for ever, and held back their messages the next time it swept. The spec ends that in two steps. First, the in-memory breaker now ends any trip after a maximum duration, whatever the sweeper does. Second, an opt-in distributed breaker shares trips between instances through the outbox's own database, so a failing topic is found once per deployment and every trip ends one trip length after its last stamp. If the shared store fails, an instance falls back to its own trips and publishing carries on.

A user can now register the distributed breaker, create a trip table or collection beside their outbox, and see deployment-wide trips on every running sweeper. A trip store is the table or collection where instances record which topics are tripped, and a trip window is the pair of "now" and "trip length" that every store call takes. The relational stores (MsSql, PostgreSql, MySql, Sqlite, Spanner) share one base class, so the retry, timeout and ordering rules are written once. The document stores (MongoDb, DynamoDB V3 and V4, Firestore) implement the contract directly and may let the database delete old rows by TTL, with a 7-day floor.

The decisions that shaped the result are in [Distributed outbox circuit breaker with elapsed-time cooldown (0089-distributed-outbox-circuit-breaker)](../../docs/adr/0089-distributed-outbox-circuit-breaker.md), Status Accepted, and [A trip store for every outbox backend (0093-trip-stores-for-every-outbox)](../../docs/adr/0093-trip-stores-for-every-outbox.md), Status Accepted. The first fixes the elapsed-time cooldown and the soft-delete rule: a store marks a trip ended and never deletes it on a read. The second gives each outbox backend a store provisioned by the route its outbox already uses, and tests all of them with one generated suite. The last phase added held-backend cancellation cases on DynamoDB, MongoDb and Spanner, each holding the client at its transport boundary.

```mermaid
flowchart LR
    Sweeper["TimedOutboxSweeper"] --> Breaker["DistributedOutboxCircuitBreaker"]
    Mediator["OutboxProducerMediator"] --> Breaker
    Breaker -->|"StoreTimeout"| Contract["IAmATrippedTopicStore"]
    Contract --> Rel["RelationDatabaseTrippedTopicStore"]
    Rel --> Sql["MsSql, PostgreSql, MySql, Sqlite, Spanner stores"]
    Contract --> Doc["MongoDb, DynamoDB V3 and V4, Firestore stores"]
    Contract --> Mem["InMemoryTrippedTopicStore"]
    Prov["TrippedTopicsProvisioner"] -.->|"creates trip table"| Sql
```

## Breaking changes

- `IAmAMongoDbConfiguration` gains `TrippedTopics`. *(source)* Add `public MongoDbCollectionConfiguration? TrippedTopics { get; set; }` to your own implementation.
- The `BaseMongoDb` validate failure for a missing collection now names the collection. *(behavioural)* Update anything matching the old message.
- `InMemoryOutboxCircuitBreaker` ends a trip after `MaximumTripDuration` (5 minutes) even if its cooldown has not run out. *(behavioural)* Raise it only if the cooldown is longer.
- The reset log message names its cause. *(behavioural)* Update alerts or queries matching the old text.
- The `InMemoryOutboxCircuitBreaker` constructor gains a trailing optional `TimeProvider`. *(binary)* Recompile; source is unchanged.
- The `TimedOutboxSweeper` constructor gains a trailing optional breaker parameter. *(binary)* Recompile; source is unchanged.
- A failed publish with the distributed breaker waits for a trip write of up to `StoreTimeout`. *(behavioural)* Keep `StoreTimeout` at or under half of `TimerInterval`.
- `SqlBoxProvisioner`'s protected constructor throws for a `BoxType` other than Outbox or Inbox. *(behavioural)* Trip tables use `TrippedTopicsProvisioner`.
- The distributed breaker ignores a stored trip stamped later than its clock plus `ClockSkewLeeway`, and logs a Warning. *(behavioural)* Set `ClockSkewLeeway` to at least your largest host clock difference.
- `BoxType` gains `TrippedTopics`. *(behavioural)* Code that switches on `BoxType` without a default arm must handle it.
- With a shared breaker, the `tripped_topics` gauge and check report on every running sweeper. *(behavioural)* Alert on the `max` across instances, not the `sum`.

Total breaking-change items: 11

## Did it ship what it said?

Shipped as planned: 20 of 22 numbered requirements — FR-1–FR-9, NFR-1–NFR-6, NFR-8–NFR-12.

- **FR-10** — every outbox backend has a trip store that meets the contract, including honouring the cancellation token. **Shipped with deviation.** Stores exist for all nine backends and held-backend cancellation is now proven on SQL, Sqlite, DynamoDB V3 and V4, MongoDb and Spanner, but Firestore's held case is not proven and its racing-end generated case is skipped. Evidence: T3.76, T3.105–T3.110, ADR 0093. Follow-up: #4812 (Firestore held cancellation, assigned elsewhere) and #4813 (racing-end gap).
- **NFR-7** — no forced dependency for a user who does not register the breaker. **Shipped with deviation.** The package-graph test for it (AC-38) was dropped with the owner's approval as orthogonal and fragile, so the claim is no longer checked by a test. Evidence: T2.68, `requirements.md` line 318.

**Shipped beyond the requirements**

- T3.76a: a Firestore end of expired trips retries one `ABORTED` transaction.
- T3.97a: the public `TripTimeToLive` type holds the document stores' 7-day floor.
- T3.97b: the four document stores move onto `TripTimeToLive`.

Shipped: 20 · Shipped with deviation: 2 · Deferred: 0 · Dropped: 0 · Withdrawn: 0 · Unverifiable: 0 (of 22)

## How it was built

- **Tasks:** 240 total — 110 `TEST + IMPLEMENT`, 21 `STRUCTURAL`, 18 `PROJECT`, 16 `DOC`, 75 untagged
- **Commits:** 581 since the merge base

## Blast radius

| Bucket | Files changed | Net lines |
| --- | --- | --- |
| `src/` | 63 | +5442/−114 |
| `tests/` | 409 | +33613/−52 |
| `docs/` | 7 | +786/−44 |
| `specs/` | 6 | +2369/−174 |
| `.github/` | 0 | +0/−0 |
| `other` | 24 | +1398/−28 |
| **Total** | 509 | +43608/−412 |

- **Public API declaration lines changed:** 238
- **Distinct `src/` subdirectories touched:** 19
- Measured from git diff e92c4aca808c504fe834a20e058d597f316e5d60..62eb5af0fbd02289b99fc7f2226116b036c1bebd (spec branch tip)
- Ref used: HEAD at 62eb5af0fbd02289b99fc7f2226116b036c1bebd; base ref origin/master at e92c4aca808c504fe834a20e058d597f316e5d60; merge base e92c4aca808c504fe834a20e058d597f316e5d60.

## Risk assessment (advisory)

| Factor | Measured value | Level |
| --- | --- | --- |
| F1 | 63 files under src/ | High |
| F2 | 11 items | High |
| F5 | 2 deviation entries of 22 requirements: 2 Shipped with deviation | Medium |

**Overall risk: High**

F1 and F2 set the level, each High: the change touches 63 files under `src/` across 19 subdirectories and the release notes list 11 breaking-change items. F5 is Medium, because two requirements shipped with a stated deviation. This assessment is advisory only. It is not a merge gate; the merge decision stays with a human reviewer.

## Where to look first

- `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs` — the breaker itself: coalesced writes, fallback, skew handling and the store timeout.
- `src/Paramore.Brighter/CircuitBreaker/IAmATrippedTopicStore.cs` — the contract every store implements, including `EndExpiredAsync` and `ReadLiveAsync`.
- `src/Paramore.Brighter/CircuitBreaker/RelationDatabaseTrippedTopicStore.cs` — the shared SQL rules: timeouts, ordering, the single retry.
- `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxSweeper.cs` — the existing sweeper that gains the shared-breaker refresh and a new constructor parameter.
- `src/Paramore.Brighter.Outbox.Firestore/FirestoreTrippedTopicStore.cs` — the most involved document store: transactions, batches of 500, retry and rollback.
- `src/Paramore.Brighter.MongoDb/IAmAMongoDbConfiguration.cs` — the one source-breaking interface change.
- `src/Paramore.Brighter.BoxProvisioning/SqlBoxProvisioner.cs` — the new box-type guard that changes behaviour for derived provisioners.

## Inputs used

| Input | Status |
| --- | --- |
| `requirements.md` | used (the FR-10 and NFR-7 declarations were read; the other ids were not read individually) |
| `tasks.md` | used (task titles, `[!]` marks and the ids cited above; not every window was read) |
| `.adr-list` | used |
| 0089-distributed-outbox-circuit-breaker | used |
| 0093-trip-stores-for-every-outbox | used |
| `.issue-number` | used |
| `release_notes.md` section | used |
| `git history` | used |
| `pull request` | not available: no PR found for branch HEAD |
