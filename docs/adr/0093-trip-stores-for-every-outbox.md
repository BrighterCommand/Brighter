---
id: 0093-trip-stores-for-every-outbox
title: "A trip store for every outbox backend"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-11-20
summary: "Each of the six outbox backends that lacked one (Sqlite, Spanner, DynamoDB, DynamoDB V4, MongoDb, Firestore) gets a trip store in its own outbox package, provisioned by that outbox's existing route: Box Provisioning for Sqlite and Spanner, the collection or table configuration for the document stores. One generated suite tests every store, proven first on MsSql, PostgreSql and MySql, and an audit fails the build when an outbox has no store."
tags:
  - "circuit-breaker"
  - "outbox"
  - "provisioning"
  - "test-generation"
---

# 93. A trip store for every outbox backend

Date: 2026-11-20

## Status

Accepted

This ADR amends ADR 0089 (`0089-distributed-outbox-circuit-breaker.md`). ADR 0089 still owns the distributed breaker, the trip store contract, and the MsSql, PostgreSql and MySql stores with their provisioning. This ADR adds a store for each of the six other outbox backends, and the generated suite that tests every store. *Scope* lists exactly which parts of ADR 0089 change.

**Amended 2026-12-09:** held-backend cancellation (AC-51) is now proven on Spanner, MongoDb, DynamoDB and DynamoDB V4 by an injected delay at the client's transport boundary, named in the backend table and the `PrepareCancellationAsync` row. Firestore stays not held.

## Context

The distributed circuit breaker shares tripped topics only through a trip table beside an MsSql, PostgreSql or MySql outbox. A deployment whose outbox is Sqlite, Spanner, DynamoDB, MongoDb or Firestore cannot share a trip at all. On those backends every instance rediscovers a failing topic with its own failed batch, and a restart forgets every trip. The three existing stores are also tested only by hand-written tests, so nothing guarantees that a new store keeps the same contract.

### Terms

ADR 0089's *Terms* block defines **trip length**, **trip table**, **stamp**, **trip batch** and **refresh**. The requirements' *Definitions* define **outbox backend**, **relational backend**, **document backend** and **trip store contract**, with its five properties. This ADR uses those words exactly as defined there. **Run out** and **marked ended** keep ADR 0089's meanings: a trip has run out when its trip length has passed, and a row is marked ended when its `EndedAt` is set. A row can have run out without being marked ended. Two words are this ADR's own, and one is extended.

- **Trip table**: as in ADR 0089, extended to a collection or a DynamoDB table. *The mechanism, end to end* gives each one's shape.
- **UTC ticks**: a stamp stored as a 64-bit integer of `DateTimeOffset.UtcTicks`. The stores that lack an exact native time type use this form. *Why UTC ticks where the native time type is not exact* gives the rule.
- **Claim token**: a value unique to one `EndExpiredAsync` call, which the MongoDb store writes onto the rows the call marks ended. *The mechanism, end to end* gives its use.

### Scope

**Parent Requirement**: [specs/0039-circuit-breaker-stale-tripped-topics/requirements.md](../../specs/0039-circuit-breaker-stale-tripped-topics/requirements.md)

**In scope**

- **FR-10, FR-10.1, FR-7.4 (replaced)**: a store for Sqlite, Spanner, DynamoDB, DynamoDB V4, MongoDb and Firestore. After this ADR every outbox backend has one.
- **FR-10.2, NFR-7**: each store lives in its outbox's package and takes the connection, client or configuration that outbox takes. No package or dependency is added.
- **FR-10.3**: every store writes to the outbox's durable database. Sqlite needs a file, not `:memory:`.
- **FR-10.4**: `SqliteTrippedTopicStore` and `SpannerTrippedTopicStore` derive from `RelationDatabaseTrippedTopicStore` and add their SQL, their `IsDeadlock` rule and their stamp form only.
- **FR-10.5**: the four document stores implement `IAmATrippedTopicStore` directly, pass the breaker's token to every call, and never block before their first `await`.
- **FR-10.6**: no store deletes a row on a read or a write. *How trip rows are removed* gives the one policy: Sqlite and Spanner publish `GetPurgeSql`; each document store may also let its database remove rows by TTL, set on the trip store's own configuration or constructor, with the database mechanism its outbox uses; and every document store has a documented purge for an operator.
- **FR-10.7**: the read cost of each store is fixed, or bounded by the formula in *The mechanism, end to end*.
- **FR-10.8**: the DynamoDB V3 and V4 stores are two copies of one design, held together by one generated suite with the same configuration.
- **FR-10.9, FR-10A, FR-10A.1 to FR-10A.4**: each store's table or collection is provisioned by the route its outbox uses. Sqlite and Spanner use Box Provisioning. MongoDb, DynamoDB and Firestore use their collection or table configuration.
- **FR-10A.5**: on Sqlite, Spanner, DynamoDB, DynamoDB V4 and MongoDb under `Validate`, a missing table or collection fails with an error that names it, and the breaker falls back. Where the backend creates collections implicitly (MongoDb under `Assume` or `CreateIfNotExists`, and Firestore), no failure is possible. No store creates schema unless its backend or its outbox's own option already does.
- **FR-10A.6**: every table and collection name passes `Identifiers.AssertSafe`.
- **FR-10.10**: an audit fails the build when an outbox project has no configured trip store.
- **NFR-10**: a `TrippedTopics` template folder and a new generator render one case per contract property into every outbox test project.
- **NFR-11**: `IAmATrippedTopicStore`, `RelationDatabaseTrippedTopicStore` and the three existing stores keep their shape. The generated suite runs against them first.
- **NFR-12**: each store's tests run against the service or emulator its outbox tests use. Spanner's run locally against the emulator only, as the Spanner outbox tests do; this ADR adds no CI job for them.
- **FR-9 for these stores**: the release notes and the ADR 0089 amendments in step 22.

**Out of scope**

- The breaker, the contract, the three SQL stores and their provisioning. ADR 0089 covers them.
- A CosmosDb outbox and its store. No CosmosDb outbox exists. FR-10.10 requires one to ship with a store, and the audit in step 21 enforces that.
- The outbox suites of the generator (`Sync`, `Async`, `Causation`, `OutstandingCount`, `TopicCounting`). ADR 0035 and ADR 0086 cover them, and this ADR does not change them.
- Lock providers. Trip stores follow outboxes, not locks. ADR 0089's *Why the outbox database* covers that choice.

**Amends ADR 0089**

- The Status section carries an amendment note that points here, and *Where this ADR sits* lists both ADRs. Step 22 rewrites the note to state what changed, and makes the rest of the edits below.
- *Scope*, Out of scope: the bullet "Trip stores for Sqlite, DynamoDB, MongoDb, Firestore and Spanner" is removed. The In scope bullet for FR-7.4 points here for the six new stores.
- *Why the outbox database*: "MsSql, PostgreSql and MySql ship first because each has a lock provider" becomes a statement that those three shipped first and this ADR adds the rest. Sqlite and Spanner need a store without a lock provider, because trips survive restarts and several processes can share one database.
- *Why the outbox database*: the DynamoDB sentence points to this ADR's bound, P scan pages plus k updates. It then reads: its scan reads every row, rows marked ended included, so P grows with them, and ending k rows costs k updates. A sentence beside it gives the Firestore bound: `ReadLiveAsync` one RPC, `EndExpiredAsync` one query plus one commit per batch of up to 500 expired topics when uncontended (AC-55).
- *How a read ends trips*: "the store never deletes rows" and the purge script stay, and the paragraph adds that on a document store with a TTL the database also deletes rows (*How trip rows are removed*).
- *Ended rows are always announced*: its exceptions gain the FR-4.4 TTL case, in which the database deletes a row before any call ends it, or before a MongoDb `EndExpiredAsync` reads it back. A lost Firestore commit reply can also leave an ended row unannounced.
- *`IAmATrippedTopicStore`*: "All-or-nothing in one transaction" holds for the relational stores. The MongoDb and DynamoDB stores are atomic per topic, and Firestore is all-or-nothing per 500 topics.
- *Ending a trip marks a row and never deletes it*, *A Reset has exactly one announcer while the store works*, and the Negative bullet "Ended rows stay until an operator runs the purge script": each gains the document-store TTL of *How trip rows are removed*, and its one exception to a Reset.
- *Terms*: **trip table** is widened from "one table beside the outbox" to a table or collection in the outbox's database.
- *Technology Choices*, OQ-1 row, and *Testing strategy*: the six later stores are named here, and the store contract suite is the generated suite.
- *Consequences*, Negative: the bullet "Sqlite, DynamoDB, MongoDb, Firestore and Spanner users cannot use the distributed breaker until a backend ships" is removed.

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0089-distributed-outbox-circuit-breaker | The distributed outbox circuit breaker with elapsed-time cooldown, its trip store contract, and the MsSql, PostgreSql and MySql stores |
| **0093-trip-stores-for-every-outbox** *(this one)* | **A trip store for each of the other six outbox backends, provisioned by that outbox's route, and one generated suite for every store** |

Every outbox circuit-breaker trip ends after a fixed elapsed time, on whichever outbox backend the deployment shares it through.

### Six of the nine outbox backends cannot share a trip

| Backend | Outbox package | Trip store today | Lock provider | How the outbox's storage is created today |
| --- | --- | --- | --- | --- |
| MsSql | `Paramore.Brighter.Outbox.MsSql` | yes | yes | Box Provisioning, `AddMsSqlOutbox` |
| PostgreSql | `Paramore.Brighter.Outbox.PostgreSql` | yes | yes | Box Provisioning, `AddPostgreSqlOutbox` |
| MySql | `Paramore.Brighter.Outbox.MySql` | yes | yes | Box Provisioning, `AddMySqlOutbox` |
| Sqlite | `Paramore.Brighter.Outbox.Sqlite` | no | no | Box Provisioning, `AddSqliteOutbox` |
| Spanner | `Paramore.Brighter.Outbox.Spanner` | no | no | Box Provisioning, `AddSpannerOutbox`, with a fresh-only runner (ADR 0057) |
| DynamoDB | `Paramore.Brighter.Outbox.DynamoDB` | no | yes | The user builds the table from `MessageItem` with `DynamoDbTableFactory` and `DynamoDbTableBuilder` |
| DynamoDB V4 | `Paramore.Brighter.Outbox.DynamoDB.V4` | no | yes | As DynamoDB, from the V4 copies of those types |
| MongoDb | `Paramore.Brighter.Outbox.MongoDb` | no | yes | `MongoDbCollectionConfiguration.MakeCollection`: `Assume`, `Validate` or `CreateIfNotExists` |
| Firestore | `Paramore.Brighter.Outbox.Firestore` | no | yes | Collections are implicit. `FirestoreConfiguration.Outbox` names the collection. No index is created in code |

Three consequences follow.

- A deployment on six backends gets no shared trips. Each instance finds a failing topic for itself, and a restart forgets every trip.
- Sqlite and Spanner have no lock provider, yet several processes can share one database. They still need a durable store.
- The three existing stores are tested by about 21 hand-written cases each. A seventh store written the same way would repeat about 130 cases with no guarantee that they agree.

The cause is scope, not design. ADR 0089 shipped the backends that had a lock provider and a box-provisioning package first, and recorded the five properties that a later backend must provide.

### The forces

- **The contract does not change (NFR-11).** `IAmATrippedTopicStore`, `TripWindow`, `TopicTrip` and `TripWriteResult` keep their shape. `RelationDatabaseTrippedTopicStore` changes only test-first, with MsSql, PostgreSql and MySql re-run.
- **No new package or dependency (NFR-7).** Each store uses only what its outbox package already references.
- **No second provisioning mechanism (FR-10A).** Each backend's trip table is created the way its outbox's storage is created today.
- **A store must not block before its first `await`.** The breaker starts a sweep's read and a dispatch call's write on the caller's thread (`IAmATrippedTopicStore.cs`). Microsoft.Data.Sqlite runs its async calls synchronously, and `BaseMongoDb<T>.Collection` resolves synchronously.
- **Stamps are microsecond-exact.** A stamp read back must equal the stamp written (ADR 0089 *Terms*). BSON dates hold milliseconds, and SQLite and DynamoDB have no time type.
- **Each backend has its own atomic primitive.** SQL has upserts and `RETURNING`. MongoDb has pipeline updates. DynamoDB has per-item conditional writes. Firestore has transactions.
- **Read cost must stay fixed or stated (FR-10.7).** DynamoDB marks one item per request, and a Firestore transaction is batched at 500 writes.
- **Outbox tests are generated (ADR 0035).** Every outbox test project already renders its suites from `test-configuration.json`, and CI audits the generated tree.
- **The DynamoDB V3 and V4 packages duplicate their sources by convention.** The outbox, the table factory and the builder are two copies in two namespaces.
- **CI infrastructure differs per backend.** Sqlite runs in-process. MongoDb and DynamoDB run in containers. Firestore runs against Google Cloud, and only on pushes and non-fork pull requests. Spanner tests run in no CI job today (`.github/workflows/ci.yml:872`).

## Decision

**Every outbox backend gets a trip store in its own outbox package, provisioned by the route that backend's outbox already uses, and tested by one generated suite.**

The two relational backends, Sqlite and Spanner, derive from `RelationDatabaseTrippedTopicStore` and are provisioned through Box Provisioning, as the three existing stores are. The four document backends implement the contract directly with their own atomic primitive, and their tables or collections are described through their outbox's configuration. One trip table serves a database, whatever payload mode its outbox uses. A new generator renders one test per contract property into every outbox test project, and runs against the three existing stores before any new store relies on it.

### The mechanism, end to end

#### How each store meets the first three properties

| Backend | Write: later stamp kept, prior returned, ended flag (property 1) | End expired: each row to exactly one caller (property 2) | Read live, changing nothing (property 3) |
| --- | --- | --- | --- |
| Sqlite | One `INSERT ... VALUES ... ON CONFLICT (Topic) DO UPDATE SET ... RETURNING Topic, PriorTripTime, TripTime, EndedAt`, with PostgreSql's `CASE` rules and `max()`. The `PriorTripTime` column carries the prior stamp, so the new row returns it | One `UPDATE ... SET EndedAt = @now WHERE EndedAt IS NULL AND TripTime <= @cutoff RETURNING Topic, TripTime`. SQLite has one writer, so racing callers run one after another | One `SELECT` |
| Spanner | One read-write transaction. Per topic, in ordinal order: `UPDATE ... THEN RETURN` with MsSql's `CASE` rules and `GREATEST`, then `INSERT ... THEN RETURN` when no row matched | One `UPDATE ... SET EndedAt = @now WHERE EndedAt IS NULL AND TripTime <= @cutoff THEN RETURN Topic, TripTime` in a read-write transaction | One single-use `SELECT` |
| MongoDb | Per topic, in ordinal order: `FindOneAndUpdateAsync` on `_id` equal to the topic, with `IsUpsert`, an aggregation-pipeline update that sets `PriorTripTime`, `EndedAt` and `TripTime` from the old document, sets `TimeStamp` to the kept stamp as a BSON date, and `ReturnDocument.After` | `UpdateManyAsync` with a pipeline update, on unmarked rows at or before the cutoff, sets `EndedAt`, this call's claim token, and `ClaimedTripTime` to the row's `TripTime`. Then `FindAsync` by the claim token, returning `Topic` and `ClaimedTripTime` | One `FindAsync` on `EndedAt` null and `TripTime` after the cutoff |
| DynamoDB and V4 | Per topic, in ordinal order: `UpdateItem` with `SET TripTime = :t REMOVE EndedAt`, plus `ExpiresAt = :expires` (the stamp plus the TTL) when a TTL is set, or `REMOVE ExpiresAt` too when none is, condition `attribute_not_exists(Topic) OR TripTime < :t`, `ReturnValues ALL_OLD` and `ReturnValuesOnConditionCheckFailure ALL_OLD`. The store maps the old item to the result | A consistent `Scan` for unmarked rows at or before the cutoff. Then per row, a conditional `UpdateItem` that sets `EndedAt` only while the row is still unmarked and still expired | A consistent `Scan` for unmarked rows after the cutoff |
| Firestore | One transaction per 500 topics: `BatchGetDocuments` in the transaction, the later-of rule in the store, then `Commit`. A write whose stamp is kept sets `EndedAt` to null and `Ttl` to the stamp plus the TTL, or null with no TTL. A write whose stamp loses changes nothing. `ABORTED` is retried once | `RunQuery` for unmarked rows. For each batch of up to 500 expired documents, an atomic commit sets only `EndedAt`, conditional on each document's queried `UpdateTime`. A version conflict triggers a read of the affected batch and a retry for the documents still eligible. Each batch permits five commit attempts in total, including at most one retry for `ABORTED` | One `RunQuery` for unmarked rows. The store drops the rows at or before the cutoff |

Every relational write keeps the later stamp in SQL, as ADR 0089's three stores do. MongoDb keeps it in the pipeline update and DynamoDB in the condition. Firestore applies the rule in the store, between a transactional read and its commit.

- Satisfies FR-10, FR-10.4, FR-10.5, NFR-5, AC-48.

#### How each store meets the last two properties, and the rules around them

| Backend | Stamp storage | Read cost (property 5) | Cancellation and `StoreTimeout` | Missing table or collection | Purge |
| --- | --- | --- | --- | --- | --- |
| Sqlite | `INTEGER`, UTC ticks | One statement per call | Every call runs on the thread pool, whatever its token. The caller stops waiting when its token is cancelled, through the guard `SqliteOutbox` already uses. A call waits for an abandoned one to finish before it starts. A blocked step ends at the command timeout | `SqliteException` "no such table: {name}" | `GetPurgeSql`, binding `@EndedBefore` as UTC ticks. No TTL |
| Spanner | `TIMESTAMP`, nanoseconds | One statement per call | The token and the command timeout reach the gRPC call. The cancellation case holds the call with a TCP proxy in front of the emulator that drops its replies, reached through a connection that trusts plaintext, and the token ends the held call | `SpannerException` naming the table | `GetPurgeSql`, binding `@EndedBefore` as a timestamp. No TTL |
| MongoDb | `TripTime` and `EndedAt` as UTC ticks. `TimeStamp` as a date, written by every write whose stamp is kept, TTL or not, and read only by the TTL index | `ReadLiveAsync`: one command. `EndExpiredAsync`: two commands. Each adds one `getMore` per further cursor batch | The driver's async calls take the token. The first resolution of the collection is async. The cancellation case holds the call with a TCP proxy that drops the server's replies, and the token ends the held call | `Validate`: fails naming the collection. `Assume`: a read finds nothing, and the first write creates it, or, with a TTL, the first resolution, because creating the TTL index creates the collection. `CreateIfNotExists`: created on first use | See *How trip rows are removed* |
| DynamoDB and V4 | `N`, UTC ticks | `ReadLiveAsync`: P pages. `EndExpiredAsync`: P pages plus k updates | The SDK's async calls take the token. The cancellation case holds each request in an HTTP message handler, below the SDK and the store, that delays on the token the SDK passes down | `ConfigurationException` naming the table, wrapping `ResourceNotFoundException` | See *How trip rows are removed* |
| Firestore | `Timestamp`, microseconds | `ReadLiveAsync`: one RPC. `EndExpiredAsync`: one query plus one commit per batch of up to 500 expired topics when uncontended | `CallSettings.FromCancellationToken` on every RPC except `Rollback`. A transaction that fails or is cancelled before its commit succeeds is rolled back under its own two-second deadline, so the rollback still reaches the server after the caller has cancelled | Collections are implicit, so none can be missing. No composite index is needed | See *How trip rows are removed* |

P is the number of 1 MB scan pages in the trip table, which is one page for about ten thousand rows. A scan reads every row, rows marked ended included, so P grows with them until the database's TTL or a purge deletes them. k is the number of rows that ran out since the last read. Neither depends on the number of outstanding messages, and both are bounded by the number of distinct topics, because a topic has one row however often it trips. On every store except DynamoDB, a read over rows marked ended makes the same number of operations however many such rows there are. The generated read-cost case uses 1,000 ended rows, which fit in one DynamoDB page, so it cannot see P grow. Step 15 adds a hand-written case over a table larger than one page.

Each store whose table or collection can be missing has a hand-written missing-table case. A read through a `DistributedOutboxCircuitBreaker` over the store falls back, logs one Warning carrying the error that names the table, and `StoreStatus` reports the failure. Steps 7, 9, 14 and 15 add it.

- Durability, satisfies FR-10.3, AC-49.
- Cost, satisfies FR-10.7, NFR-2, AC-50.
- Cancellation, satisfies FR-10.5, NFR-3, AC-51.
- Missing schema, satisfies FR-10A.5, AC-54.

#### How trip rows are removed

No store deletes a row on a read or a write (FR-10.6). A row leaves the table in one of two ways: an operator purges rows marked ended, or, on a document store with a TTL set, the database deletes rows whose expiry has passed. Every rule below follows from that.

| Backend | TTL setting | Expiry the store writes | Who switches TTL on in the database | Changing or removing the TTL | Purge with no TTL |
| --- | --- | --- | --- | --- | --- |
| Sqlite, Spanner | none | none | not applicable | not applicable | `GetPurgeSql`: a `DELETE` of rows whose `EndedAt` is before `@EndedBefore`, bound as UTC ticks on Sqlite and a timestamp on Spanner |
| MongoDb | `IAmAMongoDbConfiguration.TrippedTopics.TimeToLive` | `TimeStamp`, a BSON date of the kept stamp. The index's `expireAfter` is the TTL | Brighter: resolving the collection creates the index `brighter_ttl_{name}`, under every `OnResolvingACollection` rule, as for the outbox | Drop `brighter_ttl_{name}` first. Until then resolving the collection throws, every store call fails, the breaker falls back, and `StoreStatus` reports it. Brighter never drops the index, so a removed TTL leaves the old index deleting rows until an operator drops it | One `DeleteMany` on `EndedAt` before the cutoff, as UTC ticks, with a cutoff at least a day old |
| DynamoDB and V4 | the store's `timeToLive` constructor argument | `ExpiresAt`, Unix seconds of the kept stamp plus the TTL | The user: TTL enabled on `ExpiresAt` for the table, as for the outbox's table | A store with no TTL removes `ExpiresAt` on every write whose stamp is kept, so a revived row is not deleted under an old TTL. The user switches TTL off when it is no longer wanted | A scan for rows marked ended, then a `DeleteItem` per row, conditioned on `EndedAt` still being before the cutoff, as UTC ticks |
| Firestore | `FirestoreConfiguration.TrippedTopics.Ttl` | `Ttl`, a `Timestamp` of the kept stamp plus the TTL, or null with no TTL | The user: a TTL policy on the `Ttl` field of the collection group, as for the outbox | A store with no TTL writes `Ttl` as null. The user removes the TTL policy when it is no longer wanted | A query on `EndedAt` before the cutoff, as a `Timestamp`, then a delete per row in a transaction that re-reads it |

The rules are these.

1. **The TTL is the trip store's own value.** It uses the database mechanism the outbox uses, so the user operates one kind of TTL per backend. It is set separately, because how long to keep trip rows has nothing to do with how long to keep messages. MongoDb and Firestore set it on the trip collection's configuration, beside the outbox's. DynamoDB takes it as a constructor argument, because `DynamoDbConfiguration` describes the outbox table, its name included, and a configuration type for the trip table would hold only a name and a TTL.
2. **Every write whose stamp is kept sets the expiry from that stamp, and nothing else changes it.** Five cases follow, and each is tested: a first trip sets it; a re-trip with a later stamp moves it forward; a revive of a row marked ended moves it forward; a write whose stamp loses to the stored one leaves it as it was; and `EndExpiredAsync` leaves it as it was.
3. **A TTL under 7 days is rejected** with a `ConfigurationException` when the store is built. `DistributedOutboxCircuitBreaker` accepts at most 24 hours each of `CooldownDuration` and `ClockSkewLeeway`, so the longest trip length is 48 hours. A 7-day floor leaves at least 5 days between a trip running out and its expiry. That gap absorbs rounding, the database clock differing from the instances' clocks, and any change to the breaker's limit short of 7 days. So the database never deletes a live trip. The floor and its check live in one public type, `TripTimeToLive` in `Paramore.Brighter.CircuitBreaker`, beside the breaker whose limit sets the floor. Each document store calls it from its constructor. The type is public because each store is in its own package, and `InternalsVisibleTo` across packages is forbidden. Four private copies were rejected: nothing would tie them to the breaker's limit, and a change to that limit would have to find all four.
4. **The database may delete a row that has run out but was never marked ended.** Any sweep or refresh after the trip runs out marks it through `EndExpiredAsync`, and a write of that topic ends it and announces the Reset. So the row stays unmarked only if neither happens between run-out and expiry, which is at least 5 days. A MongoDb row that an `EndExpiredAsync` marks just as its expiry passes can also be deleted before the call reads it back, which needs the same 5 days without an ending. No instance then announces that trip's Reset. FR-4.4 allows both as its one exception. A later write of that topic inserts a fresh row and announces a Trip.
5. **Deletion lags expiry.** MongoDb's TTL monitor runs about once a minute. Firestore deletes typically within a day of expiry, and DynamoDB within a few days. Until then the row stays, and on DynamoDB it still counts in P.
6. **A TTL that is set but not switched on in the database removes nothing.** The store writes the expiry field either way. On DynamoDB and Firestore the store cannot see whether TTL is on, so the docs give the step beside the table definition and the collection name. The rows then behave as with no TTL.
7. **With no TTL, rows are kept** and stay bounded by the number of distinct topics. An operator uses the purge for that backend, as the docs give it. A purge deletes only rows marked ended before its cutoff, and re-checks `EndedAt` as it deletes, so a row revived meanwhile stays. On MongoDb the cutoff must be at least a day old, so a purge cannot delete a row that an `EndExpiredAsync` has marked but not yet read back. The other stores mark and return a row in one atomic step, so any cutoff is safe there. A purge never costs a Reset.
8. **Changing or removing a TTL never deletes a live trip.** The table's column gives each backend's step. MongoDb refuses to create an index whose name exists with other options, which is why its index must be dropped first, as for the outbox.

Steps 7 and 9 test `GetPurgeSql`. Steps 14, 15 and 18 test the TTL minimum, the five expiry cases of rule 2, a store with no TTL, and the purge with no TTL, including a row revived during it. Step 14 also tests the TTL index and a changed TTL that fails resolution.

- Satisfies FR-10.6, and the exception in FR-4.4.

#### How each table is provisioned

```mermaid
flowchart LR
    Backend["Outbox backend"] --> Rel{"Relational backend?"}
    Rel -->|"Sqlite, Spanner"| Box["AddSqliteTrippedTopics or AddSpannerTrippedTopics, then TrippedTopicsProvisioner"]
    Rel -->|"document backend"| Doc{"Which one?"}
    Doc -->|"MongoDb"| Mongo["MongoDbCollectionConfiguration and OnResolvingACollection"]
    Doc -->|"DynamoDB, DynamoDB V4"| Dyn["TrippedTopicItem through DynamoDbTableFactory and DynamoDbTableBuilder"]
    Doc -->|"Firestore"| Fs["FirestoreConfiguration.TrippedTopics"]
```

Sqlite follows MsSql exactly. `AddSqliteTrippedTopics` registers `TrippedTopicsProvisioner` with a `SqliteBoxMigrationRunner` over a `SqliteTrippedTopicsMigrationCatalog`. The catalog takes its DDL from `SqliteTrippedTopicStore.GetDDL`, and `SqliteBoxDetectionHelper.DiscriminatorFor` gains `TripTime`. Spanner has no catalog, because its runner is fresh-only (ADR 0057). `AddSpannerTrippedTopics` registers `TrippedTopicsProvisioner` over a `SpannerBoxMigrationRunner`. The runner gains a `TrippedTopics` arm that runs `SpannerTrippedTopicStore.GetDDL` and its index statement, and stamps version 1. `TrippedTopicsProvisioner` always asks for a fresh install, which both runners make idempotent.

MongoDb resolves the trip collection from a new `IAmAMongoDbConfiguration.TrippedTopics`, as `Outbox`, `Inbox` and `Locking` name theirs, by the same `Assume`, `Validate` or `CreateIfNotExists` rule as the outbox. The topic is the document's `_id`, so the unique index on the topic is the index every collection has. DynamoDB describes the table with a public, attributed `TrippedTopicItem`, keyed on `Topic`, which the user passes to `DynamoDbTableFactory.GenerateCreateTableRequest` and `DynamoDbTableBuilder.Build`, as for `MessageItem`. Firestore names the collection in a new `FirestoreConfiguration.TrippedTopics`, as `Outbox` names the outbox's. Every Firestore query filters on one field, so the automatic single-field index serves it and no composite index exists to provision.

- Satisfies FR-10.9, FR-10A.1 to FR-10A.4, AC-52, AC-53.

#### How the suite is generated and enforced

```mermaid
flowchart LR
    Config["test-configuration.json, TrippedTopicStore section"] --> Gen["TrippedTopicStoreGenerator"]
    Templates["Templates/TrippedTopics, one provider interface and seven cases"] --> Gen
    Gen --> Files["CircuitBreaker/Generated/TrippedTopics"]
    Files --> Provider["Backend provider, implements IAmATrippedTopicStoreProvider"]
    Provider --> Store["Backend trip store"]
    Audit["TrippedTopicStoreAudit"] --> Config
    Audit --> Src["src/Paramore.Brighter.Outbox.*"]
```

Each outbox test project declares one entry per trip table, not per outbox variant. MSSQL, PostgresSQL, MySQL and Sqlite have Text and Binary outboxes over one database, so each declares one store. Gcp declares two: Firestore, and Spanner for both `SpannerBinary` and `SpannerText`. A store that does not yet meet a case has that case's gap property set to a tracked issue number. The case then renders as `[Fact(Skip = "Deferred: #n ...")]`, the convention of `OutstandingCountAgeGap`.

The audit lists every `src/Paramore.Brighter.Outbox.*` directory, except `Paramore.Brighter.Outbox.Hosting`, which hosts the sweeper and is not a backend. It fails when no configuration names a `StoreType` whose namespace is exactly that directory's name, or when two do. So the V4 store, in `Paramore.Brighter.Outbox.DynamoDB.V4`, does not count for `Paramore.Brighter.Outbox.DynamoDB`. The generated restart case asserts that the provider's store is of that `StoreType`. It also holds a method that assigns a `StoreType` to an `IAmATrippedTopicStore` variable, so the test project does not compile when the type does not implement the contract. That check holds wherever the project builds, including Spanner, whose cases run in no CI job. Neither step reads `project.assets.json`.

- Satisfies NFR-10, FR-10.10, AC-45, AC-46, AC-47.

The generated cases replace a hand-written case only under one rule. A hand-written case in the MSSQL, PostgresSQL, MySQL or Core tests is retired when the generated case is green on that backend and asserts the same thing. Backend-specific cases stay hand-written: deadlock or abort retry, command timeout rounding, statement counts, provisioning, purge, and per-row bounds. Command timeout rounding lives in `RelationDatabaseTrippedTopicStore`, so its existing tests on MsSql, PostgreSql and MySql cover Sqlite and Spanner too. Their statement counts are fixed at one per call and the generated read-cost case checks them.

### Where the pieces live

```mermaid
flowchart LR
    subgraph Core["Paramore.Brighter, unchanged"]
        Role["IAmATrippedTopicStore"]
        RelBase["RelationDatabaseTrippedTopicStore"]
    end
    subgraph Sqlite["Outbox.Sqlite"]
        SqliteStore["SqliteTrippedTopicStore, new"]
    end
    subgraph Spanner["Outbox.Spanner"]
        SpannerStore["SpannerTrippedTopicStore, new"]
    end
    subgraph Prov["BoxProvisioning, unchanged"]
        TripProv["TrippedTopicsProvisioner"]
    end
    subgraph ProvSqlite["BoxProvisioning.Sqlite"]
        SqliteAdd["AddSqliteTrippedTopics and its catalog, new"]
    end
    subgraph ProvSpanner["BoxProvisioning.Spanner"]
        SpannerAdd["AddSpannerTrippedTopics and a runner arm, new"]
    end
    subgraph MongoBase["Paramore.Brighter.MongoDb"]
        BaseMongo["BaseMongoDb, async resolution"]
        MongoConfig["IAmAMongoDbConfiguration, adds TrippedTopics"]
    end
    subgraph MongoOut["Outbox.MongoDb"]
        MongoStore["MongoDbTrippedTopicStore and TrippedTopicDocument, new"]
    end
    subgraph DynOut["Outbox.DynamoDB and Outbox.DynamoDB.V4"]
        DynStore["DynamoDbTrippedTopicStore and TrippedTopicItem, new, one copy each"]
    end
    subgraph FsBase["Paramore.Brighter.Firestore"]
        FsConfig["FirestoreConfiguration, adds TrippedTopics"]
    end
    subgraph FsOut["Outbox.Firestore"]
        FsStore["FirestoreTrippedTopicStore, new"]
    end
    SqliteStore --> RelBase
    SpannerStore --> RelBase
    RelBase --> Role
    MongoStore --> Role
    MongoStore --> BaseMongo
    MongoStore --> MongoConfig
    DynStore --> Role
    FsStore --> Role
    FsStore --> FsConfig
    SqliteAdd --> SqliteStore
    SqliteAdd --> TripProv
    SpannerAdd --> SpannerStore
    SpannerAdd --> TripProv
```

Every dependency already exists as a project reference. `Paramore.Brighter.BoxProvisioning.Sqlite.csproj` references `Paramore.Brighter.Outbox.Sqlite`, and `Paramore.Brighter.BoxProvisioning.Spanner.csproj` references `Paramore.Brighter.Outbox.Spanner`. Each Outbox package references its backend's base package and driver. The DynamoDB packages keep their table factory and builder in `Paramore.Brighter.DynamoDb` and `Paramore.Brighter.DynamoDb.V4`, unchanged.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Stores trips in a SQLite file | `SqliteTrippedTopicStore` (Outbox.Sqlite, new) | SQLite SQL and quoting; stamps as UTC ticks; work on the thread pool; retries a stale WAL snapshot; publishes its DDL and purge SQL | doing | `RelationDatabaseTrippedTopicStore`, `IAmARelationalDbConnectionProvider` |
| Stores trips in Spanner | `SpannerTrippedTopicStore` (Outbox.Spanner, new) | GoogleSQL with `THEN RETURN`; read-write transactions; retries `ABORTED`; publishes its DDL, index DDL and purge SQL | doing | `RelationDatabaseTrippedTopicStore`, `IAmARelationalDbConnectionProvider` |
| Knows the Sqlite trip table's migrations | `SqliteTrippedTopicsMigrationCatalog` (BoxProvisioning.Sqlite, new) | Returns the version 1 migration from `GetDDL` | knowing | `TrippedTopicsMigrationCatalog` |
| Builds the Spanner trip table | `SpannerBoxMigrationRunner` (BoxProvisioning.Spanner, changed) | Knows version 1 and the DDL for `BoxType.TrippedTopics` | knowing, doing | `SpannerTrippedTopicStore` |
| Holds the document stores' TTL floor | `TripTimeToLive` (Paramore.Brighter, new) | Holds the 7-day minimum; rejects a shorter TTL with a `ConfigurationException` that names the table or collection | knowing, deciding | `MongoDbTrippedTopicStore`, `DynamoDbTrippedTopicStore`, `FirestoreTrippedTopicStore` |
| Stores trips in a MongoDb collection | `MongoDbTrippedTopicStore` (Outbox.MongoDb, new) | Pipeline upserts; claim-token ending; finds; rejects a short TTL | doing | `BaseMongoDb<T>`, `IAmAMongoDbConfiguration`, `TrippedTopicDocument` |
| Names each MongoDb collection Brighter uses | `IAmAMongoDbConfiguration`, `MongoDbConfiguration` (MongoDb, changed) | Adds `TrippedTopics` beside `Outbox`, `Inbox` and `Locking` | knowing | `MongoDbCollectionConfiguration` |
| Resolves a collection by the configured rule | `BaseMongoDb<T>` (MongoDb, changed) | Adds async resolution; names the collection when `Validate` fails | doing | `MongoDbCollectionConfiguration` |
| Describes a stored trip in MongoDb | `TrippedTopicDocument` (Outbox.MongoDb, new) | Holds the topic as `_id`, the stamp and prior stamp as ticks, the ended marker, the claim token and the claimed stamp, and the TTL timestamp | knowing | `MongoDbTrippedTopicStore` |
| Stores trips in a DynamoDB table | `DynamoDbTrippedTopicStore` (Outbox.DynamoDB and V4, new) | Conditional updates; consistent scans; maps old items to results; names a missing table | doing | `IAmazonDynamoDB`, `TrippedTopicItem` |
| Describes the DynamoDB trip table | `TrippedTopicItem` (Outbox.DynamoDB and V4, new) | Carries the table name, hash key and attributes that `DynamoDbTableFactory` reads | knowing | `DynamoDbTableFactory` |
| Names each Firestore collection Brighter uses | `FirestoreConfiguration` (Firestore, changed) | Adds `TrippedTopics` beside `Outbox`, `Inbox` and `Locking` | knowing | `FirestoreCollection` |
| Stores trips in Firestore | `FirestoreTrippedTopicStore` (Outbox.Firestore, new) | Transactions in batches of 500; the later-of rule; encodes topics as document IDs; retries `ABORTED` | doing, deciding | `IAmAFirestoreConnectionProvider`, `FirestoreConfiguration` |
| Renders the trip store suite | `TrippedTopicStoreGenerator` (Test.Generator, new) | Plans and renders the `TrippedTopics` templates per configured store | doing | `TrippedTopicStoreConfiguration`, `BaseGenerator` |
| Configures one store's suite | `TrippedTopicStoreConfiguration` (Test.Generator, new) | Holds the store type, provider, category, collection and one gap mark per case | knowing | `TestConfiguration` |
| Builds stores for the suite | `IAmATrippedTopicStoreProvider` (generated) and a provider class per test project | Creates a fresh table, a second store over it, a counting store and a held store; counts rows; deletes the table | doing | the backend's test infrastructure |
| Finds outbox backends with no store | `TrippedTopicStoreAudit` (Test.Generator.Tests, new) | Compares outbox directories with configured store types | deciding | `TestConfigurationLoader` |

#### `SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | `(IAmARelationalDbConnectionProvider connectionProvider, string tableName = "BrighterTrippedTopics", TimeSpan? commandTimeout = null)` | A store over the table | `ConfigurationException` for an unsafe name or a provider that shares its connection, from the base |
| constructor | `(IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics", TimeSpan? commandTimeout = null)` | A store over a new `SqliteConnectionProvider` or `SpannerConnectionProvider`, as the outbox's one-argument constructor builds | As above |
| `GetDDL` | `(string tableName)` | Sqlite: one script that creates the table and the `(EndedAt, TripTime)` index if they do not exist. Spanner: the `CREATE TABLE IF NOT EXISTS` statement | `ConfigurationException` for an unsafe name |
| `GetIndexDDL` (Spanner only) | `(string tableName)` | The `CREATE INDEX IF NOT EXISTS` statement, separate as `SpannerOutboxBuilder.GetCausationIndexDDL` is | As above |
| `GetPurgeSql` | `(string tableName)` | A `DELETE` of rows whose `EndedAt` is before `@EndedBefore` | As above |
| `IsDeadlock` | a failure | Sqlite: true for extended code 517, `SQLITE_BUSY_SNAPSHOT`. Spanner: true for gRPC status `ABORTED` | none |

Neither backend has a schema, so neither store takes one. The `Topic` column matches each outbox's `Topic` column: `TEXT` with SQLite's binary collation, and `STRING(255)` on Spanner. The Sqlite store overrides `AddStampParameter` and `ReadStamp` for UTC ticks. The Spanner store overrides them to bind and read a UTC `Timestamp`. A plain `SQLITE_BUSY` is not retried, because Microsoft.Data.Sqlite already retried it until the command timeout.

#### The provisioning extensions and the Sqlite catalog

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `AddSqliteTrippedTopics` | `(this BoxProvisioningOptions options, IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics", bool enableWalMode = true)` | The options, with a `TrippedTopicsProvisioner` over a `SqliteBoxMigrationRunner` registered. `enableWalMode` is passed to the runner, as `AddSqliteOutbox` does | `ConfigurationException` for an unsafe name, when the provisioner runs |
| `AddSpannerTrippedTopics` | `(this BoxProvisioningOptions options, IAmARelationalDatabaseConfiguration configuration, string tableName = "BrighterTrippedTopics")` | The options, with a `TrippedTopicsProvisioner` over a `SpannerBoxMigrationRunner` registered | As above |
| `SqliteTrippedTopicsMigrationCatalog` constructor | `(string tableName)` | A catalog for one trip table, deriving from `TrippedTopicsMigrationCatalog` with no schema. Its version 1 migration is `SqliteTrippedTopicStore.GetDDL(tableName)` | `ConfigurationException` for an unsafe name |

Neither extension takes a schema, because neither backend has one. Both mirror `AddMsSqlTrippedTopics(configuration, tableName = "BrighterTrippedTopics", schemaName = null)`.

#### `MongoDbTrippedTopicStore`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | `(IAmAMongoDbConnectionProvider connectionProvider, IAmAMongoDbConfiguration configuration)` | A store over `configuration.TrippedTopics` | `ArgumentException` when `TrippedTopics` is null, as the outbox does for `Outbox`. `ConfigurationException` for an unsafe name, or a `TimeToLive` under 7 days |
| constructor | `(IAmAMongoDbConfiguration configuration)` | As above, over a new `MongoDbConnectionProvider` | As above |
| the three contract members | as in ADR 0089 | as in ADR 0089 | `InvalidOperationException` naming the collection under `Validate` when it is missing |

`TrippedTopicDocument` holds these fields.

| Field | BSON type | Meaning |
| --- | --- | --- |
| `_id` | string | The topic |
| `TripTime` | int64 | The stamp, as UTC ticks |
| `PriorTripTime` | int64 or null | The stamp before the last write, when that row was unmarked |
| `EndedAt` | int64 or null | When the trip was marked ended, as UTC ticks. Null while unmarked |
| `ClaimToken` | string or null | The token of the last `EndExpiredAsync` call that marked it |
| `ClaimedTripTime` | int64 or null | The stamp that call marked ended, as UTC ticks |
| `TimeStamp` | date | The kept stamp, for the TTL index only. The property is a `DateTimeOffset` with `[BsonRepresentation(BsonType.DateTime)]`, so `BaseMongoDb.CreateTtlIndexKeys` keys the index on `TimeStamp` |
| `ExpireAfterSeconds` | absent | Always null. The index's `expireAfter` applies |

`TrippedTopicDocument` implements `IMongoDbCollectionTTL`, as `BaseMongoDb<T>` requires. The pipeline update writes `TimeStamp` as `{ $toDate: { $divide: [ { $subtract: [ <kept ticks>, 621355968000000000 ] }, 10000 ] } }`. `$toDate` reads a number as milliseconds since the Unix epoch, and UTC ticks count 100 ns from year 1, so the expression converts one to the other. The result is the BSON date that the serializer reads and the index keys on.

A write can revive a row between `EndExpiredAsync`'s two commands. The second command still finds the row by its claim token, and returns the stamp the call marked from `ClaimedTripTime`, not the revived `TripTime`. So the marking call announces the Reset of the trip it ended, and the reviving write, which found the row marked ended, announces a Trip only. That is the same outcome as on the SQL stores when a revive commits just after an end.

The pipeline update needs MongoDB 4.2 or later. On 4.2 and later, the server retries an upsert that loses a race on `_id` when the filter is an equality on `_id` and the update does not change `_id`, which this update meets. If a duplicate-key error still reaches the store, it retries the topic once, as the relational stores retry a deadlock, and the retry finds the row. A hand-written test races two first writes of one topic. A write of several topics makes one atomic upsert per topic and does not use a multi-document transaction.

#### `DynamoDbTrippedTopicStore`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | `(IAmazonDynamoDB client, string tableName = "brighter_tripped_topics", TimeSpan? timeToLive = null)` | A store over the table | `ConfigurationException` for an unsafe name, a name outside 3 to 255 characters, or a `timeToLive` under 7 days |
| the three contract members | as in ADR 0089 | as in ADR 0089 | `ConfigurationException` naming the table when it does not exist |

`TrippedTopicItem` carries `[DynamoDBTable("brighter_tripped_topics")]` and these attributes.

| Attribute | DynamoDB type | Meaning |
| --- | --- | --- |
| `Topic` | `S`, hash key | The topic |
| `TripTime` | `N` | The stamp, as UTC ticks |
| `EndedAt` | `N`, absent while unmarked | When the trip was marked ended, as UTC ticks |
| `ExpiresAt` | `N`, present only when the last write had a TTL | Unix seconds of the kept stamp plus the TTL, rounded up, as `MessageItem.ExpiresAt` is Unix seconds |

The default name follows the outbox's `brighter_outbox`. The table needs no `PriorTripTime` attribute, because `ALL_OLD` returns the old item atomically. The V3 and V4 stores are two copies with two namespaces, as the outbox is.

#### `FirestoreTrippedTopicStore`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | `(IAmAFirestoreConnectionProvider connectionProvider, FirestoreConfiguration configuration)` | A store over `configuration.TrippedTopics` | `ArgumentException` when `TrippedTopics` is null or unnamed, as the outbox does. `ConfigurationException` for an unsafe name or a `Ttl` under 7 days |
| constructor | `(FirestoreConfiguration configuration)` | As above, over a new `FirestoreConnectionProvider` | As above |
| the three contract members | as in ADR 0089 | as in ADR 0089 | An `RpcException` from the client. A second `ABORTED` from `WriteAsync` or `EndExpiredAsync` is a store failure. If an expiry commit reply is lost, the store reports the failure. Firestore may already have marked the trips ended, in which case their Reset notifications can be lost |

`FirestoreConfiguration.TrippedTopics` is a `FirestoreCollection?`, as `Outbox` is. Each trip document holds these fields.

| Field | Firestore type | Meaning |
| --- | --- | --- |
| `Topic` | string | The topic |
| `TripTime` | `Timestamp` | The stamp |
| `EndedAt` | `Timestamp`, or null while unmarked | When the trip was marked ended. Always present: an unmarked row holds an explicit null, and a revive writes null rather than deleting the field, because the `EndedAt == null` filter matches only a field that exists and holds null |
| `Ttl` | `Timestamp`, or null with no TTL | The kept stamp plus the TTL. The form is the outbox's, a `Timestamp` or null, but the outbox counts from now and the trip store counts from the stamp. A `Ttl` of `TimeSpan.Zero` is under the floor and rejected, where the outbox reads it as no TTL |

A topic can contain `/`, which a Firestore document ID cannot. The store therefore uses the base64url encoding of the topic's UTF-8 bytes as the document ID, and keeps the topic in a `Topic` field.

#### `IAmATrippedTopicStoreProvider`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `CreateStoreAsync` | none | A store over a fresh table or collection that no other test uses | Throws if the backend is unreachable |
| `CreateStoreOverTheSameTable` | none | A second store object over the same table | none |
| `CreateCountingStoreAsync` | a `TrippedTopicStoreOperationCounter` | A store over the same table whose backend calls increment the counter | none |
| `CountRowsAsync` | none | Every row in the table, ended rows included | none |
| `PrepareCancellationAsync` | how long to hold the backend | A `TrippedTopicStoreCancellationSetup`: a store, whether it is held, and how to release it. The SQL stores hold a row with a second connection. Spanner and MongoDb hold the reply with a TCP proxy, and DynamoDB and V4 hold the request in an HTTP handler, all below the client. Firestore is not held (#4812) | none |
| `DeleteStoreAsync` | none | The table or collection is gone | Never throws |

`TrippedTopicStoreOperationCounter` and `TrippedTopicStoreCancellationSetup` live in `Paramore.Brighter.Base.Test`, beside `OutstandingCountCancellationSetup`. Each provider counts at the boundary its backend offers: commands for SQL, command events for MongoDb, requests for DynamoDB and RPCs for Firestore.

#### `TrippedTopicStoreGenerator` and its templates

| Template | Case |
| --- | --- |
| `IAmATrippedTopicStoreProvider.cs.liquid` | The provider interface above |
| `When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior.cs.liquid` | Writes at t1, t2 and t0 store t2, and the second write returns prior t1 |
| `When_an_ended_trip_is_written_should_revive_it_only_with_a_later_stamp.cs.liquid` | An equal or earlier stamp leaves the row ended. A later stamp revives it |
| `When_readers_race_over_an_expired_trip_should_end_it_for_exactly_one_caller.cs.liquid` | Of 8 concurrent `EndExpiredAsync` calls, exactly one returns the row. On every store, a call that throws counts as returning nothing. A rejected Firestore batch leaves its rows untouched. If the server committed and the reply was lost, the call can fail after marking the row. The case fails when no call or more than one returns the row |
| `When_a_live_read_runs_should_change_nothing_and_delete_no_row.cs.liquid` | `ReadLiveAsync` returns only live rows, twice the same, and `CountRowsAsync` never falls |
| `When_the_store_is_recreated_over_the_same_table_should_keep_its_trips.cs.liquid` | A second store reads the first store's trip. The store is of `StoreType` |
| `When_a_read_runs_over_many_ended_trips_should_make_the_same_number_of_operations.cs.liquid` | Reads over 10 and over 1,000 rows marked ended make the same count. On DynamoDB both fit in one scan page, so step 15 covers P |
| `When_a_trip_store_call_is_cancelled_should_end_the_call.cs.liquid` | A token cancelled while the backend is held ends the call with the cancellation |

`TrippedTopicStoreConfiguration` holds `StoreType`, `StoreProvider`, `Namespace`, `Category`, `CollectionName` and seven gap marks: `LaterStampGap`, `ReviveGap`, `RacingEndGap`, `LiveReadGap`, `RestartGap`, `ReadCostGap` and `CancellationGap`. Every property is a string or a value type, so the generator copies it with `MemberwiseClone`, as `OutboxConfiguration.WithPrefix` does. `TestConfiguration` gains `TrippedTopicStore` and `TrippedTopicStores`, mirroring `Outbox` and `Outboxes`. With one `TrippedTopicStore` entry, the generator renders into `CircuitBreaker/Generated/TrippedTopics`, in the namespace `{Namespace}.CircuitBreaker.TrippedTopics`. With `TrippedTopicStores`, it renders each named entry into `CircuitBreaker/{name}/Generated/TrippedTopics`, in `{Namespace}.CircuitBreaker.{name}.TrippedTopics`, as the outbox suites do.

| Test project | Entries | Provider classes |
| --- | --- | --- |
| `Paramore.Brighter.MSSQL.Tests` | one | `MsSqlTrippedTopicStoreProvider` |
| `Paramore.Brighter.PostgresSQL.Tests` | one | `PostgresTrippedTopicStoreProvider` |
| `Paramore.Brighter.MySQL.Tests` | one | `MySqlTrippedTopicStoreProvider` |
| `Paramore.Brighter.Sqlite.Tests` | one, over a file | `SqliteTrippedTopicStoreProvider` |
| `Paramore.Brighter.Gcp.Tests` | `Firestore` and `Spanner` | `FirestoreTrippedTopicStoreProvider`, `SpannerTrippedTopicStoreProvider` |
| `Paramore.Brighter.MongoDb.Tests` | one | `MongoDbTrippedTopicStoreProvider` |
| `Paramore.Brighter.DynamoDB.Tests` and `.V4.Tests` | one each, with the same settings | `DynamoDbTrippedTopicStoreProvider` in each |

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| Paramore.Brighter | `TripTimeToLive` | New, public |
| Paramore.Brighter.Outbox.Sqlite | `SqliteTrippedTopicStore` | New |
| Paramore.Brighter.Outbox.Sqlite | `SqliteOutbox` | Its abandon-on-cancel guard moves into an internal type that both classes use. Behaviour unchanged |
| Paramore.Brighter.BoxProvisioning.Sqlite | `SqliteTrippedTopicsMigrationCatalog`, `AddSqliteTrippedTopics`, `SqliteBoxDetectionHelper.DiscriminatorFor` | New, new, one arm |
| Paramore.Brighter.Outbox.Spanner | `SpannerTrippedTopicStore` | New |
| Paramore.Brighter.BoxProvisioning.Spanner | `SpannerBoxMigrationRunner`, `AddSpannerTrippedTopics` | One arm in each of two switches, new |
| Paramore.Brighter.MongoDb | `IAmAMongoDbConfiguration`, `MongoDbConfiguration` | New `TrippedTopics` property. Source-breaking for an implementation of the interface outside Brighter |
| Paramore.Brighter.MongoDb | `BaseMongoDb<T>` | Protected async resolution. The `Validate` failure names the collection |
| Paramore.Brighter.Outbox.MongoDb | `MongoDbTrippedTopicStore`, `TrippedTopicDocument` | New |
| Paramore.Brighter.Outbox.DynamoDB, .V4 | `DynamoDbTrippedTopicStore`, `TrippedTopicItem` | New, one copy each |
| Paramore.Brighter.Firestore | `FirestoreConfiguration` | New `TrippedTopics` property |
| Paramore.Brighter.Outbox.Firestore | `FirestoreTrippedTopicStore` | New |
| Paramore.Brighter.Test.Generator | `TrippedTopicStoreGenerator`, `TrippedTopicStoreConfiguration`, `TestConfiguration`, `Program` | New, new, two properties, one call |
| Paramore.Brighter.Base.Test | `TrippedTopicStoreOperationCounter`, `TrippedTopicStoreCancellationSetup` | New |
| Paramore.Brighter.Test.Generator.Tests | `TrippedTopicStoreAudit`, `GeneratedTreeAudit` | New, one more plan |

The following stay unchanged:

- `IAmATrippedTopicStore`, `TripWindow`, `TopicTrip`, `TripWriteResult` and `InMemoryTrippedTopicStore`.
- `RelationDatabaseTrippedTopicStore`, unless step 11 finds a Spanner parameter quirk. Any change is then test-first and re-run on MsSql, PostgreSql and MySql.
- `MsSqlTrippedTopicStore`, `PostgreSqlTrippedTopicStore`, `MySqlTrippedTopicStore`, their catalogs and their extensions.
- `TrippedTopicsProvisioner`, `TrippedTopicsMigrationCatalog`, `BoxType` and `BoxProvisioningHostedService`.
- `DistributedOutboxCircuitBreaker` and every breaker role.
- Every outbox class, `DynamoDbConfiguration`, `DynamoDbTableFactory` and `DynamoDbTableBuilder`.
- `OutboxGenerator`, `OutboxConfiguration` and every outbox template.

### Technology Choices

#### Why a store per outbox, and not per lock provider

A deployment that shares trips always has a durable outbox, and does not always have a lock store that can hold data. Sqlite and Spanner have an outbox and no lock provider. Several processes can still share one Sqlite file or one Spanner database, and every deployment needs trips to survive a restart. A user whose lock is Azure Blob has a relational outbox, and that outbox's store serves them.

#### Why the Sqlite upsert needs no probe

The `RETURNING` clause of a SQLite upsert returns the new row, not the old one. The trip table already stores the prior stamp in `PriorTripTime`, which the upsert sets from the old row when the old row was unmarked. So the new row carries the prior stamp, exactly as PostgreSql's `RETURNING` does. One statement in autocommit mode is atomic, so the store opens no transaction. That also avoids `BEGIN IMMEDIATE`, which Microsoft.Data.Sqlite bounds by the connection's default timeout of 30 seconds and not by the store's command timeout. SQLite added upserts in 3.24 and `RETURNING` in 3.35. Microsoft.Data.Sqlite 10.0.12 ships a newer native library through SQLitePCLRaw 2.1.

#### Why Sqlite work runs on the thread pool

Microsoft.Data.Sqlite opens connections and steps statements synchronously, even through its async methods. A store that called them directly would block the sweeper's thread before its first `await`. `SqliteOutbox` already solves the same problem for reads: it runs the read on the thread pool, and stops waiting when the token is cancelled. The trip store reuses that guard, moved into one internal type, so the rule is written once in the package.

`SqliteOutbox` runs a read inline when its token cannot be cancelled. The trip store must not, because the contract forbids blocking before the first `await` whatever the token. The extracted type therefore takes an option to offload every call, which `SqliteOutbox` leaves off and the trip store turns on. A call that starts after an abandoned one waits for it to finish, reads included. SQLite has one writer, so for a write or an `EndExpiredAsync` behind an abandoned write the wait adds nothing that the database would not impose. A `ReadLiveAsync` would not be blocked by the writer under WAL, so for a read the wait is a real cost. The command timeout bounds it, and the breaker treats a call that runs past `StoreTimeout` as a timeout and uses its fallback view.

#### Why Spanner uses `UPDATE ... THEN RETURN` rather than `INSERT OR UPDATE`

`INSERT OR UPDATE` writes the given values and cannot read the stored row. The later-of rule would then move into C#, after a separate read. An `UPDATE` reads the old row in its `SET` expressions, as MsSql's does, and `THEN RETURN` gives the new row with its prior stamp. A read-write transaction is serialisable, so two first trips of one topic conflict, and Spanner aborts one with `ABORTED`. The base class retries it once, and the retry finds the row.

#### Why UTC ticks where the native time type is not exact

A stamp read back must equal the stamp written, and the later-stamp comparison must be exact. A BSON date holds milliseconds, so two stamps within one millisecond would compare equal. SQLite and DynamoDB have no time type, and SQLite would compare text. A 64-bit integer of UTC ticks is exact, sorts correctly and compares natively on all three. Spanner's `TIMESTAMP` holds nanoseconds and Firestore's `Timestamp` holds microseconds, so those stores keep their native type.

#### Why MongoDb ends rows with a claim token

`UpdateManyAsync` changes each document atomically, and the server re-checks the filter when two updates conflict. So each unmarked row is marked by exactly one call. The claim token lets that call find exactly the rows it marked, in a second command, and `ClaimedTripTime` gives it the stamp it marked even if a write revived the row in between. The read costs two commands however many rows have expired. A loop of `FindOneAndUpdateAsync` calls would cost one command per expired row.

#### Why DynamoDB scans rather than querying a sparse index

A global secondary index is read with eventual consistency only, so a read could miss a write that has completed. That breaks FR-3.1, which counts from the completed write. A `Scan` can be strongly consistent, and the trip table holds one row per distinct topic, so a scan is usually one page. Ending rows still costs one conditional update per row, because DynamoDB has no conditional update over a range. The table needs no index, so it has no index throughput to provision.

#### Why Firestore queries one field

A query that filters on `EndedAt` and ranges on `TripTime` needs a composite index. No route delivers an index to a user: no outbox index is created in code today. A composite index would be a manual step for every Firestore user, and a user who missed it would find every trip query failing. Each trip query filters only on `EndedAt` being null, which the automatic single-field index serves. The store then filters the stamps itself. The unmarked rows are bounded by the number of distinct topics, so the extra rows cost little.

#### Why document stores remove trips with their outbox's TTL mechanism

The database deletes expired rows, so the application account still deletes nothing, and FR-10.6 holds. Each document outbox already has a TTL mechanism that its users operate: `MongoDbCollectionConfiguration.TimeToLive`, `DynamoDbConfiguration.TimeToLive` with `ExpiresAt`, and `FirestoreCollection.Ttl`. Using the same mechanism adds no new operational step. The trip store does not take the outbox's value, because message retention and trip retention are unrelated. Counting the expiry from the kept stamp makes one rule, because every write whose stamp is kept sets it and nothing else does. The 7-day floor makes a deleted row one whose trip ran out at least 5 days earlier.

Brighter switches TTL on only where the outbox does. MongoDb's TTL index is created from code, so the trip store creates it. DynamoDB's TTL setting and Firestore's TTL policy are table and project administration that the outbox leaves to the user, and doing them from code would need rights the application account does not otherwise have.

#### Why a new generator rather than another `OutboxGenerator` suite

An outbox suite renders once per outbox variant, and its model is `OutboxConfiguration`. The trip suite renders once per trip table, and Text and Binary variants share one table. A separate configuration and generator keep that difference in the model, not in a filter. `GatewayConformanceGenerator` sets the precedent: it renders once per project, never per gateway variant.

#### Why the suite is proven on the existing stores first

The three SQL stores already pass about 21 hand-written cases each, on real databases. A generated case that fails there exposes a defect in the template, not in a store. The new stores then rely on a suite that has already passed on three databases.

### Implementation Approach

Each behavioural step is red first through `/tdd:test-first`. Each structural step keeps every suite green before and after, per Tidy First.

#### Phase A: the generated suite, proven on the three existing stores

1. **Structural: test helpers.** Add `TrippedTopicStoreOperationCounter` and `TrippedTopicStoreCancellationSetup` to `tests/Paramore.Brighter.Base.Test/CircuitBreaker/`, beside `RelationDatabaseTrippedTopicStoreTestBase.cs`.
2. **Behavioural, tooling: the generator.** Add `TrippedTopicStoreConfiguration`. Add `TrippedTopicStore` and `TrippedTopicStores` to `TestConfiguration.cs`, after `Outboxes` at `:65`. Add `TrippedTopicStoreGenerator` with `Plan` and `GenerateAsync` over one `Suites` description, as `OutboxGenerator.cs:88` does. Call it in `Program.cs:90-97` and add its plan to `GeneratedTreeAudit.cs:158-188`. Tests in `tests/Paramore.Brighter.Test.Generator.Tests` cover one and many entries, gap marks rendering `Skip`, and a plan that matches the generated files.
3. **Behavioural, tooling: the templates.** Add `Templates/TrippedTopics` with the provider interface and the seven cases. Describe the suite in `.agent_instructions/generated_tests.md`, beside the `OutstandingCount` section (AC-46).
4. **Behavioural: three projects render the suite.** Add a `TrippedTopicStore` entry and a provider to the MSSQL, PostgresSQL and MySQL test projects. Regenerate and run against the databases. A failing case is a template defect, fixed in the template.
5. **Structural: retire duplicates.** Per backend, in its own commit, delete a hand-written case only when its generated case is green there and asserts the same thing. The Core in-memory cases stay, because no outbox project renders the in-memory store.

#### Phase B: Sqlite

6. **Structural: share the Sqlite cancellation guard.** Move `SqliteOutbox.cs:113-171`, the abandoned-reads guard, into an internal type in `Paramore.Brighter.Outbox.Sqlite`, with an option to offload a call whose token cannot be cancelled. `SqliteOutbox` uses it with the option off, so its behaviour is unchanged.
7. **Behavioural: the store.** Add `SqliteTrippedTopicStore` with both constructors, `GetDDL` and `GetPurgeSql`. Override `IsDeadlock` (`RelationDatabaseTrippedTopicStore.cs:172`), `AddStampParameter` (`:225`) and `ReadStamp` (`:349`). Add the Sqlite provider over a temporary file and its entry. Hand-written tests cover a held write lock that ends at the command timeout without a retry, `SQLITE_BUSY_SNAPSHOT` retried once, two processes over one file, purge, unsafe names, the missing-table case, and a call with `CancellationToken.None` that does not block its caller.
8. **Behavioural: provisioning.** Add the `TripTime` arm to `SqliteBoxDetectionHelper.cs:191-196`. Add `SqliteTrippedTopicsMigrationCatalog`, and `AddSqliteTrippedTopics` beside `SqliteBoxProvisioningExtensions.cs:47`, modelled on `MsSqlBoxProvisioningExtensions.cs:154-171`. Tests in `tests/Paramore.Brighter.Sqlite.Tests/BoxProvisioning` cover a fresh install, a re-run and a table created by hand from `GetDDL` (AC-52).

#### Phase C: Spanner

9. **Behavioural: the store.** Add `SpannerTrippedTopicStore` with `GetDDL`, `GetIndexDDL` and `GetPurgeSql`, and `IsDeadlock` for `ABORTED`. Add `SpannerTrippedTopicStoreProvider` and the `Spanner` entry to the Gcp configuration, with `Category` `Spanner`. Hand-written tests cover `ABORTED` retried once, purge, unsafe names and the missing-table case.
10. **Behavioural: provisioning.** Add `BoxType.TrippedTopics` arms to `SpannerBoxMigrationRunner.cs:182-187`, with version 1, and to `:205-214`, with the two DDL statements. Add `AddSpannerTrippedTopics` beside `SpannerBoxProvisioningExtensions.cs:40`. Tests in `tests/Paramore.Brighter.Gcp.Tests/Spanner/BoxProvisioning` cover AC-52.
11. **Check: parameters.** Confirm that a `SpannerParameter` accepts the base's `DbType.String` topic parameter. If it does not, change the base test-first and re-run MsSql, PostgreSql and MySql (NFR-11).

#### Phase D: MongoDb

12. **Behavioural, shared: the configuration.** Add `MongoDbCollectionConfiguration? TrippedTopics { get; set; }` to `IAmAMongoDbConfiguration` and `MongoDbConfiguration`, after `Locking`. `MongoDbConfiguration` is the interface's only implementation in Brighter, and `OutstandingCountTimeout` was added the same way.
13. **Behavioural, shared: collection resolution.** In `BaseMongoDb.cs:124`, name the collection in the `Validate` failure. Add a protected async resolution beside `Collection` (`:75`) that applies the same rules with the driver's async calls. Existing MongoDb outbox, inbox and locking tests stay green.
14. **Behavioural: the store.** Add `MongoDbTrippedTopicStore` and `TrippedTopicDocument`, the provider and the entry. Hand-written tests cover the missing-table case under `Validate`, `CreateIfNotExists`, the TTL minimum, the TTL index, the five expiry cases of rule 2 on `TimeStamp`, a changed TTL that fails resolution, the two-command claim, a revive between the claim's two commands that yields exactly one Reset and one Trip, two racing first writes of one topic, and the purge with no TTL set, including a row revived during it.

#### Phase E: DynamoDB, then DynamoDB V4

15. **Behavioural: the V3 store.** Add `DynamoDbTrippedTopicStore` and `TrippedTopicItem`, keyed as `MessageItem.cs:13` declares its table. Add the provider, building the table as `tests/Paramore.Brighter.DynamoDB.Tests/Outbox/DynamoDbOutboxTable.cs:76-99` does. Hand-written tests cover the bound of P pages plus k updates over a table larger than one scan page, the missing-table case, the TTL minimum, the five expiry cases of rule 2 on `ExpiresAt`, a store with no TTL that removes `ExpiresAt` from a row written under one, and the purge with no TTL set, including a row revived during it.
16. **Behavioural: the V4 store.** Copy the store, the item and the tests into the V4 packages, with the V4 namespaces and the same configuration (FR-10.8).

#### Phase F: Firestore

17. **Behavioural: the configuration.** Add `TrippedTopics` to `FirestoreConfiguration.cs`, after `Outbox` at `:36`.
18. **Behavioural: the store.** Add `FirestoreTrippedTopicStore`, the provider and the `Firestore` entry. It writes `Ttl` in the form `FirestoreOutbox.cs:1297-1311` uses, with the value the kept stamp plus the TTL. Hand-written tests cover 501 expired rows in two atomic commits, a topic that contains `/`, a revive that writes `EndedAt` as null, the TTL minimum and a `Ttl` of `TimeSpan.Zero` rejected, the five expiry cases of rule 2 on `Ttl`, a store with no TTL that writes `Ttl` as null, and the purge with no TTL set, including a row revived during it.

#### Phase G: enforcement and records

19. **Structural: gap marks.** Remove any gap mark whose case is now green.
20. **Check: retirement.** Apply step 5's rule to the remaining hand-written cases.
21. **Behavioural: the audit.** Add `TrippedTopicStoreAudit` beside `GatewayConformanceAudit.cs:69`, with the same split into a pure `Of` and a thin `OfRepository` (`:143`). It excludes `Paramore.Brighter.Outbox.Hosting` by name (AC-45).
22. **Docs.** Run `/spec:write_release_notes` to replace the marked 0039 section. It names each new store, its provisioning extension or table definition, and the DynamoDB and Firestore bounds (AC-55). Its existing *Breaking changes* list gains two items: `IAmAMongoDbConfiguration.TrippedTopics` *(source)*, with a migration snippet, and the changed `Validate` message in `BaseMongoDb` *(behavioural)*. The section's prose names the new `FirestoreConfiguration.TrippedTopics`, the 7-day TTL minimum, and the rules of *How trip rows are removed* that a user acts on: switching TTL on and off for DynamoDB and Firestore, a Firestore `Ttl` of `TimeSpan.Zero` being rejected where the outbox reads it as no TTL, the MongoDb index `brighter_ttl_{name}` and dropping it before changing or removing the TTL, and the purge with no TTL. Make the ADR 0089 amendments listed under *Scope*, including the rewrite of its Status note. List the BrighterCommand/Docs changes in the pull request: per-backend construction, provisioning, the DynamoDB table definition, the MongoDb and Firestore collections, the TTL minimum, switching TTL on and off for DynamoDB (`ExpiresAt`) and Firestore (a policy on `Ttl`), dropping the MongoDb TTL index before changing or removing the TTL, and the purge for each document store with its cutoff.

## Consequences

### Positive

- A deployment on any of the nine outbox backends can share trips, so a failing topic is found once per deployment (FR-10.1).
- Trips survive restarts on every backend, Sqlite included (FR-10.3).
- No user adds a package, a database, a credential or a provisioning mechanism to share trips (FR-10.2, NFR-7).
- One generated suite states the contract once, for nine stores, and a gap mark makes any shortfall visible (NFR-10).
- A new outbox cannot ship without a store, because the audit fails the build (FR-10.10).
- No store needs a Firestore composite index, a DynamoDB secondary index or a MongoDb index beyond `_id` and the optional TTL index.

### Negative

- Eight packages gain public types: six stores, two `TrippedTopicItem` copies, one `TrippedTopicDocument`, one catalog and two extensions. `Paramore.Brighter.MongoDb` and `Paramore.Brighter.Firestore` gain a public property each. Each one is API to support.
- The DynamoDB read scans the whole trip table on every sweep and refresh. Ended rows add to it until the database's TTL or a purge deletes them, and ending k rows costs k more requests (FR-10.7).
- MongoDb and DynamoDB writes are atomic per topic, not per batch. A failed write can leave some topics stored. The breaker treats all of them as unshared, and its recovery write sets them again.
- Firestore applies the later-of rule in C#, so a fourth copy of that rule exists beside SQL, the pipeline update and the DynamoDB condition.
- The DynamoDB V3 and V4 stores are two copies. Only the shared generated suite keeps them alike.
- Sqlite has one writer. Under contention a call waits up to its command timeout on a thread pool thread (`SqliteOutbox.cs:113`).
- On MongoDb with `Assume` and on Firestore, a missing collection reads as empty, not as a failure, until the first write creates it. A misnamed collection therefore splits trips silently and reports nothing (FR-10A.5).
- A TTL can delete a row that has run out but was never marked ended, or, on MongoDb, one an `EndExpiredAsync` marked but had not yet read back, so its Reset is never announced. That needs no sweep, no refresh and no write of that topic for at least 5 days after the trip ran out. FR-4.4 records it as an exception.
- A user cannot keep trip rows for less than 7 days through TTL. Shorter retention needs the purge.
- On DynamoDB and Firestore, a TTL does nothing until the user switches it on in the database, and the store cannot tell whether they have.
- Purge cutoffs differ in form: UTC ticks on Sqlite, MongoDb and DynamoDB, and a timestamp on Spanner, Firestore and the three existing SQL stores.
- The generator gains a configuration, a generator, eight templates and an audit, and every outbox test project gains a provider.
- CI costs grow, because Firestore cases run against Google Cloud.
- Spanner trip tests run in no CI job, so a regression there shows only when someone runs them locally.
- `IAmAMongoDbConfiguration` gains a member. A user's own implementation of the interface, if any exists, stops compiling.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| A template defect is read as a store defect | Phase A proves the suite on three stores before a new store relies on it |
| The Spanner emulator runs one read-write transaction at a time, so racing callers abort twice | The racing case counts callers that returned the row, and a caller that throws returns nothing. A store that still fails gets a gap mark with an issue |
| Spanner trip tests run in no CI job | The Spanner cases run locally against the emulator, as the Spanner outbox tests do. Any change to the Spanner store or `RelationDatabaseTrippedTopicStore` is run there before it merges |
| DynamoDB Local does not support `ReturnValuesOnConditionCheckFailure` | Step 15 tests it first. The fallback is a consistent `GetItem` after a failed condition, which cannot move the stored stamp backwards |
| A V3 or V4 fix lands in one copy only | Both projects render the same suite with the same settings, so a divergence fails one of them |
| A user sets a short TTL that deletes live trips | Each document store rejects a TTL under 7 days at construction |
| A user sets a TTL on DynamoDB or Firestore and never switches it on, so rows marked ended stay and the DynamoDB scan grows | The docs give the switch-on step beside the table definition and the collection name. The purge with no TTL still works |
| A Firestore topic is not a legal document ID | The store encodes every topic in base64url and keeps the topic in a field |
| `SET` expressions on Spanner read assigned values, not the old row | The later-stamp and revive cases catch it on the emulator |
| A first resolution of a MongoDb collection blocks the sweeper | The store uses the new async resolution, so no call blocks before its first `await` |
| A provider counts operations at the wrong boundary | The read-cost case compares two counts from the same provider, so a constant offset cancels out |

## Alternatives Considered

**1. One shared base class for the document stores.** **Rejected because** the four stores share no primitive. MongoDb uses pipeline updates, DynamoDB conditional items, and Firestore transactions. A base would hold only the duplicate-topic check and ordinal ordering, and would add a public type to core.

**2. Store trips in the lock store.** **Rejected because** Sqlite and Spanner have no lock provider, `IDistributedLock` has no data API, and Azure Blob has a lock and no outbox. ADR 0089 alternative 2 gives the same reasons.

**3. A Sqlite store in process memory, or no Sqlite store.** **Rejected because** trips must survive a restart, and several processes can share one Sqlite file. `InMemoryTrippedTopicStore` serves one process only.

**4. A trip table per payload variant.** **Rejected because** a trip does not depend on payload mode. Two tables over one database would split one deployment's trips, so Text and Binary instances would not see each other's trips.

**5. Create the table on first use.** **Rejected because** it adds a second provisioning mechanism, needs DDL rights for the application account, and hides a missing provisioning step. MongoDb keeps `CreateIfNotExists` because its outbox already offers it.

**6. Hand-written tests per backend.** **Rejected because** six more stores would repeat about 130 cases that nothing keeps in agreement. Generated tests already serve every outbox (ADR 0035).

**7. Another suite in `OutboxGenerator`.** **Rejected because** its model renders per outbox variant, and one trip table serves several variants. A filter on the variant would hide that rule in code.

**8. A sparse secondary index on unmarked DynamoDB rows.** **Rejected because** an index is read with eventual consistency only, so a completed write could be missed. It also adds index throughput, and ending rows still costs one request each.

**9. A Firestore composite index on `EndedAt` and `TripTime`.** **Rejected because** no route delivers an index to a user, so every Firestore user would have to create it by hand. The single-field query costs a few extra rows, bounded by the number of topics.

**10. A probe, then an upsert, inside `BEGIN IMMEDIATE` on Sqlite.** **Rejected because** the `PriorTripTime` column already returns the prior stamp from one statement. An explicit transaction is also bounded by the connection's 30-second default timeout, not the store's command timeout.

**11. `INSERT OR UPDATE` on Spanner.** **Rejected because** it cannot read the stored row, so the later-of rule would move into C# after a separate read.

**12. The MongoDb collection configuration as a store constructor parameter.** **Rejected because** the outbox, inbox and lock all name their collection on `IAmAMongoDbConfiguration`, and the trip store should be configured the same way. Adding the member breaks an outside implementation of the interface, but `MongoDbConfiguration` is the only one Brighter ships, and `OutstandingCountTimeout` was added the same way.

**13. A CI job for the Spanner emulator.** **Rejected because** the Spanner outbox tests do not run in CI either. Adding a job is a separate change to the CI workflow, not part of this ADR.

**14. Multi-document transactions on MongoDb and DynamoDB.** **Rejected because** MongoDb transactions need a replica set, which the outbox does not require. DynamoDB's `TransactWriteItems` cannot return old items, so it cannot answer the prior stamp.

**15. One source file shared by the DynamoDB V3 and V4 projects.** **Rejected because** the outbox, the factory and the builder are duplicated by convention, in two namespaces, for two SDKs with different collection defaults. The shared suite holds the two copies together.

**16. An AC-45 test that loads every outbox assembly by reflection.** **Rejected because** the test project would reference every backend driver, or would read `project.assets.json`. The audit compares directory names with configured types, as the gateway audit does.

**17. Forbid a TTL on the document trip stores.** **Rejected because** a user of a document outbox already relies on TTL for retention, and without it every such user must schedule a purge. The 7-day floor keeps a TTL from deleting a live trip, and limits the lost-Reset case to no instance sweeping, refreshing or writing that topic for at least 5 days.

**18. Switch on DynamoDB TTL or a Firestore TTL policy from the store.** **Rejected because** it needs table or project administration rights that the application account does not otherwise have, and the outboxes leave the step to the user.

## References

- Requirements: [specs/0039-circuit-breaker-stale-tripped-topics/requirements.md](../../specs/0039-circuit-breaker-stale-tripped-topics/requirements.md), FR-10, FR-10A, NFR-10 to NFR-12, AC-45 to AC-55. Issue [#4628](https://github.com/BrighterCommand/Brighter/issues/4628).
- Related ADRs:
  - [0089-distributed-outbox-circuit-breaker.md](0089-distributed-outbox-circuit-breaker.md): the breaker, the contract and the three SQL stores. Amended here.
  - [0035-generated-test.md](0035-generated-test.md): the test generator.
  - [0058-box-provisioning-rdd-role-interfaces.md](0058-box-provisioning-rdd-role-interfaces.md): the provisioner, runner and catalog roles, and the free-standing Spanner provisioner.
  - [0057-box-schema-versioning-and-migrations.md](0057-box-schema-versioning-and-migrations.md): the migration chains and the fresh-only Spanner runner.
  - [0086-outbox-per-topic-stale-count.md](0086-outbox-per-topic-stale-count.md): the gap-mark convention of the outbox count suites.
- External references:
  - [SQLite UPSERT](https://www.sqlite.org/lang_upsert.html) and [RETURNING](https://www.sqlite.org/lang_returning.html)
  - [Microsoft.Data.Sqlite: busy and locked errors](https://learn.microsoft.com/dotnet/standard/data/sqlite/database-errors)
  - [Spanner DML THEN RETURN](https://cloud.google.com/spanner/docs/dml-syntax)
  - [MongoDB updates with an aggregation pipeline](https://www.mongodb.com/docs/manual/tutorial/update-documents-with-aggregation-pipeline/)
  - [DynamoDB UpdateItem and ReturnValuesOnConditionCheckFailure](https://docs.aws.amazon.com/amazondynamodb/latest/APIReference/API_UpdateItem.html)
  - [Firestore transactions and index types](https://cloud.google.com/firestore/docs/concepts/index-overview)
