# Bugfix: A slow SQL Server reply loses the message and stops the async consumer

**Linked Issue**: none
**Status**: Verified

Paths: `GW` = `src/Paramore.Brighter.MessagingGateway.MsSql`, `SA` = `src/Paramore.Brighter.ServiceActivator`.

## Symptom

An async consumer on the SQL Server queue stops for good when one receive takes longer than the subscription's `TimeOut`, 300 ms by default. If SQL Server had already run the command, the message is lost as well. A short database outage stops both the async and the sync consumer, without losing a message.

**Expected:** a slow or briefly unavailable database delays messages. It neither loses them nor stops the consumer.

## Suspected Location

- `GW/MsSqlMessageConsumer.cs:197-207`: `ReceiveAsync` links the receive timeout to the cancellation token of the command. Nothing catches the cancellation.
- `GW/SqlQueues/MsSqlMessageQueue.cs`, `TryReceiveAsync` and `InitRemoveDbCommand`: receiving is `delete ... output deleted`, committed by the server as it runs.
- `GW/SqlQueues/MsSqlMessageQueue.cs`, `TryReceive`: the sync path uses the timeout only to stop polling and never cancels a command.
- `SA/Proactor.cs` and `SA/Reactor.cs`: the pump waits and retries on `ChannelFailureException`. Any other receive exception leaves `message` null, which disposes the channel, sets `MP_ERROR` and throws.

## Root-Cause Hypothesis

1. The async receive uses its timeout to cancel a destructive read. SQL Server has already deleted and committed the row, so the cancelled reply was the only copy.
2. The consumer lets raw ADO.NET exceptions reach the pump, which retries only on `ChannelFailureException`.

## Confirmed Root Cause
1. **Lost message.** `ReceiveAsync` turns the receive timeout into the cancellation token of an autocommitted `delete ... output deleted`. If the server has run the command when the token fires, the reply that is thrown away holds the only copy of the message. Acknowledge and nack do nothing on this transport, so nothing brings it back.
2. **Stopped pump.** The consumer never raises `ChannelFailureException`, the only receive failure the pumps retry. A cancelled receive, a lock wait or a dropped connection disposes the channel and ends the pump, and the dispatcher doesn't replace the consumer.

The timeout also covers opening the connection, so a slow login triggers the second fault on its own.

## Evidence
Measured against SQL Server (azure-sql-edge) through a TCP proxy, net10.0, receive timeout 300 ms.

Consumer, 20 messages each:

| Case | Received | Threw | Lost |
|---|---|---|---|
| async, no delay | 20 | 0 | 0 |
| async, replies held back 600 ms | 0 | 20 | **20** |
| sync, replies held back 600 ms | 20 | 0 | 0 |
| async, queue table locked by another session | 0 | 20 | 0 |

Pump, 3 messages:

| Case | Proactor | Reactor |
|---|---|---|
| slow replies | **stops, 1 lost** | 3/3 handled |
| 2 s connection outage | **stops**, 0 lost | **stops**, 0 lost |

- [x] Code trace: `GW/MsSqlMessageConsumer.cs:201-204`; `GW/SqlQueues/MsSqlMessageQueue.cs:161-165`, `:248-250`; `SA/Proactor.cs:184-215`; `SA/Reactor.cs:135-166`; `SA/Dispatcher.cs:747-759`.
- The async receive has had this timeout since 10.0.0 (#3409).

## Scope Notes
**Fix options**
- **Never cancel the delete once it is sent: chosen.** Opening the connection still honours the caller's token. This matches the sync path, which never cancels a command.
- **Return "no message" on timeout: wrong.** The message is still gone, and the consumer would look healthy while losing messages.
- **Delete in an explicit transaction: too much here.** It adds round trips and an ambiguous commit, and a crash after the commit still loses the message.

**Outage:** log receive failures and raise them as `ChannelFailureException`, as RabbitMQ, Azure Service Bus and Redis do. A caller's cancellation still propagates. A permanent fault, such as a dropped table, is then retried about once a second and logged, instead of stopping the consumer.

**Still possible after the fix, as on the sync path:** a message is lost if the reply takes longer than the command timeout (30 s by default), or the connection drops after the delete commits. Receiving here is a delete, so only a lease design would close that.

**Out of scope, to raise separately**
- A message received while the channel is stopping may be dropped (from reading the code, not run).
- Postgres, SQS, GCP pull and RocketMQ also let raw receive errors stop the pump. Postgres doesn't lose messages this way, because it leases rows.

## Regression Test
`tests/Paramore.Brighter.MSSQL.Tests/MessagingGateway/When_a_reply_outlasts_the_receive_timeout_should_still_return_the_message.cs`, against a real SQL Server through `SqlServerFaultProxy`:
- a reply that outlasts the timeout, or a caller that cancels after the delete, still returns the message
- an unavailable database raises `ChannelFailureException`, and the next receive gets the message (async and sync)
- cancelling while still connecting throws the cancellation (passed before the fix too)

## Fix
- `MsSqlMessageQueue.TryReceiveAsync` honours cancellation until the delete is sent, and never after.
- `MsSqlMessageConsumer` no longer applies the receive timeout in `ReceiveAsync`. `Receive` and `ReceiveAsync` log a `SqlException` and raise it as `ChannelFailureException`.

With the fix, the pump measurements above become 3/3 handled, 0 lost and still running in all four cases, and the held-back replies give 20 of 20 received. Returning "no message" on timeout instead fails the two loss tests.

A locked queue table now holds an async receive for the 30 s command timeout, as it already held the sync one.
