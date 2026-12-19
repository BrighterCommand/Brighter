# Bugfix: AWS scheduler's static topic and queue lookup caches stay at "not found" and are shared across connections

**Status**: Fixed

## Symptom

Once a routing key's topic or queue lookup fails, the AWS scheduler never looks that name up again. It reports "not found" until the process restarts, even after the queue or topic exists or the fault has cleared. Every `AwsScheduler` in the process shares the same cached answers, whatever its connection (region, account, credentials).

**Reproduction (observed).** The probe is `probe-v4/Program.cs`.

- `StaticLookupCaches` (`:380`) runs against `InMemoryAwsCloud`.
- `UseMessageTopicAsTarget = true`, and `SchedulerTopicOrQueue` is not set.
- Each case builds a fresh `Env`, which means a new cloud, a new connection and a new `AwsSchedulerFactory`.
- SQS goes through a `FaultInjector` `DelegatingHandler` (`:132`). While `Failing` (`:134`) it throws `HttpRequestException` on `GetQueueUrl` (`:143-144`).

V4 output, `probe-v4.out:71-84`:

```
--- (a) a queue created after the first lookup: late-q-ca3a826096c6
  before the queue exists: ScheduleAsync threw InvalidOperationException: Queue or Topic for Scheduler message not found
  after creating the queue, same process, new scheduler factory: ScheduleAsync threw InvalidOperationException: Queue or Topic for Scheduler message not found
--- (b) one transient fault: queue flaky-q-02dfe88b2c35 exists throughout
  while GetQueueUrl fails with a network fault: ScheduleAsync threw InvalidOperationException: Queue or Topic for Scheduler message not found
  after SQS has recovered, new scheduler factory: ScheduleAsync threw InvalidOperationException: Queue or Topic for Scheduler message not found
  GetQueueUrl calls after recovery: 0
--- (c) a topic created after the first lookup: late-t-3521c564e8cb (a queue of that name exists from the start)
  before the topic exists: scheduled to sendMessage QueueUrl https://sqs.eu-west-1.amazonaws.com/000000000000/late-t-3521c564e8cb
  after creating the topic: scheduled to sendMessage QueueUrl https://sqs.eu-west-1.amazonaws.com/000000000000/late-t-3521c564e8cb
--- (d) two connections (eu-west-1, eu-north-1), each with its own queue shared-q-fd2342b71a7c
  on the eu-west-1 connection: scheduled to sendMessage QueueUrl https://sqs.eu-west-1.amazonaws.com/000000000000/shared-q-fd2342b71a7c
  on the eu-north-1 connection: scheduled to sendMessage QueueUrl https://sqs.eu-west-1.amazonaws.com/000000000000/shared-q-fd2342b71a7c
```

V3 output, `probe-v3.out:71-84`: the same four results, with other random names (`late-q-06a697b35571`, `flaky-q-4280ded3f1e7`, `late-t-e49ae16baac4`, `shared-q-902a3ca82d2d`). In (b), "GetQueueUrl calls after recovery" is again `0`.

What the four cases show:

- **(a) A queue created later is never seen.** It is still "not found" through a brand-new `AwsSchedulerFactory`.
- **(b) One transient network fault is cached for good.** The queue existed the whole time. After recovery the scheduler does not call `GetQueueUrl` at all.
- **(c) A topic created later is never used.** The schedule still targets the queue with the same name.
- **(d) The cache leaks across regions.** A scheduler on an eu-north-1 connection targets the **eu-west-1** queue URL that an eu-west-1 scheduler cached. Each `Env` has its own cloud, so the only thing they share is process-wide state. On real AWS that schedule still delivered to the eu-north-1 queue (see Evidence).

**User impact.**

- **Message scheduling with the default settings.** `UseMessageTopicAsTarget` defaults to `true` (V4 `AwsSchedulerFactory.cs:57`, V3 `AwsSchedulerFactory.cs:57`). After one failed lookup, every later `Schedule`/`ScheduleAsync` for that routing key throws `InvalidOperationException: Queue or Topic for Scheduler message not found` (V4 `AwsScheduler.cs:293`).
  - This covers both the sync and async entry points, which both reach `ScheduleAsync` → `CreateTargetAsync` (`:483`).
  - It lasts until the process restarts.
- **The error hides the real cause.** Throttling, access denied or a network fault all come out as "not found", because the original exception is swallowed.
- **Request scheduling is exposed the same way.** `ScheduleCoreAsync` builds its `FireAwsScheduler` message on `scheduler.SchedulerTopic` (`:90-91`). One failed lookup of the scheduler topic or queue therefore breaks every scheduled `Send`/`Post`/`Publish` request.
- **Multi-region or multi-account apps get another connection's queue URL or topic ARN in their schedules.**
  - A second connection reuses the first connection's queue URL or topic ARN.
  - Real AWS, same account, two regions: the eu-north-1 schedule carried the eu-west-1 URL, yet delivered to the eu-north-1 queue of the same name, because the scheduler calls SQS in its own region (see Evidence). Same-account, same-name SQS queues across regions are therefore not misrouted in practice.
  - Not probed: a queue that exists only in the first region (the north schedule would then fire at a queue that does not exist in its region); topic ARNs, which name their region explicitly; and two accounts, where the URL and ARN carry the first account's ID.

## Suspected Location

**V4 scheduler: `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`**

- **Static caches keyed by name only** (`:36-37`):
  ```csharp
  private static readonly ConcurrentDictionary<string, string?> s_queueUrl = new();
  private static readonly ConcurrentDictionary<string, string?> s_topic = new();
  ```
  - The key is `message.Header.Topic.Value` (`:298`, `:343`).
  - The scheduler's `AWSClientFactory` is per connection (`AwsSchedulerFactory.cs:77`), but the caches are not.
- **`GetTopicAsync`** (`:296-319`):
  - A cache hit returns the cached value, including `null` (`:298-301`).
  - On a miss it calls `FindTopicArnAsync` (`:322-336`), which pages `ListTopicsAsync` and returns `null` when no topic matches.
  - The result, `null` included, is stored with `s_topic.TryAdd` (`:316`).
  - Exceptions from `ListTopicsAsync` (`:327`) propagate and are not cached, so only a real "not found" sticks here.
- **`GetQueueAsync`** (`:341-371`):
  - A cache hit returns the cached value, including `null` (`:343-346`).
  - The miss path calls `client.GetQueueUrlAsync(queueName)` (`:361`) inside a bare `catch` (`:365-369`). That catch stores `null` for **any** exception: `QueueDoesNotExistException`, but also throttling, `HttpRequestException` and access denied.
- **Entries are added and never changed.**
  - `TryAdd` (`:310`, `:316`, `:354`, `:362`, `:367`) never overwrites an entry.
  - Nothing calls `TryRemove`, sets an expiry or retries.
- **Both target paths read the same cache entries.**
  - The direct path (`:232-255`) looks up `message` at `:234` and `:245`.
  - When both come back `null`, `CreateTargetAsync` falls through to the `FireAwsScheduler` wrapper path (`:257-291`). That path looks up `message` again at `:271` and `:282`, which is the wrapper-target bug, `bugfixes/0068-aws-scheduler-wrapper-targets-message-topic`.
  - So the wrapper fallback hits the same cached `null`s and also reaches `:293`.
  - Even with 0068 fixed (looking up the scheduler topic or queue instead), that lookup goes through the same static caches. One cached failure for the scheduler topic would then break every wrapper and request schedule.
- **Sibling, not probed: `s_checkedGroup`** (`:35`).
  - It is keyed by schedule group name only and checked at `:196`.
  - An entry is added only after a successful get or create (`:226`), so failures are not cached.
  - It is still shared across connections, so a group created in one region could be skipped in another.

**V3 scheduler: `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`.** Same structure:

- statics `:33-35`
- `CreateTargetAsync` `:227-293`, with the direct lookups at `:232`/`:243`, the wrapper lookups at `:269`/`:281`, and the throw at `:292`
- `GetTopicAsync` `:295-318`
  - It uses the SDK's `FindTopicAsync` (`:314`).
  - It caches `topic?.TopicArn` at `:315`.
- `GetQueueAsync` `:320-350`, with `GetQueueUrlAsync` at `:340` and the bare `catch` caching `null` at `:344-347`

**How the gateway's own lookups behave, for comparison: `src/Paramore.Brighter.MessagingGateway.AWSSQS.V4/`**

- **`ValidateQueueByName.cs:36-48`** catches only `QueueDoesNotExistException` (`:44`). Any other exception propagates to the caller.
- **`ValidateTopicByName.cs:79-101`** returns `(false, null)` only when no topic matches. `ListTopicsAsync` exceptions propagate (`:92`). Its remark at `:74-78` warns that `ListTopics` is throttled to 30 calls per second.
- **The V3 gateway does the same:** `src/Paramore.Brighter.MessagingGateway.AWSSQS/ValidateQueueByName.cs:44`.
- **The gateway caches only successes, and only per producer instance.**
  - The cache fields are the instance properties `ChannelTopicArn` and `ChannelQueueUrl` (`AWSMessagingGateway.cs:63`, `:68`). They hang off a per-connection `AWSClientFactory` (`:51`).
  - `SqsMessageProducer.ConfirmQueueExistsAsync` short-circuits only when `!string.IsNullOrEmpty(ChannelQueueUrl)` (`SqsMessageProducer.cs:107-109`) and stores the result at `:125`.
  - `SnsMessageProducer.ConfirmTopicExistsAsync` does the same at `SnsMessageProducer.cs:99-103`.
  - So a failed or missing lookup is tried again on the next send. Nothing leaks between connections.

**Places a regression test could sit, running in CI**

- **V4:** `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/Sqs/When_no_sns_topics_exist_should_schedule_a_message_to_its_queue.cs` is the in-memory pattern to copy:
  - its own `InMemoryAwsCloud` (`:39`)
  - a `CreateAwsSdkHttpClientFactory` that routes scheduler, IAM and STS to fakes (`:48-55`)
  - `FakeEventBridgeScheduler.FireScheduleIfDueByAsync` (`:81`)
  - SQS could be wrapped in a fault-injecting `DelegatingHandler`, as in the probe.
- **V3:** `tests/Paramore.Brighter.AWSScheduler.Tests` has no `InMemoryAws` package reference. The existing V3 test, `When_a_scheduled_message_is_read_under_another_culture_should_keep_its_timestamp.cs:44`, captures requests with `InMemoryDeadlineHttpClientFactory`. A V3 test would need that approach or the package.
- **Static state.** The caches live for the whole test process and xUnit runs test classes in parallel. Each test must use unique routing keys, as the existing tests do with `Guid.NewGuid():N` (`When_no_sns_topics_exist...cs:66`). Otherwise one test's cached entry decides another test's result.

## Root-Cause Hypothesis

**1. A negative or failed lookup is cached for the life of the process.**

- `GetQueueAsync` treats every exception as "queue does not exist" and caches `null` (V4 `:365-369`, V3 `:344-347`).
- `GetTopicAsync` caches `null` when no topic matches (V4 `:316`, V3 `:315`).
- Because the code only ever calls `TryAdd` and has no eviction, the first answer for a name is final.
- That explains (a), (b) and (c).
- **Falsifiable:**
  - In (b), with no cached failure, `GetQueueUrl` would be called again after recovery and the schedule would succeed. The probe counted 0 calls.
  - In (c), if the topic cache were refreshed, the second schedule would go to `sns:publish`.

**2. The cache is process-wide, but lookup results depend on the connection.**

- `s_queueUrl` and `s_topic` are `static` and keyed by routing key alone.
- Queue URLs and topic ARNs contain the region and account. A lookup made by one `AWSMessagingGatewayConnection` is therefore reused by every other one.
- That explains (d).
- **Falsifiable:** with a cache per connection or per instance, the eu-north-1 scheduler would call `GetQueueUrl` and get `sqs.eu-north-1...`.

**3. The fallback makes it worse.**

- When the direct lookups return `null`, `CreateTargetAsync` tries the wrapper path.
- Because of 0068, that path looks up the same keys (`:271`, `:282`), so it cannot recover and throws at `:293`.
- The thrown message says "not found" for what may have been a transient fault.

**Caveat on the expected behaviour (to decide in /bugfix:confirm).**

- In an app that uses only SQS, the `null` cached in `s_topic` is a correct answer that saves a full paged `ListTopics` scan on every schedule. `ListTopics` is throttled; see `ValidateTopicByName.cs:74-78`.
- "Stop caching not-found topics" is therefore not free.
- Confirm should establish two things:
  1. Which outcomes should be cacheable: success only, or also a definite not-found, and for how long.
  2. What the cache key should include: connection, region and credentials.
- It should also check whether the `QueueDoesNotExistException` case and the other exceptions should be told apart, as `ValidateQueueByName.cs:44` does.

## Confirmed Root Cause
**Verdict:** CONFIRMED. All three parts of the hypothesis hold in both V3 and V4. I found no flaw in the probe that undermines any of the four cases, though two of the regression tests need a stricter design than the probe used (see Scope Notes).

`AwsScheduler` stores the results of its topic and queue lookups in two process-wide static caches, `s_topic` and `s_queueUrl`. The key is the routing-key string and nothing else. Entries are only ever added with `TryAdd`, and nothing ever removes or replaces one.

- V4: `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs:36-37`
- V3: `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs:34-35`

Four things follow:

1. **Every failed queue lookup is cached as "not found" forever.** `GetQueueAsync` wraps `GetQueueUrlAsync` in a bare `catch` and stores `null` whatever the exception was (V4 `:359-369`, V3 `:338-348`). The read side returns that `null` on a cache hit (V4 `:343-346`, V3 `:322-325`), so the queue is never looked up again. This causes (a) and (b).
2. **A "no matching topic" answer is cached forever.** `GetTopicAsync` stores the `null` returned when no topic matches (V4 `:315-316` via `FindTopicArnAsync` `:322-336`; V3 `:314-315` via the SDK's `FindTopicAsync`). Exceptions from `ListTopics` propagate and are not cached (V4 `:327`). This causes (c): `CreateTargetAsync` tries the topic first (V4 `:234`), gets the cached `null`, and drops through to the queue (`:245-254`).
3. **The caches ignore the connection.** Each scheduler gets its own `AWSClientFactory(connection)` (V4/V3 `AwsSchedulerFactory.cs:77`). The cache key carries no region, account or endpoint, yet the cached values (queue URLs, topic ARNs) do. A lookup on one connection is therefore handed to every other connection in the process. This causes (d).
4. **The fallback cannot recover.** When both direct lookups return `null`, the wrapper fallback looks up the same key again (V4 `:271` and `:282`, which is bug 0068). It hits the same cached `null`s and throws `InvalidOperationException("Queue or Topic for Scheduler message not found")` at V4 `:293` / V3 `:292`. The real fault (throttling, access denied, network) is lost.

## Evidence
- [x] **Real AWS (eu-west-1 and eu-north-1, 2026-11-29): (a)–(c) confirmed on V4 and V3; (d) confirmed for the target, but delivery was not misrouted.**
  - (a) Before the queue exists: throws. After creating it, the SDK's own `GetQueueUrl` finds it, yet a new scheduler factory still throws "not found".
  - (b) The queue exists throughout; `GetQueueUrl` was failed client-side with an `HttpRequestException` (real SQS cannot be made to fail on demand). After the fault cleared, a new factory still throws, with 0 `GetQueueUrl` calls.
  - (c) A topic created after the first lookup is never used; the schedule still targets the same-named queue.
  - (d) The eu-north-1 scheduler's schedule carries the **eu-west-1** queue URL that the eu-west-1 scheduler cached. **But when that real eu-north-1 schedule fired, the message landed in the eu-north-1 queue (1 message) and not the eu-west-1 one (0).** EventBridge Scheduler's `sqs:sendMessage` runs in the schedule's region, and SQS resolved the queue by the URL's account and name against that regional endpoint.
  - Output: `real-probe-v4.out` and `real-probe-v3.out`, item 4. Probe source: `real-probe/Program.cs`, driver `real-probe.sh`. Every resource was tagged `Environment=Test`, prefixed with the run name and deleted by the same command; the closing sweep found 0 left over.

- [x] **Code-trace, symptom to cause (V4; V3 line numbers in brackets).**
  - `Schedule`/`ScheduleAsync` → private `ScheduleAsync` `:475` → `CreateTargetAsync` `:483`. The sync overloads take the same route (`:536-537`, `:549-550`, `:568`, `:587`).
  - With `UseMessageTopicAsTarget` on (default `true`, `AwsSchedulerFactory.cs:57`, copied at `:86`):
    - `GetTopicAsync(message)` `:234` reads `s_topic[message.Header.Topic.Value]` `:298`.
    - On a miss: ARN short-circuit `:308-312`, otherwise `CreateSnsClient` `:314` → `FindTopicArnAsync` `:315` → `TryAdd(topicName, foundArn)` `:316`, which stores `null` when nothing matched (`:335`).
  - `GetQueueAsync(message)` `:245` reads `s_queueUrl` at `:343`.
    - On a miss: URL short-circuit `:352-356`, otherwise `GetQueueUrlAsync` `:361`.
    - Success: `TryAdd` `:362`.
    - Any exception: `catch` `:365` → `TryAdd(queueName, null)` `:367`.
  - The wrapper branch `:257-291` repeats both lookups with `message` (`:271`, `:282`), then throws at `:293`. [V3: `:232`, `:243`, `:269`, `:281`, `:292`, `:297`, `:315`, `:322`, `:340`, `:344-346`.]
  - The only writes to either cache are `TryAdd` calls (`:310`, `:316`, `:354`, `:362`, `:367`). There is no `TryRemove`, indexer set, `AddOrUpdate` or expiry anywhere, and no other file touches these fields (grep across `src` and `tests`).
  - Why the scheduler cannot simply move the cache onto the instance: `CommandProcessor` creates a **new** scheduler for every request-scheduling call (`src/Paramore.Brighter/CommandProcessor.cs:346`, `:363`, `:430`, `:448`, `:543`, `:560`, `:670`, `:688`, `:730`, `:747`). The DI message scheduler is a singleton (`ServiceCollectionExtensions.cs:213-218`, `:679-684`). So a per-`AwsScheduler` cache would mean a `ListTopics` scan on every scheduled request. The factory is the object that lives long enough and is tied to exactly one connection.

- [x] **Red repro, already observed.** Read directly from `probe-v4.out` lines 71-84 and the V3 file `probe-v3.out` lines 71-84. Both match the record's quotes. The probe was checked for flaws case by case.
  - **(a) Queue created after the first lookup.** The queue is created in the same `Env.Cloud` (`Program.cs` `QueueAsync`, `:84`). Case (d)'s west run shows the scheduler finds a queue created this way on its first lookup. So the second failure can only come from the `null` cached at `:367`.
  - **(b) One transient fault.**
    - Detection works. `FaultInjector` (`Program.cs:132-147`) recognises GetQueueUrl by `X-Amz-Target` ending `.GetQueueUrl` (the JSON protocol in SDK v4 and v3.7.5xx) or a query body. It fired: the queue existed, yet the first schedule failed.
    - Whether or not the SDK retries an `HttpRequestException`, `Failing` stays `true` for every attempt, so the exception still reaches the bare `catch`.
    - Could the cached `null` be the topic path's? The topic path's `null` is real: SNS is not faulted and no topic exists. The deciding figure is "GetQueueUrl calls after recovery: 0". A miss in `s_queueUrl` must call `:361`. Zero calls therefore means a hit at `:343`. The hit held `null`, because a URL would have returned a target at `:246-253`. The only place that writes `null` is `:367`.
  - **(c) Topic created after the first lookup.** The scheduler's SNS client goes through `ProbeHttpClientFactory` to the same cloud (`Program.cs:152-157`). Item 3's output shows this route does resolve a topic ARN when one exists. The second schedule still chose the queue, which can only mean a hit on the `null` cached at `:316`.
  - **(d) Two connections, two regions.**
    - The routing is clean. Each `Env` has its own `InMemoryAwsCloud`, and its own `FaultInjector`, IAM and STS fakes (`Program.cs:63-80`). The override closures capture that `Env`'s own handlers.
    - `UseSDKHttpClientCaching => false` (`:155`), so the SDK does not reuse an `HttpClient` across `Env`s, even though every config reports the same `"probe"` unique string (`:157`).
    - Region is honoured. `AWSClientFactory` sets `RegionEndpoint` from the connection (`AWSClientFactory.cs:75`). InMemoryAws builds queue URLs as `"https://sqs." + region + ".amazonaws.com/"` (strings in the DLL), so a real north lookup would return `sqs.eu-north-1…`.
    - The decisive point needs no HTTP at all: the north scheduler hits `s_topic` (`null` cached by west) and `s_queueUrl` (the west URL cached at `:362`) for the same key.
    - Gap: the probe did not print north's GetQueueUrl count, which would be 0. The regression test should assert it.

- [x] **What each regression test should assert (red today).** All use unique names. Tests (a)-(c) reuse **one** `AwsSchedulerFactory` and, where possible, one scheduler instance (see Scope Notes for why).
  - **(a)** After the queue is created, `ScheduleAsync` on the same factory produces a `Target.Arn` of `arn:aws:scheduler:::aws-sdk:sqs:sendMessage`, with a `QueueUrl` equal to the created URL. Firing it delivers one message. Today: `InvalidOperationException`.
  - **(b)** After `Failing = false`, the same factory's `ScheduleAsync` succeeds to the queue URL, and the GetQueueUrl call count goes up by at least 1. Today: it throws, with a delta of 0. If propagating faults is approved, also: while failing, `ScheduleAsync` throws something that is **not** `InvalidOperationException("…not found")`, i.e. the SDK or `HttpRequestException` path. Today it is the not-found exception.
  - **(c)** Set `AwsSchedulerFactory.TimeProvider` to a `FakeTimeProvider` (already referenced by the V4 tests). Schedule (it goes to the queue), create the topic, advance time past the negative-result TTL, schedule again. Assert `Target.Arn == …sns:publish` with the new `TopicArn`. Today: `sqs:sendMessage`.
    - Guard, which passes today and must keep passing: two schedules **within** the TTL make at most one `ListTopics` scan.
  - **(d)** Two clouds in eu-west-1 and eu-north-1, each with its own factory. Assert the north target's `QueueUrl` equals north's created URL (`https://sqs.eu-north-1…`), and that north's handler saw at least 1 GetQueueUrl. Today: the eu-west-1 URL, with 0 calls.

### Suggested-Fix Assessment

The triage did not propose a fix; it left the choice open as a caveat. Below is the recommendation for the user to approve, with the minimal fix scope stated last.

**Which outcomes to cache, and for how long**

| Outcome | Cache? | Why |
|---|---|---|
| Topic ARN found / queue URL found | Yes, for the life of the cache owner | ARNs and URLs are fixed by name, region and account, and do not change if the resource is deleted and recreated. The gateway caches successes in the same way: `SqsMessageProducer.cs:107-109,125` and `SnsMessageProducer.cs:99-103` ("Only do this on first send … won't auto-recreate"). |
| ARN or URL given as the routing key (`:308`, `:352`) | Doesn't matter (pure check) | Keep as is. |
| No matching topic (definite) | Yes, with a **short TTL** (recommend 1 minute, a constant, timed with the factory's `TimeProvider`) | With the default `UseMessageTopicAsTarget = true`, an SQS-only app would otherwise run a full paged `ListTopics` scan before **every** schedule. That eats into the 30 TPS account and region quota (`ValidateTopicByName.cs:74-78`), which the gateway's own `ValidateTopicByName` also draws on at startup. One scan per key per minute is negligible, and the TTL makes (c) recover by itself. A common case for (c) is a producer with `MakeChannels` creating its topic on first send, after the scheduler has already looked it up. |
| `QueueDoesNotExistException` (definite) | **No** | Matches the gateway: `ValidateQueueByName.cs:44` (V4 and V3) catches only this exception and caches nothing. `GetQueueUrl` has no comparable low quota. It is reached only after the topic lookup has missed, so it costs nothing extra for SNS apps. This fixes (a) with no time travel. A uniform "definite not-found gets the TTL" rule for both is the simpler alternative if the user prefers one rule. |
| Any other exception (throttling, access denied, network, `HttpRequestException`) | **Never cache. Let it propagate** (do not turn it into `null`) | Matches `ValidateQueueByName` and the topic path, which already propagates (`:327`). Swallowing the fault and falling back to the wrapper would silently change where the message goes, especially once 0068 is fixed. Behaviour change: callers get the AWS exception instead of `InvalidOperationException`. Mention this in release notes. |

**What the cache is keyed by.** The cache should be owned by the `AwsSchedulerFactory` instance and passed into each `AwsScheduler` it creates; within that cache, the key stays the name.

- A factory wraps exactly one `AWSMessagingGatewayConnection`: credentials, region, and `ClientConfigAction` (which carries `ServiceURL` and LocalStack overrides). That is the full identity a result depends on.
- Keying a static by region alone would fix (d) but not two accounts in one region. The account cannot be known without an STS call.
- The factory is a singleton under DI (`UseMessageScheduler` → `AddSingleton`, `ServiceCollectionExtensions.cs:679`), so request schedulers created per call (`CommandProcessor.cs:346`, …) still share it.
- The public 6-argument `AwsScheduler` constructor, used directly by five tests and possibly by users (`tests/…/When_scheduling_a_post_should_preserve_context_metadata.cs:60`, etc.), should keep working with a private cache. Use an optional parameter or an extra constructor overload, not a breaking change.
- An acceptable alternative: a static `ConditionalWeakTable<AWSMessagingGatewayConnection, cache>`.

**Minimal scope that fixes the four observed cases**

- V4 and V3 `GetQueueAsync`: catch only `QueueDoesNotExistException` → return `null` **without caching**; any other exception propagates. This fixes (a) and (b).
- V4 and V3 `GetTopicAsync`: cache "no matching topic" with an expiry measured by the `TimeProvider`. This fixes (c).
- Move `s_topic` and `s_queueUrl` (recommended: and `s_checkedGroup`) from `static` to a cache object owned by the factory. This fixes (d).
- Writes must use the indexer or `AddOrUpdate`, not `TryAdd`, so an expired negative entry can be replaced. A negative result must never overwrite a positive one.
- The two packages are separate assemblies with no shared source (`*.csproj` show only project references), so the change is written twice.

## Scope Notes
**In scope**

- **V4** `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs:35-37`, `:296-319`, `:341-371`. Thread the cache through `AwsSchedulerFactory.cs:69-90`.
- **V3, for parity** `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs:33-35`, `:295-318`, `:320-350`, and `AwsSchedulerFactory.cs:69-90`. V3 uses the SDK's `FindTopicAsync` (`:314`). Under SDK v3 that returns `null` on no match and lets service errors propagate, the same semantics as V4's `FindTopicArnAsync`, so the same rule applies. Probe v3 reproduces all four cases.
- **`s_checkedGroup`, cross-connection (code trace only, not probed).**
  - It is keyed by group name only (V4 `:35`, `:196`, `:226`; V3 `:33`, `:194`, `:224`). Failures are *not* cached: the entry is added only after a get or create succeeds.
  - Failure path: with `MakeSchedulerGroup = Create` and a custom group name, a group created in eu-west-1 makes an eu-north-1 scheduler skip `EnsureGroupExistsAsync`. `CreateScheduleAsync` (`:488`) then fails with `ResourceNotFoundException` on every call until restart.
  - It is harmless by default: the group is `"default"` (`SchedulerGroup.cs:13`), which exists in every region, and `MakeSchedulerGroup` defaults to `Assume` (`OnMissingSchedulerGroup.cs:11`), so the dictionary is never consulted (`:195`).
  - Recommendation: move it with the other caches (no extra cost). A test is optional.
- **Concurrency.**
  - Today, two lookups of the same key that run at the same time race on `TryAdd`. A failing call that writes first leaves its `null` in place even though the other call succeeded, a second route to (b).
  - After the fix, positives are idempotent, but the expiring negative needs "a positive always wins". Example: an in-flight scan started before the topic was created must not overwrite an ARN another call just stored.
  - The startup thundering herd (N concurrent misses → N `ListTopics` scans) exists today and is not made worse. A `GetOrAdd(Lazy<Task>)` that evicts faulted tasks would be a separate improvement.
- **Test design traps.**
  - Moving the cache to the factory makes "new scheduler factory" tests pass **spuriously**: each new factory starts with an empty cache. The probe's (a) and (b) (`TrySchedule` → `env.SchedulerFactory(...)` each time, `Program.cs:425`) would turn green on the keying change alone. The tests for (a), (b) and (c) must reuse one factory so they prove the outcome rule. The test for (d) must use two factories.
  - Static state: until the fix lands, the caches live for the whole test process, and xUnit runs test classes in parallel. Every test needs `Guid`-unique routing keys (existing pattern: `When_no_sns_topics_exist…cs:66`). The tests that construct `AwsScheduler` directly use ARN routing keys, which short-circuit at `:308`, so they are unaffected.
  - InMemoryAws returns `AWS.SimpleQueueService.NonExistentQueue` / `QueueDoesNotExist` (strings in the DLL), which the SDK maps to `QueueDoesNotExistException`. So the narrowed catch keeps the existing "no topic, queue exists" test (`When_no_sns_topics_exist…`) and case (a) on the "not found" path. The test author should still confirm that under the V3 SDK.
- **V3 test harness.** `tests/Paramore.Brighter.AWSScheduler.Tests` has no InMemoryAws reference. InMemoryAws 2.0.0 has no AWSSDK dependency (nuspec: only BCL packages), and the V3 probe ran with it plus the V4 test doubles compiled in. Adding the package and copying the three fakes from `tests/Paramore.Brighter.AWSScheduler.V4.Tests/TestDoubles/` is feasible.
- **Interaction with 0068 (`bugfixes/0068-aws-scheduler-wrapper-targets-message-topic/bugfix.md`).**
  - Once the wrapper looks up `schedulerMessage` / `scheduler.SchedulerTopic`, that name goes through the same caches. The 0069 rules keep a transient fault on the scheduler topic from breaking every wrapper and request schedule for good.
  - **Combined hazard:** `SchedulerTopicOrQueue` defaults to `RoutingKey.Empty` (`AwsSchedulerFactory.cs:47`). With 0068 fixed and 0069's propagate-on-fault rule, the wrapper path would call `GetQueueUrl("")`. That is an SQS parameter error, not `QueueDoesNotExist`, so it would now propagate instead of reaching the clear `:293` message. Whichever fix lands second should skip the wrapper lookup when `SchedulerTopic` is empty and throw the not-found or configuration error.
  - The 0069 tests should not assert the exact "before" exception text. 0068 changes what the fallback does.

**Not in scope (noted)**

- **Cache keys use the raw routing key.** The gateway normalises names (`ToValidSQSQueueName` / `ToValidSNSTopicName`, `ValidateQueueByName.cs:40`, `ValidateTopicByName.cs:81`); the scheduler does not.
- **No cancellation token reaches the lookups.** `CreateTargetAsync` takes no token, so `ListTopicsAsync` (`:327`) and `GetQueueUrlAsync` (`:361`) cannot be cancelled.
- **`CreateSchedulerGroup` never disposes its client.** It uses `var client` without `using` (V4 `:206`, V3 `:204`).

## Regression Test
Not part of this change. The regression tests for this fix run the scheduler against InMemoryAws, with fakes for EventBridge Scheduler, IAM and STS. Upstream has no such test harness yet, so they are kept out of this change along with it. They were observed red before the fix and green after it, in V3 and V4.

## Fix
- New internal class `AwsSchedulerLookups` (V4 and V3) replaces the three static dictionaries.
  - Topic ARNs, queue URLs and checked schedule groups are remembered for good.
  - "No such topic" is remembered for one minute, timed by the factory's `TimeProvider`.
  - A found topic always wins over a stale "no topic" entry.
- `AwsSchedulerFactory` owns one `AwsSchedulerLookups` and passes it to each `AwsScheduler` it creates, through a new internal constructor.
- The public 6-argument constructor is unchanged; it gets a private cache.
- `GetQueueAsync` catches only `QueueDoesNotExistException`, which is not cached. Any other fault now reaches the caller, instead of being cached as "not found".
- `s_checkedGroup` moved into the per-factory cache along with the others, as the Scope Notes recommend.
