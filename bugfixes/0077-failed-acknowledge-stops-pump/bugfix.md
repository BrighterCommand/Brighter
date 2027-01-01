# Bugfix: Failed acknowledge (or reject) escapes the message pump and permanently stops the performer

**Linked Issue**: #4553
**Status**: Verified

## Symptom

**Observed (10.8.0, code path still present on master `ee1eabc79`):** when completing an Azure Service Bus message fails, typically with `MessageLockLost`, the exception leaves the pump. The performer's task faults, the consumer is disposed and removed, and nothing replaces it. Later messages on that subscription are not read by that performer again.

**Expected (10.7.0):** the failure is logged, the broker redelivers the message after its lock expires, and the pump carries on.

**Reproduction (from the issue, Service Bus emulator; not re-run in triage):**
1. Create a queue with a 5 s lock and `MaxDeliveryCount` 3.
2. Subscribe with one performer, `bufferSize` 1 and `MaxAutoLockRenewalDuration` 2 s (zero behaves the same).
3. Use a handler that takes 10 s, with a second message queued behind the first.
4. `Complete` on the first message throws `MessageLockLost`. The second message is never handled, and `BrighterServiceActivatorHealthCheck` reports "0 of 1 expected consumers".

**One detail in the issue is out of date.** In 10.8.0 the fault was visible only as a Debug "Performer stopped with state Faulted". Since 10.8.1 (`43d16f0b6`, #4540) the dispatcher also logs it at Error as "Dispatcher: Error on consumer; consumer shut down". The consumer is still not restarted.

## Suspected Location

Paths are relative to `src/`. `SA` = `Paramore.Brighter.ServiceActivator`, `ASB` = `Paramore.Brighter.MessagingGateway.AzureServiceBus`.

### 1. Failure path

1. `ASB/AzureServiceBusConsumer.cs:119` calls `CompleteAsync`. The catches at `:123-145` log and rethrow. The `throw` statements at `:128` and `:139` are what #4497 added; 10.7.0 only logged there.
2. `Paramore.Brighter/ChannelAsync.cs:102` and `Paramore.Brighter/Channel.cs:101` pass the call through with no guard. The ASB channel subclass overrides receive only (`ASB/AzureServiceBusChannelAsync.cs:34`).
3. The pump's acknowledge runs after the dispatch try/catch, inside a `try/finally` with no catch:
   - `SA/Proactor.cs:429` (helper `:106`), enclosing finally `:433`
   - `SA/Reactor.cs:396` (helper `:421`), enclosing finally `:400`
   - The loop's outer `try` also has only a finally (`Proactor.cs:443`, `Reactor.cs:410`).
4. `Run` throws (`Proactor.cs:99`, `Reactor.cs:95`), so the `Performer.Run` task faults (`SA/Performer.cs:66-79`).
5. `SA/Dispatcher.cs:714-745` (`HandleStoppedPerformer`) logs the status at Debug (`:716`) and the exception at Error (`:726-727`). It then removes and disposes the consumer (`:747-759`). There is no restart logic.
6. If that was the last performer, the control loop ends and the dispatcher becomes `DS_STOPPED` (`:655-658`).

### 2. Settlement calls in the pumps

| Call | Proactor | Reactor | Guarded? |
|---|---|---|---|
| Acknowledge (also reached after an unhandled handler exception) | 429 | 396 | **No** |
| Reject, `MT_UNACCEPTABLE` in the receive block (outside the receive try/catch; finally only) | 227 | 188 | **No** |
| Reject, aggregate: `RejectMessageAction` | 344 | 308 | **No** |
| Reject, aggregate: `InvalidMessageAction` | 352 | 316 | **No** |
| Reject, aggregate: configuration stop | 358 | 322 | **No** |
| Reject, `ConfigurationException` | 369 | 338 | **No** |
| Reject, `RejectMessageAction` | 398 | 366 | **No** |
| Reject, `InvalidMessageAction` | 406 | 373 | **No** |
| Reject, `MessageMappingException` | 415 | 382 | **No** |
| Reject inside `RequeueMessage` (requeue count reached) | 549 | 543 | **No** |
| Nack, `DontAckAction` in an aggregate | 334 | 298 | **No** |
| Nack, `DontAckAction` direct | 389 | 357 | **No** |
| Requeue (`PublishRequeue(Async)`) | 565 | 556 | Yes |
| Nack after a failed requeue | 592 | 583 | Yes |

Most of these calls sit inside `catch` clauses, and sibling catches do not catch what they throw.

**How the guarded requeue behaves** (`Proactor.cs:561-600`, `Reactor.cs:552-591`). It logs at Error, then takes one of three routes:
- **`ChannelFailureException.RetryOnSameDelivery`:** re-queues the transfer locally without re-running the handler, waits `DontAckDelay`, returns `true`.
- **`Exception.Data[StopPumpOnRequeueFailureKey]`:** logs Critical, calls `Channel.Stop`, returns `true`.
- **Anything else:** nacks (a nack failure is logged and swallowed), waits `DontAckDelay`, returns `true` so the message is not acknowledged.

Only the two RMQ consumers set the special cases, and only from requeue.

### 3. Lock renewal (#4498) does not close the hole

`ASB/AzureServiceBusWrappers/ServiceBusLock.cs`:
- Renewal is off when the duration is zero (`:54`).
- It stops when the budget is spent (`:109-113`, `:118-123`, `:127-131`, `:141-145`). The default is 5 minutes (`ASB/AzureServiceBusSubscriptionConfiguration.cs:58`), counted from batch receipt, so buffer time uses it up.
- It stops on any non-transient failure (`:173-179`), and transient failures can outlast the lock (`:146-167`).

The validity check runs only before dispatch (`AzureServiceBusConsumer.cs:446-459`), and a running handler is not cancelled. ADR 0079 (lock renewal) says lock loss remains possible. `Complete` can also fail for other reasons, such as `ServiceBusy`.

### 4. Other transports

| Transport | Acknowledge throws? | Reject throws? | State if the pump carries on |
|---|---|---|---|
| ASB | Yes | Yes (`:334-338`), already so in 10.7.0 | Receiver looks reusable. A failed receive resets it and throws `ChannelFailureException` (`:205-224`). Sessions are reopened on the next receive (`:189-193`). |
| RMQ sync | Yes (`RmqMessageConsumer.cs:186-190`) | Yes (`:352-356`) | Closed channel: `DeliveryChannel` throws `ChannelFailureException` (`:437-443`), and the next receive rebuilds the channel (`:453`) or throws `ChannelFailureException` (`:589-594`). **Open channel: see below.** |
| RMQ async | Yes (`:197-201`) | Yes (`:414-418`) | Same as RMQ sync |
| SQS v3 / v4 | Yes, except an expired receipt handle (v3 `:551-563`, v4 `:548-560`) | Yes, through the same delete (v3 `:276`, `:326`; v4 `:173`, `:223`) | Message reappears after its visibility timeout |
| Postgres | Yes (`:73-77`, `:97-101`) | Yes (`:262`, `:328`) | Row reappears after its visible timeout |
| GCP pull | Yes (`:60-64`, `:85-89`) | No, deliberately swallowed (`:387-392`, `:443-448`) | Redelivered after the ack deadline |
| GCP stream | No, local signal only | No | n/a |
| RocketMQ | Yes, no catch (`:64`) | Only with no DLQ or invalid channel (`:151`) | Should reappear after the invisibility timeout |
| Kafka | Not for broker commit failures: commits run in the background and swallow errors (`:903-941`, `:1203-1215`) | Same; a failed DLQ send is logged and acknowledged (`:659-664`) | Offset harm does not arise here, because commit failures never reach the pump |
| Redis, MSSQL, MQTT | No | No, DLQ failures are swallowed | n/a |

**Where carrying on could be harmful: RMQ with the channel still open.** If forwarding to the invalid-message channel fails, the original stays unacknowledged on a live channel. Prefetch equals the batch size (`RMQ.Sync/PullConsumer.cs:86`, `RMQ.Async/PullConsumer.cs:100`). Logging and continuing without releasing that delivery could therefore starve the consumer silently. Today the fault disposes the consumer, which releases it. This is inferred from the code, not reproduced.

**The next receive does not always surface as `ChannelFailureException`.** These rethrow raw exceptions:
- SQS: v3 `:215-219`, v4 `:303-307`
- Postgres: `:182-186`
- GCP pull, for anything other than `Unavailable`: `:246-250`
- RocketMQ: `:93`, no catch

The pump then has a null message and throws anyway (`Proactor.cs:192-205`, `Reactor.cs:153-166`). In a continuing outage, those pumps would still stop on the next receive.

### 5. Tests and ADRs that pin the present behaviour

**Tests (under `tests/`):**
- `Paramore.Brighter.Core.Tests/MessageDispatch/When_a_claimed_delivery_is_not_completed_should_preserve_luggage.cs:66-67` expects `Run` to throw on an acknowledgement failure. The luggage assertions at `:82-85` are the part that protects #4480.
- `Paramore.Brighter.Core.Tests/MessageDispatch/When_consumer_disposal_throws_should_drain_remaining_consumers_and_allow_restart.cs:44-53` depends on it **indirectly**. Its 10 `failAcknowledgment: true` rows use a throwing acknowledge to make the pump exit (`TestDoubles/InMemoryDisposalFailureConsumer.cs:50-53`), then wait for disposal before calling `End()` (`:99-101`). They would time out if the pump survived.
- `Paramore.Brighter.AzureServiceBus.Tests/MessagingGateway/When_service_bus_acknowledgement_fails_should_report_failure_to_the_caller.cs:41-48` pins the consumer rethrow, including `MessageLockLost`. `When_settling_a_message_should_stop_lock_renewal.cs:77,293` and `When_retry_scheduling_fails_should_leave_the_original_unacknowledged.cs:89-101` also expect it.
- I found no test expecting a throw from reject or nack to leave the pump.

**ADRs and specs:**
- **ADR 0061** (Accepted, `:126`, `:146`) and spec 0030 C-6 deliberately leave reject unguarded: "A throwing reject should surface". The stated worry is a fallback acknowledge silently deleting the message.
- **ADR 0052** (Accepted, section "Transport failures during requeue") defines log, nack and continue for requeue. It puts a reject failure after the delivery budget is spent outside that policy.
- **ADR 0078** (GCP, Accepted, `:44`) notes that an exception from `Reject` stops the performer, and fixes that inside the GCP consumer.
- **ADR 0079** (claim-check cleanup, Proposed, `:40`, `:55`, `:193`) requires ASB acknowledge failures to propagate so luggage is kept. It does not mention that this stops the pump.

## Root-Cause Hypothesis

**The pumps treat acknowledge, reject and the `DontAckAction` nack as calls that cannot fail, so any exception from them ends the event loop and permanently removes the performer.** This gap predates 10.8.0. #4497 exposed it for ASB acknowledge by turning a logged failure into a thrown one. Lock expiry is one trigger, not the cause.

**The hypothesis is refuted if any of these holds:**
- With a channel whose acknowledge throws once, `Run` does not throw and a second queued message is handled (either pump).
- With a channel whose reject or `DontAckAction` nack throws once, the pump survives.
- Restoring 10.7.0's log-only catch in the ASB consumer does not restore pump survival on `MessageLockLost`.

**Suggested fixes from the issue:**

- **(a)** The pumps treat a failed acknowledgement and a failed reject as #4494 treats a failed requeue: log, carry on, and skip `delivery.CompleteAsync()`. **UNVERIFIED — to be proven or refuted in /bugfix:confirm**
  - It covers every transport, but for reject it reverses the decision in ADR 0061 / C-6.
  - The two configuration-stop rejects must still stop the pump.
  - A `false` result from `RequeueMessage` falls through to acknowledge (`Proactor.cs:381`, `:429`), which could delete the message.
  - "Log and carry on" alone may not be enough for RMQ on an open channel.
  - The issue does not mention the exposed `DontAckAction` nack.
- **(b)** The ASB consumer goes back to only logging `MessageLockLost`. **UNVERIFIED — to be proven or refuted in /bugfix:confirm**
  - The pump would see success and call `CompleteAsync` (`Proactor.cs:430-431`), deleting claim-check luggage for a message that will be redelivered. That reopens #4480.
  - It leaves `SessionLockLost`, `ServiceBusy`, ASB reject and all other transports exposed.
  - It contradicts ADR 0079 and the ASB test above.

## Confirmed Root Cause
Both pumps treat settling a message as something that cannot fail. Only requeue is guarded (`SA/Proactor.cs:561-600`, `SA/Reactor.cs:552-591`). An exception from acknowledge, reject or the `DontAckAction` nack leaves the event loop, faults the performer's task, and the dispatcher removes the consumer without replacing it.

The gap predates 10.8.0: 10.7.0 had the same unguarded acknowledge. #4497 made Azure Service Bus reach it by rethrowing a failed `Complete`, which it must do so that claim-check luggage is kept. Lock expiry is one trigger, not the cause.

## Evidence
- [x] **Red repro** (temporary test, net10.0, both pumps, two commands queued, one settlement call throws once):

| Call that throws | `Run` throws | Handled | Left in queue |
|---|---|---|---|
| none (control) | no | 2/2 | 0 |
| requeue (already guarded) | no | 2/2 | 0 |
| acknowledge | **yes** | 1/2 | 1 |
| reject | **yes** | 1/2 | 1 |
| nack from `DontAckAction` | **yes** | 1/2 | 1 |

- [x] **Code trace** from Azure Service Bus to the pump: `ServiceBusReceiverWrapper.cs:182-186` (no catch), `AzureServiceBusConsumer.cs:136-140` (logs, rethrows), `ChannelAsync.cs:100-103` / `Channel.cs:99-102` (pass-through), `Proactor.cs:429` / `Reactor.cs:396` (finally only), `Performer.cs:68-78`, `Dispatcher.cs:724-758`. `BrighterAsyncContext.Run` surfaces the original exception unwrapped.
- [x] **Real consumer** (temporary test): `AzureServiceBusQueueConsumer` over a fake receiver whose `Complete` throws `MessageLockLost`, run in each pump. Before the fix both pumps threw and handled 1/2; after it both handled 2/2.
- Not run: a live lock loss against Azure Service Bus or its emulator.

## Scope Notes
**Suggested fixes**
- **(a) guard the pumps: PARTIAL.** Right layer and direction. It also needs a nack, so a delivery is not left held on an open RabbitMQ channel, and it misses the `DontAckAction` nack. A guarded reject must return `true`, because `false` from `RequeueMessage` falls through to acknowledge, which would delete the message. The configuration-stop rejects must still stop the pump.
- **(b) only log `MessageLockLost` in the consumer: WRONG.** The pump would see success and delete the luggage of a message that will be redelivered, reopening #4480.

**Policy:** the one ADR 0052 already sets for a failed requeue: log at Error, nack (a nack failure is logged), wait `DontAckDelay`, continue, never complete the delivery. No transport was found where the nack after a failed acknowledge does material harm; the duplicate arrives sooner than lock expiry would bring it.

**Scope approved:** acknowledge, reject and nack.

**Reject changes ADR 0061, so the maintainer has to agree to it.** ADR 0061 left a throwing reject unguarded, and its spec (C-6) put a guard out of scope. Its reason for rejecting a guard was a fallback *acknowledge* that could delete the message; a nack avoids that. The cost: a reject that keeps failing is redelivered about once a second, unbounded unless `UnacceptableMessageLimit` is set.

**Tests affected**
- `When_a_claimed_delivery_is_not_completed_should_preserve_luggage`: the acknowledgement-failure rows expect `Run` to throw. Luggage assertions stay.
- `When_consumer_disposal_throws_should_drain_remaining_consumers_and_allow_restart`: ten rows use a throwing acknowledge to make a pump exit, so they need another fault.

**Out of scope, to raise separately**
- SQS, Postgres, RocketMQ and GCP pull rethrow raw receive errors, so a continuing outage still stops those pumps.
- SQS v4 and Postgres requeue return `false` on error, and the pump then acknowledges the message.

## Regression Test
`tests/Paramore.Brighter.Core.Tests/MessageDispatch/When_acknowledging_a_message_fails_should_log_release_it_and_continue.cs`, both pumps:
- a failed acknowledge, reject or `DontAckAction` nack is logged, the message is released and the next one is handled
- a failed reject after a configuration error is logged and the pump still stops with `MP_ERROR`

Updated because they pinned the old behaviour:
- `When_a_claimed_delivery_is_not_completed_should_preserve_luggage`: the pump no longer throws, and the message is nacked
- `When_consumer_disposal_throws_should_drain_remaining_consumers_and_allow_restart`: crashes the pump with a message that has no header instead of a failed acknowledge

## Fix
`Proactor` and `Reactor` guard every acknowledge, reject and `DontAckAction` nack. On failure they log at Error, then release the message with the nack and `DontAckDelay` that a failed requeue already used.

- A failed acknowledge skips completing the delivery, so luggage is kept.
- A failed reject returns `true`, so a requeue that hit its limit never falls through to acknowledge.
- ADR 0052 and ADR 0061 amended; release note added.

Breaking each guard in turn fails the matching tests: returning `false` from a failed reject (4), completing after a failed acknowledge (2), not releasing the message (26).
