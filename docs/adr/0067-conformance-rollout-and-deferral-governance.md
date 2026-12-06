---
id: 0067-conformance-rollout-and-deferral-governance
title: "Universal Conformance Rollout Sequencing and Auditable-Deferral Governance"
status: Accepted
author:
  - "Ian Cooper"
created: 2026-07-18
summary: "A checked-in conformance ledger, one row per gateway configuration and one column per canonical behaviour, is the single source of truth for conformance; the generator turns every cell that is not Pass or Fixed into a 'Deferred: #n' Skip on the generated test, CI cross-checks the generated Skips against the ledger, and a cell may be Deferred only on recorded evidence, after in-scope fixes and harness work have been tried, for a blocker that is external or beyond the size/risk boundary. The initial rollout generated everywhere first, fixed transports in order (Kafka, then the DLQ-ADR transports, then the known-gap transports and onboardings), and retired the legacy gates last."
tags:
  - "test-generation"
  - "testing"
  - "message-rejection"
  - "meta"
---

# 0067. Universal Conformance Rollout Sequencing and Auditable-Deferral Governance

Date: 2026-07-18

## Status

Accepted

## Context

[ADR 0066](0066-conformance-test-provider-and-ungating.md) makes every canonical behaviour generate for every gateway configuration, with no flag able to switch a behaviour off. Some configurations do not conform yet, and some cannot conform until something outside Brighter changes, such as an emulator limit or an upstream client bug. Without a rule, the only ways to keep master green are a bare `Skip` or a rushed fix, and a bare `Skip` looks the same whether anyone owns the gap or not.

This ADR decides how conformance is recorded, how a non-conforming test is marked, and when a gap may be deferred instead of fixed. It also records the order of the initial rollout.

### Terms

- **Canonical behaviour**, **gateway configuration** — see [ADR 0066](0066-conformance-test-provider-and-ungating.md).
- **Conformance ledger** — the markdown matrix at `specs/0036-universal-transport-conformance-tests/conformance-status.md`. *The ledger* below specifies its rows, columns and cells.
- **Cell** — the conformance state of one gateway configuration for one canonical behaviour.
- **Deferral marker** — the `Skip` string the generator puts on a generated test whose cell is not proven. *The deferral marker* below specifies its form.
- **Placeholder row** — a ledger row for a transport that declares no gateway configuration yet. *The ledger* below specifies its rules.

### Scope

**Parent requirement:** [specs/0036-universal-transport-conformance-tests/requirements.md](../../specs/0036-universal-transport-conformance-tests/requirements.md)

**In scope:**

- FR-21, AC-24 — the ledger: row identity, columns, cell vocabulary and placeholder rows.
- FR-13, AC-13 — the deferral marker, the CI audit, the deferral preconditions and the fix-to-conform boundary.
- FR-14 — Reactor and Proactor parity in the ledger.
- FR-20, AC-23 — what an onboarding transport contributes to the ledger, including an onboarding that cannot finish.
- The order of the initial rollout.

**Out of scope:**

- The provider interface, the retirement of the capability gates, and the deletion of the legacy templates. [ADR 0066](0066-conformance-test-provider-and-ungating.md) decides these.
- What each canonical behaviour asserts. The requirements define this.
- Supplementary per-transport tests of a native mechanism (OOS-2).

### Where this ADR sits

| ADR | Decides |
| --- | --- |
| 0066 | what a transport supplies to the generated suite, and that no flag can switch a canonical behaviour off |
| **0067** *(this one)* | how per-configuration conformance is recorded, and when a non-conformance may be deferred |

Every transport runs every canonical behaviour, and a transport that does not yet conform says so in the ledger, never in a flag.

### A skipped test does not say who owns the gap

| A generated test that | Can mean | What a reader needs to know |
| --- | --- | --- |
| passes | the configuration conforms | that it ran against a real broker, in both pump variants |
| fails | the configuration does not conform | nothing more; master is red |
| is skipped | anything: not yet tried, blocked, abandoned | why, who agreed, and where the work is tracked |

A skip carries no information by default. The ledger and the deferral marker exist to give each skip a cause, an owner and a tracking issue, and to make CI fail when any of the three is missing.

### The forces

- A canonical template generates for every configuration from its first merge, and master must stay green at every merge.
- FR-13 forbids a silent skip. A deferral must name and link a follow-up and carry a maintainer's sign-off.
- Conformance is a property of a gateway configuration, not of a project. SQS Standard can conform where SNS FIFO does not.
- The Reactor and Proactor paths are distinct code, and FR-14 requires both to pass.
- Some blockers are outside Brighter: a cloud-only service, an emulator that cannot model a feature, an upstream client bug.
- The build must not depend on the state of an external issue tracker.
- `Deferred` is the easiest way to close a task. A rule that does not say when deferral is allowed will be used for gaps that were simply not finished.

## Decision

**The checked-in conformance ledger is the single source of truth for whether each gateway configuration conforms to each canonical behaviour, and the generator turns every cell that is not `Pass` or `Fixed` into a linked deferral marker on the generated test.**

Master stays green because a non-conforming test is skipped with a marker that names its tracking issue. CI cross-checks the markers in the generated tree against the ledger, so neither can drift from the other. A cell may become `Deferred` only when three preconditions hold, and the boundary between fixing inline and deferring is a size and risk judgement that a maintainer signs.

### How master stays green

```mermaid
flowchart LR
    L["ledger cell for configuration x behaviour"] --> G["generator renders the canonical template"]
    G --> Q{"cell value"}
    Q -- "Pass or Fixed" --> R["test runs"]
    Q -- "Unknown" --> S1["Skip: Deferred: #NNNN placeholder"]
    Q -- "Deferred -> #n" --> S2["Skip: Deferred: #n"]
    S1 --> A["CI audit"]
    S2 --> A
    R --> A
    A -- "marker, ledger row, issue link and sign-off agree" --> OK["build passes"]
```

The generator reads the ledger on every run. A test whose cell is `Pass` or `Fixed` runs with no `Skip`. A test whose cell is `Unknown` or `Deferred` carries a deferral marker. Changing a cell and regenerating is the only way a marker appears or disappears, so a fix and the removal of its marker land in the same pull request.

A cell moves through these states:

| # | Situation | Action | Resulting cell |
| --- | --- | --- | --- |
| 1 | A configuration or a behaviour is new | seed the cell | `Unknown` |
| 2 | Both variants pass against a running broker, with no change | record it | `Pass` |
| 3 | A localized gateway fix makes both variants pass | land the fix and the cell change together | `Fixed (#PR or commit)` |
| 4 | The behaviour fails only because the harness cannot observe it | complete the provider hook; this is not deferrable | back to row 2 or 3 |
| 5 | A run timed out, ran out of context or hit an API limit | re-run it; a tool failure is not a result | stays `Unknown` |
| 6 | One variant passes and the other does not | treat as non-conforming; the issue names the lagging variant | per rows 3 or 7 |
| 7 | The failure survives every in-scope remedy, and the blocker is external or beyond the size/risk boundary | record evidence, link the issue, obtain sign-off | `Deferred -> #n (sign-off: @handle)` |

### Where the pieces live

```mermaid
flowchart LR
    subgraph SPEC["specs/0036-universal-transport-conformance-tests"]
        LED["conformance-status.md"]
    end
    subgraph GEN["tools/Paramore.Brighter.Test.Generator"]
        CL["ConformanceLedger"]
        CB["CanonicalBehaviours"]
        MGG["MessagingGatewayGenerator.SetCanonicalSkip"]
    end
    subgraph TP["tests/Paramore.Brighter.{Transport}.Tests"]
        CFG["test-configuration.json, LedgerKey per configuration"]
        OUT["Generated canonical tests"]
    end
    subgraph AUD["tests/Paramore.Brighter.Test.Generator.Tests/ConformanceAudit"]
        SC["GatewaySkipConventionAudit"]
        XC["LedgerSkipCrossCheckAudit"]
    end
    LED --> CL
    CL --> MGG
    CB --> MGG
    CFG --> MGG
    MGG --> OUT
    OUT --> SC
    OUT --> XC
    LED --> XC
```

The ledger sits with the spec that created it. The generator locates it by walking up from its build-output directory, and fails rather than generating an unmarked suite when it cannot find it.

### Key Components

#### The roles, and what each is responsible for

| Role | Type | Responsibilities | Responsibility classifier | Collaborators |
| --- | --- | --- | --- | --- |
| Records conformance | `conformance-status.md` | holds one cell per configuration and behaviour; records the evidence for each `Fixed` and `Deferred` cell | knowing | maintainers, `ConformanceLedger` |
| Reads the ledger | `ConformanceLedger` | parses the matrix; computes the marker for a cell | knowing, doing | `MessagingGatewayGenerator` |
| Maps templates to columns | `CanonicalBehaviours` | knows which template asserts which FR column | knowing | `MessagingGatewayGenerator` |
| Applies the marker | `MessagingGatewayGenerator.SetCanonicalSkip` | sets the `Skip` for each canonical template render | doing | `ConformanceLedger`, `CanonicalBehaviours` |
| Polices the marker form | `GatewaySkipConventionAudit` | fails any messaging-gateway `Skip` that does not match `Deferred: #<n>` | deciding | generated tree |
| Polices agreement | `LedgerSkipCrossCheckAudit` | fails a marker with no `Deferred` row, a `Deferred` cell without an issue link or sign-off, and a placeholder sign-off handle | deciding | ledger, generated tree |
| Confirms the trail is real | maintainer review | confirms the issue is open and the sign-off genuine | deciding | pull request |

The split that matters most is between the audits and the maintainer. The build proves that the in-tree trail is complete and consistent. The maintainer proves that it is true.

#### The ledger

A row is one gateway configuration. Each configuration in `test-configuration.json` declares a `LedgerKey` of the form `Project / Configuration`, such as `AWS.V4 / SqsStandard` or `Kafka / PartitionKey`, and the ledger holds a row with that name. A row per configuration lets the ledger say that SQS Standard passes a behaviour and SNS FIFO does not.

A column is one canonical behaviour: FR-2, FR-4 to FR-9, FR-15, FR-16, FR-17, FR-22 and FR-23. `CanonicalBehaviours.cs` holds the template-to-column map. FR-3 is not a column, because ADR 0066 folds it into a mechanism-agnostic FR-2, and so every column applies to every configuration.

Each cell holds exactly one of these values:

| Value | Meaning |
| --- | --- |
| `Unknown` | not yet resolved; allowed only during a fix phase |
| `Pass` | conforms as generated; both variants green against a running broker |
| `Fixed (#PR or commit)` | conforms after an in-spec gateway fix, linked to the change |
| `Deferred -> #n (sign-off: @handle)` | a linked, maintainer-signed-off gap |

A partial conformance, where one variant passes, is a single `Deferred` cell whose issue names the lagging variant. The ledger never splits a cell by variant, so the vocabulary stays closed and the audit needs no further grammar.

Every targeted transport occupies the ledger, whether or not it declares a configuration. A transport with no configuration yet takes one placeholder row, `{Project} / (not yet declared)`. A placeholder cell may resolve only to `Deferred`, because nothing has generated that could pass. The cleanup gate counts transports, not rows, so a transport with no row fails the gate instead of passing it silently.

#### The deferral marker

```csharp
[Fact(Skip = "Deferred: #4240 — requeue with delay not yet conformant for GCP / Stream (maintainer sign-off)")]
```

The marker names the issue, the behaviour and the ledger row. The generator writes it from the ledger cell. An `Unknown` cell produces the same form with the literal `#NNNN` in place of an issue number.

#### The CI audit

The audit scans in-tree artifacts only: the messaging-gateway templates, the generated tests and the ledger. It fails:

- any messaging-gateway `Skip` that does not match `Deferred: #<n>`;
- any marker without a matching `Deferred` ledger cell, or that disagrees with its cell;
- any `Deferred` cell without an issue link or a `sign-off: @handle`;
- any sign-off whose handle is a placeholder such as `@maintainer`.

The audit does not query the issue tracker. Whether the issue is still open and the sign-off genuine is for maintainer review.

#### The deferral preconditions

A cell may be `Deferred` only when all three conditions hold. A `Deferred` cell without them is a governance violation, not an audited deferral.

1. **Evidence, not inference.** The failure has been reproduced, and its cause read from the actual error or stack trace and recorded in the ledger or decision log. A cause guessed from a test name or a symptom does not qualify.
2. **Implementation attempted.** Every in-scope remedy has been tried and the failure survives. In scope includes completing the provider hooks a behaviour needs to be observable, such as a real dead-letter read or a wired scheduler, as well as a localized gateway fix.
3. **Blocker external, or beyond the boundary.** What remains is a broker, emulator or CI environment that cannot be stood up, a cloud-only service, an upstream client bug, or a fix that needs a new subsystem or a runtime API change (C-1).

A failed tool run and unfinished in-scope work are not deferral grounds. Both leave the cell `Unknown` and the task open.

#### The fix-to-conform boundary

A localized, low-risk gateway change of the shape the per-transport DLQ ADRs established is fixed inline and recorded `Fixed`. Examples are a lazy DLQ or invalid-message producer, forwarding the scheduler to a consumer, or stamping the metadata set under the transport's own keys. A change that needs a new subsystem, a public runtime API change beyond the generated providers, or a cross-cutting redesign is deferred. A maintainer judges the boundary and signs the `Deferred` cell.

### Technology Choices

#### Why generate everywhere with markers, rather than hold templates back

A template that is held back is not exercised. The broken `with_delay` template survived undetected for exactly that reason. Generating every canonical template from its first merge runs it against real brokers at once, and the marker keeps master green without hiding the gap.

#### Why a ledger and a marker, cross-checked

A ledger alone leaves the gap invisible to a reader of the test tree. A marker alone gives no single coverage view and no sign-off record beyond a string. Together, and checked against each other, they give both views, and neither can drift.

#### Why the generator writes the marker

Generated files are overwritten on every regenerate, so a hand-written `Skip` would not survive. Deriving the marker from the ledger also means a cell change is the only edit needed, and the audit compares two artifacts that one rule produced.

#### Why one tracking issue may carry many deferred cells

The ledger records each cell's cause and evidence. A separate issue per cell would repeat that record and spread one piece of work across many tickets. A `Deferred` cell must link an issue that tracks the work, and one umbrella issue may serve many cells.

#### Why the build does not query the issue tracker

A build that depends on tracker state breaks when the tracker changes. The audit enforces what the repository can prove, and maintainer review covers the rest.

### Implementation Approach

The initial rollout ran in this order. Each stage merged to a green master.

1. **Seed the ledger.** Every targeted configuration and behaviour starts `Unknown`. The seeded ledger is the work list and the cleanup gate.
2. **Land the canonical templates.** Apply step A of ADR 0066, then merge the templates. They generate for every configuration at once, each unproven cell carrying a marker.
3. **Stage (i) — prove the reference.** Run the suite against Kafka, whose hand-written suite already conformed, to prove the templates and the provider interface end to end.
4. **Stage (ii) — the DLQ-ADR transports.** AWS, AWS.V4, Redis, MSSQL, PostgreSQL and RocketMQ, which have per-transport DLQ ADRs, and RMQ.Async, which dead-letters natively through a dead-letter exchange. Each non-conforming cell is fixed inline or deferred under the preconditions.
5. **Stage (iii) — the known-gap transports.** GCP first, then the transports with no generator wiring: AzureServiceBus, MQTT and RMQ.Sync. Each onboarding adds a `test-configuration.json`, a provider for both variants and CI infrastructure. An onboarding that cannot finish keeps a signed-off `Deferred` placeholder row and stays in the target set.
6. **Cleanup.** Only when no cell is `Unknown`, merge step C of ADR 0066.
7. **Enforce in CI.** The audit runs on every pull request.

A transport that joins later follows the same path: add its configurations with their `LedgerKey` values, replace its placeholder row with one `Unknown` row per configuration, generate, and resolve each cell through the state table above. [The new-transport guide](../guides/transport-conformance-new-transport.md) gives the steps.

## Consequences

### Positive

- Master stays green at every merge, and every skipped canonical test has a cause, an owner and a tracking issue.
- Templates are exercised against real brokers from their first merge, so a defective template surfaces at once.
- AC-13's "no silent skip and no unaudited deferral" is enforced by CI, not by convention.
- The ledger gives one per-configuration view of conformance and doubles as the cleanup gate.
- A new transport cannot drop out of the target set by declaring nothing, because its placeholder row holds its place.

### Negative

- Many markers are visible on master during a fix phase. The suite then looks like normalized red, and only the ledger shows the difference, which raises the cost of letting the ledger drift.
- The ledger, the marker and the audits are machinery to build and maintain.
- The size/risk boundary is a judgement, and a reviewer can contest it per cell.
- A native-dead-letter or cloud-only transport may carry `Deferred` cells for a long time, and "universal" is then partly promissory for that transport.

### Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| Deferrals grow until "universal" is hollow | every deferral is a signed, linked ledger cell, so growth is visible and the sign-off is where it is challenged |
| A transport needs infrastructure that CI cannot run | `Pass` requires a real run; a transport that cannot run takes a signed-off `Deferred` cell, not a skip |
| The cleanup waits forever on stragglers | the ledger names every `Unknown` cell, and a straggler can become a signed-off deferral without hiding the gap |
| A cell is set `Deferred` because a task was not finished | the deferral preconditions, and maintainer review of the evidence |
| Templates and gateways drift during a long fix phase | the provider interface is compiled against every provider, and the suite re-runs per transport as templates settle |

## Alternatives Considered

**1. Retire the gates first, then fix the fallout.** **Rejected because** it ungates the four legacy templates onto every configuration. Master then carries known-failing old tests, and only a bare `Skip` or a rushed fix to code about to be deleted can green it. The adopted approach also skips tests for a while, but it skips canonical tests that are being adopted, each one owned and audited, and it never ungates a legacy test.

**2. Prove Kafka, then land every remaining fix and the cleanup in one merge.** **Rejected because** one unreviewable merge cannot be bisected, and one regression anywhere blocks the whole rollout.

**3. Ledger only, with no marker in the test tree.** **Rejected because** a reader of the suite cannot tell a passing test from a deferred one, and CI has nothing in the tree to check.

**4. Marker only, with no ledger.** **Rejected because** there is no coverage view, no sign-off record beyond a string, and nothing to cross-check the marker against.

**5. Hand-written markers in each generated test.** **Rejected because** the generator overwrites generated files, and a second source for the marker would drift from the ledger.

**6. One follow-up issue per deferred cell.** **Rejected because** it repeats what the ledger already records and fragments one piece of work across many tickets.

**7. Fix every transport inline and forbid deferral.** **Rejected because** some gaps, such as an upstream client bug or a runtime API change that C-1 forbids, belong in follow-up work, and the spec would have no bound.

**8. Defer every gateway fix.** **Rejected because** conformance would be almost wholly promissory at merge, which defeats the purpose of proving the obligations.

## References

- Requirements: [specs/0036-universal-transport-conformance-tests/requirements.md](../../specs/0036-universal-transport-conformance-tests/requirements.md)
- Ledger: [specs/0036-universal-transport-conformance-tests/conformance-status.md](../../specs/0036-universal-transport-conformance-tests/conformance-status.md)
- Decision log: [specs/0036-universal-transport-conformance-tests/decision-log.md](../../specs/0036-universal-transport-conformance-tests/decision-log.md)
- Guides: [getting started](../guides/transport-conformance-getting-started.md), [adding a transport](../guides/transport-conformance-new-transport.md), [adding a behaviour](../guides/transport-conformance-new-behaviour.md)
- Related ADRs:
  - [0066-conformance-test-provider-and-ungating](0066-conformance-test-provider-and-ungating.md) — sibling. The provider interface and the retirement of the capability gates.
  - [0037-add-messaging-gateway-generated-test](0037-add-messaging-gateway-generated-test.md) — created the generator and `MessagingGatewayConfiguration`.
  - [0077-delivery-count-contract](0077-delivery-count-contract.md) — moves FR-23 cells and changes the redelivery-arm oracle under this ADR's governance.
  - `0047-message-rejection-routing-strategy` — the `Reject` fallback ladder and origin-metadata contract that the reject cells measure.
  - Per-transport DLQ ADRs, the model for an inline `Fixed` change: `0038-aws-sqs-dlq-direct-send`, `0039-redis-dlq-brighter-managed`, `0040-mssql-dlq-brighter-managed`, `0041-postgres-dlq-brighter-managed`, `0042-rocketmq-dlq-brighter-managed`, `0043-mqtt-dlq-brighter-managed`, `0046-kafka-dlq-producer-for-requeue`.
  - `0037-universal-scheduler-delay`, `0039-transport-scheduler-wiring`, `0045-provide-dlq-where-missing` — the runtime mechanisms that in-spec fixes wire up.
