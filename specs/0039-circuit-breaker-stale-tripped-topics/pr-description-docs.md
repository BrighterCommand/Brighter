## BrighterCommand/Docs changes

Writing these pages is tracked separately. This PR changes behaviour that the pages below describe.

### Circuit-breaker page

- Register `DistributedOutboxCircuitBreaker` (and `InMemoryOutboxCircuitBreaker`) as a **singleton** shared with the mediator. Brighter adds no `AddDistributedOutboxCircuitBreaker` extension, and registers no breaker by default.
- The clock assumption: hosts run NTP, and `ClockSkewLeeway` covers residual skew. The distributed trip length is `CooldownDuration` plus `ClockSkewLeeway`.
- The table name passed to the store must match the one passed to `Add{Backend}TrippedTopics`. Both default to `BrighterTrippedTopics`.
- Set the store's `commandTimeout` equal to `StoreTimeout`, and keep `StoreTimeout` at or under half of `TimerInterval`.
- The purge script (`GetPurgeSql`, with the `@EndedBefore` cutoff the operator binds) runs under a separate account with `DELETE` permission. The application account needs only `SELECT`, `INSERT` and `UPDATE`.

### Telemetry page

- With the distributed breaker every instance reports the deployment-wide count, so alert on `max` across instances, not `sum`. Counts agree within `TimerInterval` plus `StoreTimeout`.
- The new span attribute, `circuit_breaker.cooldown_duration`.
- The difference in announcement rate between the breakers: the in-memory breaker announces every failed message, and the distributed breaker announces once per coalesced write.

### Health-check page

- The new `tripped_topics_store_unavailable` condition and its `exception_type` (the exception's short type name, or `timeout`).
- The changed applies-when rule for `tripped_topics`: the sweeper is active, or the sweeper is running and the breaker shares trips.

### Trip stores for every outbox (Phase 3)

Each outbox backend now has a trip store. These pages need the following.

- **Construction, per backend:**
  - `SqliteTrippedTopicStore` and `SpannerTrippedTopicStore`: over an `IAmARelationalDbConnectionProvider` or an `IAmARelationalDatabaseConfiguration`, with an optional table name and command timeout.
  - `MongoDbTrippedTopicStore`: over an `IAmAMongoDbConfiguration`.
  - `DynamoDbTrippedTopicStore` (V3 and V4): over an `IAmazonDynamoDB`, with an optional table name (default `brighter_tripped_topics`) and an optional `timeToLive`.
  - `FirestoreTrippedTopicStore`: over a `FirestoreConfiguration`.
- **Provisioning:**
  - `AddSqliteTrippedTopics` and `AddSpannerTrippedTopics`.
  - The DynamoDB `TrippedTopicItem` table definition, passed to `DynamoDbTableFactory.GenerateCreateTableRequest` and `DynamoDbTableBuilder.Build` as for `MessageItem`.
  - The MongoDb and Firestore collections, named by the new `TrippedTopics` property on `IAmAMongoDbConfiguration` / `MongoDbConfiguration` and on `FirestoreConfiguration`. Firestore needs no composite index.
- **The 7-day TTL minimum** on the document stores. A shorter TTL makes the store's constructor throw a `ConfigurationException`. A Firestore `Ttl` of `TimeSpan.Zero` is rejected too, although the outbox reads zero as no TTL.
- **Switching TTL on and off, beside the table definition and the collection name.** On DynamoDB, enable TTL on the table's `ExpiresAt` attribute. On Firestore, create a TTL policy on the collection group's `Ttl` field. Brighter cannot do either or detect it. Until you do, the database removes nothing.
- **MongoDb:** resolving the collection creates the index `brighter_ttl_{name}`. Drop it before changing or removing the TTL.
- **The purge for each document store when there is no TTL**, with its cutoff. Each deletes only rows marked ended before the cutoff and re-checks `EndedAt` as it deletes. The cutoff is UTC ticks on MongoDb (at least a day old) and on DynamoDB, and a `Timestamp` on Firestore. The tested snippets are in `release_notes.md`.
- **The relational purges:** the `GetPurgeSql` cutoff `@EndedBefore` is a timestamp on Spanner and UTC ticks on Sqlite.

🤖 Generated with [Claude Code](https://claude.com/claude-code)

https://claude.ai/code/session_01GcetE2hjJheqtQvHoVF1at
