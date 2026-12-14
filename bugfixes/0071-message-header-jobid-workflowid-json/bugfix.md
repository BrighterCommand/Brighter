# Bugfix: MessageHeader.JobId and WorkflowId are get-only, so a System.Text.Json round trip drops them (seen on the AWS scheduler's FireAwsScheduler wrapper)

**Status**: Fixed

## Symptom

A message scheduled through the AWS scheduler's `FireAwsScheduler` wrapper comes back with `WorkflowId` and `JobId` set to `null` when the schedule fires. The header no longer equals the header that was scheduled.

The serialized wrapper body does contain both values. They are lost when the body is deserialized:

```
################ item 7
  MessageHeader get-only properties: JobId, WorkflowId
  serialized header has workflowId: True, jobId: True
  before: WorkflowId=workflow-7, JobId=job-7
  after : WorkflowId=<null>, JobId=<null>
  header equal after the round trip: False
```

**Reproduction (observed).** The probe method `Probes.WrapperHeaderRoundTrip`, in `probe-v4/Program.cs:488`, does the following:

- Builds a `Message` whose header was created with `workflowId: new Id("workflow-7"), jobId: new Id("job-7")`.
- Serializes `new FireAwsScheduler { Id = "schedule-1", Async = true, Message = message }` with `JsonSerialisationOptions.Options`. This is what `CreateTargetAsync` does.
- Passes that body to `new AwsSchedulerFiredMapper().MapToRequest(...)`.

Both outputs show the same result:

- `probe-v4.out:93-98` (V4 scheduler).
- `probe-v3.out:93-98` (V3 scheduler).

The body contains `"workflowId":"workflow-7"` and `"jobId":"job-7"`. Both come back `null`, and `MessageHeader.Equals` returns false. Reflection over the public instance properties of `MessageHeader` finds `JobId` and `WorkflowId` as the only ones with no setter.

## Suspected Location

**The type: `src/Paramore.Brighter/MessageHeader.cs`**

- `JobId` is `public Id? JobId { get; }` (`:237`). `WorkflowId` is `public Id? WorkflowId { get; }` (`:379`). Neither has a setter or an `init`.
- Both have `[JsonConverter(typeof(IdConverter))]` (`:235`, `:377`), so System.Text.Json writes them.
- Only the full constructor (`:411-453`) sets them, at `:441-442`.
- The other `Id` properties can be set: `MessageId { get; init; }` (`:249`) and `CorrelationId { get; set; }` (`:193`). So can `TimeStamp { get; init; }` (`:329`).
- There is a public parameterless constructor, "Intended for serialization" (`:381-387`).
- `MessageHeader` has no `[JsonConstructor]` and no `[JsonInclude]`.
- `JsonSerialisationOptions.cs:33-44` registers no `Message` or `MessageHeader` converter.
- No `JsonConverter<Message>` or `JsonConverter<MessageHeader>` exists anywhere under `src/`.
- `Message`'s `[JsonConstructor]` (`Message.cs:142-144`) takes `(MessageHeader header, MessageBody body)`, so the header inside it is still built through the parameterless constructor.
- `Equals` compares both properties (`:533-534`).
- Both properties carry the remark "Reserved for future use, currently not used in Brighter" (`:233`, `:376`).

**Where it was seen: the AWS scheduler wrapper path**

- V4, `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`:
  - `CreateTargetAsync` (`:229`) builds the wrapper at `:257-269`.
  - The user's message is serialized into the body at `:265-267`, as `new FireAwsScheduler { Id = id, Async = async, Message = message }` with `JsonSerialisationOptions.Options`.
- V3, `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`: the same code at `:254-266`.
- When the schedule fires, `AwsSchedulerFiredMapper.MapToRequest` deserializes the body. That is `JsonSerializer.Deserialize<FireAwsScheduler>(message.Body.Value, JsonSerialisationOptions.Options)` at V4 `FireAwsScheduler.cs:63-64` and V3 `FireAwsScheduler.cs:63-64`.

**What happens after the schedule fires**

1. `AwsSchedulerFiredHandler` sends `new FireSchedulerMessage { ..., Message = command.Message }` (V4 `AwsSchedulerFiredHandler.cs:16-20`, V3 `:18-19`).
2. `FireSchedulerMessageHandler` Posts that command (`src/Paramore.Brighter/Scheduler/Handlers/FireSchedulerMessageHandler.cs:15-22`).
3. `OutboxProducerMediator.CreateMessageFromRequest` and `CreateMessageFromRequestAsync` return `scheduler.Message` as it is, without a mapper (`OutboxProducerMediator.cs:541-544`, `:566-569`). So the header that reaches the outbox is the deserialized one, with nulls.
4. Outboxes persist the two fields:
   - Relational: `RelationDatabaseOutbox.cs:1660-1661`.
   - DynamoDB: V4 `MessageItem.cs:262-263`, V3 `src/Paramore.Brighter.Outbox.DynamoDB/MessageItem.cs:262-263`.
   - MongoDB: `OutboxMessage.cs:57-58`.
   - Firestore: `FirestoreOutbox.cs:1385-1392`.
5. The fired message has the original `MessageId`, so what happens in the outbox depends on the outbox (unverified):
   - The relational outbox ignores a duplicate `MessageId` (`RelationDatabaseOutbox.cs:117`), so if the original row exists it keeps its values.
   - DynamoDB writes with `SaveAsync` (`DynamoDbOutbox.cs:1445`), which is a put. That probably overwrites the row with null `JobId` and `WorkflowId`.

**Impact on the AWS wire is limited.**

- The AWSSQS gateways never carry these fields. `grep -i "workflowid|jobid"` finds nothing in `src/Paramore.Brighter.MessagingGateway.AWSSQS` or `src/Paramore.Brighter.MessagingGateway.AWSSQS.V4`.
- The AWS scheduler projects do not reference them either.
- So an SNS or SQS consumer sees `null` whether or not a scheduler is involved. On AWS, the loss can only be seen in-process between fire and dispatch, and in the outbox row.

**Who sets these fields.**

- No production code in Brighter creates a header with a new `workflowId` or `jobId`. The only `workflowId:` and `jobId:` arguments under `src/` copy values that already exist:
  - `AzureServiceBusRequeueScheduler.cs:227` copies from the header.
  - The outbox readers (`RelationDatabaseOutbox.cs:1860-1861`, `OutboxMessage.cs:253-254`, `FirestoreOutbox.cs:1530-1531`) copy from storage.
- Values come from user mappers. The core test double shows the pattern: it reads them from the request context with `workflowId: Context.GetWorkflowId(), jobId: Context.GetJobId()` (`tests/Paramore.Brighter.Core.Tests/CommandProcessors/TestDoubles/MyCommandMessageMapper.cs:52-53`), using `RequestContextExtensions.cs:89` and `:210`.
- Request scheduling is different. `ScheduledRequestContext` has settable `JobId` and `WorkflowId` (`ScheduledRequestContext.cs:62`, `:66`) and restores them into the context bag (`:131-134`). Only message scheduling, which carries a `Message`, loses them.

**Other sites with the same cause.** Each one round-trips a `Message` through System.Text.Json with `JsonSerialisationOptions.Options`.

- **Azure Service Bus scheduler:** serialized at `src/Paramore.Brighter.MessageScheduler.Azure/AzureServiceBusScheduler.cs:47-49` and `:220-222`, deserialized at `FireAzureScheduler.cs:63-64`, then re-sent at `AzureSchedulerFiredHandler.cs:19`.
- **Hangfire:** serialized at `src/Paramore.Brighter.MessageScheduler.Hangfire/HangfireMessageScheduler.cs:179-180`, deserialized at `BrighterHangfireSchedulerJob.cs:18`.
- **Quartz:** serialized at `src/Paramore.Brighter.MessageScheduler.Quartz/QuartzScheduler.cs:40-42` and `:168-170`, deserialized at `QuartzBrighterJob.cs:18`.
- **TickerQ:** serialized at `src/Paramore.Brighter.MessageScheduler.TickerQ/TickerQScheduler.cs:243-245`, deserialized at `TickerQBrighterJob.cs:42`.
- **MQTT gateway:** the whole `Message` is the payload. It is written at `MQTTMessagePublisher.cs:80` and read at `MqttMessageCreator.cs:55-56`. Here the values do reach the consumer and are lost, which makes this more serious than the AWS path.
- **Postgres gateway:** the whole `Message` is the row content.
  - Written at `PostgresMessageProducer.cs:66`, `:95`, `:117` and `:146`.
  - Read at `PostgresMessageConsumer.cs:494`, `:511` and `:528`.
  - Requeue writes the already-reduced message back at `:352` and `:465`.
  - As with MQTT, the values reach the consumer and are lost.

**Checked and not affected**

- `src/Paramore.Brighter/InMemoryScheduler.cs`: messages are held as an in-memory `FireSchedulerMessage` (`:82`, `:191`) and fired from the timer state (`:312-319`). Only requests are serialized (`:127`, `:237`).
- `InMemoryOutbox` keeps a reference to the `Message` (`InMemoryOutbox.cs:60`) and does not serialize it.

**Why existing tests miss it.** The gateway assertions compare header fields one by one and leave out `JobId` and `WorkflowId`, although their builders set random values for both (MQTT `DefaultMessageBuilder.cs:57`, `:70`).

- `tests/Paramore.Brighter.MQTT.Tests/DefaultMessageAssertion.cs:44-66`.
- `tests/Paramore.Brighter.PostgresSQL.Tests/DefaultMessageAssertion.cs:46-` follows the same pattern.

**Where a regression test could sit, running in CI.**

- This is pure logic in core. The test can go in `tests/Paramore.Brighter.Core.Tests/MessageSerialisation/`.
- The pattern to follow is `When_A_Bag_Key_Round_Trips_Through_Brighter_Json_Options.cs:30-48` (`BagKeyRoundTripTests`). It serializes a `MessageHeader` with `JsonSerialisationOptions.Options`, deserializes it back to `MessageHeader`, and asserts on one field.
- A second case could wrap a `Message` the way `FireSchedulerMessage` does, so the scheduler shape is covered without AWS.
- Related header round-trip tests in that folder use Newtonsoft (`When_Round_Tripping_A_Message_Header_Through_Newtonsoft.cs`, `When_Message_Header_Custom_Properties_Cross_Stj_And_Newtonsoft.cs`).

**Noted, but a different cause.** `MessageHeader.Copy()` (`:459-481`) also drops `WorkflowId` and `JobId`, along with several other fields. It does this through its constructor arguments, not through JSON.

## Root-Cause Hypothesis

**1. Primary cause.** System.Text.Json serializes every public readable property, so `jobId` and `workflowId` are written. When it deserializes `MessageHeader`, which has no `[JsonConstructor]`, it uses the public parameterless constructor (`MessageHeader.cs:384`). It then assigns only the properties that have a setter or `init`. A get-only auto-property has neither, so the incoming `jobId` and `workflowId` values are skipped without any error, and both stay `null`.

This explains why the probe shows `serialized: True` but `after: <null>`. It also explains why these are the only two members lost: every other public property can be set. It can be disproved by asserting that a `MessageHeader` built with both ids, serialized and deserialized with `JsonSerialisationOptions.Options`, still has them.

**2. The cause is in core, not in the AWS scheduler.** Every component that sends a `Message` through System.Text.Json and builds the header again on the other side loses the two values in the same way. That covers the AWS, Azure, Hangfire, Quartz and TickerQ schedulers and the MQTT and Postgres gateways. For AWS the effect stays local, because SNS and SQS never carry the fields. For MQTT and Postgres it reaches the consumer.

**3. Newtonsoft (hypothesis, not checked).** `MessageHeader` also has `[Newtonsoft.Json.JsonConverter]` attributes on both properties (`:236`, `:378`). Newtonsoft also cannot assign a get-only auto-property when it uses a parameterless constructor. So Newtonsoft round trips may lose the values too. No production `JsonConvert.DeserializeObject<Message>` or `<MessageHeader>` call was found under `src/`, only in the core tests.

**Suggested direction (UNVERIFIED — to be proven or refuted in /bugfix:confirm).** Let System.Text.Json set the two properties, matching the other `Id` properties (`MessageId { get; init; }`), for example with `init`. Decide whether to give Newtonsoft the same treatment. Then pin the round trip with a core test.

## Confirmed Root Cause
**Verdict:** CONFIRMED. `MessageHeader.JobId` and `MessageHeader.WorkflowId` are get-only auto-properties. Both serializers write them, and neither can set them on read: System.Text.Json (STJ) with `JsonSerialisationOptions.Options`, and Newtonsoft with its defaults. The record describes the cause correctly. The scope is wider than it says (the MsSql gateway is affected too), and its outbox and AWS-path impact claims need correcting.

When STJ deserializes a `MessageHeader`, it builds it with the public parameterless constructor (`src/Paramore.Brighter/MessageHeader.cs:384-387`). It then assigns only properties that have a setter or `init`.

- **No setter.** `JobId` (`:237`) and `WorkflowId` (`:379`) are `{ get; }` only. The full constructor is the only thing that sets them (`:441-442`).
- **Still written.** Both carry `[JsonConverter(typeof(IdConverter))]` (`:235`, `:377`) and `[Newtonsoft.Json.JsonConverter(typeof(NIdConverter))]` (`:236`, `:378`). Both serializers therefore write them as plain strings.
- **Read back as null.** On read, the incoming `jobId` and `workflowId` tokens match a property that cannot be set. They are skipped without an error and both stay `null`.

**Refutation attempts, all failed:**

- **Options.** `JsonSerialisationOptions` (`src/Paramore.Brighter/JsonConverters/JsonSerialisationOptions.cs:25-44`):
  - It sets no `TypeInfoResolver`, so the reflection-based `DefaultJsonTypeInfoResolver` is used with no `Modifiers`.
  - It sets no `PreferredObjectCreationHandling`, so the default `Replace` applies, and Replace never assigns a property that has no setter.
  - It sets no `IncludeFields`, so the compiler-generated backing field is not reachable.
  - Even `Populate` would not help: `Id` is a `record` (`src/Paramore.Brighter/Id.cs:38`) handled by a custom `JsonConverter<Id>` (`IdConverter.cs`), and STJ does not populate converter-backed values.
- **Customisations under `src/`.** A grep finds no `JsonObjectCreationHandling`, `TypeInfoResolver`, `.Modifiers`, `JsonSerializerContext`, `[JsonSerializable]`, `[JsonInclude]`, or `[JsonConstructor]` on `MessageHeader`.
- **Converters.** There is no `JsonConverter<Message>` or `JsonConverter<MessageHeader>`. The converters registered at `:33-44` handle `string`, `object`, `Dictionary<string, object>`, enums and value types only.
- **`Message`.** Its `[JsonConstructor]` (`src/Paramore.Brighter/Message.cs:142-144`) takes `(MessageHeader header, MessageBody body)`, so the nested header still goes through the parameterless constructor.
- **Replaced options.** The only production place that swaps the options is `ConfigureJsonSerialisation` (`src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:866-873`). It copies the current options and runs a user callback. Out of the box it adds nothing that could set these properties. A user could add a resolver modifier there, but nothing in Brighter does.
- **Only these two.** Reflection in the probe lists `JobId` and `WorkflowId` as the only public instance properties with no setter. Both other `Id` members can be set: `MessageId { get; init; }` (`:249`) and `CorrelationId { get; set; }` (`:193`), as can `TimeStamp { get; init; }` (`:329`). So the loss is limited to these two members.
- **Other fields round-trip.** `tests/Paramore.Brighter.MQTT.Tests/DefaultMessageAssertion.cs:44-66` checks every other header field over the same STJ `Message` round trip and does not fail on them. That is indirect evidence, not a direct proof.

**Newtonsoft (the record's third hypothesis) has now been observed, not just inferred.**

- `probe-v4-newtonsoft.out` (item 7n, the probe's `NewtonsoftHeaderRoundTrip` at `probe-v4/Program.cs:489-496`) prints `json has WorkflowId: True, JobId: True` and then `after : WorkflowId=<null>, JobId=<null>`. That run used default `JsonConvert` settings, Newtonsoft assembly 13.0.0.0.
- Newtonsoft's default contract resolver also cannot write a property that has no setter.
- No production code under `src/` calls `JsonConvert.*` or `Newtonsoft.Json.JsonSerializer` (grep, excluding `NJsonConverters/`). So the Newtonsoft loss only matters to users who serialize headers with Newtonsoft themselves.

## Evidence
- [x] **Real AWS (eu-west-1, 2026-11-29): confirmed on V4 and V3.** A message with `workflowId: workflow-7` and `jobId: job-7` was scheduled with `UseMessageTopicAsTarget = false`, and a real schedule fired the `FireAwsScheduler` wrapper. Reading it back through `AwsSchedulerFiredMapper` gave `WorkflowId = <null>` and `JobId = <null>` on both the SQS and the SNS path.
  - Output: `real-probe-v4.out` and `real-probe-v3.out`, item 3 (the "item 7" lines). Probe source: `real-probe/Program.cs`, driver `real-probe.sh`. Every resource was tagged `Environment=Test`, prefixed with the run name and deleted by the same command; the closing sweep found 0 left over.

- [x] **Code-trace: the AWS wrapper path (the reported symptom).**
  1. `CreateTargetAsync` (V4 `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs:229`) serializes `new FireAwsScheduler { Id = id, Async = async, Message = message }` with `JsonSerialisationOptions.Options` at `:265-267`. V3 does the same at `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs:263-265`.
  2. When the schedule fires, `AwsSchedulerFiredMapper.MapToRequest` deserializes it with `JsonSerializer.Deserialize<FireAwsScheduler>(…, JsonSerialisationOptions.Options)` (V4 and V3 `FireAwsScheduler.cs:64`). `FireAwsScheduler.Message` is a plain settable `Message?`, so its header goes through the parameterless constructor and both ids are lost here.
  3. `AwsSchedulerFiredHandler` sends `FireSchedulerMessage { Message = command.Message }` (V4 and V3 `AwsSchedulerFiredHandler.cs:19`).
  4. `FireSchedulerMessageHandler` calls `Post` or `PostAsync` (`src/Paramore.Brighter/Scheduler/Handlers/FireSchedulerMessageHandler.cs`).
  5. `Post` (`CommandProcessor.cs:714-720`) leads to `DepositPost` (`:863`). That calls `CreateMessageFromRequest` (`:881`), which returns `scheduler.Message` unchanged (`OutboxProducerMediator.cs:541-544`; async `:566-569`). It then calls `CallAddToOutbox` (`:886`), which leads to `OutboxProducerMediator.AddToOutbox` (`:321-352`).
  6. **The scheduled-message path does not skip the outbox add.** The reduced header is written to the outbox.
  7. `ClearOutbox` (`CommandProcessor.cs:1398`, then `OutboxProducerMediator.cs:398`) **reads the message back from the outbox** with `_outBox.Get(posts)` and dispatches what it reads. So what goes on the wire is whatever the outbox now holds.
- [x] **Red repro (already observed, executable, no infrastructure needed).**
  - `probe-v4.out:93-98` and `probe-v3.out:93-98` (item 7) show `serialized header has workflowId: True, jobId: True`, then `after : WorkflowId=<null>, JobId=<null>`, and `header equal after the round trip: False`.
  - That output comes from `Probes.WrapperHeaderRoundTrip`, now at `probe-v4/Program.cs:498`. The record cites `:488`, but the file was edited after the run and `:488` is now the item-7 comment above the Newtonsoft probe.
- [x] **Core regression test 1: STJ header round trip.** It goes in `tests/Paramore.Brighter.Core.Tests/MessageSerialisation/`, following `When_A_Bag_Key_Round_Trips_Through_Brighter_Json_Options.cs:30-48`.
  - Arrange: `var header = new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT, workflowId: new Id("workflow-7"), jobId: new Id("job-7"));`
  - Act: `var json = JsonSerializer.Serialize(header, JsonSerialisationOptions.Options);`, then `var back = JsonSerializer.Deserialize<MessageHeader>(json, JsonSerialisationOptions.Options);`
  - Assert: `Assert.Equal(new Id("workflow-7"), back!.WorkflowId); Assert.Equal(new Id("job-7"), back.JobId);`
  - It fails today with `Expected: workflow-7, Actual: null`. That is the probe's result for a nested header, and a top-level header goes through the same parameterless-constructor path.
- [x] **Core regression test 2: a `Message` wrapped the way the schedulers wrap it.**
  - Serialize `new FireSchedulerMessage { Id = Id.Random(), Async = true, Message = new Message(header, new MessageBody("payload")) }` with `JsonSerialisationOptions.Options`.
  - Deserialize it with `JsonSerializer.Deserialize<FireSchedulerMessage>(json, JsonSerialisationOptions.Options)`.
  - Assert `back.Message.Header.WorkflowId` and `.JobId` equal the originals.
  - This is the exact shape used by Hangfire (`BrighterHangfireSchedulerJob.cs:18`), Quartz (`QuartzBrighterJob.cs:18`) and TickerQ (`TickerQBrighterJob.cs:42`). It is the same shape as `FireAwsScheduler` and `FireAzureScheduler`, which also expose a settable `Message` property, so AWS needs no test of its own. `FireSchedulerMessage` lives in core (`src/Paramore.Brighter/Scheduler/Events/FireSchedulerMessage.cs`).
- [x] **Optional third case: the Newtonsoft header round trip.**
  - `JsonConvert.DeserializeObject<MessageHeader>(JsonConvert.SerializeObject(header))` should keep both ids. It fails today (item 7n).
  - Add it only if the fix is meant to cover Newtonsoft; see the Suggested-Fix Assessment.
- [x] **What the existing Newtonsoft tests imply: they cannot catch this.**
  - `When_Round_Tripping_A_Message_Header_Through_Newtonsoft.cs` only serializes, and asserts on Topic, ReplyTo, TraceParent and TraceState.
  - `When_round_tripping_a_message_header_through_newtonsoft_should_preserve_content_type.cs` does deserialize, but builds the header without `workflowId` or `jobId` and asserts on neither.
  - `When_Message_Header_Custom_Properties_Cross_Stj_And_Newtonsoft.cs` compares only four serialized values.
  - None of the core MessageSerialisation tests mention JobId or WorkflowId.
  - `NIdConverter` (`src/Paramore.Brighter/NJsonConverters/NIdConverter.cs:30-54`) reads and writes a plain string correctly. The loss is in property assignment, not in the converter.

### Suggested-Fix Assessment

**CONFIRMED** (adding `init` to both properties), with one note on Newtonsoft.

- **It fixes the proven cause.** With `public Id? JobId { get; init; }` and `public Id? WorkflowId { get; init; }`, STJ's reflection resolver gets a setter and assigns both properties. This is the same mechanism that already restores `MessageId` (`:249`) and `TimeStamp` (`:329`), and `Message.Header` (`Message.cs:65`).
- **It probably fixes Newtonsoft too.** An `init` accessor is a public set method marked with `modreq(IsExternalInit)`. Newtonsoft's `DefaultContractResolver` sees a public setter and marks the property writable. This is **unverified**: the optional third test would prove it.
- **No polyfill problem.** On `netstandard2.0`, `IsExternalInit` already comes from the internal polyfill `src/Paramore.Brighter/Polyfill/CompilerServices.cs:4`, which `MessageId` and `TimeStamp` already depend on. The target frameworks are `netstandard2.0;net8.0;net9.0;net10.0` (`src/Directory.Build.props:42`).
- **Binary compatibility: additive.** `get_JobId` and `get_WorkflowId` keep their signatures. Adding a `set_*` method does not break compiled callers. The repo has no `PublicAPI.*.txt` and no ApiCompat or package-validation baseline to update.
- **Source compatibility: additive.** Callers gain the option of setting the properties in an object initializer (`new MessageHeader { JobId = … }`). Anything that reflects over `CanWrite` sees a change, but no code under `src/` does `typeof(MessageHeader)` reflection.
- **Rejected alternatives.**
  - `[JsonConstructor]` on the 19-parameter constructor would change how every field is bound and adds risk.
  - `[JsonInclude]` with a private setter works for STJ but needs a separate attribute for Newtonsoft.
  - `init` matches the existing convention, so it is the smallest change.
- **Not changed by the fix: the remarks.** "Reserved for future use, currently not used in Brighter" (`:233`, `:376`) stays accurate. Consider whether to keep it.
- **Out of scope: `MessageHeader.Copy()`.** `Copy()` (`:459-481`) drops `WorkflowId` and `JobId`, but also `Source`, `Type`, `DataSchema`, `Subject`, `TraceParent`, `TraceState`, `Baggage`, `SpecVersion` and `DataRef`. That is a constructor-argument omission, not a JSON problem. It has **no callers** in `src/` or `tests/` (grep for `.Copy()`). Record it as a separate bug.

## Scope Notes
**In scope (same cause; the core fix covers them all, with no per-site change needed).**

- **AWS scheduler.**
  - V4: serialized `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs:265-267`, deserialized `FireAwsScheduler.cs:64`.
  - V3: serialized `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs:263-265`, deserialized `FireAwsScheduler.cs:64`.
- **Azure Service Bus scheduler.** Serialized `src/Paramore.Brighter.MessageScheduler.Azure/AzureServiceBusScheduler.cs:47` and `:220`, deserialized `FireAzureScheduler.cs:64`, then re-sent at `AzureSchedulerFiredHandler.cs:19`.
- **Hangfire.** Serialized `src/Paramore.Brighter.MessageScheduler.Hangfire/HangfireMessageScheduler.cs:179`, deserialized `BrighterHangfireSchedulerJob.cs:18`.
- **Quartz.** Serialized `src/Paramore.Brighter.MessageScheduler.Quartz/QuartzScheduler.cs:40-41` and `:168-169`, deserialized `QuartzBrighterJob.cs:18`.
- **TickerQ.** Serialized `src/Paramore.Brighter.MessageScheduler.TickerQ/TickerQScheduler.cs:243-244`, deserialized `TickerQBrighterJob.cs:42`.
- **MQTT gateway (confirmed: the values reach the consumer and are lost).**
  - Write: `src/Paramore.Brighter.MessagingGateway.MQTT/MQTTMessagePublisher.cs:80`, `JsonSerializer.Serialize(message, …Options)`.
  - Read: `MqttMessageCreator.cs:55-56`, `Deserialize<Message>(payload, …Options)`.
  - A consumer receives `null` today.
- **Postgres gateway (confirmed: the values reach the consumer and are lost).**
  - Write: `PostgresMessageProducer.cs:66`, `:95`, `:117`, `:146`.
  - Read: `PostgresMessageConsumer.cs:494`, `:511`, `:528`.
  - Requeue writes the already-reduced message back at `PostgresMessageConsumer.cs:352`, `:465`.
- **New, missed by the record: the MsSql gateway is affected the same way.**
  - Producer and consumer both use `MsSqlMessageQueue<Message>` (`MsSqlMessageProducer.cs:46`, `:86`; `MsSqlMessageConsumer.cs:19`, `:41`).
  - Write: `JsonSerializer.Serialize(message, …Options)` at `src/Paramore.Brighter.MessagingGateway.MsSql/SqlQueues/MsSqlMessageQueue.cs:212` and `MsSqlMessageQueue.Routing.cs:119`.
  - Read: `JsonSerializer.Deserialize<T>(json, …Options)` at `MsSqlMessageQueue.cs:136` and `:162`.
  - Requeue resends the reduced message at `MsSqlMessageConsumer.cs:348`, `:394`.
- **Gateway test blind spots** (optional hardening; these suites need live infrastructure and are not the regression test).
  - `tests/Paramore.Brighter.MQTT.Tests/DefaultMessageAssertion.cs:44-66` and `tests/Paramore.Brighter.PostgresSQL.Tests/DefaultMessageAssertion.cs` contain no JobId or WorkflowId assertions, even though the builders set random values for both (MQTT `DefaultMessageBuilder.cs:57`, `:70`; Postgres same lines).
  - The MsSql gateway assertion probably has the same gap; unverified.

**Corrections to the record's impact claims.**

- **Correction: the fired message *is* re-added to the outbox.**
  - The route is `Post`, then `DepositPost`, then `AddToOutbox` (`CommandProcessor.cs:881-886`, then `OutboxProducerMediator.cs:321-352`). Nothing skips it for `FireSchedulerMessage`; the special case only bypasses the mapper (`:541-544`).
  - `ClearOutbox` then dispatches **the copy read back from the outbox** (`OutboxProducerMediator.cs:398`), not the in-memory one.
- **Correction: the relational result depends on which outbox fires.**
  - Duplicate `MessageId` inserts are swallowed (`RelationDatabaseOutbox.cs:114-119`, `:1300-1308`, async `:1344-1351`). The in-memory outbox also ignores duplicates (`InMemoryOutbox.cs:147-149`).
  - **If the firing service's outbox already has the row:** the original values are kept, and because dispatch reads that row back, they also go out on the wire.
  - **If it does not:** a new row is inserted with nulls. That is the common case, because message scheduling is reached through producers' `SendWithDelay` on consumer requeue (for example `KafkaMessageConsumer.cs:749`, `MQTTMessageConsumer.cs:440`, `MsSqlMessageConsumer.cs:337`, `RedisMessageConsumer.cs:475`, `RmqMessageConsumer.cs:389` and `:489`), so the original row usually lives in the publishing service's outbox. Core never calls `SendWithDelay` from `OutboxProducerMediator`.
  - `CommandProcessor`'s delayed `Post`/`Send`/`Publish` schedule *requests*, not messages (`CommandProcessor.cs:348-817`). So that path, which uses `ScheduledRequestContext`, is not affected, as the record says.
- **DynamoDB: the row is overwritten.**
  - `WriteMessageToOutbox` calls `_context.SaveAsync(messageToStore, _saveConfig)` (`src/Paramore.Brighter.Outbox.DynamoDB.V4/DynamoDbOutbox.cs:1443-1449`). `_saveConfig` only sets the table name (`:117`), so there is no condition check and no duplicate guard. `MessageItem` writes `JobId = message.Header.JobId?.Value` (`MessageItem.cs:262-263`).
  - So an existing row loses both values, whether the SDK does a put or an update-with-nulls. Exactly which DynamoDB operation runs is **unverified**: that is SDK behaviour.
  - Adjacent and out of scope: the same overwrite probably also resets the row's delivered or outstanding state.
- **Unverified:** what MongoDB and Firestore do when a duplicate MessageId is added.

**Checked and not affected.**

- `AzureServiceBusRequeueScheduler.cs:165` serializes the header into a telemetry tag only; it is never read back. `CopyForRetry` (`:221-232`) copies both ids explicitly.
- The RMQ, SQS and RMQ.Async calls `JsonSerializer.Serialize(message, …)` (`RmqMessageProducer.cs:202`/`:226`, `SqsMessageConsumer.cs:233`/`:321`, `RmqMessageConsumer.cs:275`/`:303`) only write to logs or local stores; nothing deserializes them here.
- `InMemoryScheduler` and `InMemoryOutbox` are not affected, as the record says.
- AWS SNS and SQS still never carry the two fields on the wire. That is separate from this bug and unchanged by the fix.

## Regression Test
- `tests/Paramore.Brighter.Core.Tests/MessageSerialisation/When_a_message_header_round_trips_through_json_should_keep_its_job_and_workflow_ids.cs`

RED: `WorkflowId` expected `workflow-7`, actual `null`.

## Fix
`MessageHeader.JobId` and `WorkflowId` are now `{ get; init; }`, so System.Text.Json and Newtonsoft can set them when deserializing. Existing code that reads them is unaffected.
