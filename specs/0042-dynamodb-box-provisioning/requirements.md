# Requirements

> **Note**: This document captures user requirements and needs. Technical design decisions and implementation details should be documented in an Architecture Decision Record (ADR) in `docs/adr/`.

**Linked Issue**: #4156

## Problem Statement

As a developer who keeps the Brighter outbox in DynamoDB, I would like the outbox table to be created when my application starts, so that a fresh environment works without a script of my own, as it does for the relational stores with `UseBoxProvisioning`.

Today each application writes that code itself, as `samples/WebAPI/WebAPI_Common/DbMaker/OutboxFactory.cs` does with `DynamoDbTableFactory` and `DynamoDbTableBuilder`. That code has to handle two instances starting together, wait for the table to be usable, and choose a billing mode: `DynamoDbTableFactory` called with no throughput asks for provisioned capacity of zero units, which DynamoDB Local rejects. Nothing in Brighter enables Time To Live on the table, so `DynamoDbConfiguration.TimeToLive` writes `ExpiresAt` on each message but no message expires unless the user turns it on by hand.

## Proposed Solution

A developer adds the DynamoDB outbox to `UseBoxProvisioning`, giving it the DynamoDB client and the same `DynamoDbConfiguration` the outbox uses. At start-up Brighter creates the table if it is missing and waits until it can be used. A table that already exists is checked and left as it is.

## Definitions

- **Outbox table**: the table named by `DynamoDbConfiguration.TableName`.
- **Required indexes**: the global secondary indexes named by `OutstandingIndexName`, `OutstandingAllTopicsIndexName`, `DeliveredIndexName` and `DeliveredAllTopicsIndexName`. The index named by `CausationIndexName` is not required, because the outbox already works without it.
- **Usable**: the table is `ACTIVE` or `UPDATING`, and so is each required index. DynamoDB serves reads and writes in both states.
- **Existing table**: a table that is already usable when an instance first looks at it. A table found missing or `CREATING` is being created.
- **Creating instance**: the instance whose own request created the table.

## Requirements

### Functional Requirements

**FR-1 — The outbox table can be added to box provisioning.** For example, with `TableName` `orders_outbox` and an empty DynamoDB, starting the host leaves a table `orders_outbox` that the outbox can `Add` to and read outstanding messages from. It ships as `Paramore.Brighter.BoxProvisioning.DynamoDb` for `Paramore.Brighter.Outbox.DynamoDB` (AWS SDK V3) and `Paramore.Brighter.BoxProvisioning.DynamoDb.V4` for `Paramore.Brighter.Outbox.DynamoDB.V4`. The outbox packages gain no new dependency.

**FR-2 — A missing table is created with the schema the outbox needs.**
- **FR-2.1 — Name and indexes.** The table takes the name in `TableName`. It gets the required indexes and the causation index, under the names in the configuration. With `TableName` `orders_outbox`, no `brighter_outbox` table is created.
- **FR-2.2 — Billing.** With nothing said, the table uses on-demand billing. A developer can ask for provisioned billing and give the units for the table and for each of the five indexes. A missing unit, or a unit below one, throws a `ConfigurationException` when the outbox is added to box provisioning, so no request is made.
- **FR-2.3 — Other settings.** A developer can set the tags, the server side encryption and the stream of the table being created. With nothing said they are the ones `DynamoDbTableFactory` uses today: encryption on, a `NEW_IMAGE` stream and the tag `outbox=brighter_outbox`. As in the factory, tags given by the developer replace that tag. The name, keys, indexes and projections cannot be changed, and every index projects all attributes, because the outbox reads whole messages from them.

**FR-3 — Start-up continues only when the table is usable.**

| Table or required index | Start-up |
| --- | --- |
| Table missing | creates it |
| `ACTIVE` or `UPDATING` | checks it (FR-6) and continues |
| `CREATING`, table or required index | waits |
| Table `DELETING` | waits, then creates it |
| Required index `DELETING` on a usable table | treats the index as missing (FR-6) |
| Table in any other state | fails at once, naming the table and the state |

The wait is bounded by one timeout that covers creating and waiting. The developer can set it, it must be greater than zero, and it is five minutes by default. When it runs out, start-up fails with a `TimeoutException` that names the table and the last status or the last refusal. Cancelling start-up ends the wait with `OperationCanceledException`.

**FR-4 — Several instances can start at once.** With three instances starting against an empty DynamoDB, one table is created and all three start. A create request refused because the table already exists is not an error. A create request refused with `LimitExceededException`, as when DynamoDB is already creating another table with indexes, is tried again within the timeout of FR-3. So is any request of the provisioner that is throttled (`ThrottlingException` or `RequestLimitExceeded`).

**FR-5 — A table the instance did not create is not altered.** Brighter adds no index, changes no throughput and enables no setting on it.

**FR-6 — A table the outbox cannot use stops start-up.** Start-up fails when the hash key is not `MessageId` of type string, when there is a range key, or when a required index is missing, has other key names or types than `DynamoDbTableFactory` gives it, or does not project all attributes. The error is a `ConfigurationException` that names the table and each thing that is wrong. A table without the causation index passes.

**FR-7 — Time To Live follows the configuration.** When `TimeToLive` is not set, Time To Live is neither read nor changed. When it is set:
- **FR-7.1 — New table.** The creating instance enables Time To Live on `ExpiresAt` once the table is usable. If that fails, start-up fails, and the error says that Time To Live has to be enabled by hand, because later starts find an existing table.
- **FR-7.2 — Existing table.** When Time To Live is neither `ENABLED` nor `ENABLING` on `ExpiresAt`, Brighter logs a warning that names the table and changes nothing. An instance that saw the table missing or `CREATING` does not warn. One that first looks after the table is `ACTIVE` and before the creating instance has enabled it can still warn.

**FR-8 — A failure to provision stops the application.** As with the other stores, the caller gets the box provisioning `ConfigurationException`, and the error from DynamoDB or from FR-3 or FR-6 is its inner exception.

### Non-functional Requirements

- **NFR-1 — Permissions.** Starting against an existing table needs only `DescribeTable`, and `DescribeTimeToLive` when `TimeToLive` is set. If the second is denied, start-up continues without the warning of FR-7.2. Creating a table needs `CreateTable` and `TagResource`, and enabling Time To Live needs `UpdateTimeToLive`.
- **NFR-2 — Compatibility.** No existing public signature changes. An application that does not add the DynamoDB outbox to box provisioning behaves as before.
- **NFR-3 — Testing.** Every acceptance criterion is tested for both SDK versions. AC-1, AC-2, AC-5, AC-7, AC-8, AC-9 and the first case of AC-10 run against DynamoDB Local, apart from the check in AC-9 that no request is sent. The others use a double of the client, because DynamoDB Local creates tables at once, supports no tags and enforces neither permissions nor the limit on tables being created.
- **NFR-4 — Documentation.** The release notes describe the new packages, the permissions they need and when Time To Live is enabled. A pull request to the docs repository explains how to use them.

### Constraints and Assumptions

- DynamoDB has no migration history, and `Paramore.Brighter.Locking.DynamoDB` needs a table of its own, so concurrent start-up must be safe without either.
- `ExpiresAt` is set when a message is added, so with Time To Live on, DynamoDB can delete a message that was never dispatched once that time passes. That is what `TimeToLive` already means.

### Out of Scope

- The inbox, the distributed lock table and the trip table of issue #4628.
- MongoDb and Firestore, the other stores in issue #4156.
- Changing the schema of an existing table, and versioned migrations.
- Creating the `OutstandingByShard` index of PR #4735. That design is not merged yet. Once it is, a new table can take the index when the developer opts in, as a follow up to this work. The provisioner never adds it to an existing table.
- Global tables, auto scaling and backups.

## Acceptance Criteria

- **AC-1** (FR-1, FR-2.1) Given an empty DynamoDB and `TableName` `orders_outbox`, when the host starts, then `orders_outbox` exists with `MessageId` as hash key, the four required indexes and the causation index, each projecting all attributes, no `brighter_outbox` exists, and a message added by the outbox is returned as outstanding.
- **AC-2** (FR-2.1, FR-2.2) Given all five index names changed in the configuration and no billing setting, when the table is created, then it has those indexes, its billing mode is `PAY_PER_REQUEST`, and a message added is returned as outstanding. Given provisioned billing with 5 read and 7 write units for the table and 2 and 3 for each index, then the table and indexes have those units.
- **AC-3** (FR-2.2, FR-2.3) Given provisioned billing with no units for one index, or with zero units, then adding the outbox throws a `ConfigurationException`. Given no other setting, then the create request asks for encryption, a `NEW_IMAGE` stream and the tag `outbox=brighter_outbox`. Given the tag `team=orders`, encryption off and no stream, then the create request carries that tag only and those settings.
- **AC-4** (FR-3) Given a table that stays in `CREATING` and a timeout of 2 seconds, then start-up fails with an inner `TimeoutException` that names the table and `CREATING`. Given a table that goes from `CREATING` to `ACTIVE`, then the host starts. Given a cancelled start-up, then the wait ends with `OperationCanceledException`. Given an `UPDATING` table, then the host starts, and given an `ARCHIVED` one, then it fails at once. Given a `DELETING` table that then goes missing, then it is created. Given an `ACTIVE` table with a required index in `CREATING` and then `ACTIVE`, then the host starts. Given no timeout setting, then the timeout is five minutes, and given zero, then adding the outbox throws a `ConfigurationException`.
- **AC-5** (FR-4) Given three hosts started together against an empty DynamoDB, then all three start and one table exists.
- **AC-6** (FR-4) Given a client that refuses the first create request with `LimitExceededException`, `ThrottlingException` or `ResourceInUseException`, and then reports the table `ACTIVE` or accepts the second request, then the host starts.
- **AC-7** (FR-5, FR-6) Given an existing table with the right keys and required indexes, no causation index and provisioned billing, when the host starts, then it starts and the table is unchanged.
- **AC-8** (FR-6, FR-8) Given an existing table with hash key `Id` and no `Outstanding` index, when the host starts, then the inner `ConfigurationException` names both. The same holds, one case each, for a range key, a hash key of type number, an index with another hash key and an index that projects only keys.
- **AC-9** (FR-7) Given `TimeToLive` of 1 day and no table, when the host starts, then Time To Live is enabled on `ExpiresAt`. Given no `TimeToLive`, then it is disabled and no Time To Live request is sent.
- **AC-10** (FR-7.2) Given `TimeToLive` of 1 day and an existing table with Time To Live disabled, when the host starts, then it starts, a warning names the table, and Time To Live stays disabled. Given a table first seen as `CREATING`, then the host starts and logs no such warning.
- **AC-11** (FR-7.1, FR-8) Given `TimeToLive` set, no table and a client that denies `UpdateTimeToLive`, then start-up fails and the error says to enable it by hand. Given a client that denies `DescribeTable`, then start-up fails with that error as the inner exception.
- **AC-12** (NFR-1) Given `TimeToLive` set, an existing table and a client that denies `CreateTable`, `UpdateTimeToLive` and `DescribeTimeToLive`, then the host starts and logs no warning about Time To Live.

## Additional Context

The provisioner plugs into `IAmABoxProvisioner` and `BoxProvisioningHostedService`, which the relational packages use (ADR 0053, ADR 0058).
