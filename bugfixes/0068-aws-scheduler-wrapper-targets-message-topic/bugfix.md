# Bugfix: AWS scheduler sends the FireAwsScheduler wrapper to the message's own topic or queue, not to SchedulerTopicOrQueue

**Status**: Fixed

## Symptom

A message is scheduled with `IAmAMessageScheduler` on the AWS scheduler, and the scheduler wraps it in a `FireAwsScheduler`. That wrapper should go to `SchedulerTopicOrQueue`. It goes to the message's own topic or queue instead.

- **The consumer of the user's topic or queue** receives a `FireAwsScheduler` JSON body (`{"schedulerType":"Send",...,"message":{...}}`) instead of its own payload. The subject is `FireAwsScheduler` and the message type is `MT_COMMAND`, even when the user's message was an `MT_EVENT`.
- **The scheduler subscription** (the `SchedulerTopicOrQueue` channel) receives nothing. `AwsSchedulerFiredHandler` (`src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsSchedulerFiredHandler.cs:12-41`) never runs. So the wrapped message is never unwrapped and dispatched through `FireSchedulerMessage` (`:16-21`).
- **When `UseMessageTopicAsTarget = true` (the default) and the message's topic does not exist**, `ScheduleAsync` throws, even though `SchedulerTopicOrQueue` exists:
  ```
  InvalidOperationException: Queue or Topic for Scheduler message not found
  ```

**Reproduction (observed).** The probe is `probe-v4/Program.cs`, method `WrapperTarget` (`:316`).

- It runs on its own `InMemoryAwsCloud` and fires the schedule with `tests/Paramore.Brighter.AWSScheduler.V4.Tests/TestDoubles/FakeEventBridgeScheduler.cs`.
- Output is in `probe-v4.out` "item 3" (V4) and `probe-v3.out` "item 3" (the same probe built against the V3 packages). Both give the same result.

SQS, with `UseMessageTopicAsTarget = false` and a separate scheduler queue (V4):

```
--- SQS: UseMessageTopicAsTarget = false, SchedulerTopicOrQueue = sched-q-726a0d9fa364, message topic = user-q-a6e6bf829778
  schedule target: arn:aws:scheduler:::aws-sdk:sqs:sendMessage {"QueueUrl":"https://sqs.eu-west-1.amazonaws.com/000000000000/user-q-a6e6bf829778", ... "subject":{"StringValue":"FireAwsScheduler", ...
  scheduler queue sched-q-726a0d9fa364: 0 message(s)
  user queue      user-q-a6e6bf829778: 1 message(s)
      subject=FireAwsScheduler, topic=user-q-a6e6bf829778, body starts {"schedulerType":"Send","requestType":null,"requestContextData":null,"
  control, request scheduling: schedule target arn:aws:scheduler:::aws-sdk:sqs:sendMessage {"QueueUrl":"https://sqs.eu-west-1.amazonaws.com/000000000000/sched-q-726a0d9fa364",...
```

SNS, with the same settings (V4):

```
--- SNS: UseMessageTopicAsTarget = false, SchedulerTopicOrQueue = sched-t-a1864eb0b569, message topic = user-t-68ba61c0e6cd
  schedule target: arn:aws:scheduler:::aws-sdk:sns:publish {"TopicArn":"arn:aws:sns:eu-west-1:000000000000:user-t-68ba61c0e6cd","Subject":"FireAwsScheduler", ...
  scheduler queue sched-q-20244ceda714: 0 message(s)
  user queue      user-q-b39205b18236: 1 message(s)
      subject=, topic=user-t-68ba61c0e6cd, body starts {"schedulerType":"Send","requestType":null,"requestContextData":null,"
  control, request scheduling: schedule target arn:aws:scheduler:::aws-sdk:sns:publish {"TopicArn":"arn:aws:sns:eu-west-1:000000000000:sched-t-a1864eb0b569","Subject":"FireAwsScheduler", ...
```

Default setting, with the message's topic missing (V4; V3 is identical):

```
--- UseMessageTopicAsTarget = true (default), message topic missing-042bad12ad32 does not exist, SchedulerTopicOrQueue = sched-q-4715a7ac4821 exists
  ScheduleAsync threw InvalidOperationException: Queue or Topic for Scheduler message not found
```

- **The control works.** Request scheduling targets the scheduler queue or topic correctly in both cases.
- **The empty `subject=` on the SNS case** is a separate problem. The probe subscribes with raw delivery, which drops the SNS `Subject` (see 0067). The `Publish` input itself carries `"Subject":"FireAwsScheduler"`.

## Suspected Location

**V4 scheduler: `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`, `CreateTargetAsync` (`:229-294`)**

- **Direct branch** (`if (scheduler.UseMessageTopicAsTarget)`, `:232-255`). It resolves the message's own topic (`:234`), then its queue (`:245`), and sends the unwrapped `message`. This part is correct.
- **Wrapper branch.** `schedulerMessage` is built with `new MessageHeader(id, scheduler.SchedulerTopic, MessageType.MT_COMMAND, subject: nameof(FireAwsScheduler))` (`:257-269`, header at `:263`).
- **Its target is resolved from the user's message, not the wrapper:**
  - `:271`: `var messageSchedulerTopicArn = await GetTopicAsync(message);`
  - `:282`: `var messageSchedulerQueueUrl = await GetQueueAsync(message);`
  - The variable names say "message scheduler", but the argument is `message`.
- **Both lookup helpers key on the argument's own topic.** `GetTopicAsync` uses `message.Header.Topic.Value` (`:296-303`), and so does `GetQueueAsync` (`:341-348`). So the wrapper goes to `message.Header.Topic`, and `scheduler.SchedulerTopic` is never looked up for message scheduling.
- **The throw** is at `:293`.

**V3 scheduler: `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`**

- The code is the same.
- Direct branch: `:230-253`.
- Wrapper header: `:261`.
- Lookups: `:269` (`GetTopicAsync(message)`) and `:281` (`GetQueueAsync(message)`).
- Throw: `:292`.

**Request scheduling is not affected.**

- `ScheduleCoreAsync` builds its `FireAwsScheduler` message on `scheduler.SchedulerTopic` itself: V4 `:82-103` (header `:90`), V3 `:88`.
- It reaches `CreateTargetAsync` through `ScheduleAsync` (V4 `:475-483`, V3 `:462`). There `message` already is the scheduler message, so `GetTopicAsync(message)` resolves the scheduler topic.
- `:258` skips re-wrapping when the subject is already `FireAwsScheduler` (V3 `:256`).

**What the design says should happen**

- `docs/adr/0024-scheduling-requests-and-messages.md:220-224` says:
  - message scheduling goes "directly to the specific SNS & SQS";
  - request scheduling goes "via and extra SNS/SQS".
- The ADR's configuration sample (`:259-268`) says at `:261-263`:
  > "This flags is true by default / Brighter will try to find a SNS/SQS for the provided Topic / If it exists we will publish to that SQS/SNS, otherwise it'll be via fire scheduler SNS/SQS"
  - It then sets `UseMessageTopicAsTarget = false` (`:264`) with `SchedulerTopicOrQueue = new RoutingKey("paramore.example.scheduler")` (`:265`).
  - The fire subscription is `SqsSubscription<AwsSchedulerFired>` on that same routing key (`:238-248`).
- **`AwsSchedulerFactory.SchedulerTopicOrQueue`** (V4 `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsSchedulerFactory.cs:43-47`) is documented as:
  > "The topic or queue that Brighter should use for publishing/sending messaging scheduler. It can be Topic Name/ARN or Queue Name/Url"
- **`UseMessageTopicAsTarget`** (`:54-57`) is documented as:
  > "Allow Brighter to give a priority to `MessageHeader.Topic` as destiny topic, in case it exists."

  "In case it exists" implies a fallback to something else when the topic does not exist.
- **The factory copies `SchedulerTopicOrQueue` into `Scheduler.SchedulerTopic`** (`:84`) and copies `UseMessageTopicAsTarget` (`:86`).
- **`Scheduler.SchedulerTopic`** (`src/Paramore.Brighter.MessageScheduler.AWS.V4/Scheduler.cs:21-27`) is documented as "The scheduler message topic … It can be SNS name/ARN or SQS Name/Url". `UseMessageTopicAsTarget` (`:29`) has no XML doc.
- **V3 matches:** `src/Paramore.Brighter.MessageScheduler.AWS/AwsSchedulerFactory.cs:43-47`, `:54-57`, `:84`, `:86`, and `Scheduler.cs:21-29`.

**History**

- `git log -S "GetTopicAsync(message)"` finds only two commits:
  - `ce1fd61b3` "Add support to scheduler message (#3487)", 2025-02-27. This is where the scheduler was introduced.
  - `61c829eff` "[Feature] Add support to AWS SDK v4 (#3641)", 2025-07-14. This copied the code into V4.
- `git log -S "GetTopicAsync(schedulerMessage)"` finds nothing.
- In `ce1fd61b3`, `src/Paramore.Brighter.MessageScheduler.Aws/AwsScheduler.cs` already has `GetTopicAsync(message)` at `:239` and `GetQueueAsync(message)` at `:251`. The defect has been there since the feature was written. It was never `schedulerMessage`.

**Why the existing tests miss it**

- **All eight Via_FireScheduler tests use one routing key for both roles.** Each sets `SchedulerTopicOrQueue` to the same `routingKey` as the message's own topic or queue, so both lookups resolve to the same destination:
  - V4 SNS:
    - `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/Sns/When_Scheduling_A_Sns_Message_Via_FireScheduler.cs`: `routingKey` at `:32`, `SchedulerTopicOrQueue = routingKey` at `:60`, message on `_topicName` at `:67`.
    - `.../Sns/When_Scheduling_A_Sns_Message_Via_FireScheduler_Async.cs`: `:32`, `:60`, `:67`.
  - V4 SQS:
    - `.../Sqs/When_Scheduling_A_Sqs_Message_Via_FireScheduler.cs`: `:32`, `UseMessageTopicAsTarget = false` at `:48`, `SchedulerTopicOrQueue = routingKey` at `:50`, message on `_queueName` at `:57-59`.
    - `.../Sqs/When_Scheduling_A_Sqs_Message_Via_FireScheduler_Async.cs`: `:32`, `:48`, `:50`, `:57`.
  - V3:
    - `tests/Paramore.Brighter.AWSScheduler.Tests/Scheduler/Messages/Sns/When_Scheduling_A_Sns_Message_Via_FireScheduler{,_Async}.cs`: `:32`, `:59`, `:66`.
    - `.../Sqs/When_Scheduling_A_Sqs_Message_Via_FireScheduler{,_Async}.cs`: `:32`, `:48`, `:50`, `:57`.
- **They only check what lands on the shared channel.** They receive from it and assert that the body deserialises to `FireAwsScheduler` and wraps the message (V4 SQS `:72-83`). Nothing checks that the user's topic did not also receive the wrapper.
- **None runs in CI.** All eight carry `[Trait("Fragile", "CI")]`: V4 and V3 SNS `:12`, SQS `:11`.

**Where a regression test could run in CI**

- **V4.** `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/Sqs/When_no_sns_topics_exist_should_schedule_a_message_to_its_queue.cs` is the in-memory pattern to follow:
  - it uses its own `InMemoryAwsCloud` (`:39`) and a `FakeEventBridgeScheduler` (`:40`, `:45`);
  - it builds the factory at `:69-72`;
  - it schedules at `:79`.

  A test like that, with separate scheduler and user queues or topics, can fire the schedule and check which queue receives the wrapper. The probe does exactly this.
- **V3** has no in-memory cloud. `tests/Paramore.Brighter.AWSScheduler.Tests/TestDoubles/InMemoryDeadlineHttpHandler.cs` records each scheduler request body in `Requests` (`:36`, `:48-49`). A test could check the `CreateSchedule` target `Input`.
  - V3 `GetTopicAsync` skips the SNS lookup when the routing key is an ARN (`AwsScheduler.cs:307`).
  - V3 `GetQueueAsync` skips the SQS lookup when it is an absolute URL (`:331`).
  - So a V3 test can avoid real AWS lookups by using ARN or URL routing keys.

## Root-Cause Hypothesis

**1. Wrong target.** In the wrapper branch of `CreateTargetAsync`, the target is resolved from `message`, the user's message, instead of `schedulerMessage`:

- V4: `:271`, `:282`.
- V3: `:269`, `:281`.

The wrapper's header topic is `scheduler.SchedulerTopic` (V4 `:263`, V3 `:261`), but `GetTopicAsync` and `GetQueueAsync` look up `message.Header.Topic`. As a result, `SchedulerTopicOrQueue` is ignored for every message schedule. It is honoured only for request schedules, because there `message` already is the scheduler message.

This is falsifiable. Schedule a message whose topic differs from a `SchedulerTopicOrQueue` that exists, then:

- read the `CreateSchedule` target's `TopicArn` or `QueueUrl`;
- or fire the schedule and count messages on each queue.

The probe has done both and saw the wrong target.

**2. Corollary: under the default setting, the fallback can never succeed.**

- With `UseMessageTopicAsTarget = true`, the direct branch (V4 `:232-255`) has already tried `GetTopicAsync(message)` and `GetQueueAsync(message)`.
- The wrapper branch runs only when both returned nothing. It then repeats the same two lookups on the same name.
- Misses are cached as `null`: `s_topic.TryAdd(topicName, foundArn)` at `:316`, and `s_queueUrl.TryAdd(queueName, null)` at `:367`. The repeats are cache hits that return null again.
- So it always throws at `:293`.

This explains the observed `InvalidOperationException` when the scheduler queue exists. The "otherwise it'll be via fire scheduler SNS/SQS" fallback in ADR 0024 `:263` is unreachable.

**3. Corollary: with `UseMessageTopicAsTarget = false`.**

- The wrapper goes to the user's own topic or queue whenever that exists. This is the observed misdelivery.
- If the user's topic does not exist either, the call throws, even though the scheduler queue exists. This follows from the same lines but was not probed.

## Confirmed Root Cause
**Verdict:** CONFIRMED. When the AWS scheduler wraps a scheduled message in a `FireAwsScheduler`, it picks the wrapper's destination from the user's message topic and never looks at `SchedulerTopicOrQueue`. This holds in V4 and V3, and the probe output matches the code.

**Entry point.** Message scheduling reaches `CreateTargetAsync` from all four public entry points.
- Async: `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs:48` and `:61`.
- Sync: `:529-549`, through `BrighterAsyncContext.Run`.
- All of them go through the private `ScheduleAsync` (`:475-483`), which calls `CreateTargetAsync(id, message, async)` at `:483`.
- V3 has the same call chain.

So there is one fix site per version.

**The direct branch is correct.** It runs only when `scheduler.UseMessageTopicAsTarget` is true (`:232`). It looks up the user's topic (`:234`), then the user's queue (`:245`), and sends the unwrapped message (`:241`, `:252`).

**The wrapper branch builds the right message.**
- `schedulerMessage` is built on `scheduler.SchedulerTopic` with subject `FireAwsScheduler` (`:257-269`, header at `:263`).
- `scheduler.SchedulerTopic` is the factory's `SchedulerTopicOrQueue`, copied in `AwsSchedulerFactory.cs:84`.

**It then resolves the wrong destination.**
```csharp
var messageSchedulerTopicArn = await GetTopicAsync(message);     // :271
var messageSchedulerQueueUrl = await GetQueueAsync(message);     // :282
```
- `GetTopicAsync` keys on `message.Header.Topic.Value` (`:298`, `:303`), and so does `GetQueueAsync` (`:343`, `:348`).
- The argument is the user's `message`, so the wrapper is delivered to the user's topic or queue.
- If neither lookup succeeds, the branch throws at `:293`.
- `scheduler.SchedulerTopic` is only ever read in two places: the request header (`:90`) and the wrapper header (`:263`). Neither one drives a lookup.

**Request scheduling is unaffected.** `ScheduleCoreAsync` builds its message on `scheduler.SchedulerTopic` (`:87-91`). In `CreateTargetAsync`, `message` therefore already is the scheduler message: `:258` skips re-wrapping, and `GetTopicAsync(message)` resolves the scheduler name.

**V3 is the same code.** In `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`:
- direct branch `:230-253`, wrapper header `:261`, lookups `:269` and `:281`, throw `:292`, lookup keys `:297`/`:302` and `:322`/`:327`;
- one difference: V3 `GetTopicAsync` calls the SDK's `FindTopicAsync` (`:314`) with no try/catch, so SNS errors propagate instead of being reported as "not found".

**Why the default setting always throws when the user's topic is missing** (the record's corollary 2 holds).
- With `UseMessageTopicAsTarget = true`, `:234` and `:245` have already looked up the user's name and cached the misses (`:316` stores the null `foundArn`; `:367` stores null).
- `:271` and `:282` repeat the same keys, get cache hits that return null, and throw at `:293`.
- The ADR's "otherwise it'll be via fire scheduler SNS/SQS" fallback can never be reached.

**History** (checked). `git log -S "GetTopicAsync(message)"` finds only `ce1fd61b3` and `61c829eff`. In `ce1fd61b3`, the wrapper lookups at `:239` and `:251` already passed `message`. The variable names, `messageSchedulerTopicArn` and `messageSchedulerQueueUrl`, show the author meant to resolve the scheduler destination.

### Intended design: I tried to refute it and could not
No source supports reading "the wrapper goes to the message's own topic" as intended.
- **ADR 0024.**
  - `docs/adr/0024-scheduling-requests-and-messages.md:221-224` says message scheduling goes "directly" and request scheduling goes "via and extra SNS/SQS".
  - The config comment at `:261-263` makes the fire-scheduler SNS/SQS the fallback when the message's topic does not exist. That fallback only makes sense if it is a different destination.
  - The sample at `:264-265` sets `UseMessageTopicAsTarget = false` together with a dedicated `SchedulerTopicOrQueue = "paramore.example.scheduler"`.
  - The fire subscription is on that same key (`:240-246`).
  - Note: the ADR's type names are out of date (`AwsMessageSchedulerFactory`, `AwsSchedulerFired`, `GetOrCreateSchedulerId`), but the topology it describes is unambiguous.
- **XML docs.**
  - `SchedulerTopicOrQueue` is "The topic or queue that Brighter should use for publishing/sending messaging scheduler" (V4 `AwsSchedulerFactory.cs:43-47`, V3 the same lines).
  - `UseMessageTopicAsTarget` gives priority to `MessageHeader.Topic` "in case it exists" (`:54-57`).
  - `MessageSchedulerTarget.cs:10-23` (V4 and V3; an enum nothing uses) says that for the fired scheduler message "is necessary to configure a subscription to FireSchedulerMessage". That is a dedicated subscription, not the user's.
- **Samples.** The receiver subscribes `SqsSubscription<FireAwsScheduler>` on `"message-scheduler-topic"` (`samples/Scheduler/AwsTaskQueue/GreetingsReceiverConsole/Program.cs:59-68`). Separately, it subscribes `GreetingEvent` and `FarewellEvent` on their own topics (`:69-89`).
  - The pumper sets `SchedulerTopicOrQueue = "message-scheduler-topic"` with the default `UseMessageTopicAsTarget` (`GreetingsPumper/Program.cs:77-82`).
  - If a wrapper landed on the `GreetingEvent` topic, the `GreetingEvent` mapper would receive a `FireAwsScheduler` body.
  - Caveat: the pumper's `commandProcessor.Post(TimeSpan, …)` (`:122`) is request scheduling (`CommandProcessor.cs:543-546` uses `IAmARequestSchedulerSync…`). So the sample shows the intended topology but never runs the message-scheduling path.
- **Docs folder.** Nothing outside ADR 0024 mentions `FireAwsScheduler` or `AwsSchedulerFactory`.
- **Tests.** The eight Via_FireScheduler tests give the same key both roles, so they fit either reading and don't support the misdelivery one.

### Probe check (no flaws that affect the verdict)
- **Isolation.** Each case builds a fresh `Env` with its own `InMemoryAwsCloud` and GUID-suffixed names (`probe-v4/Program.cs:162`). The process-wide caches from 0069 therefore cannot leak between cases or items.
- **Settings.** `SchedulerFactory` sets `UseMessageTopicAsTarget` and `SchedulerTopicOrQueue` exactly as the output reports (`:101-107`).
- **The target is read from the schedule itself**, via `GetSchedule` (`:116-121`), and fired with the real `FakeEventBridgeScheduler` (`:345`). Delivery is counted per queue (`:375-380`).
- **The exception text** `Queue or Topic for Scheduler message not found` appears only at V4 `:293` and V3 `:292`, so the default-setting case can only have thrown from there.
- **The V3 run is genuine.** `probe-v4/bin/v3/probe-v4.deps.json` resolves `AWSSDK.Core/3.7.501.1` and `AWSSDK.SQS/3.7.502.57`, and `bin/v3` contains `Paramore.Brighter.MessageScheduler.AWS.dll` (the V3 package). So V3 code ran on SDK v3, and InMemoryAws 2.0.0 works under SDK 3.7.
- **Raw SNS delivery** drops the `Subject` (`:94-96`). This explains `subject=` in the SNS row, but the misdelivery shows in the queue counts and the `TopicArn`, not the subject.

## Evidence
- [x] **Real AWS (eu-west-1, 2026-11-29): confirmed on V4 and V3.** With `UseMessageTopicAsTarget = false` and real schedules left to fire:
  - SQS: the schedule targets the user's queue URL. The `FireAwsScheduler` wrapper arrived on the user queue (1 message); the scheduler queue got 0.
  - SNS: the schedule targets the user's topic ARN. The wrapper arrived via the user topic; the scheduler topic's queue got 0.
  - Control: request scheduling on the same factory targets the scheduler queue or topic.
  - Default `UseMessageTopicAsTarget = true` with a missing message topic and an existing scheduler queue: `ScheduleAsync` threw `InvalidOperationException: Queue or Topic for Scheduler message not found`.
  - Output: `real-probe-v4.out` and `real-probe-v3.out`, item 3. Probe source: `real-probe/Program.cs`, driver `real-probe.sh`. Every resource was tagged `Environment=Test`, prefixed with the run name and deleted by the same command; the closing sweep found 0 left over.

- [x] **Code-trace.** User topic → V4 `AwsScheduler.cs:263` builds the wrapper on `scheduler.SchedulerTopic` → `:271` and `:282` resolve `message`, not `schedulerMessage` → `:298`/`:303` and `:343`/`:348` key on `message.Header.Topic.Value` → `:278`/`:289` put the user's ARN or URL into the target `Input` → `:293` throws when the user's name doesn't resolve. V3 is the same at `:261`, `:269`, `:281`, `:297`, `:322` and `:292`.
- [x] **Red repro, already observed.** In `probe-v4.out:55-69` and `probe-v3.out:55-69`:
  - **SQS (false):** the target `QueueUrl` is `…/user-q-…` (`:57`). The scheduler queue has 0 messages (`:58`); the user queue has 1, with subject `FireAwsScheduler` and a wrapper body (`:59-60`).
  - **SNS (false):** the target `TopicArn` is `…:user-t-…` (`:63`). The scheduler queue has 0 messages and the user queue has 1 (`:64-66`).
  - **Control:** request scheduling targets `sched-q` / `sched-t` (`:61`, `:67`).
  - **Default setting:** `ScheduleAsync threw InvalidOperationException` (`:69`).
- **Assertions a regression test would make that fail today.** Use the V4 in-memory pattern from `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/Sqs/When_no_sns_topics_exist_should_schedule_a_message_to_its_queue.cs:39-86`, with GUID-unique names because of the static caches.
  1. **Separate queues, `UseMessageTopicAsTarget = false`.** Create `sched-q` and `user-q`, set `SchedulerTopicOrQueue = sched-q`, schedule a message on `user-q`, and call `FireScheduleIfDueByAsync`. Assert that exactly one message is received from `sched-q`, that its body deserialises to `FireAwsScheduler`, and that its `Message` is equivalent to the scheduled message. Also assert `user-q` is empty. Today `Assert.Single` on `sched-q` fails with 0 messages. A cheaper alternative is to assert the `CreateSchedule` target `Input.QueueUrl` ends with `/sched-q-…`; today it is `/user-q-…`.
  2. **Default `true`, message topic missing, `SchedulerTopicOrQueue = sched-q` exists.** Assert `ScheduleAsync` does not throw and that `sched-q` then holds one `FireAwsScheduler`. Today it throws `InvalidOperationException` from `:293`.

### Suggested-Fix Assessment

The record doesn't propose a fix. The cause implies the wrapper branch should resolve its target from `schedulerMessage` (whose topic is `scheduler.SchedulerTopic`), not `message`: V4 `:271` and `:282`, V3 `:269` and `:281`.

| Setting | Expected behaviour after the change | Against ADR 0024 |
|---|---|---|
| `UseMessageTopicAsTarget = true`, message topic/queue exists | Direct to the user's topic or queue, unwrapped (`:234-254`, unchanged) | **CONFIRMED** (`:223`, `:262-263`) |
| `UseMessageTopicAsTarget = true`, message topic/queue missing, `SchedulerTopicOrQueue` exists | Wrapper goes to `SchedulerTopicOrQueue` (SNS first, then SQS). `AwsSchedulerFiredHandler` → `FireSchedulerMessage` → `OutboxProducerMediator.cs:541-544` then re-posts the inner message through the producer to its own topic | **CONFIRMED** (`:263`: "otherwise it'll be via fire scheduler SNS/SQS") |
| `UseMessageTopicAsTarget = false` | Wrapper always goes to `SchedulerTopicOrQueue`, whether or not the user's topic exists. The user's topic is never looked up | **CONFIRMED** (`:264-265` plus the subscription at `:240-246`; XML doc `AwsSchedulerFactory.cs:43-47`) |
| Either setting, wrapper needed, `SchedulerTopicOrQueue` empty | Throw, because there is no destination | **PARTIAL.** The ADR is silent. Throwing follows from the empty default, but a clearer message would help (see Scope Notes) |

- **Request scheduling is unchanged.** There `message == schedulerMessage` (`:257-258`), so the change is a no-op for that path.
- **The fix must land in V3 and V4 together.**

## Scope Notes
- **Default `SchedulerTopicOrQueue = RoutingKey.Empty`** (`AwsSchedulerFactory.cs:47`; `RoutingKey.Empty` is `new(string.Empty)`, `RoutingKey.cs:61`, so `Value` is `""`, never null, and `ConcurrentDictionary` won't throw).
  - **Today:** an empty name never reaches the wrapper lookups for message scheduling. It only reaches request scheduling, where `""` goes through the same lookups.
  - **After the change**, with the wrapper needed and the name empty:
    - V4 `GetTopicAsync("")` runs `ListTopics` through every page (`:322-335`). `IsNamed` never matches `""`, because an ARN's last segment is never empty (`:338-339`). It caches `s_topic[""] = null`.
    - `GetQueueAsync("")` calls `GetQueueUrlAsync("")` (`:361`). Whatever happens, SDK-side validation or a service error, the bare `catch` (`:365-368`) caches null.
    - The branch throws the same `InvalidOperationException` (`:293`).
    - V3 is similar, but `FindTopicAsync("")` (`:314`) also scans every page and is not wrapped. An SNS access or throttling error would surface there instead.
  - **Net effect for default-config users:** the same exception, plus one full `ListTopics` scan and one failing `GetQueueUrl` per process.
  - **Behaviour change:** with `UseMessageTopicAsTarget = false` and `SchedulerTopicOrQueue` unset, users today get the wrapper on their own channel. After the change they get an exception. This is release-note worthy.
  - **Worth considering:** a guard such as `if (RoutingKey.IsNullOrEmpty(scheduler.SchedulerTopic)) throw new InvalidOperationException("…set SchedulerTopicOrQueue…")` before the lookups. It avoids the pointless calls and gives a clear error.
- **Interaction with the 0069 static caches** (`s_topic` and `s_queueUrl`, keyed by name only: V4 `:36-37`, V3 `:34-35`; `bugfixes/0069-aws-scheduler-sticky-lookup-cache/bugfix.md`).
  - **The two fixes are independent and neither hides the other.**
    - 0069's repro (`StaticLookupCaches`, `probe-v4/Program.cs:423-439`, with `useMessageTopicAsTarget: true` and no `SchedulerTopicOrQueue`) still prints the same lines after this fix: the user-name miss is cached, and the `""` lookup also misses.
    - In 0069 case (b), the change adds one faulted `GetQueueUrl("")` during the failure window, but "calls after recovery" stays at 0.
  - **The 0068 fix makes sticky user-topic misses fail over.** After the change, a cached user-topic miss falls back to the wrapper on the scheduler destination instead of throwing forever. The flip side is that a user topic created later keeps being routed through the wrapper until the process restarts.
  - **A single failed lookup of the scheduler name breaks every wrapped message schedule in the process.** Today that already happens for request scheduling, per 0069. The cross-connection leak also starts to apply to the scheduler ARN or URL.
  - **Regression tests need unique names per test**, or they will read each other's cached results.
- **Lost SNS subject under raw delivery.** No receiving code depends on `Subject == FireAwsScheduler`.
  - **Sender side.** SNS `ToPublishRequest` puts the subject only in the `Publish` `Subject` field (`:404`), not in `MessageAttributes` (`:380-391`). Raw delivery therefore drops it (see 0067).
  - **Consumer side.**
    - Subscriptions map the message by request type: `MapRequestType = getRequestType ?? (message => requestType!)` (`Subscription.cs:224`).
    - `AwsSchedulerFiredHandler` (`AwsSchedulerFiredHandler.cs:12-41`) branches on `Message`/`RequestType`, never on the subject.
    - The only subject check in `src` is the sender-side re-wrap guard at `:258`.
  - **Message type survives.** `message-type` = `MT_COMMAND` travels as an attribute (`:387`), and `FireAwsScheduler` is a `Command` (`FireAwsScheduler.cs:9`), so `MT_COMMAND` is correct for the wrapper. The inner message keeps `MT_EVENT` inside the body, as the probe body at `probe-v4.out:57` shows.
  - **The sample would still work.** Its receiver subscription uses the default `rawMessageDelivery = true` (`SqsAttributes.cs:34`) and maps by type.
  - Conclusion: the empty subject is cosmetic for this bug and stays in 0067's scope.
- **V3 parity.** The code is the same. For the V3 regression test there are two corrections to the record:
  - **The "URL routing keys avoid lookups" idea is half right.** `GetTopicAsync` runs first, and `Arn.IsArn` fails for an SQS URL, so `FindTopicAsync(url)` still calls SNS `ListTopics` (`:307-316`). Only the SNS-ARN variant avoids every lookup: user ARN A, scheduler ARN B, `UseMessageTopicAsTarget = false`, and `MakeRole = Assume` with a role ARN (`AwsSchedulerFactory.cs:94`). The test would then assert that the `CreateSchedule` body recorded by `InMemoryDeadlineHttpHandler.Requests` (`tests/Paramore.Brighter.AWSScheduler.Tests/TestDoubles/InMemoryDeadlineHttpHandler.cs:7`, `:17-18`) has `Target.Input.TopicArn == B`.
  - **InMemoryAws is also an option for V3.** The V3 probe build ran on AWSSDK 3.7 with InMemoryAws 2.0.0, so the V3 test project (which doesn't reference it today) could add the centrally pinned `InMemoryAws` (`Directory.Packages.props:72`) and copy the V4 fire-and-receive test.
- **Existing tests.**
  - **The eight Via_FireScheduler tests do not need to change to stay green.** Each sets `SchedulerTopicOrQueue = routingKey`, the same name as the message topic. After the change the wrapper resolves the same name and lands on the same channel.
    - V4 and V3 SNS: `:32`, `:59-60`, `:66-69`.
    - V4 and V3 SQS: `:32`, `:48-50`, `:57-59`.
  - **But they cannot tell right from wrong.** They are also `[Trait("Fragile", "CI")]` (`:11`/`:12`) and need real AWS. Giving them separate scheduler and user names would make them discriminating; that's optional.
  - **The other scheduler tests are unaffected.**
    - The `UseMessageTopicAsTarget = true` message tests always have an existing target, so they return at `:234-254`.
    - The request tests already use the scheduler message.
    - The two culture tests use the direct path.
- **Not affected.** `ReScheduler*` (V4 `:124-160`) updates the existing schedule's time and never recomputes the target. `Cancel` is unaffected too.
- **Small corrections to the record's citations.**
  - V4 SNS Via_FireScheduler: `:67` is `var routingKey = new RoutingKey(_topicName)`; the `MessageHeader` is at `:69`.
  - `bugfixes/0066-aws-scheduler-timestamp-precision/bugfix.md:137` cites V4 `:270`/`:281` and V3 `:268`/`:280`. These are one line off from the current `:271`/`:282` and `:269`/`:281`.

## Regression Test
Not part of this change. The regression tests for this fix run the scheduler against InMemoryAws, with fakes for EventBridge Scheduler, IAM and STS. Upstream has no such test harness yet, so they are kept out of this change along with it. They were observed red before the fix and green after it, in V3 and V4.

## Fix
V4 and V3 `AwsScheduler.CreateTargetAsync`:
- The wrapper's topic and queue are now looked up from `schedulerMessage`, whose topic is `SchedulerTopicOrQueue`, not from the user's `message`.
- If the wrapper is needed and its topic is empty, scheduling throws `ConfigurationException` before any lookup. The `SchedulerTopicOrQueue` XML docs (`AwsSchedulerFactory.cs`) now say so.
