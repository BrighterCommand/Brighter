---
id: 0094-dynamodb-outbox-box-provisioning
title: "Provision the DynamoDB outbox table at start-up"
status: Proposed
author:
  - "Guilherme Appel"
created: 2026-12-14
summary: "A provisioner for BoxType.Outbox creates the DynamoDB outbox table when it is missing and waits until it is usable. It is safe across instances without a migration history or a lock, and never alters a table it did not create."
tags:
  - "outbox"
  - "provisioning"
  - "dynamo"
---

# 94. Provision the DynamoDB outbox table at start-up

Date: 2026-12-14

## Status

Proposed

## Context

`UseBoxProvisioning` creates and migrates the outbox table of each relational store when an application starts. DynamoDB has no equivalent, so each application writes its own table creation code. That code has to cope with several instances starting together, wait until the table can be used, and choose a billing mode. A mistake shows up only in a fresh environment.

### Terms

- **Required index**, **usable**, **existing table** and **creating instance**: as the Definitions of the parent requirements state them.

### Scope

**Parent requirement**: [specs/0042-dynamodb-box-provisioning/requirements.md](../../specs/0042-dynamodb-box-provisioning/requirements.md)

**In scope**

- FR-1: two new packages that plug into `BoxProvisioningOptions`.
- FR-2: one create request, derived from `DynamoDbTableFactory` and the outbox configuration.
- FR-3 and FR-4: a loop that reads the table state and acts on it, under one timeout.
- FR-5 and FR-6: a comparison of an existing table with that same create request.
- FR-7: Time To Live, enabled by the creating instance only.
- FR-8: errors reach `BoxProvisioningHostedService`, which already wraps them.
- NFR-1: an existing table needs only read calls.
- NFR-2: the work is in new packages, and no existing signature changes.
- NFR-3: tests with a scripted client sit beside the DynamoDB Local tests.
- NFR-4: release notes and a pull request to the docs repository.

**Out of scope**

- The inbox, the lock table and the trip table.
- MongoDb and Firestore.
- Changing an existing table. DynamoDB schema versions are not decided here.
- The `OutstandingByShard` index. ADR 0091-dynamodb-outstanding-count-reads-only-stale-items proposes it in PR #4735. A follow-up can add it to a new table when the developer opts in.

### A table has no history, so the table is the only state

| Question | Relational provisioning | DynamoDB provisioning |
| --- | --- | --- |
| What has been applied? | a migration history table | nothing is recorded |
| Who goes first? | a database lock | whoever `CreateTable` accepts |
| When can the box be used? | when the DDL commits | some time after `CreateTable` returns |
| Is the DDL transactional? | yes, on most backends | no, and Time To Live is a second request |

`SqlBoxMigrationRunner` is built on the left column. Its parts have nothing to act on in DynamoDB. The provisioner can only ask what the table looks like now, and act on the answer.

### The forces

- `BoxProvisioningHostedService` calls `IAmABoxProvisioner.ProvisionAsync` and wraps any failure. It needs nothing else from a store.
- `CreateTable` is atomic on the table name: one caller succeeds and the others get `ResourceInUseException`.
- DynamoDB refuses a create while it is creating another table with secondary indexes.
- `DescribeTable` is eventually consistent, so it can report no table just after `CreateTable` succeeded.
- `DynamoDbTableFactory` reads index names from attributes on `MessageItem`, not from `DynamoDbConfiguration`.
- `DynamoDbTableFactory` with no throughput asks for provisioned capacity of zero units, which is rejected.
- `UpdateTimeToLive` is not idempotent.
- `DynamoDbOutbox` reads whole messages from its indexes.

## Decision

**A single `IAmABoxProvisioner` compares the DynamoDB outbox table with one expected description, and creates the table only when it is missing.**

There is no runner, catalog or migration. The expected description is the create request itself, so the same object says what to create and what to accept. `CreateTable` is the only arbitration between instances.

### The mechanism, end to end

```mermaid
sequenceDiagram
    participant A as Instance A
    participant D as DynamoDB
    participant B as Instance B
    A->>D: DescribeTable
    B->>D: DescribeTable
    D-->>A: no table
    D-->>B: no table
    A->>D: CreateTable
    D-->>A: CREATING
    B->>D: CreateTable
    D-->>B: ResourceInUseException
    Note over A,B: both poll DescribeTable until the table is usable
    B->>B: compare with the expected description
    A->>A: compare with the expected description
    A->>D: UpdateTimeToLive, when configured
```

Each turn of the loop reads the table and takes the first row that applies:

| # | What `DescribeTable` reports | The provisioner |
| --- | --- | --- |
| 1 | no table, and this instance has not created it | sends `CreateTable` |
| 2 | no table, and this instance has created it | waits |
| 3 | table `CREATING` or `DELETING` | waits |
| 4 | table in a state other than `ACTIVE` or `UPDATING` | fails, naming the state |
| 5 | a required index `CREATING` | waits |
| 6 | table `ACTIVE` or `UPDATING` | compares it with the expected description, then continues or fails |

A `CreateTable` answered with `ResourceInUseException` or `LimitExceededException` leaves the instance as it was, and the loop waits and reads again. Row 2 keeps a late `DescribeTable` from causing a second create.

One rule covers throttling: any request of the provisioner answered with the error code `ThrottlingException` or `RequestLimitExceeded` is sent again.

The first read is immediate, and every wait after it is one second. One timeout covers every request and every wait, Time To Live included. When it runs out, the provisioner throws a `TimeoutException` that names the table and the last state or refusal. The provisioner links that timeout to the token of the host. Only cancellation by the host leaves as an `OperationCanceledException`.

The comparison in row 6 reports every fault at once:

- the hash key is `MessageId` of type string, and there is no range key;
- each required index exists, with the key names and types of the expected description;
- each required index projects all attributes.

The causation index is not compared, because the outbox probes for it and works without it. A required index that is `DELETING` counts as missing. A collection the SDK leaves null counts as empty, so a table with no index is reported like any other.

Time To Live comes after the loop, and only when `DynamoDbConfiguration.TimeToLive` is set:

| This instance | Action |
| --- | --- |
| created the table | enables Time To Live on `ExpiresAt`. A failure stops start-up and says to enable it by hand |
| did not create the table, and its first read did not find it usable | nothing |
| found a usable table at its first read | reads Time To Live, and warns unless it is `ENABLED` or `ENABLING` on `ExpiresAt` |

Only the creating instance writes, so instances do not race on a request that is not idempotent.

When its `UpdateTimeToLive` fails, the creating instance reads Time To Live once, because an earlier attempt may have succeeded. It continues only if the read reports `ENABLED` or `ENABLING` on `ExpiresAt`. Otherwise it reports the failure of the update, also when the read is refused. The error is a `ConfigurationException` that says to enable Time To Live by hand. A timeout during the update reports the same, with a `TimeoutException`.

The read of an existing table has its own rule. When `DescribeTimeToLive` is refused with `AccessDeniedException`, the instance logs at debug level and continues. Any other failure stops start-up.

### Where the pieces live

```mermaid
flowchart TD
    subgraph core["Paramore.Brighter.BoxProvisioning (unchanged)"]
        host["BoxProvisioningHostedService"]
        role["IAmABoxProvisioner"]
    end
    subgraph pkg["Paramore.Brighter.BoxProvisioning.DynamoDb (new)"]
        ext["registration extensions"]
        prov["DynamoDbOutboxProvisioner"]
        schema["DynamoDbOutboxTableSchema"]
        opts["DynamoDbOutboxProvisioningOptions"]
    end
    subgraph outbox["Paramore.Brighter.Outbox.DynamoDB (unchanged)"]
        cfg["DynamoDbConfiguration"]
        item["MessageItem"]
    end
    subgraph dyn["Paramore.Brighter.DynamoDb (unchanged)"]
        factory["DynamoDbTableFactory"]
        builder["DynamoDbTableBuilder"]
    end
    host --> role
    prov -.implements.-> role
    ext --> prov
    prov --> schema
    prov --> opts
    prov --> cfg
    prov --> builder
    schema --> factory
    schema --> item
```

`Paramore.Brighter.BoxProvisioning.DynamoDb.V4` has the same shape over the `.V4` packages. The two packages share no code, as the two outbox packages share none: the AWS SDK types differ.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Brings the outbox table into use | `DynamoDbOutboxProvisioner` | reads the state, creates, waits, enables Time To Live | doing, deciding | `IAmazonDynamoDB`, `DynamoDbOutboxTableSchema`, `DynamoDbTableBuilder` |
| Describes the table the outbox needs | `DynamoDbOutboxTableSchema` | builds the create request, lists the faults of an existing table | knowing, deciding | `DynamoDbTableFactory`, `DynamoDbConfiguration` |
| Carries the developer's choices | `DynamoDbOutboxProvisioningOptions` | billing, tags, encryption, stream, timeout | knowing | none |

The split that matters is between the schema and the provisioner. The schema is a function of configuration and options and sends nothing. The provisioner holds every request and every wait. The schema is internal, and tests reach its rules through the provisioner.

#### DynamoDbOutboxTableSchema

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| `CreateRequest` | configuration, options | a `CreateTableRequest` | none |
| `Faults` | a `TableDescription` | every fault, empty when the outbox can use the table | none |

#### DynamoDbOutboxProvisioner

| Member | Input | Output | Error conditions |
| --- | --- | --- | --- |
| constructor | client, configuration, options, `TimeProvider` defaulting to the system clock | a provisioner | `ConfigurationException` for invalid options |
| `BoxType` | none | `BoxType.Outbox` | none |
| `BoxTableName` | none | `TableName` of the configuration | none |
| `ProvisionAsync` | the token of the host | completes when the table is usable | `ConfigurationException` for faults or a state the outbox cannot use, `TimeoutException`, `OperationCanceledException`, errors of the SDK |

#### DynamoDbOutboxProvisioningOptions

| Member | Input | Default | Error conditions |
| --- | --- | --- | --- |
| `TableThroughput` | SDK `ProvisionedThroughput` | null | a unit missing or below one |
| `IndexThroughputs` | SDK `ProvisionedThroughput` by index name | null | an index missing, or a unit missing or below one |
| `Tags` | list of tags | the factory's tag | none |
| `SSESpecification` | SDK type | the factory's value | none |
| `StreamSpecification` | SDK type | the factory's value | none |
| `Timeout` | `TimeSpan` | five minutes | zero or negative |

With both throughput members null, billing is on-demand. With either one set, billing is provisioned and both must be complete, keyed by the index names in the configuration. The errors are a `ConfigurationException` when the outbox is added.

#### Registration

`DynamoDbBoxProvisioningExtensions` extends `BoxProvisioningOptions`, as the relational packages do:

| Member | Input |
| --- | --- |
| `AddDynamoDbOutbox(configuration, configure)` | takes `IAmazonDynamoDB` from the container |
| `AddDynamoDbOutbox(client, configuration, configure)` | takes the client given |

`BoxTableName` is `DynamoDbConfiguration.TableName`. The application passes the same configuration to `DynamoDbOutbox`.

#### Where each type is touched

| Assembly | Type | Change |
| --- | --- | --- |
| `Paramore.Brighter.BoxProvisioning.DynamoDb` | provisioner, schema, options, extensions | new |
| `Paramore.Brighter.BoxProvisioning.DynamoDb.V4` | provisioner, schema, options, extensions | new |

Unchanged: `IAmABoxProvisioner`, `BoxProvisioningHostedService`, `BoxType`, `DynamoDbTableFactory`, `DynamoDbTableBuilder`, `DynamoDbOutbox` and `MessageItem`.

### Technology Choices

#### Why the factory's request rather than a schema written by hand

The factory already derives keys and indexes from `MessageItem`. A second description would drift from the item the outbox writes. The schema adjusts the factory's output: table name, index names, billing and the options.

#### Why a new options type for throughput

`DynamoDbCreateProvisionedThroughput` replaces a missing table throughput with 100 read and 100 write units. A developer who gave units for the indexes only would get a table billed at 100 units without asking.

#### Why no migration chain

ADR 0053-box-database-migration named `IAmABoxMigration.UpScript` to leave room for DynamoDB calls written as scripts. This ADR does not use that room. A DynamoDB table has no history table to read a version from, so the provisioner compares the live table instead.

ADR 0057-box-schema-versioning-and-migrations already treats Spanner as fresh install only, and its second creator loses on the error of the database, with no lock. DynamoDB follows the same two rules. The role interfaces of ADR 0058-box-provisioning-rdd-role-interfaces work over a database connection and a history table. DynamoDB has neither, so this package implements only `IAmABoxProvisioner`.

#### Why the loop is not a shared type yet

The loop knows about the outbox only through the expected description and the Time To Live setting. The inbox and the trip table of issue #4628 can reuse it with a description of their own. The shared type is extracted when the second table arrives.

#### Why CreateTable rather than a lock

A lock in `Paramore.Brighter.Locking.DynamoDB` needs a table, which would need provisioning first. `CreateTable` already lets exactly one caller through.

#### Why a new wait rather than DynamoDbTableBuilder.EnsureTablesReady

`EnsureTablesReady` waits five seconds before its first read and has no time limit. It also treats a missing table as not ready, without knowing who should create it.

### Implementation Approach

1. Structural: add the two projects to `Brighter.slnx`, referencing `Paramore.Brighter.BoxProvisioning` and the matching outbox package.
2. `DynamoDbOutboxTableSchema`: the create request. Call `GenerateCreateTableRequest` of `DynamoDbTableFactory` for `MessageItem` with no throughput, then set the table name and map each default index name to the configured one. After the rename, either set the billing mode to on-demand and clear every throughput, or set the units of the table and of each index from the options. The factory gets no throughput because it looks up index units by the default names.
3. `DynamoDbOutboxTableSchema`: the comparison with a `TableDescription`.
4. `DynamoDbOutboxProvisioner`: the loop, creating through `Build` of `DynamoDbTableBuilder`, with a `TimeProvider` for the delays and the timeout.
5. `DynamoDbOutboxProvisioner`: Time To Live.
6. Options validation and the registration extensions.
7. Release notes and the docs pull request.

Tests go in `Paramore.Brighter.DynamoDB.Tests` and `Paramore.Brighter.DynamoDB.V4.Tests`, which CI already runs against DynamoDB Local. States that DynamoDB Local cannot produce come from a subclass of the SDK client that scripts its answers.

## Consequences

### Positive

- A fresh environment needs no table script for the outbox.
- A table the outbox cannot use fails at start-up, not at the first sweep.
- `DynamoDbConfiguration.TimeToLive` takes effect on a table the provisioner creates.
- An application whose table already exists needs no permission to create tables.

### Negative

- Two more packages to release.
- A developer who renames a required index in the configuration must rename it on an existing table too, or start-up fails.
- A table that passes today but projects only some attributes now stops an application that opts in.
- No schema change can be delivered. A new index needs a later decision, or the developer's own script.
- MongoDb and Firestore can reuse only `IAmABoxProvisioner` and the hosted service.

### Risks and Mitigations

- **The creating instance stops before it enables Time To Live.** Later starts warn and name the table.
- **The response to `CreateTable` is lost and the SDK retries.** The retry is refused, so no instance counts as the creator. Later starts warn.
- **A later start warns in the short gap between `ACTIVE` and the enable.** The warning changes nothing.
- **Many applications create indexed tables in one account.** The create is retried within the timeout.
- **DynamoDB Local differs from DynamoDB.** It does not enforce permissions or the limit on concurrent creates. Scripted tests cover those answers, and the first use on AWS remains unproven by CI.

## Alternatives Considered

**Do nothing and keep the sample code.** Each application keeps solving concurrency and waiting on its own, and DynamoDB stays without the start-up provisioning that the relational stores have.

**A runner, catalog and detection helper like the relational packages.** DynamoDB has no history table and no DDL lock. The roles would exist with nothing behind them.

**The provisioner inside the outbox packages.** Every outbox user would take a dependency on box provisioning and hosting.

**One package for both AWS SDK versions.** The SDK types in every signature differ between V3 and V4.

**Every instance enables Time To Live.** It races on a request that is not idempotent, and it changes tables the instance did not create.

**Alter an existing table to add what is missing.** An index added to a live table backfills for an unbounded time, and the outbox may need data written first.

## References

- Parent: [specs/0042-dynamodb-box-provisioning/requirements.md](../../specs/0042-dynamodb-box-provisioning/requirements.md)
- Related ADRs: 0053-box-database-migration, 0057-box-schema-versioning-and-migrations, 0058-box-provisioning-rdd-role-interfaces, 0034-optimise-reads-and-writes-from-dynamo-outbox, 0091-dynamodb-outstanding-count-reads-only-stale-items (PR #4735)
- External: [Working with secondary indexes](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/SecondaryIndexes.html), [Enable Time To Live](https://docs.aws.amazon.com/amazondynamodb/latest/developerguide/time-to-live-ttl-how-to.html)
