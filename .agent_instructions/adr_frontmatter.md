# ADR Frontmatter Conventions

<!-- crave:begin about -->
This document defines the YAML frontmatter that every Architecture Decision Record (ADR) in
`docs/adr/` carries. It is the source of truth for the `read_adr_metadata` and
`write_adr_metadata` skills, for `/spec:design` and `/adr`, and for the generated index.
<!-- crave:end about -->

## Why frontmatter

<!-- crave:begin why -->
Agents (and people) need to find prior ADRs relevant to a new design without reading every ADR in
full. Grepping whole ADR bodies is expensive in tokens and pollutes context, especially with
superseded decisions. A small, structured metadata block at the top of each ADR lets a reader scan
`title`, `summary` and `tags` cheaply and decide which ADRs are worth opening.
<!-- crave:end why -->

See ADR *"Add Frontmatter to ADRs"* for the decision record behind this convention.

## Schema

<!-- crave:begin schema -->
Frontmatter is a YAML block delimited by `---` fences, placed at the very top of the file, before
the `# N. Title` heading:

```yaml
---
id: 0007-retry-failed-requests
title: "Retry Failed Requests"
status: Accepted
author:
  - "A. Contributor"
created: 2026-01-15
summary: "Retries a failed request up to a configured limit with exponential backoff, and surfaces the last failure to the caller once the limit is reached."
tags:
  - "resilience"
  - "retry"
---

# 7. Retry Failed Requests

Date: 2026-01-15
...
```
<!-- crave:end schema -->

## Field reference

<!-- crave:begin field-reference -->
| Field     | Required | Type            | Notes |
|-----------|----------|-----------------|-------|
| `id`      | yes      | string          | **Stable identity = the filename stem** (name without `.md`), e.g. `0007-retry-failed-requests`. This is the unique key; see *Identity and numbering* below. |
| `title`   | yes      | string (quoted) | The ADR title. Use the H1 title text, without the leading `N.` number. |
| `status`  | yes      | enum            | One of `Proposed`, `Accepted`, `Deprecated`, `Superseded`. Mirrors the body `## Status`. See *Status* below. |
| `author`  | yes      | list of strings | Always list form, even for one author: `- "Name"`. Where no author is recorded, use the default author below. |
| `created` | yes      | date (ISO 8601) | `YYYY-MM-DD`. For existing ADRs use the body `Date:` line. |
| `summary` | yes      | string (quoted) | One or two sentences saying *what was decided*, not just the topic. An agent reads this to decide whether to open the full ADR. |
| `tags`    | yes      | list of strings | 1–4 topic tags drawn from the controlled vocabulary below. |
<!-- crave:end field-reference -->

**Default author:** `- "Brighter Team"`, where no author is recorded.

## Identity and numbering

<!-- crave:begin identity -->
The ADR **number is an ordering hint, not an identity.** Each branch picks `max+1` without locking,
so parallel branches can collide. Do **not** renumber: inbound references make renumbering costly.

- The **identity is the `id` field = the filename stem** (number + slug), which is unique.
- Tooling (`read_adr_metadata`, the generated index) keys off `id`, never the bare number.
- New ADRs take `max+1` as a number. A collision with a concurrent branch is acceptable.

When you refer to an ADR in prose or in `Related ADRs`, prefer the filename stem over the bare
number where ambiguity is possible.
<!-- crave:end identity -->

In Brighter, numbers were historically allocated this way, so several (37, 38, 39, 53, 57, …) are
shared by more than one ADR. The inbound references (inter-ADR links, `release_notes.md`,
`CONTRIBUTING.md`, `specs/`) are why we do not renumber.

## Status

<!-- crave:begin status -->
Canonical values (Nygard's vocabulary):

- **Proposed**: drafted, not yet approved. New ADRs start here (set by `/spec:design` or `/adr`).
- **Accepted**: approved and in force. `/adr:accept`, run when `/spec:approve design` approves a
  design, flips `Proposed` to `Accepted` in both the frontmatter `status` and the body `## Status`.
- **Deprecated**: no longer in force, and *not* replaced by a specific ADR.
- **Superseded**: replaced by a *specific* later ADR. Set the older ADR's `status` to `Superseded`
  and add a `Superseded by` reference to the ADR that replaces it.

`read_adr_metadata` skips `Deprecated` and `Superseded` ADRs by default when surfacing prior art.
A later ADR that supersedes only a *section* of an older one leaves the older one `Accepted`; say so
in prose instead.
<!-- crave:end status -->

### Backfill status normalization

The legacy ADR bodies use inconsistent status prose. Backfill normalizes to the canonical values in
**both** the frontmatter `status` **and** the body `## Status` line (this is an intentional cleanup):

| Body text (legacy)                                                  | Canonical `status` |
|---------------------------------------------------------------------|--------------------|
| `Accepted`, `Adopted`, `Approved`, `Modified`, `Accepted. Amended …`| `Accepted`         |
| `Proposed`, `Proposal`, `Draft`, `Proposed (Draft PR …)`            | `Proposed`         |
| `Retired`                                                           | `Deprecated`       |
| An ADR explicitly replaced by a *specific* later ADR                | `Superseded`       |

Normalization rules:
- Where a status line carries extra information (e.g. `Accepted. Amended 2026-02-17 to add Transport
  Nack (see Decision §6).`), normalize the status **word** to the canonical value but preserve the
  amendment sentence in the body (move it below the status line if needed — do not lose it).
- **Partial** supersession (a later ADR supersedes only a *section* of an older one, e.g. ADR 0057
  supersedes `0053 §7`) does **not** change the older ADR's status — it stays `Accepted`; note the
  partial supersession in prose instead.
- Do **not** guess. Only assign `Superseded` when a specific replacing ADR exists; only assign
  `Deprecated` for a genuinely retired decision. Flag anything unclear for human confirmation.

## Tag taxonomy (controlled vocabulary)

<!-- crave:begin tag-rules -->
Tags are lowercase kebab-case, quoted, 1–4 per ADR, drawn from this controlled vocabulary: Crave's
core tags below, and this project's own tags after them. Prefer the most specific tags that apply.
If no tag fits, propose an addition to the project's list rather than inventing an ad-hoc tag.

List tags as lines of backticked tags separated by commas, under a bold group name.
`/adr:regenerate-index` and `write_adr_metadata` check every ADR's tags against these lines with
`dotnet run .agents/crave/scripts/adr/adr_tags.cs`.
<!-- crave:end tag-rules -->

<!-- crave:begin tag-core -->
**Architecture & API**
`architecture`, `api-design`, `configuration`, `cqrs`, `di`, `lifetime`, `pipeline`

**Reliability & error handling**
`resilience`, `retry`, `circuit-breaker`, `error-handling`

**Concurrency & performance**
`concurrency`, `async`, `performance`, `memory`

**Observability**
`observability`, `otel`, `metrics`, `logging`, `tracing`

**Data & security**
`serialization`, `security`

**Process & tooling**
`meta`, `testing`
<!-- crave:end tag-core -->

Brighter's own tags, beyond the core list:

**Architecture & API**
`mediator`, `middleware`, `aop`, `dsl`, `specification-pattern`, `reactive`, `workflow`

**Messaging**
`messaging`, `message-pump`, `message-mapping`, `cloudevents`, `claim-check`, `bulk-messaging`,
`publish`, `dispatcher`, `scheduling`, `request-context`, `request-validation`

**Reliability & error handling**
`dead-letter-queue`, `message-rejection`

**Storage & boxes**
`outbox`, `inbox`, `box`, `archive`, `provisioning`, `migration`, `locking`, `multi-tenancy`

**Concurrency & IO**
`reactor`, `proactor`

**Transports & infrastructure**
`transports`, `aws`, `gcp`, `sqs`, `sns`, `dynamo`, `rabbitmq`, `kafka`, `redis`, `mssql`,
`postgres`, `sqlite`, `rocketmq`, `mqtt`, `tls`

**Process & tooling**
`test-generation`, `roslyn-analyzers`

## Skills

<!-- crave:begin skills -->
- **`read_adr_metadata`** extracts frontmatter blocks cheaply and returns matching ADRs (`id`,
  `title`, `summary` and path), filtered by tag and status. `/spec:design` uses it to find prior
  art before drafting a new ADR.
- **`write_adr_metadata`** adds or updates a file's frontmatter and enforces the status rules (new
  is `Proposed`; supersession sets the old ADR to `Superseded`). It is idempotent.
<!-- crave:end skills -->

## Derived index

<!-- crave:begin derived-index -->
`docs/adr/index.md` is a table generated *from* the frontmatter (id, title, status, tags,
summary). It is a derived cache: never hand-edit it. The generated file carries a `DO NOT EDIT`
banner.

**Regenerate it after adding an ADR or changing any frontmatter** (status, tags, summary, title).
`/adr` and `/spec:approve` regenerate it through `/adr:regenerate-index`; by hand, run:

```bash
awk -f .claude/commands/adr/generate_adr_index.awk docs/adr/[0-9]*.md > docs/adr/index.md
```

The generator reads only the frontmatter block of each ADR, keys rows off `id`, and orders by
filename. It is deterministic: rerunning it with no ADR changes produces no diff, so a dirty
`index.md` after regeneration means an ADR's frontmatter actually changed.
<!-- crave:end derived-index -->
