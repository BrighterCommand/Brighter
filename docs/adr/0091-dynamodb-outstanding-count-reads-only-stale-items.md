---
id: 0091-dynamodb-outstanding-count-reads-only-stale-items
title: "DynamoDB outstanding count reads only stale items"
status: Proposed
author:
  - "Guilherme Appel"
created: 2026-11-13
summary: "The DynamoDB outbox counts stale messages with a query on an opt-in OutstandingByShard index, sorted by age within each count shard and projected KEYS_ONLY by default. One count reads at most OutstandingCountShards times C items. Tables without the index keep the current scan, with a larger page Limit."
tags:
  - "outbox"
  - "dynamo"
  - "performance"
  - "aws"
---

# 91. DynamoDB outstanding count reads only stale items

Date: 2026-11-13

## Status

Proposed

## Context

The DynamoDB outbox counts stale messages by scanning the `OutstandingAllTopics` index. That index cannot sort by age, so the scan can read every outstanding message before it finds C stale ones. It drops the young ones after the read. The cost of one count grows with the whole backlog, not with the stale messages or with the ceiling C. A large backlog of young messages can also make every count run past the outbox's 500 ms default timeout.

### Terms

- **Stale**, **age** and **the ceiling C**: ADR 0085-outbox-stale-message-telemetry defines them.
- **Young message**: an outstanding message that is not stale yet.
- **Count shard**: here, the value of the new `OutstandingShard` attribute, a number from 0 to `OutstandingCountShards - 1`. It is not the topic shard in `TopicShard`, and `NumberOfShards` does not set it.

### Scope

**Parent requirement**: [specs/0038-outbox-stale-message-telemetry/requirements.md](../../specs/0038-outbox-stale-message-telemetry/requirements.md), NFR-4 (b), which records this limit of the DynamoDB count.

**In scope**:

- The overall count, `GetOutstandingMessageCount` and `GetOutstandingMessageCountAsync`, in `Paramore.Brighter.Outbox.DynamoDB` and `Paramore.Brighter.Outbox.DynamoDB.V4`.
- NFR-4 (b) for DynamoDB. On a table with the new index, the count queries for stale messages only, so it reads at most C items per count shard.
- How `DynamoDbTableFactory` creates the new index: only when the caller asks for it, and with only the keys projected unless the caller says otherwise.
- The upgrade path for existing tables. The outbox probes the table for the new index and falls back to the scan when the index is absent.
- The page `Limit` of that fallback scan.

**Out of scope**:

- The per-topic count, which ADR 0086-outbox-per-topic-stale-count decides and PR #4736 implemented for DynamoDB (issue #4688). It queries the `Outstanding` index for each topic shard. The probe and the query here apply only to the overall count.
- The sweeper's read of outstanding messages for all topics, and the read of dispatched messages, which ADR 0034-optimise-reads-and-writes-from-dynamo-outbox decides. Both keep their scans.
- How the age, the ceiling and the cancellation behave. ADR 0085-outbox-stale-message-telemetry defines them, and this ADR keeps them.

### Why the count reads young messages

| Index | Partition key | Sort key | Range condition on age? |
| --- | --- | --- | --- |
| `Outstanding` | `TopicShard` | `OutstandingCreatedTime` | Yes, but only within one topic shard |
| `OutstandingAllTopics` | `OutstandingCreatedTime` | `MessageId` | No: the age is the partition key |

The overall count has no list of topics, so it cannot use `Outstanding`. On `OutstandingAllTopics` the age is the partition key, which takes only an equality condition. So the count applies the age as a `FilterExpression`. DynamoDB evaluates a filter after it reads an item. `Limit` caps the items read in one page, not the items that match.

A measurement on DynamoDB Local shows the effect. The setup had 5 stale messages, 2 KB bodies, the default `ScanConcurrency` of 3 and a C of 100:

| Young messages | Scan requests | Items read | Items counted | With the 500 ms default timeout |
| ---: | ---: | ---: | ---: | --- |
| 0 | 3 | 5 | 5 | Returns 5 |
| 300 | 5 | 305 | 5 | Returns 5 |
| 3000 | 32 | 3005 | 5 | Cancelled |

DynamoDB Local is much slower than DynamoDB. The last column shows the trend, not the backlog at which DynamoDB itself cancels the count. The requests and the items read carry over to DynamoDB.

`DynamoDbTableFactory` projects all attributes into every index by default. DynamoDB bills a scan by the size of each item read, body included, even when the scan returns only a count. The monitor calls the count once per interval. The producer's outstanding check calls it at most once per check interval while the application posts or clears messages. The cost repeats on every call.

### What ADR 0034-optimise-reads-and-writes-from-dynamo-outbox protects

ADR 0034-optimise-reads-and-writes-from-dynamo-outbox reshaped the outstanding indexes because, under load, hot index partitions throttled writes to the base table, and the sweeper sent too many requests. A new index must not bring either back for an outbox that does not ask for it:

- `Outstanding` spreads writes over one key value for each topic shard, so its write ceiling grows with the number of topics. `OutstandingAllTopics` has one key value for each created time, so in practice it has no ceiling.
- An index with a few key values and a sort key that only increases, such as a created time, takes every new write at the end of each partition's range. DynamoDB cannot split that hot spot, so each key value stays at about 1,000 write units a second.
- When an index partition throttles, DynamoDB throttles the base table write. For the outbox that write is `Add`, on the producer's path and inside the caller's transaction.
- The sweeper sends one query for each topic and topic shard. Raising `NumberOfShards` multiplies those queries, which is the fan-out that ADR 0034-optimise-reads-and-writes-from-dynamo-outbox removed.

### The forces

- The count must read a number of items bounded by C, whatever the number of young messages.
- The count has no list of topics. A design that needs one cannot serve the overall count.
- A DynamoDB index can apply a range condition only to its sort key, within one partition key value.
- A new index adds a write ceiling, and costs write capacity on every `Add` and `MarkDispatched`, whether or not the outbox counts. Only users of `MaxOutStandingMessages` or the stale message monitor call the count.
- The write headroom of the new index must not depend on `NumberOfShards`, because raising that setting multiplies the sweeper's queries.
- Existing tables do not have a new index. An upgrade must not break the count on a table that has not been changed.
- DynamoDB indexes only items that carry every key attribute of the index. A new key attribute is absent from items written before the upgrade.
- The age boundary stays `<=`, and the age, the ceiling and the cancellation behave as ADR 0085-outbox-stale-message-telemetry defines them.

## Decision

**The DynamoDB outbox counts stale messages by querying an opt-in index sorted by age within each count shard, and scans when the table lacks that index.**

The new `OutstandingByShard` index takes `OutstandingShard` as its partition key and `OutstandingCreatedTime` as its sort key. The outbox writes `OutstandingShard` on every message, from a hash of the message id, over `OutstandingCountShards` count shards. Within each count shard the index is sorted by age. A query with an age condition on the sort key reads only stale items, so `Limit` caps the stale items read. The index is sparse in the same way as the two existing outstanding indexes: marking a message dispatched removes `OutstandingCreatedTime`, and the message leaves the index.

Three choices keep the index from undoing ADR 0034-optimise-reads-and-writes-from-dynamo-outbox:

- **Opt-in.** `DynamoDbTableFactory` creates the index only when the caller names it. A table created with the defaults has no new index and no new write ceiling, and its writes cost nothing new beyond the small `OutstandingShard` attribute.
- **A count-only number of shards.** `OutstandingCountShards`, 10 by default, sets the count shards. It does not change the topic shards, so raising it adds write headroom without adding queries to the sweeper.
- **Keys only by default.** The factory projects only the keys into the new index unless the caller passes a projection for it. The count needs only the keys, so a message's body is not written into the index.

With the index opt-in, the fallback scan is what a table created with the defaults runs. So the scan also changes: each page gets a `Limit` of at least 1,000 items, instead of C minus the matches so far. DynamoDB still ends a page at 1 MB, so for items of 1 KB or more the floor works as no `Limit` at all. That cuts the requests of a count over a young backlog to about one for every 1,000 items or every 1 MB read, whichever comes first. It does not cut the items read, which only the index does.

### The mechanism, end to end

```mermaid
flowchart TD
    Start["GetOutstandingMessageCountAsync(age, C)"] --> Probe{"OutstandingByShard index present,<br/>ACTIVE or UPDATING?<br/>(DescribeTable, memoised)"}
    Probe -- yes --> Query["For each count shard, in parallel:<br/>Query OutstandingByShard<br/>OutstandingShard = shard AND OutstandingCreatedTime &lt;= now minus age<br/>Select COUNT, Limit = C minus the items this shard has counted"]
    Probe -- no --> Scan["Scan of OutstandingAllTopics<br/>(filter after read)<br/>Limit = the larger of 1,000 and C minus the matches so far"]
    Query --> Cap["Sum the count shards, cap at C"]
    Scan --> Cap
```

The invariants read off the diagram:

- With the index, each count shard reads at most C items, and every item read is stale. One count reads at most `OutstandingCountShards` times C items.
- Without the index, the count runs today's scan with a larger page `Limit`. It reads the same items, in fewer requests.
- Both paths sum and cap at C in the same way, so the caller sees the same contract.
- A C of zero or less returns 0 before the probe and sends no request, as the scan does today.
- The count builds one linked cancellation token from the caller's token and the outbox `Timeout`, as it does today. The probe runs under that token too.

The write side changes in two places:

- `Add` writes `OutstandingShard` on every message, whether or not the table has the index. On a table without the index the attribute is a plain attribute, as `CausationId` is on a table without the `Causation` index. So the upgrade below needs no change to the user's code.
- A replay sets `OutstandingCreatedTime` again, and also sets `OutstandingShard` if the item does not have it. The item returns to the index, including an item written before the upgrade.

`MarkDispatched` is unchanged: it removes `OutstandingCreatedTime`, which removes the item from the new index.

### Where the pieces live

```mermaid
flowchart LR
    subgraph V3["Paramore.Brighter.Outbox.DynamoDB"]
        Item3["MessageItem<br/>+ OutstandingShard<br/>+ opt-in mark on OutstandingByShard"]
        Config3["DynamoDbConfiguration<br/>+ OutstandingByShardIndexName<br/>+ OutstandingCountShards"]
        Outbox3["DynamoDbOutbox<br/>Add, replay, count"]
        Outbox3 --> Item3
        Outbox3 --> Config3
    end
    subgraph V4["Paramore.Brighter.Outbox.DynamoDB.V4"]
        Item4["MessageItem<br/>+ OutstandingShard<br/>+ opt-in mark on OutstandingByShard"]
        Config4["DynamoDbConfiguration<br/>+ OutstandingByShardIndexName<br/>+ OutstandingCountShards"]
        Outbox4["DynamoDbOutbox<br/>Add, replay, count"]
        Outbox4 --> Item4
        Outbox4 --> Config4
    end
    subgraph Factory["Paramore.Brighter.DynamoDb and .V4"]
        OptIn["OptInGlobalSecondaryIndexAttribute"]
        TableFactory["DynamoDbTableFactory<br/>leaves opt-in indexes out unless asked,<br/>applies their default projection"]
        TableFactory --> OptIn
    end
    TableFactory -.-> Item3
    TableFactory -.-> Item4
```

`DynamoDbTableFactory` builds indexes from the attributes on `MessageItem`. A new class attribute marks `OutstandingByShard` as an opt-in index with a `KEYS_ONLY` default projection. The factory reads that mark, and needs no knowledge of the outbox.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Holds a message's index keys | `MessageItem` | Carries `OutstandingShard` beside the existing index attributes. Declares it as the partition key of `OutstandingByShard`, and `OutstandingCreatedTime` as that index's sort key. Marks `OutstandingByShard` as opt-in, with a `KEYS_ONLY` default projection | knowing | `DynamoDbTableFactory` |
| Marks an index as opt-in | `OptInGlobalSecondaryIndexAttribute` | Names an index of the type that the factory creates only on request, and the projection it gets when the caller passes none | knowing | `DynamoDbTableFactory` |
| Builds the table request | `DynamoDbTableFactory` | Leaves an opt-in index out of the request unless the caller names it. Gives an opt-in index its default projection when the caller passes no projection for it | doing | `OptInGlobalSecondaryIndexAttribute` |
| Holds the table layout | `DynamoDbConfiguration` | Knows the name of the new index and the number of count shards | knowing | `DynamoDbOutbox` |
| Stores and counts outbox messages | `DynamoDbOutbox` | Validates the number of count shards. Assigns the count shard on `Add` and on replay. Decides between the query and the scan from the probe. Queries each count shard, or scans. Sums and caps the result | knowing, deciding, doing | `MessageItem`, `DynamoDbConfiguration`, `IAmazonDynamoDB` |

`DynamoDbOutbox` keeps the decision between the two read paths. It memoises the probe result in a private field, as `SupportsCausationTrackingAsync` already does for the `Causation` index.

`DynamoDbTableBuilder.Build` already drops the attribute definitions that no key schema uses, so when the factory leaves `OutstandingByShard` out, the `OutstandingShard` definition does not reach `CreateTable`.

#### `DynamoDbOutbox` overall count

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `GetOutstandingMessageCountAsync` | Age, request context, C, args, token. Unchanged | The number of outstanding messages at least as old as the age, capped at C. Unchanged | `OperationCanceledException` when the token or the outbox `Timeout` ends the call, as today. An error from `Query` or `Scan` propagates, as today, and so does an error from `DescribeTable`. A C of zero or less returns 0 with no request |
| `GetOutstandingMessageCount` | As above | As above | As above. It still blocks on the asynchronous count |

#### `MessageItem.OutstandingShard`

| Member | Value | Notes |
| --- | --- | --- |
| `OutstandingShard` | `int`, from 0 to `OutstandingCountShards - 1` | A hash of the message id, which spreads messages evenly, taken as an unsigned number before the remainder so it is never negative. `Add` writes it, a replay writes it when it is missing, and nothing removes it |

#### `DynamoDbConfiguration`

| Member | Default | Notes |
| --- | --- | --- |
| `OutstandingByShardIndexName` | `"OutstandingByShard"` | Settable, like the other index names. As with `CausationIndexName`, setting it does not rename the index that `DynamoDbTableFactory` creates, because the index attributes on `MessageItem` are compile-time constants. The probe looks for the configured name |
| `OutstandingCountShards` | `10` | A settable property, like `ScanConcurrency`. The constructor does not change. The `DynamoDbOutbox` constructor throws `ArgumentOutOfRangeException` for a value below 1 or above 20, the same maximum as `NumberOfShards`, which keeps a count to at most 20 queries. Only the count uses it |

#### `DynamoDbTableFactory` and `OptInGlobalSecondaryIndexAttribute`

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `OptInGlobalSecondaryIndexAttribute` | An index name, and a default projection type as a string, `"ALL"` when not given, because an attribute argument cannot be a `ProjectionType`. On a class, more than one allowed | None | None |
| `GenerateCreateTableRequest<T>(DynamoDbCreateProvisionedThroughput? provisionedThroughput, IEnumerable<string> optInIndexNames, DynamoGSIProjections? gsiProjections = null, BillingMode? billingMode = null, SSESpecification? sseSpecification = null, StreamSpecification? streamSpecification = null, IEnumerable<Tag>? tags = null)`, new overload | The existing parameters, with the names of the opt-in indexes to create as a required second parameter | The request, as today, with each named opt-in index. An opt-in index that the caller does not name is left out | `ArgumentException` when a name is not an opt-in index of `T`, or when an opt-in index declares a projection type that is not `ALL` or `KEYS_ONLY`. An `INCLUDE` projection needs its non-key attributes, so the caller passes it through `DynamoGSIProjections` |
| `GenerateCreateTableRequest<T>`, existing signature | Unchanged | The request, with no opt-in index | Unchanged |

A named opt-in index gets the projection the caller passes for it in `DynamoGSIProjections`, or the attribute's default projection when the caller passes none for it. Every other index keeps the current default of `ALL`.

Every existing call still binds to the existing signature, and the existing method is not changed, so compiled callers keep working. The one source break is a call that passes a literal `null` as the second positional argument, which becomes ambiguous; naming the argument resolves it.

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `Paramore.Brighter.DynamoDb` | `OptInGlobalSecondaryIndexAttribute` | New |
| `Paramore.Brighter.DynamoDb` | `DynamoDbTableFactory` | New overload. Opt-in indexes and their default projection |
| `Paramore.Brighter.DynamoDb.V4` | The same two types | The same changes |
| `Paramore.Brighter.Outbox.DynamoDB` | `MessageItem` | New `OutstandingShard` attribute. `OutstandingCreatedTime` also becomes the sort key of the new index. The class marks `OutstandingByShard` as opt-in, `KEYS_ONLY` by default |
| `Paramore.Brighter.Outbox.DynamoDB` | `DynamoDbConfiguration` | New `OutstandingByShardIndexName` and `OutstandingCountShards` |
| `Paramore.Brighter.Outbox.DynamoDB` | `DynamoDbOutbox` | Validates `OutstandingCountShards`. `Add` and replay write the count shard. The count probes, then queries or scans with the larger page `Limit` |
| `Paramore.Brighter.Outbox.DynamoDB.V4` | The same three types | The same changes |
| The DynamoDB and DynamoDB V4 test projects | `DynamoDbOutboxTable` and the tests that build a table with explicit index throughput | `DynamoDbOutboxTable` asks for the new index and provisions its throughput |
| The DynamoDB and DynamoDB V4 test projects | `DelayedDynamoDbHttpHandler` | Its `DescribeTable` response lists the new index as `ACTIVE`, so the timeout test reaches the query path |
| The DynamoDB and DynamoDB V4 test projects | A new HTTP handler for the regression tests | Records the requests, and the items each `Scan` and `Query` response reports as read |

Deliberately unchanged:

- The default projection of every existing index, and the existing signature of `GenerateCreateTableRequest<T>`.
- The `Outstanding` and `OutstandingAllTopics` indexes.
- `MarkDispatched`, the sweeper's reads, the per-topic count, `NumberOfShards` and `GetShardNumber`.
- The count's signature, its `<=` boundary, its ceiling and its cancellation.

### Technology Choices

#### Why opt-in, and not on every new table?

The index costs write capacity on every message and adds a write ceiling for the whole outbox. Only an outbox that uses `MaxOutStandingMessages` or the stale message monitor gets anything back, through a read that runs once per interval. So the user who counts decides to pay. The probe means nothing else changes: an outbox on a table without the index scans. The indexes of ADR 0034-optimise-reads-and-writes-from-dynamo-outbox are on every new table because the sweeper of every outbox reads them. The `Causation` index of ADR 0057-replay-outbox-on-inbox-duplicate is on every new table too, but only messages with a causation enter it. The new index takes every message.

#### Why a count-only number of shards?

`NumberOfShards` sets the topic shards. Using it for the count would tie the count's write headroom to the sweeper's fan-out: the only way to raise the ceiling would multiply the sweeper's queries for every topic. On the read side, `OutstandingCountShards` changes only the number of count queries, which run once per interval and each read at most C keys.

Raising it strands no message once every process uses the new value, because the count queries every count shard from 0 up. While a writer uses a higher value than a process that counts, that process misses the messages in the count shards it does not query. So raise it in the processes that count no later than in the writers.

#### Why 10 count shards by default?

As a rough estimate, not a measurement, a `KEYS_ONLY` index item takes one write unit, and each message writes the index twice, on add and on dispatch. One count shard then takes about 500 messages a second, and 10 take about 5,000. A count sends 10 queries, each limited to C keys. A user who needs more headroom raises the setting, up to 20. A user who never sees that load can set a lower value before the outbox writes its first message.

#### Why a floor of 1,000 items on the fallback scan's page `Limit`?

Today each page of the scan reads at most C minus the matches so far, so a count over a young backlog makes about one request for every C items. With the floor, a page reads up to 1,000 items or 1 MB, whichever comes first, because the scan reads `OutstandingAllTopics`, which projects every attribute. For items under 1 KB that is about a tenth of the requests for the default C of 100. For the 2 KB items of the measurement above, a page ends at 1 MB, about 500 items, so the floor works as no `Limit`. The cost is that a page can read up to 1,000 items or 1 MB even when C is reached early, when most items are stale. The sum is still capped at C.

#### Why a mark on `MessageItem`, and not outbox knowledge in the factory?

`DynamoDbTableFactory` serves the outbox, the inbox and the locking table, and builds every index from the attributes on the type it is given. A class attribute keeps that shape. The factory only learns that some index of a type is opt-in, and what projection it gets by default.

#### Why a count shard from the message id, and not from the message's `PartitionKey`?

`GetShardNumber` hashes the message's `PartitionKey` header, so that every message with one key lands in one topic shard. That rule keeps order within a key for the per-topic reads. The count needs no order, only an even spread. A hash of the message id spreads messages evenly even when all of them share one `PartitionKey`. `GetShardNumber` can also return a negative number, because it takes the remainder of a signed integer. The new hash cannot.

#### Why probe the table, and not a configuration switch?

The probe follows the precedent of the `Causation` index (ADR 0057-replay-outbox-on-inbox-duplicate). An upgraded outbox works on an unchanged table. The probe accepts an index whose status is `ACTIVE` or `UPDATING`, because DynamoDB can query both. It rejects `CREATING`, because the index is still being filled. `DynamoDbOutbox` memoises the result for the life of the outbox instance, so an outbox starts to use a new index only after a restart, as with `Causation`.

### Implementation Approach

The steps run in this order. Steps 1 and 2 change the factory and land as one commit each, the first for `Paramore.Brighter.DynamoDb` and the second for V4, each with its tests. Steps 3 to 6 change `Paramore.Brighter.Outbox.DynamoDB` and its test project, and land as one commit: the regression tests are written first and fail until step 6. Step 7 is a commit for the V4 outbox. Step 8 happens outside the code commits.

1. **Opt-in indexes in the factory.**
   - Add `OptInGlobalSecondaryIndexAttribute` and the new overload of `GenerateCreateTableRequest<T>`. The factory leaves out the opt-in indexes that the caller does not name after it has built every index from the hash and range key attributes, because a range key added to an index without its hash key throws.
   - Tests, on a test type with one opt-in index: without the name, the request has no such index; with the name, the request has the index with its default projection; a projection passed for it wins; an unknown name and an invalid projection type throw.
2. **The same in `Paramore.Brighter.DynamoDb.V4`.**
3. **Regression tests.**
   - A test adds stale messages and a larger number of young messages, on a table of its own that it drops afterwards. The table's create request adds the `OutstandingByShard` index and the `OutstandingShard` attribute definition, a number, by hand, because `MessageItem` does not declare them until step 4. The index stays empty until step 5, which does not matter while the count scans. The test counts the messages through a client whose HTTP handler records each `Scan` and `Query` response, and asserts that the items read equal the stale messages. It fails today, because `DynamoDbOutbox.ScanOutstandingIndexSegmentForCount` reads every outstanding item when fewer than C are stale.
   - A second test counts the same messages, with bodies small enough that 1,000 items fit in one page, on a table without the index, and asserts that the scan requests are at most `ScanConcurrency` plus one for every 1,000 items. It fails today, because each page reads at most C items.
4. **Index attributes.**
   - Add `OutstandingShard` to `MessageItem`, with `[DynamoDBProperty]` and `[DynamoDBGlobalSecondaryIndexHashKey("OutstandingByShard")]`. `DynamoDbTableFactory` writes an attribute definition only for a property with `[DynamoDBProperty]`.
   - On `OutstandingCreatedTime`, change the range key attribute to `indexNames: ["Outstanding", "OutstandingByShard"]`. The attribute cannot repeat on a property, so both index names go in one attribute, as on `MessageId`.
   - Mark `MessageItem` with `[OptInGlobalSecondaryIndex("OutstandingByShard", "KEYS_ONLY")]`.
   - Add `OutstandingByShardIndexName` and `OutstandingCountShards` to `DynamoDbConfiguration`, and the range check to the `DynamoDbOutbox` constructor.
   - `DynamoDbOutboxTable` asks for the new index and provisions its throughput, and the first regression test moves to it. So do the tests that build a table with explicit index throughput and need the index.
5. **Write the count shard.** `DynamoDbOutbox.AddAsync`, which `Add` also runs, computes the count shard from the message id and sets it on the item. `ReplayCausationAsync` adds `OutstandingShard = if_not_exists(OutstandingShard, :shard)` to its update expression.
6. **Probe, query and scan.**
   - Add a memoised probe for the index, modelled on `SupportsCausationTrackingAsync`, that also checks `IndexStatus` and runs under the count's token.
   - In `GetOutstandingMessageCountAsync`, return 0 for a C of zero or less before the probe. Otherwise query each count shard when the probe finds the index, and keep the segment scan, with the 1,000-item floor on its page `Limit`, when it does not.
   - The `DescribeTable` response of `DelayedDynamoDbHttpHandler` lists the new index as `ACTIVE`. The timeout test keeps one count case on a `DescribeTable` response without the index, so the fallback scan keeps its timeout coverage.
   - Both regression tests turn green. A characterisation test, green from the start, shows that on a table created with the defaults, and so without the index, the count still returns the right number through the scan.
7. **V4.** Repeat steps 3 to 6 in `Paramore.Brighter.Outbox.DynamoDB.V4` and its test project.
8. **Documentation, outside the code commits.**
   - A pull request to the documentation repository describes the opt-in, `OutstandingCountShards`, the write ceiling and the upgrade steps under *Negative* below.
   - The DynamoDB limitation in the telemetry documentation points at issue #4684, so the same pull request updates it.
   - The release notes name the opt-in, the upgrade steps, the new index throughput and the rollback hazard: a writer rolled back after the index is added writes messages the count misses, until every writer is back on the new version and the shard script runs again.

The generated outstanding-count conformance suite runs unchanged in both test projects. Its tables come from `DynamoDbOutboxTable`, which asks for the new index, so the suite covers the query path.

## Consequences

### Positive

- On a table with the index, one count reads at most `OutstandingCountShards` times C items, all of them stale, whatever the number of young messages.
- On a table with the index, with the default of 10 count shards and a C of 100, a count makes 10 queries, plus one for each extra page. Today's scan makes about one request for every C items in the backlog, 32 for the 3000 young messages above.
- On a table with the index, a young backlog no longer adds reads to the count, so it no longer pushes the count toward the 500 ms default timeout.
- On a table without the index, a count over a young backlog makes about one request for every 1,000 items or every 1 MB read, whichever comes first, instead of one for every C.
- A table created with the defaults gets no new index, so its writes have the ceiling they have today, and cost nothing new beyond the small `OutstandingShard` attribute on each item.
- An outbox upgraded on an unchanged table keeps its read path, the scan, with fewer requests.

### Negative

- **An outbox that opts in gets a write ceiling that does not grow with its topics.** The new index takes every write of the outbox on `OutstandingCountShards` key values, and its sort key only increases, so the ceiling is about `OutstandingCountShards` times 1,000 write units a second.
  - The table takes the lower of the two ceilings. With `KEYS_ONLY` a write to the new index costs about one unit, while a write to `Outstanding`, projected `ALL`, costs about one unit for each KB of the item. So the new index becomes the lower ceiling once the outbox's topic shards, its topics times `NumberOfShards`, outnumber `OutstandingCountShards` times the item size in KB. With the defaults that is from 4 topics for items under 1 KB, and from 11 topics for items of about 3 KB, when the load spreads over the topics. Below that, `Outstanding` stays the lower ceiling.
  - When the index throttles, DynamoDB throttles `Add`, on the producer's path and inside the caller's transaction.
  - As a rough estimate, with `KEYS_ONLY` and the default of 10 count shards, the index takes about 5,000 messages a second. With the `ALL` projection and items of about 3 KB, it takes about 1,700. The lever is `OutstandingCountShards`, which adds count queries and no sweeper queries.
- Each message writes the index twice, on add and on dispatch. With `KEYS_ONLY` each write is about one write unit.
- On a table with the index, a count sends `OutstandingCountShards` queries even with nothing outstanding, 10 by default, against today's 3 scan requests with the default `ScanConcurrency`. Each reads only keys.
- The fix reaches only users who opt in. On a table without the index, including every table created with the defaults, the count still reads every outstanding item and keeps the cost and the timeout behaviour of NFR-4 (b), in fewer requests.
- On a table without the index, a page of the scan can read up to 1,000 items or 1 MB even when C is reached early, when most items are stale.
- A user who opts in and creates tables with explicit index throughput must add throughput for `OutstandingByShard`. Otherwise `DynamoDbTableFactory` gives the index 0 units of throughput, and DynamoDB rejects the table.
- Users who want the fix on an existing table must change it. They pay that cost once, in four steps, in this order:
  1. Deploy the new version to every instance that writes to the outbox, so that every new message carries `OutstandingShard`.
  2. Set `OutstandingShard` on each outstanding message that does not have it. Any value from 0 to `OutstandingCountShards - 1` is correct, because only the count reads the attribute. The documentation gives a script, which writes a number and uses `attribute_exists(MessageId)` as its condition.
  3. Add the `OutstandingByShard` index to the table, with only the keys projected. DynamoDB fills the index from the items that carry both key attributes, which after step 2 is every outstanding message.
  4. Restart the outbox processes once the index is `ACTIVE`, so that each one probes the table again.
- A user who adds the index before step 2 makes the count miss the outstanding messages written before step 1. Those are often the stale messages that the count exists to report.
- A writer on an older version writes messages without `OutstandingShard`, and the count misses them. If writers are rolled back after step 3, run the script again once every writer is back on the new version.
- Reducing `OutstandingCountShards` on a table that holds outstanding messages strands the messages in the higher count shards, and the count misses them. Raising it in the writers before the processes that count makes those processes miss messages until they are raised too.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| A user adds the index before setting the count shard on old messages, so the count misses old stale messages | The documentation and the release notes give the shard script before the index, as one procedure. A process that has already probed keeps the scan until it restarts after the index is `ACTIVE` |
| The count undercounts, and the producer's outstanding limit lets more messages through | The same upgrade order, and the order for raising `OutstandingCountShards`. The regression test and the conformance suite cover the query path on a table with the index |
| A high-throughput outbox that opts in throttles on the new index | The ceiling and the lever are in the documentation. `OutstandingCountShards` raises the ceiling without adding sweeper queries, and an outbox that does not count does not opt in |
| The probe adds a `DescribeTable` call | The call happens once for each outbox instance, and its result is memoised. The `Causation` probe in `SupportsCausationTrackingAsync` makes the same call once, when pipeline validation or a replay asks for it |
| A query on the index fails because the index is still being created | The probe rejects `CREATING`. The fallback tests in step 6 cover the path without the index |
| The index is deleted after a process has memoised it, so every count in that process fails until it restarts | The error propagates, the monitor reports the failure and the producer logs it, as with the `Causation` probe. Recreating the index or restarting the process recovers |
| The query path changes the count's results | The generated outstanding-count conformance suite runs on tables that have the index. The timeout test reaches the query path because its test double lists the index |

## Alternatives Considered

**1. Do nothing, and document the limit.** NFR-4 (b) already records it. **Rejected because** the items read, and the capacity they cost, grow with every young message on every call. When the count fails, the producer's outstanding check logs the error and sets its count to zero, so its outstanding limit stops working.

**2. Only raise or drop the scan's page `Limit`.** Each page then reads up to 1,000 items or 1 MB, whichever comes first, or up to 1 MB without a `Limit`, so the 3000-message case above needs a few requests instead of 32. **Rejected as the fix because** the scan still reads every outstanding item, and DynamoDB still bills each one. The read volume of NFR-4 (b) does not change. It is not exclusive with the index, though, and the decision takes the 1,000-item floor for the fallback scan, which tables without the index run.

**3. A new index with only the keys projected, still scanned.** The index would keep the keys of `OutstandingAllTopics`, so each item read becomes small and a scan stops paying for the bodies. It has one partition value per message, so it adds no write ceiling. It needs no new attribute, so there is no shard script and no upgrade order: DynamoDB fills it from the existing items. **Rejected because** the scan still reads every young message, and NFR-4 (b) asks for reads bounded by C. As a rough estimate, 100,000 young messages of about 100 bytes each are about 10 MB per count, or about 1,250 read units with eventually consistent reads.

**4. Query the `Outstanding` index for each topic shard.** The index already sorts by age within a topic shard. **Rejected because** the overall count has no list of topics. That index serves the per-topic count.

**5. Partition the new index on one constant value.** One query would then count every stale message. **Rejected because** the index would take every outbox write on one partition, a ceiling of about 1,000 write units a second for the whole outbox. With `OutstandingCountShards` at 1, the chosen design is this alternative.

**6. Use `NumberOfShards` for the count shards.** This was the earlier proposal. No new setting, and one rule against reducing it instead of two. **Rejected because** raising the count's write ceiling would then multiply the sweeper's queries for every topic, the fan-out that ADR 0034-optimise-reads-and-writes-from-dynamo-outbox removed. With its default of 3, the ceiling would also be low.

**7. A fixed, private number of count shards, such as 20.** No new public setting, and no rule a user can break. **Rejected because** an outbox that needs more headroom has no lever, and an outbox that needs less still sends 20 queries per count. Lowering the constant in a later release would strand messages, and raising it would undercount while old and new versions run side by side.

**8. Partition the new index on an existing attribute.** Items written before the upgrade would be indexed at once, with no shard script. **Rejected because** no existing attribute has both a small number of values and an even spread. `SpecVersion` is constant, `MessageType` has a few uneven values, and the time and id attributes have one value per message.

**9. A configuration switch instead of the probe.** The user would turn the index on after the shard script. ADR 0034-optimise-reads-and-writes-from-dynamo-outbox had no switch and no probe. It required its new indexes as part of the v10 upgrade, with a configured index name. **Rejected because** the upgrade order already closes the window that a switch would close. A switch also adds a setting that the user must change after the table change.

**10. Create the index on every new table.** The earlier proposal did this with the `ALL` projection. With `KEYS_ONLY` and its own count shards instead, the fix would reach every user who creates a table with the defaults, and the factory would need no opt-in overload, only a default projection for the index. **Rejected because** every outbox would then pay about two write units per message and a write ceiling of about 5,000 messages a second, for a read that only the outboxes that count make. With the `ALL` projection it would also write each body into a third outstanding index on add and again on dispatch.

**11. Let the outbox package add the index to the create request, and leave the factory alone.** A helper in `Paramore.Brighter.Outbox.DynamoDB` would add `OutstandingByShard`, its key schema, its `KEYS_ONLY` projection and its throughput to a `CreateTableRequest`, and `MessageItem` would not declare the index. **Rejected because** the helper would restate in code the keys that `MessageItem` declares for every other index, and the review of this ADR asked for the opt-in in the factory. It is a smaller change, though, with no new public API in `Paramore.Brighter.DynamoDb`, and a reasonable one if the factory should stay as it is.

**12. A differently named factory method for the opt-in.** A new method name would avoid the one source break of the overload, a literal `null` as the second argument. **Rejected because** the overload keeps one entry point for building a table, and the break needs a call that passes `null` for the second positional argument, which no call in this repository does.

## References

- Requirements: [specs/0038-outbox-stale-message-telemetry/requirements.md](../../specs/0038-outbox-stale-message-telemetry/requirements.md), NFR-4 (b)
- Issue #4684, DynamoDB outstanding count reads outstanding items that are not stale yet
- Issue #4688, per-topic count for DynamoDB and DynamoDB V4, done in PR #4736
- Related ADRs:
  - [ADR 0034: Optimise reads/writes from/to Dynamo outbox](0034-optimise-reads-and-writes-from-dynamo-outbox.md) - introduces `OutstandingAllTopics` and the count scan
  - [ADR 0057: Replay outbox on inbox duplicate](0057-replay-outbox-on-inbox-duplicate.md) - the probe pattern for a new DynamoDB index
  - [ADR 0085: Outbox stale message telemetry](0085-outbox-stale-message-telemetry.md) - defines the count's age, ceiling and cancellation
  - [ADR 0086: Outbox per-topic stale count](0086-outbox-per-topic-stale-count.md) - the per-topic count
- External references:
  - [Filter expressions for Scan](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/Scan.html#Scan.FilterExpression)
  - [Using global secondary indexes](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/GSI.html)
  - [Throttling on global secondary indexes](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/gsi-throttling.html)
  - [Designing partition keys](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/bp-partition-key-design.html)
