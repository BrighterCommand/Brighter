# Bugfix: MessageBody constructors change the caller's ContentType, so a shared instance races with readers

**Linked Issue**: #4840
**Status**: Verified

## Symptom
**What happens:** Every `MessageBody` constructor sets `CharSet` on the `ContentType` the caller passes in. Some callers reuse one `ContentType` for every message. When one thread builds a body with that shared instance while another thread formats it, the reader sometimes throws:

```
System.InvalidOperationException: Collection was modified; enumeration operation may not execute.
   at System.Collections.Hashtable.HashtableEnumerator.MoveNext()
   at System.Net.Mime.ContentType.Encode(...)
   at System.Net.Mime.ContentType.ToString()
   at Paramore.Brighter.MessageBody.GetHashCode()
```

Publishing concurrently through the JustSaying and MassTransit mappers or transforms crashes intermittently.

**What should happen:** Building a `MessageBody` should not write to the caller's `ContentType`. Building bodies and formatting their content types on different threads should never throw.

**How to reproduce:** The guest is at `~/.cache/pawprint-brighter/transport/guest/Program.cs` (outside the repo).
- `contenttype-hash` (lines 387-406): build 3 bodies with one shared `new ContentType("application/json")`. On a second thread, build more bodies with the same instance while the first thread calls `GetHashCode()` on the bodies already built. Under PawPrint this fails on 24 of seeds 0–59.
- `contenttype-shared` (364-382): a writer builds bodies while a reader calls `shared.ToString()`.
- `contenttype-stress` (429-447): CoreCLR loop of 2,000,000 iterations; 4,808–9,457 reader exceptions per run.
- `contenttype-hash-stress` (408-426): about 81 exceptions per 1,000,000.

## Suspected Location
**Where the write happens:** `src/Paramore.Brighter/MessageBody.cs`
- `:126` — `MessageBody(string?, ContentType?, CharacterEncoding)`. Calls `SetCharacterEncoding` at `:130` (`NETSTANDARD2_0`) and `:133` (other targets).
- `:164` — `MessageBody(byte[]?, ContentType?, CharacterEncoding)`. Calls it at `:168` and `:171`.
- `:191` — `MessageBody(in ReadOnlyMemory<byte>, ...)`. Calls it at `:195` and `:198`.
- In all three, both `#if` branches first do `ContentType = contentType ?? new ContentType(...)` (`:129/:132`, `:167/:170`, `:194/:197`). The branches differ only in the default media type literal (`"application/json"` vs `MediaTypeNames.Application.Json`). Either way, the body's `ContentType` is the caller's object, not a copy.
- `:292-297` — `SetCharacterEncoding`. `:296` does `contentType.CharSet = characterEncodingString;` with no check for whether the value is already the same.
- `:82` — `public ContentType? ContentType { get; set; }`. Keeps the reference.

**Shared `ContentType` instances passed into `MessageBody` again and again:**
- `src/Paramore.Brighter.Transformers.JustSaying/JustSayingMessageMapper.cs:29`: `private static readonly ContentType s_justSaying`. It goes to both the header and the body: `:75`/`:88` and `:108`/`:121`.
- `src/Paramore.Brighter.Transformers.MassTransit/MassTransitTransform.cs:43`: `private static readonly ContentType s_massTransitContentType`. Assigned to the header at `:124` and passed to the body at `:125`.
- `src/Paramore.Brighter.Transformers.MassTransit/MassTransitMessageMapper.cs:49`: `public static ContentType MassTransitContentType { get; }`. It is static on a generic class, so there is one instance per closed `TMessage`. Used for the header at `:98` and the body at `:114`.
- Callers that pass the header's own instance into the body (header and body then share it):
  - `src/Paramore.Brighter.Transformers.JustSaying/JustSayingCompressionTransform.cs:64`
  - `src/Paramore.Brighter.MessagingGateway.Kafka/KafkaMessageCreator.cs:147`
  - `src/Paramore.Brighter.MessagingGateway.RocketMQ/RocketMessageConsumer.cs:393`

**Readers that format a possibly shared instance** (`ContentType.ToString()` enumerates the parameter table):
- `src/Paramore.Brighter/MessageBody.cs:263`: `GetHashCode` → `hash.Add(ContentType?.ToString())`
- `src/Paramore.Brighter/MessageHeader.cs:484-487`: `CopyForDelivery` → `new ContentType(ContentType.ToString())`
- `src/Paramore.Brighter/Message.cs:172-175`: `Message.CopyForDelivery` → `new ContentType(Body.ContentType.ToString())`
- `src/Paramore.Brighter/RelationDatabaseOutbox.cs:1660`: outbox Add → `message.Header.ContentType.ToString()`
- `src/Paramore.Brighter.MessagingGateway.AWSSQS/SnsMessagePublisher.cs:92,101,125` (same pattern in the `AWSSQS.V4` variant)
- `src/Paramore.Brighter.MessagingGateway.RMQ.Async/RmqMessagePublisher.cs:115-116`
- `src/Paramore.Brighter.MessagingGateway.RMQ.Sync/RmqMessagePublisher.cs:104`

## Root-Cause Hypothesis
`MessageBody` keeps the caller's `ContentType` by reference and always writes `CharSet` to it (`MessageBody.cs:296`). On `System.Net.Mime.ContentType`, setting `CharSet` writes into the internal parameter table even when the value doesn't change, which bumps the table's version. Any thread that is part-way through `ContentType.ToString()` / `Encode` on the same instance then gets `InvalidOperationException: Collection was modified`.

The static instances in the JustSaying and MassTransit mappers/transforms are shared across every message, so concurrent publishes give one thread writing (body construction) and another reading (`GetHashCode`, `CopyForDelivery`, outbox Add, the publishers).

This hypothesis is wrong if any of these hold:
- setting `CharSet` to the value it already has does not change the table's version, or
- bodies built from a shared instance do not end up holding that same reference, or
- the guest scenarios still fail once `MessageBody` stops writing to its argument.

**Suggested fix from the issue — UNVERIFIED, to be proven or refuted in /bugfix:confirm:** copy the `ContentType` before setting `CharSet`, so `MessageBody` never changes its argument. Separately, consider not sharing static `ContentType` instances in the mappers.

**Risks for confirm to check before scoping a fix:**
1. **The header may depend on this side effect.** The JustSaying and MassTransit mappers give the same static instance to the `MessageHeader` and the `MessageBody`. Today the header's content type only gets `charset=utf-8` because building the body changes the shared object (and after the first message, the static keeps it for good). If `MessageBody` copies instead, the header (and so SNS/RMQ/outbox wire values) would lose `charset`. The same applies to the Kafka (`:147`), RocketMQ (`:393`) and JustSaying compression (`:64`) callers.
2. **Tests may depend on it.** Mapper tests pass the shared static to both header and body: `tests/Paramore.Brighter.Transforms.Adaptors.Tests/MassTransit/MassTransitMessageMapperTest.cs:91,98,149,156`. Their equality assertions may only hold because of the side effect. Many Core tests assert `charset=utf-8` on header or body content types (for example `tests/Paramore.Brighter.Core.Tests/Compression/*`, `CloudEvents/When_a_message_uses_cloud_events.cs:115,367`); each needs checking for whether the charset comes from the header's own construction or from a body sharing the instance. No test asserting reference identity (`Assert.Same` / `ReferenceEquals`) on `ContentType` was found.
3. **`MessageHeader` itself does not write `CharSet`.** It stores the caller's reference (`MessageHeader.cs:446`, property setter `:184`), and `MessageHeader.Copy()` passes `ContentType` by reference (`:471`). Only `CopyForDelivery` (`:487`) copies. Recorded only; not in scope.
4. **Where a regression test would go:** `tests/Paramore.Brighter.Core.Tests/MessageBodyTests/` already holds four MessageBody tests in `When_..._Should_...` form.

## Confirmed Root Cause
**CONFIRMED.** All three `MessageBody` constructors store the caller's `ContentType` by reference (`src/Paramore.Brighter/MessageBody.cs:129/132`, `:167/170`, `:194/197`) and then call `SetCharacterEncoding` (`:130/133`, `:168/171`, `:195/198`), which runs `contentType.CharSet = ...` with no equality check (`:296`). On `System.Net.Mime.ContentType` that setter writes the parameter `Hashtable` even when the value is unchanged. The write bumps the table's version and sets `IsChanged = true`, so:
1. it breaks any enumeration of the table already in progress on another thread ("Collection was modified"), and
2. it makes the next `ToString()` skip its cached string and walk the table again (`Encode`).

Every body built from a shared instance therefore races with every reader that formats that instance. The JustSaying and MassTransit statics share one instance across all messages. Only `CharacterEncoding.Raw` skips the write (`Extensions/CharacterEncodingExtensions.cs:42-50` returns null).

## Evidence
- [x] **Code-trace**
  - Shared statics: `JustSayingMessageMapper.cs:29` goes to the header (`:75`/`:108`) and the body (`:88`/`:121`); `MassTransitMessageMapper.cs:49` (`:98`/`:114`); `MassTransitTransform.cs:43` (`:124`/`:125`).
  - Write: `MessageBody.cs:296`. Reference kept: `MessageBody.cs:82`.
  - Readers: `MessageBody.GetHashCode` `:263`, `MessageBody.Equals` `:231` and `MessageHeader.Equals` `:528` (both through `ContentType.Equals`, which compares `ToString()`), `MessageHeader.CopyForDelivery` `:487`, `Message.CopyForDelivery` `:174`, `RelationDatabaseOutbox.cs:1660`, `SnsMessagePublisher.cs:92,101,125`, RMQ publishers.
- [x] **Red repro (deterministic, no threads).** A probe against core `Paramore.Brighter` built for net10.0 into the scratchpad, running on .NET 10.0.16:
  - `var shared = new ContentType("application/json"); var body = new MessageBody("x", shared);`
    - Before: `shared` is `application/json` and `CharSet` is null.
    - After: `shared` is `application/json; charset=utf-8` and `ReferenceEquals(body.ContentType, shared)` is true.
    - These assertions fail today: `Assert.Equal("application/json", shared.ToString())`, `Assert.Null(shared.CharSet)` and `Assert.NotSame(shared, body.ContentType)`.
    - This must stay true: `body.ContentType.CharSet == "utf-8"`.
  - Same-value write:
    - `var ct = new ContentType("application/json; charset=utf-8"); _ = ct.ToString();` leaves `IsChanged` false.
    - Then `var e = ct.Parameters.GetEnumerator(); e.MoveNext(); new MessageBody("{}", ct);`, and the next `e.MoveNext()` throws `InvalidOperationException: Collection was modified`.
- [x] **Stress run** (2 s, one writer thread and one reader thread). Today: 886,031 exceptions with a `shared.ToString()` reader and 914,631 with a `MessageBody.GetHashCode()` reader. With the clone simulated (`new MessageBody("{}", new ContentType(ct.ToString()))`), both readers give 0.
- [x] **PawPrint guest** `~/.cache/pawprint-brighter/transport/guest/Program.cs:364-447`: the scenarios match this mechanism exactly.
- Falsification checks from the triage: none of them hold. A same-value set does bump the table's version, the body does keep the same reference, and with cloning the race goes to 0.

**Suggested-fix assessment: PARTIAL.** Cloning before setting `CharSet` fixes the race. `new ContentType(ct.ToString())` works on every target and is already used in this assembly (`Message.cs:174`, `MessageHeader.cs:487`, `CloudEventsTransformer.cs:205`). But the clone is **not behaviour-neutral**: some callers rely on the side effect to put `charset=utf-8` on their **header** (see Scope Notes). "Stop sharing statics" alone would not fix it, because `MessageBody` would still mutate whatever it is given.

## Scope Notes
**Callers that give the header and the body the same instance, so the header gets `charset` today only through the side effect.** With a clone, the header keeps the caller's original value:

| Site | Header after a clone | Existing tests that go red |
|---|---|---|
| `Transformers.JustSaying/JustSayingMessageMapper.cs:75/88, :108/121` | `application/json` (SNS ContentType, CloudEvents datacontenttype and the outbox column lose `charset`) | none |
| `Transformers.MassTransit/MassTransitMessageMapper.cs:98/114`, `MassTransitTransform.cs:124/125` | `application/vnd.masstransit+json` | none |
| `Transformers.JustSaying/JustSayingCompressionTransform.cs:64` (receive) | the received value | none |
| `MessagingGateway.Kafka/KafkaMessageCreator.cs:136/147` (receive) | the received value | none (assertions compare MediaType only) |
| `MessagingGateway.RocketMQ/RocketMessageConsumer.cs:393` (receive) | the received value | none (`RocketMqMessageAssertion.cs:40-44` compares MediaType only and comments on this side effect) |
| **`Transforms/Transformers/CompressPayloadTransformer.cs` `Unwrap` `:236-243`, `UnwrapAsync` `:163-170`** | the original content type from the Bag, **without** `charset` | **6 Core tests:** `Compression/When_decompressing_a_large_payload_in_a_message.cs:51-52, :92-94, :134-136` and `..._async.cs:54, :93, :132` assert `application/json; charset=utf-8` on `msg.Header.ContentType` |
| **`MessagingGateway.AWSSQS/SqsMessageCreator.cs:89/100/115`, `AWSSQS.V4/SqsMessageCreator.cs:86/97/113`** (receive) | `text/plain` | **AWS integration tests (LocalStack):** `AWS.Tests/AwsMessageAssertion.cs:46` and `AWS.V4.Tests/AwsMessageAssertion.cs:46` hard-code `text/plain; charset=utf-8`; the assertion is used about 64 times per project |
| `Outbox.DynamoDB/MessageItem.cs:274/303/321/326` (and V4) | the read-back header loses `charset` | none (`Assert.StartsWith`) |

**Other findings (not #4840, reported only):**
- `Outbox.MongoDb/OutboxMessage.cs:326` sets `CharSet = nameof(characterEncoding)`, which is the literal `"characterEncoding"`. It is a separate bug, and `MessageBody` hides it except for Raw.
- `CompressPayloadTransformer.cs:123,125` and `NContentTypeConverter.cs:81` write only to instances they have just created, so they are not this defect.
- `MessageBody.ContentType` has a public setter (`:82`), but nothing in `src/` writes through `Body.ContentType` after construction.
- Other failure modes from the same cause:
  - `Equals` or `GetHashCode` on any `MessageBody` or `MessageHeader` holding a shared instance can throw.
  - The first concurrent use of a fresh static makes concurrent `Hashtable` inserts (at most once per process).
  - A reader racing that first insert can briefly see the value without `charset`.

**Scope decision (approved at the Confirm gate, 2026-12-13): "Copy + fix Unwrap"**
1. `MessageBody` copies the caller's `ContentType` before setting `CharSet`, and never writes to or keeps the caller's object. (Superseded at Verify: the body keeps the caller's object when no charset write is needed; see Fix.)
2. `CompressPayloadTransformer.Unwrap` / `UnwrapAsync` set `message.Header.ContentType` from the body's content type, so the header keeps `charset`. The 6 compression tests stay unchanged and green.
3. `AWS.Tests/AwsMessageAssertion.cs:46` and `AWS.V4.Tests/AwsMessageAssertion.cs:46` change to expect `text/plain` without `charset` on SQS receive. `SqsMessageCreator` does not change.
4. Out of scope: JustSaying, MassTransit, Kafka, RocketMQ and DynamoDB header values (they now keep the caller's original value, and no test depends on them), un-sharing the mapper statics, and the MongoDb `nameof(characterEncoding)` bug.

## Regression Test
- `tests/Paramore.Brighter.Core.Tests/MessageBodyTests/When_constructing_a_MessageBody_with_a_callers_ContentType_should_not_modify_it.cs` is a theory over the `string`, `byte[]` and `ReadOnlyMemory<byte>` constructors.
  - It asserts that the caller's `ContentType` stays `application/json` and that `body.ContentType` is `application/json; charset=utf-8`.
  - Before the fix, all 3 cases failed on net10.0 with `Expected: "application/json"` / `Actual: "application/json; charset=utf-8"`.
  - The test was approved at the test-first gate on 2026-12-13.
- The header after decompression is already pinned by the existing `Compression/When_decompressing_a_large_payload_in_a_message.cs` and `..._async.cs`, 6 tests in all. They must stay unchanged and green.

## Fix
**Final design: copy only on change.** The user approved it at Verify on 2026-12-13, after two earlier designs proved insufficient (below).

- `src/Paramore.Brighter/MessageBody.cs`
  - Each of the three constructors (both `#if` branches) stores `WithCharacterEncoding(contentType, defaultMediaType, characterEncoding)`, which replaces the old `SetCharacterEncoding`.
  - `WithCharacterEncoding` returns the caller's instance unchanged when no charset write is needed: the encoding is `Raw`, or the caller's `CharSet` already equals the target, compared case-insensitively.
  - Otherwise it builds its own instance (a copy of the caller's via `new ContentType(contentType.ToString())`, or the default media type when the caller passes null) and sets `CharSet` on that. It never writes to an instance it did not create.
  - The default `ContentType` used when the caller passes null is unchanged.
- `src/Paramore.Brighter/Transforms/Transformers/CompressPayloadTransformer.cs`
  - `Unwrap` and `UnwrapAsync` set `message.Header.ContentType = message.Body.ContentType!`, so the decompressed header still carries `charset`.
  - The `Wrap` paths are unchanged. They use `CharacterEncoding.Raw`, which never writes `CharSet`.
- `tests/Paramore.Brighter.AWS.Tests/AwsMessageAssertion.cs` and `tests/Paramore.Brighter.AWS.V4.Tests/AwsMessageAssertion.cs`
  - They assert `expected.Header.ContentType` (`text/plain` from `DefaultMessageBuilder`) instead of the hard-coded `text/plain; charset=utf-8`.
  - The doc comments that credited the transport with adding `charset` are removed, along with the unused `using System.Net.Mime;`.

**Why not always copy.** `new ContentType(ct.ToString())` is not a faithful copy.
- `ContentType.ToString()` re-encodes its parameters from a `Hashtable` keyed with `OrdinalIgnoreCase`. .NET Core randomises that string hashing per process, so with several parameters the order depends on the process and on insertion order.
- A probe ran 40 processes per TFM with `application/json; charset=utf-8; profile=orders`. The copy printed differently from the original in 4 of 40 runs on net9.0 and 8 of 40 on net10.0.
- So always-copy made the existing `MessageSerialisation/When_serializing_a_message_with_a_custom_content_type_converter_should_preserve_its_persisted_format.cs:56` flaky. It failed on net9.0 in the full run, with or without the same-value guard.
- With copy-only-on-change, the body keeps the caller's instance there: 40 of 40 runs match on both TFMs.
- `MessageHeader.CopyForDelivery` and `Message.CopyForDelivery` already used this same copy before this fix, so they have the same order instability. That is out of scope.

**Why the race is still fixed.**
- The caller's object is never written.
- Shared instances without a charset (the JustSaying and MassTransit statics, and the guest scenarios) always take the copy path.
- Shared instances that already carry the charset are only read, and concurrent readers of an unwritten `ContentType` are safe.

**Targeted results:**
- MessageSerialisation, MessageBodyTests and Compression pass 198 of 198 on net9.0 and net10.0.
- With the `Unwrap` change reverted, exactly the 6 predicted `*UncompressLargePayloadTests` fail.
- Core builds for every TFM, including netstandard2.0, with 0 warnings. The AWS and AWS.V4 test projects compile; their LocalStack tests were not run.

## Adversarial review (PR #4854, 2026-12-18)
Gemini 4 Neon and Gemini 4 Carbon reviewed the PR independently. The user approved these changes:
- **Case-sensitive charset check.** `charset=UTF-8` missed the keep-instance path and was copied, so the parameter order could change. A probe with `application/json; charset=UTF-8; profile=orders` found the caller's and the body's content types unequal in 14 of 30 net10.0 processes. The check is now `OrdinalIgnoreCase`.
- **Two reads of `CharSet`.** `CopyIfCharSetWouldChange` and `SetCharacterEncoding` each read the caller's `CharSet`. A caller changing it between the reads made the body write to the caller's object (Neon: 588 of 20,000). The single `WithCharacterEncoding` reads it once and writes only to its own instance.
- **Test coverage of the keep-instance path.** Added `MessageBodyTests/When_constructing_a_MessageBody_with_a_callers_ContentType_that_has_the_charset_should_leave_it_unwritten.cs`: a theory over the 3 constructors × `utf-8` / `UTF-8`. It opens a `Parameters` enumerator before construction and asserts `MoveNext()` does not throw and the body's content type is unchanged. Against master all 6 fail with `Collection was modified`, a deterministic repro of the original bug. Against the previous branch commit the 3 `UTF-8` cases failed.
- The `Payload` const became `PAYLOAD` (code_style.md), and the stale `RocketMqMessageAssertion` comment that credited `MessageBody` with adding `charset` was removed.

Rejected as out of scope or pre-existing: the body keeping a reference to the caller's mutable instance (master always did); `Unwrap` sharing one instance between header and body (preserves master); equality between bodies built from different inputs (master had the same `Hashtable` ordering); removing the now-duplicate `AwsMessageAssertion`.
