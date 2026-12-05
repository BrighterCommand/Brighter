# Bugfix: AWS scheduler writes no `cloudeventheaders` on a direct schedule, and puts the SNS Subject only where raw delivery drops it

**Status**: Fixed

## Symptom

A message scheduled with `AwsSchedulerFactory { UseMessageTopicAsTarget = true }` is published by EventBridge Scheduler's universal target, either SQS `SendMessage` or SNS `Publish`. When it arrives, the consumer has its CloudEvents header values replaced by defaults or nulls. The same message sent through the gateway producer arrives intact.

- **Lost on every target:** `Source`, `Type`, `SpecVersion`, `DataSchema`, `TraceParent`, `TraceState`, `Baggage`.
- **Also lost on the SNS target under raw message delivery:** `Subject`. Raw delivery is Brighter's default.
- **Not lost:** `TimeStamp`, now that 0066 is fixed.

**Reproduction (observed).** The probe `CloudEventsHeadersOnDirectSchedule` is in `probe-v4/Program.cs:199-214`. It does the following:

- Builds a message with non-default CloudEvents fields.
- Runs on an `InMemoryAwsCloud` with `FakeEventBridgeScheduler`.
- Schedules the message with `UseMessageTopicAsTarget = true`, fires the schedule and receives the message with `SqsMessageConsumer`.
- Sends the same message through `SqsMessageProducer` or `SnsMessageProducer` and compares the two.
- Covers three targets: SQS, SNS with raw delivery, and SNS with the envelope.

V4 output, from `probe-v4.out` "item 1":

```
--- target SQS: expected | via the gateway producer | via the scheduler (UseMessageTopicAsTarget)
  Source         LOST  expected=https://example.com/orders-service | gateway=https://example.com/orders-service | scheduler=http://goparamore.io/
  Type           LOST  expected=com.example.order.placed | gateway=com.example.order.placed | scheduler=
  SpecVersion    LOST  expected=1.0-probe | gateway=1.0-probe | scheduler=1.0
  DataSchema     LOST  expected=https://example.com/schemas/order-placed.json | gateway=https://example.com/schemas/order-placed.json | scheduler=<null>
  Subject        same  expected=order-42 | gateway=order-42 | scheduler=order-42
  TraceParent    LOST  expected=00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01 | gateway=00-0af7...-01 | scheduler=<null>
  TraceState     LOST  expected=congo=t61rcWkgMzE | gateway=congo=t61rcWkgMzE | scheduler=<null>
  Baggage        LOST  expected=userId=alice,tenant=acme | gateway=userId=alice,tenant=acme | scheduler=
  TimeStamp      same  ...
--- target SNS raw delivery: ...
  Subject        LOST  expected=order-42 | gateway=order-42 | scheduler=<null>
  (Source, Type, SpecVersion, DataSchema, TraceParent, TraceState, Baggage LOST as for SQS; TimeStamp same)
--- target SNS envelope: ...
  Subject        same  expected=order-42 | gateway=order-42 | scheduler=order-42
  (Source, Type, SpecVersion, DataSchema, TraceParent, TraceState, Baggage LOST as for SQS; TimeStamp same)
```

- **V3 matches V4 line for line.** `probe-v3.out` "item 1" is headed "Brighter AWS SDK v3 packages" and shows the same LOST and same pattern on all three targets.
- **The values the scheduler path gets are the readers' fallbacks:**
  - `http://goparamore.io/` is `MessageHeader.DefaultSource` (`src/Paramore.Brighter/MessageHeader.cs:90`, `:311`).
  - `1.0` is `DefaultSpecVersion` (`:85`).
  - The empty `Type` is `CloudEventsType.Empty` (`:370`).
- **The existing scheduler tests cannot see this.** For example, `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/Sns/When_Scheduling_A_Sns_Message.cs:69-70` builds its header with default CloudEvents fields and no subject. Its `Assert.Equivalent` at `:89` therefore compares a default value with a default value.

**Real AWS shows raw delivery drops the SNS Subject (observed, eu-west-1).** `real-sns-raw-subject.sh` does the following:

- Creates one topic with two SQS subscriptions: `RawMessageDelivery=true` and `false`.
- Publishes with `--subject "my-subject"` and one `id` attribute.
- Receives from both queues.

Results from `real-sns-raw-subject.out`:

- The raw subscription delivers only the body and the attributes:
  ```
  === received on brighter-probe-…-raw ===
  { "Body": "hello body", "MessageAttributes": { "id": { "StringValue": "abc", "DataType": "String" } } }
  ```
- The envelope subscription carries the Subject inside the body JSON:
  ```
  === received on brighter-probe-…-env ===
  "Body": "{ \"Type\" : \"Notification\", ... \"Subject\" : \"my-subject\", \"Message\" : \"hello body\", ... }"
  ```

So the in-memory cloud's behaviour in the probe matches real SNS.

## Suspected Location

**Writers in the V4 scheduler: `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`**

- `ToPublishRequest` (`:373`) builds the SNS `Input` attributes at `:380-399`: `id`, `topic`, `contenttype`, `handledcount`, `messagetype`, `timestamp`, `correlationid`, an optional `replyto`, and `bag`.
  - There is **no `cloudeventheaders`** attribute.
  - Subject goes only into SNS's own field, `["Subject"] = message.Header.Subject` (`:404`). There is **no `subject` attribute**.
- `ToSendMessageRequest` (`:422`) builds the SQS attributes at `:424-453`.
  - There is **no `cloudeventheaders`**.
  - It does write a `subject` attribute (`:441-444`), which is why SQS keeps Subject.
- **Direct path (affected):** `CreateTargetAsync` (`:229`) with `UseMessageTopicAsTarget` calls `ToPublishRequest(topicArn, message)` at `:241` and `ToSendMessageRequest(queueUrl, message)` at `:252`, passing the user's message.
- **Wrapper path (hypothesis: not affected for the user's message).**
  - At `:258-268` the user's message is serialized whole into a `FireAwsScheduler` body with `JsonSerialisationOptions.Options`. It is sent at `:278` and `:289`.
  - When the schedule fires, `AwsSchedulerFiredHandler.cs:16-20` sends a `FireSchedulerMessage` carrying `command.Message`.
  - `OutboxProducerMediator.cs:541-544` and `:566-569` return that message unchanged, and it is published through the gateway producer, which writes `cloudeventheaders`.
  - `Source`, `Type`, `SpecVersion`, `DataSchema`, `TraceParent`, `TraceState`, `Baggage` and `Subject` are settable on `MessageHeader` (`:171`, `:201`, `:292`, `:300`, `:311`, `:345`, `:359`, `:370`). `Baggage` and `TraceParent` have STJ converters (`Observability/Baggage.cs:39`, `JsonConverters/TraceParentConverter.cs`).
  - Those fields should therefore survive the JSON round trip. This is unverified.
  - The wrapper message's own CloudEvents headers are lost, but they are Brighter's internal defaults.
- **Request scheduling** (`ScheduleCoreAsync`, `:82-98`) only ever sends the `FireAwsScheduler` wrapper, so the same reasoning applies.

**V3 scheduler: identical code in `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`.**

- `ToPublishRequest` is at `:352`, with SNS `Subject` at `:383`.
- `ToSendMessageRequest` is at `:401`, with the `subject` attribute at `:420-423`.
- The direct calls are at `:239` and `:250`.

**The gateway producers write what the readers expect: `src/Paramore.Brighter.MessagingGateway.AWSSQS.V4/`**

- `SnsMessagePublisher.cs`:
  - Writes `[HeaderNames.CloudEventHeaders]` at `:96`, built by `CreateCloudEventHeadersJson` (`:120-151`).
  - That JSON holds `datacontenttype`, `dataschema`, `specversion`, `type`, `source`, `time`, `baggage`, plus `subject` (`:134-135`), `dataref`, `traceparent` and `tracestate` (`:143-147`).
  - The SNS gateway writes no `subject` attribute either. Subject survives raw delivery only because it is inside `cloudeventheaders`.
  - It also puts Subject in the SNS field (`:66`).
- `SqsMessageSender.cs`:
  - Writes `cloudeventheaders` at `:112` (`CreateCloudEventHeadersJson`, `:137-169`) and a `subject` attribute at `:124-125`.
  - `handledcount` goes into the bag, not an attribute (`:130`).
- The V3 gateway is the same: `src/Paramore.Brighter.MessagingGateway.AWSSQS/SnsMessagePublisher.cs:96`, `:120`, and `SqsMessageSender.cs:114`, `:139`.

**Readers, and which method takes each field (V4).**

Under raw delivery, which is the default, the reader is `SqsMessageCreator`. The default comes from `SqsAttributes.cs:34`, is applied to the subscription at `AWSMessagingGateway.cs:480-483`, and is passed to the consumer at `SqsMessageConsumer.cs:84`. The consumer creates the reader at `:320`, and `SqsMessageCreatorFactory.cs:30-32` picks `SqsMessageCreator`.

`SqsMessageCreator.cs` parses the `cloudeventheaders` attribute in `ReadCloudEventHeaders` (`:148-166`). If the attribute is missing, it returns an empty dictionary without saying so.

| Field | Method | Source of the value |
|---|---|---|
| Source | `ReadCloudEventSource` (`:168-183`) | `cloudeventheaders` only; otherwise null, so the header default applies |
| Type | `ReadCloudEventType` (`:194-202`) | `cloudeventheaders` only; otherwise `CloudEventsType.Empty` |
| SpecVersion | `ReadCloudEventsSpecVersion` (`:185-192`) | `cloudeventheaders` only; otherwise `DefaultSpecVersion` |
| DataSchema | `ReadCloudEventsDataSchema` (`:135-146`) | `cloudeventheaders` only |
| TraceParent | `ReadCloudEventsTraceParent` (`:204-212`) | `cloudeventheaders` only |
| TraceState | `ReadCloudEventsTraceState` (`:214-221`) | `cloudeventheaders` only |
| Baggage | `ReadCloudEventsBaggage` (`:223-232`) | `cloudeventheaders` only |
| Subject | `ReadSubject` (`:450-464`) | the `subject` attribute first (`:452-456`), then `cloudeventheaders` (`:458-461`). It never reads SNS's Subject field, and raw delivery does not deliver that field anyway. |

Under envelope delivery the reader is `SqsInlineMessageCreator.cs`. It parses `cloudeventheaders` from the envelope's attributes in `ReadMessageCloudEvents` (`:462-486`).

- `ReadSpecVersion` (`:212-225`), `ReadType` (`:227-245`), `ReadSource` (`:247-274`) and `ReadDataSchema` (`:276-291`) try a top-level attribute first, then `cloudeventheaders`. The scheduler writes neither.
- `ReadCloudEventsTraceParent` (`:488-496`), `ReadCloudEventsTraceState` (`:498-505`) and `ReadCloudEventsBaggage` (`:507-516`) read only from `cloudeventheaders`.
- `ReadMessageSubject` (`:394-419`) tries the `subject` attribute, then the envelope's `"Subject"` property (`:403-406`), then `cloudeventheaders`. The envelope property is why SNS envelope delivery keeps Subject.

V3 readers are the same shape:

- `src/Paramore.Brighter.MessagingGateway.AWSSQS/SqsMessageCreator.cs`: `ReadCloudEventHeaders` `:151`, `ReadCloudEventSource` `:170`, `ReadSubject` `:434`.
- `SqsInlineMessageCreator.cs`: `ReadMessageCloudEvents` `:207`, `ReadMessageSubject` `:429`.

**The test double is not the cause.**

- `tests/Paramore.Brighter.AWSScheduler.V4.Tests/TestDoubles/FakeEventBridgeScheduler.cs:116` parses `Target.Input`.
- `:138-147` (SQS) and `:149-159` (SNS) copy every attribute's `DataType` and `StringValue` through, along with SNS `Subject` (`:152`).
- Dropping Subject under raw delivery is done by the in-memory SNS, which matches real AWS (see Symptom).

**Places a regression test could sit, running in CI:**

- **V4, end to end:** next to `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/When_a_scheduled_message_is_read_under_another_culture_should_keep_its_timestamp.cs`. That test:
  - runs on its own `InMemoryAwsCloud` (`:45`), with HTTP routed to `FakeEventBridgeScheduler` (`:54-64`);
  - is a theory over `"SQS"` and `"SNS"` (`:67-69`);
  - uses `UseMessageTopicAsTarget = true` (`:110-112`), fires at `:117` and receives with `SqsMessageConsumer` at `:122`.

  The same shape works with a message that sets non-default `Source`, `Type`, `SpecVersion`, `DataSchema`, `TraceParent`, `TraceState`, `Baggage` and `Subject`. An SNS raw-delivery case would cover Subject. It is not `Fragile`.
- **V3, request capture only:** V3 has no in-memory cloud. `tests/Paramore.Brighter.AWSScheduler.Tests/TestDoubles/InMemoryDeadlineHttpHandler.cs:36` records requests, and the V3 culture test parses `Target.Input` → `MessageAttributes` at `When_a_scheduled_message_is_read_under_another_culture_should_keep_its_timestamp.cs:85-88`. A V3 test could check that a `cloudeventheaders` attribute is present and what it holds, and that a `subject` attribute is present on the SNS publish input. It could also feed the captured attributes to the V3 `SqsMessageCreator`, but that class may be internal; check before relying on it.

## Root-Cause Hypothesis

**1. No `cloudeventheaders` attribute.** `ToPublishRequest` and `ToSendMessageRequest` were written separately from the gateway's `BuildMessageAttributes` / `SetMessageAttributes` and never gained the `cloudeventheaders` attribute.

- The readers take `Source`, `Type`, `SpecVersion`, `DataSchema`, `TraceParent`, `TraceState` and `Baggage` only from that JSON. The envelope reader also accepts top-level attributes for the first four, but the scheduler writes none of those.
- So on the direct path every one of these fields falls back to its default.
- This applies to both targets, both delivery modes, and V3 and V4.
- **How to falsify it:** capture `Target.Input` and look for a `cloudeventheaders` key under `MessageAttributes`. The probe's LOST rows say it is absent.

**2. SNS Subject is not in an attribute.** On the SNS target, Subject goes only into the `Publish` request's `Subject` field (V4 `:404`, V3 `:383).

- Under raw delivery SNS does not deliver that field (observed on real AWS).
- `SqsMessageCreator.ReadSubject` looks only at the `subject` attribute and `cloudeventheaders`, and the scheduler writes neither on SNS.
- Under envelope delivery the `"Subject"` envelope property rescues it (`SqsInlineMessageCreator.cs:403`).
- On SQS the `subject` attribute (`:441-444`) carries it.
- The gateway avoids the problem by putting `subject` in `cloudeventheaders` (`SnsMessagePublisher.cs:134-135`). So fixing facet 1 the way the gateway does would also fix facet 2.

**3. Hypothesis: the wrapper path is not affected for the user's message.** The inner message travels as STJ JSON in the `FireAwsScheduler` body and is re-published through the gateway when the schedule fires (`AwsSchedulerFiredHandler.cs:16-20` → `OutboxProducerMediator.cs:541-544`). This should be confirmed, not assumed.

**4. Caveat: the 10-attribute limit.** The SQS writer's own comment says "we can set up to 10 attributes" (`AwsScheduler.cs:451`). The scheduler still writes `handledcount` as an attribute (`:385`, `:429`), whereas the gateway moved it into the bag (`SqsMessageSender.cs:130`, `SnsMessagePublisher.cs:112`).

- On SQS with `replyto`, `subject` and `correlationid` all present, the scheduler already writes 10 attributes. Adding `cloudeventheaders` would make 11.
- On SNS, adding both `cloudeventheaders` and a `subject` attribute could reach 11.
- Whatever /bugfix:confirm settles as the expected behaviour should be checked against this limit.

**Suggested direction (UNVERIFIED — to be proven or refuted in /bugfix:confirm).** Have the scheduler write attributes the way the gateway does:

- a `cloudeventheaders` JSON attribute that includes `subject`;
- `handledcount` in the bag rather than as an attribute.

Do this in both V3 and V4. Do not change the readers.

## Confirmed Root Cause
**Verdict:** CONFIRMED. On a direct schedule (`UseMessageTopicAsTarget = true`, the default at `AwsSchedulerFactory.cs:57`), both scheduler writers leave out the `cloudeventheaders` attribute. The SNS writer also puts Subject only in SNS's own `Subject` field, which raw delivery does not deliver. Hypotheses 1, 2 and 3 hold. Hypothesis 4 holds and is now quantified. The suggested direction is CONFIRMED, with one test-breaking caveat (`dataschema`, see Suggested-Fix Assessment).

V4 `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`:

1. **No `cloudeventheaders` (all targets, both delivery modes).**
   - `CreateTargetAsync` (`:229`) checks `UseMessageTopicAsTarget` (`:232`) and passes the user's message straight to `ToPublishRequest` (`:241`) or `ToSendMessageRequest` (`:252`).
   - `ToPublishRequest` (`:373`) writes only `id`, `topic`, `content-type`, `handled-count`, `message-type`, `timestamp` and `correlation-id` (`:382-390`), an optional `reply-to` (`:395`) and `bag` (`:399`).
   - `ToSendMessageRequest` (`:422`) writes `id`, `topic`, `content-type`, `handled-count`, `message-type` and `timestamp` (`:426-433`), optional `reply-to` (`:438`), `subject` (`:443`) and `correlation-id` (`:448`), and `bag` (`:453`).
   - Neither writes `HeaderNames.CloudEventHeaders` (`HeaderNames.cs:65`).
   - The raw-delivery reader parses that one attribute (`SqsMessageCreator.cs:148-166`). If it is missing, the reader returns `{}` without saying so. Every CloudEvents field reads from that dictionary only:
     - Source (`:168-183`) falls back to `MessageHeader.DefaultSource`.
     - SpecVersion (`:185-192`) falls back to `DefaultSpecVersion`.
     - Type (`:194-202`) falls back to `CloudEventsType.Empty`.
     - DataSchema (`:135-146`) falls back to null.
     - TraceParent (`:204-212`) and TraceState (`:214-221`) fall back to null.
     - Baggage (`:223-232`) falls back to empty.
   - The envelope reader (`SqsInlineMessageCreator`) also accepts top-level `source`, `type`, `specversion` and `dataschema` attributes. The scheduler writes none of them, so the result is the same.
2. **SNS Subject (raw delivery only).**
   - `ToPublishRequest` puts Subject only in the request's `["Subject"]` (`:404`). There is no `subject` attribute and no `cloudeventheaders`.
   - Raw delivery strips the SNS Subject field (seen on real AWS).
   - `SqsMessageCreator.ReadSubject` (`:450-464`) looks only at the `subject` attribute (`:452-456`), then `cloudeventheaders` (`:458-461`). So it gets null.
   - The envelope reader recovers Subject from the envelope's `"Subject"` property (`SqsInlineMessageCreator.cs:403`). SQS keeps Subject through the `subject` attribute (`:443`).

The gateway writes what the readers expect:
- `SnsMessagePublisher.cs:96` and `SqsMessageSender.cs:112` write `cloudeventheaders`.
- That JSON includes `subject` (`SnsMessagePublisher.cs:134-135`, `SqsMessageSender.cs:152-153`).

V3 has the same code: `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`, with `CreateTargetAsync` at `:227`, direct calls at `:239` and `:250`, `ToPublishRequest` at `:352` (SNS Subject at `:383`) and `ToSendMessageRequest` at `:401`. A diff of the V3 and V4 writers differs only in whether `Convert.ToString` wraps the CorrelationId and ReplyTo values. The V3 gateway writes `cloudeventheaders` too (`SnsMessagePublisher.cs:96`, `SqsMessageSender.cs:114`).

**This is reached in production through the gateway's own delayed sends, not only by calling the scheduler directly:**
- `SnsMessageProducer.SendWithDelayAsync` hands any non-zero delay to the scheduler (`SnsMessageProducer.cs:167-177`).
- `SqsMessageProducer` does the same for FIFO queues or delays over 15 minutes (`SqsMessageProducer.cs:149-156`).

So the same producer gives a different header depending only on the delay.
## Evidence
- [x] **Real AWS (eu-west-1, 2026-11-29): confirmed on V4 and V3.** A real EventBridge Scheduler schedule (`aws-sdk:sqs:sendMessage` / `aws-sdk:sns:publish`), fired 66–107 s after scheduling, was compared field by field with the same message sent through the gateway producer.
  - SQS, SNS raw delivery and SNS envelope: Source, Type, SpecVersion, DataSchema, TraceParent, TraceState and Baggage are LOST, with the same fallback values as the InMemoryAws probe.
  - Subject is LOST only on SNS raw delivery. TimeStamp survives everywhere. The gateway column matches expected on every row.
  - Output: `real-probe-v4.out` and `real-probe-v3.out`, item 1. Probe source: `real-probe/Program.cs`, driver `real-probe.sh`. Every resource was tagged `Environment=Test`, prefixed with the run name and deleted by the same command; the closing sweep found 0 left over.

- [x] **Red repro (observed, re-read from source rather than the record's quotes).**
  - `probe-v4.out` item 1 says what the record says:
    - Source, Type, SpecVersion, DataSchema, TraceParent, TraceState and Baggage are LOST on SQS, SNS raw and SNS envelope.
    - Subject is LOST only on SNS raw.
    - TimeStamp is the same everywhere.
    - The gateway column matches expected on every row.
  - `probe-v3.out` item 1 is identical.
  - The scheduler values are exactly the readers' fallbacks: `http://goparamore.io/`, `1.0`, `""` and `<null>`.

- [x] **I tried to find a flaw in the probe and found none.** Source: `probe-v4/Program.cs`.
  - **The gateway control really uses the gateway writers.**
    - SQS: `SqsMessageProducer.SendAsync` with zero delay skips the scheduler branch (`SqsMessageProducer.cs:149`) and sends through `new SqsMessageSender(...)` (`:191-192`).
    - SNS: `SnsMessageProducer.SendAsync` (`:135`) with zero delay goes to `new SnsMessagePublisher(...)`.
  - **The consumer cannot explain a LOST row.**
    - Both arms receive through the same `Env.ReceiveAsync`: `new SqsMessageConsumer(Connection, queueName, batchSize: 10, rawMessageDelivery: raw)`.
    - Each arm uses its own fresh queue (`N("ce-q")`).
    - `.Single()` throws unless exactly one non-`MT_NONE` message arrives, so a LOST row cannot mean "nothing arrived".
    - The gateway arm, through the identical consumer, gets every field back.
  - **The fake scheduler does not drop anything.** `FakeEventBridgeScheduler.cs:116` parses `Target.Input`. `:144-146` (SQS) and `:156-158` (SNS) copy every attribute's `DataType` and `StringValue` through, and `:152` copies Subject.
  - **Direct sight of the wire format.** Item 3 of `probe-v4.out` prints the actual `Target.Input` that `ToSendMessageRequest` and `ToPublishRequest` produced. The attribute keys are `id, topic, content-type, handled-count, message-type, timestamp, subject, bag` (SQS) and `id, topic, content-type, handled-count, message-type, timestamp, correlation-id, bag` (SNS). There is no `cloudeventheaders`.
    - That capture is of the wrapper message, but it comes from the same two writer functions.
    - This is the falsification check the record named, and it fails to falsify.
  - **Real AWS.** `real-sns-raw-subject.out` shows the raw subscription receiving only `Body` and `MessageAttributes`. The envelope body carries `"Subject" : "my-subject"`. The in-memory SNS behaves the same way.

- [x] **Code-trace:** as in Confirmed Root Cause. Raw delivery is the default: `SqsAttributes.cs:34` → `SqsMessageConsumer.cs:84` default `rawMessageDelivery = true` → `:320` → `SqsMessageCreator`.

- [x] **Assertion a regression test would make that fails today.** Put a V4 end-to-end theory next to `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/When_a_scheduled_message_is_read_under_another_culture_should_keep_its_timestamp.cs`, with cases `SQS` and `SNS` (raw). The message should set non-default Source, Type, SpecVersion, DataSchema, Subject, TraceParent, TraceState and Baggage. Then assert, for example:
  - `Assert.Equal(new Uri("https://example.com/orders-service"), received.Header.Source)`. RED on both cases: Actual `http://goparamore.io/`.
  - The same pattern for Type (Actual `""`), SpecVersion (Actual `1.0`), DataSchema, TraceParent and TraceState (Actual null), and `Baggage.ToString()` (Actual `""`).
  - `Assert.Equal("order-42", received.Header.Subject)`. RED on the SNS case only: Actual null.
  - **Optional guard for the 10-attribute limit:** a third case whose message also has `replyTo`, `subject` and `correlationId` on the SQS target. The bundled InMemoryAws 2.0.0 enforces a maximum attribute count: the string `"Number of message attributes [...] exceeds the allowed maximum [...]"` is present in `InMemoryAws.dll`. A fix that adds `cloudeventheaders` without moving `handled-count` would fail this case.
  - **V3:** it has no in-memory cloud, and V3 `SqsMessageCreator` is `internal` (`src/Paramore.Brighter.MessagingGateway.AWSSQS/SqsMessageCreator.cs:56`). So a V3 test can only parse the captured `Target.Input` and assert that `MessageAttributes["cloudeventheaders"]` exists and holds `source`, `type`, `specversion`, `dataschema`, `subject`, `traceparent`, `tracestate` and `baggage`.

- [x] **Hypothesis 3: wrapper path unaffected for the user's message. CONFIRMED by code trace. Not probed with non-default CloudEvents values.**
  1. **Serialized.** `CreateTargetAsync` serializes the user's message whole into `FireAwsScheduler { Message = message }` with `JsonSerialisationOptions.Options` (`AwsScheduler.cs:257-268`).
  2. **Deserialized.** `AwsSchedulerFiredMapper.MapToRequest` deserializes it with the same options (`FireAwsScheduler.cs:63-64`).
     - `Message` has a `[JsonConstructor]` (`Message.cs:142-144`). `MessageHeader` has a public parameterless constructor (`MessageHeader.cs:384`).
     - These CloudEvents properties are settable: Source `:311`, SpecVersion `:300`, DataSchema `:201`, Subject `:292`, Type `:370`, and TimeStamp (`init`, `:329`).
     - `CloudEventsType` binds through its single `(string value)` constructor (`CloudEventsType.cs:44`). TraceParent and TraceState have STJ converters (`MessageHeader.cs:343`, `:357`), and so does Baggage (`Baggage.cs:39`, and also registered at `JsonSerialisationOptions.cs`).
  3. **Re-sent.** `AwsSchedulerFiredHandler.cs:16-20` sends `FireSchedulerMessage { Message = command.Message }`.
     - `FireSchedulerMessageHandler.cs:15-17` calls `PostAsync`.
     - `CommandProcessor.cs:785-786` deposits the message and then clears the outbox.
     - `OutboxProducerMediator.cs:566-569` (async) and `:541-544` (sync) return `schedulerMessage.Message` unchanged.
  4. **Published.** The message then goes through the gateway producer: `SnsMessagePublisher.cs:96` or `SqsMessageSender.cs:112`, which write `cloudeventheaders`.

  Caveats, none of which make this defect apply on the wrapper path:
  - JobId and WorkflowId are get-only, so they are lost (bugfix 0071).
  - When a producer span exists, `BrighterTracer.WriteProducerEvent` → `TextContextPropogator` (`BrighterTracer.cs:1114`, `Message.cs:181-197`) replaces TraceParent, TraceState and Baggage with the dispatching span's context. That is by design.
  - The wrapper's own Brighter-default headers are lost. They are internal.
  - Request scheduling (`ScheduleCoreAsync`, `:82-98`) always uses the wrapper. With `UseMessageTopicAsTarget` it sends that wrapper directly, so the wrapper's Subject `FireAwsScheduler` is lost under SNS raw delivery. The probe shows this in item 3, SNS: `subject=,`. It is harmless because routing is by topic and mapper, not by subject.

- [x] **Hypothesis 4: attribute counts (V4; V3 is the same).** The limit: SQS `SendMessage` accepts at most 10 message attributes. For SNS→SQS raw delivery the SQS limit applies to the delivered message.

  | Writer | Always written | Optional | Worst case |
  |---|---|---|---|
  | Scheduler SQS (`:426-453`) | 6 (`id`, `topic`, `content-type`, `handled-count`, `message-type`, `timestamp`) + `bag` | `reply-to`, `subject`, `correlation-id` | **10**: at the limit today |
  | Scheduler SNS (`:382-399`) | 7 (adds `correlation-id`, which it always writes; it generates one at `:375-378`) + `bag` | `reply-to` | **9** |
  | Gateway SQS (`SqsMessageSender.cs:111-133`) | 6 (`id`, `cloudeventheaders`, `topic`, `message-type`, `content-type`, `timestamp`) + `bag` | `reply-to`, `subject`, `correlation-id` | **10** |
  | Gateway SNS (`SnsMessagePublisher.cs:95-115`) | 6 (same as gateway SQS) + `bag` | `correlation-id`, `reply-to` | **9** |

  What the fix options give:
  - **Add `cloudeventheaders` and keep `handled-count`:** SQS 11 (over the limit), SNS 10. Adding a `subject` attribute on SNS as well gives 11 (over).
  - **Gateway shape** (`handled-count` into the bag, `cloudeventheaders` added, no SNS `subject` attribute): SQS 10 and SNS 9, the same as the gateway. Both are within the limit.
  - An over-limit SQS send fails when the schedule fires, inside EventBridge, not when `ScheduleAsync` is called. It would therefore not show up in the caller's code.

### Suggested-Fix Assessment

**CONFIRMED, with one caveat.** Make both writers build their attributes the way the gateway does, in V3 and V4, and leave the readers alone:
- a `cloudeventheaders` JSON that includes `subject`;
- `handled-count` moved into the bag;
- no SNS `subject` attribute.

Points to settle in the fix:

- **Reuse is not available directly.** `SnsMessagePublisher` and `SqsMessageSender` are public (`SnsMessagePublisher.cs:39`, `SqsMessageSender.cs:20`), but `CreateCloudEventHeadersJson` and `BuildMessageAttributes`/`SetMessageAttributes` are `private static`. The scheduler references the gateway project (`Paramore.Brighter.MessageScheduler.AWS.V4.csproj:15`) but can only call them if they are extracted into a shared helper. Otherwise the code has to be duplicated, which is how the two drifted apart in the first place.
- **`dataschema` caveat (likely to break the 4 existing tests if copied verbatim).**
  - The gateway writes `dataschema = ""` when DataSchema is null (`SnsMessagePublisher.cs:126`, `SqsMessageSender.cs:144`).
  - `ReadCloudEventsDataSchema` then calls `Uri.TryCreate("", UriKind.RelativeOrAbsolute, …)` (`SqsMessageCreator.cs:139`). In .NET, `EmptyUriString` is an acceptable relative-URI error, so this returns `true` and gives a non-null empty relative `Uri`.
  - The four tests build their message with `DataSchema == null` and `Assert.Equivalent(message.Header, received.Header)`. They would then compare null with `Uri("")` and fail.
  - This also happens on the gateway today. It is not caught there because `DefaultMessageBuilder.cs:35` always sets a DataSchema.
  - Options: write `dataschema` only when it is non-null (a small, defensible departure from the gateway), or accept the gateway's behaviour and adjust those tests. I inferred this from `Uri` semantics without running it, so confirm it in /bugfix:test.
- **`handled-count` into the bag changes what consumers see only in narrow cases.**
  - The raw reader reads `handled-count` from the bag only (`SqsMessageCreator.cs:337`). The attribute is a known name (`HeaderNames.cs:77`), so `ReadMessageBag` does not bring it in (`:273`). The scheduler's attribute is therefore already ignored under raw delivery today.
  - The envelope reader reads it from the attribute (`SqsInlineMessageCreator.cs:332`). It would lose it after the move, exactly as gateway messages already do.
  - `DeliveryCount.Resolve` uses the stamped count only when the broker count is missing or the message is a rejection copy. So in practice the difference is small, and it matches the gateway.
## Scope Notes
**In scope**
- V4 `src/Paramore.Brighter.MessageScheduler.AWS.V4/AwsScheduler.cs`: `ToPublishRequest` (`:373-419`) and `ToSendMessageRequest` (`:422-472`).
- V3 parity in `src/Paramore.Brighter.MessageScheduler.AWS/AwsScheduler.cs`: `ToPublishRequest` (`:352`) and `ToSendMessageRequest` (`:401`).
- Use `BagWithoutLocalHeaders()` for the bag. Both scheduler writers serialize `message.Header.Bag` as it is (`:398`, `:452`). So a message that came through `WrapPipeline` and is delayed through the scheduler puts `paramore.brighter.ProducerTopic` on the wire (`WrapPipeline.cs:102`, `MessageHeader.cs:108-110`). The gateway filters it out (`SnsMessagePublisher.cs:114`, `SqsMessageSender.cs:132`). This sits in the same lines as the fix and the gateway is the reference, so include it.
- **The four tests** `tests/Paramore.Brighter.AWSScheduler.V4.Tests/Scheduler/Messages/{Sns,Sqs}/When_Scheduling_A_{Sns,Sqs}_Message{,_Async}.cs`:
  - They use default CloudEvents fields, so today they cannot detect the bug (`Sns/When_Scheduling_A_Sns_Message.cs:68-72`, `:89`).
  - After the fix they stay green on Source, SpecVersion, Type, Baggage and TraceParent/TraceState, because the defaults round-trip.
  - If the fix writes `handled-count` into `message.Header.Bag` the way the gateway does, the expected bag gains `"handled-count":"0"`. The received bag reads it back as the string `"0"` (`ObjectToInferredTypesConverter` line 25), plus `ReceiptHandle`, and a non-strict `Equivalent` accepts that.
  - They **break on DataSchema** unless the fix avoids writing `""` (see above).
  - They are `Fragile` (real AWS), so CI would not show it.
  - The `Via_FireScheduler` tests only deserialize the wrapper body (`Sqs/When_Scheduling_A_Sqs_Message_Via_FireScheduler.cs:79-82`), so the fix does not affect them.

**Not in scope (noted)**
- **`dataref`:** the gateway writes it (`SnsMessagePublisher.cs:140-141`, `SqsMessageSender.cs:158-159`), but no reader reads it (only `HeaderNames.cs:56`/`:79` and the writers match). Writing it is harmless parity, but it cannot be observed.
- **SNS correlation-id:** the scheduler generates and writes one when the message has none, and changes the caller's message in doing so (`:375-378`). The gateway writes one only if it exists (`SnsMessagePublisher.cs:105-107`). This is a behavioural difference, not a loss.
- **`MessageDeduplicationId`:** the scheduler writes it whenever the bag has one (`:414-416`, `:467-469`), even without a PartitionKey. The gateway writes it only inside the FIFO/partition branch (`SqsMessageSender.cs:92-101`, `SnsMessagePublisher.cs:78-87`). On a standard queue SQS would reject a dedup id. This is an edge case and a separate defect if it is real.
- **`partitionKey`:** both sides set `MessageGroupId` the same way. No difference.
- **`reply-to`:** both write it the same way.
- **`content-type`:** the scheduler has no null fallback (`:384`, `:428`); the gateway falls back to `text/plain` (`SnsMessagePublisher.cs:92`). Minor.
- **Gateway/reader quirks the fix would inherit:** `dataschema = ""` reads back as a non-null `Uri` (above). `ReadTimestamp` looks for `cloudeventheaders["timestamp"]` while the writers write `time` (noted in 0066).
- **Related records:** the wrapper resolves its target from the message topic (0068), static lookup caches (0069), and JobId/WorkflowId JSON (0071).
## Regression Test
Not part of this change. The regression tests for this fix run the scheduler against InMemoryAws, with fakes for EventBridge Scheduler, IAM and STS. Upstream has no such test harness yet, so they are kept out of this change along with it. They were observed red before the fix and green after it, in V3 and V4.

## Fix
V4 and V3 `AwsScheduler.cs`, in `ToPublishRequest` and `ToSendMessageRequest`:
- They now write a `cloudeventheaders` attribute, built by the new `ToCloudEventHeadersJson`. It carries datacontenttype, specversion, type, source, time and baggage, plus subject, dataschema, dataref, traceparent and tracestate when present.
- `dataschema` is left out when null, which keeps the four existing direct-schedule tests green.
- Source and DataSchema are written as their `OriginalString`, so the URI the reader builds equals the one sent. With `ToString()`, the default source gains a trailing `/`, and the four existing tests' `Assert.Equivalent` fails on `Source`.
- `handled-count` moves from a separate attribute into the bag, as the gateway writers do. That keeps the SQS writer within SQS's 10-attribute limit.
- The bag is serialized from `BagWithoutLocalHeaders()` through the new `ToBagJson`, so local-only keys such as the producer topic no longer go over the wire, and the caller's message is no longer modified.
- SNS still sets the `Subject` field, which the envelope reader uses.
