# Bugfix: Outbox sweep aborts when one outstanding message has no matching producer

**Linked Issue**: #4823
**Status**: Verified

## Symptom

**Observed.** If one outstanding message has no matching producer, the sweep throws `ConfigurationException: No matching producers found in the registry` and stops there. The row is never marked dispatched, so each later sweep that reads it fails the same way. The reporter saw about 50,000 exceptions in 21 hours.

**Correction to the issue.** It says no outstanding messages are dispatched. Only messages *after* the bad one in page order are blocked; those before it are sent and marked. Page order is the store's: MSSQL, MongoDB and in-memory read oldest first; PostgreSQL, MySQL, SQLite, Spanner and Firestore read newest first. This matches the second reporter's comment.

**Expected (per issue).** The unroutable message is logged at Error and skipped, and the rest of the page is dispatched.

**Reproduction**
1. Build a `ProducerRegistry` with a producer for topic `A` only, plus an `InMemoryOutbox`.
2. Add a message for topic `B` (older timestamp) and one for topic `A` (newer).
3. Call `OutboxSweeper.SweepAsync()`, with `useBulk` true and false.
4. The sweep throws and `A` stays outstanding.

## Suspected Location

Line numbers are at `952942749`, in `src/Paramore.Brighter/OutboxProducerMediator.cs`.

| Method | Unguarded lookup | Reached from |
|---|---|---|
| `BulkDispatchAsync` | `:1221`, before the inner `try` at `:1234` | Sweeper only (`:776`) |
| `DispatchAsync` | `:1349` via `LookupProducer` `:1124-1130` | Sweeper (`:780`) **and** explicit `ClearOutboxAsync` (`:485`) |
| `Dispatch` | `:1146` via `LookupProducer` | Explicit `ClearOutbox` (`:419`) only; never the sweeper |

## Root-Cause Hypothesis

Producer lookup is a per-message (or per-batch) failure treated as a whole-sweep failure. It runs inside the loop but outside the handling that contains send failures, so it exits the loop. It also happens before `TripTopic` (`:1305`, `:1392`), so the topic is never excluded from the next read.

**Falsified if**, with topic `B` ahead of topic `A`, `A` is dispatched in the same sweep, or `B` appears in `TrippedTopics` afterwards.

**Issue's suggested fix: UNVERIFIED — to be proven or refuted in /bugfix:confirm.** Catch the failed lookup in all three dispatch methods, log at Error, call `TripTopic` with the wire topic, and `continue`. Optionally add `ProducerNotFoundException : ConfigurationException` so an empty registry still fails loudly.

## Confirmed Root Cause
A producer lookup that fails for one message or batch is not contained, so it ends the whole sweep. Send failures are turned into a result value and the loop carries on; the lookup sits outside that handling and throws out of the loop. It also throws before `TripTopic`, so the breaker never excludes the topic from the next read.

## Evidence
- [x] **Red repro** (throwaway project, `InMemoryOutbox`, topic `B` unregistered and ahead of topic `A`). All four combinations of bulk/non-bulk and breaker/no breaker gave the same result on two consecutive sweeps: `ConfigurationException: No matching producers found in the registry`, `A` not sent, `TrippedTopics` empty. Both falsifiers failed to fire.
- [x] **Code-trace**
  1. `ProducerRegistry.cs:126-130` throws when the (topic, type) key is missing.
  2. Bulk: the lookup at `:1221` precedes the inner `try` at `:1234`, which rethrows anyway (`:1314-1318`).
  3. Non-bulk: `:1349` calls `LookupProducer`; the method has only a `finally`.
  4. `BackgroundDispatchUsingAsync` logs and rethrows (`:790-795`); `TimedOutboxSweeper.cs:244-248` logs again and reports the sweep failed.
  5. The only sweep-time trips (`:1305`, `:1392`) follow a send.
  6. Contrast: `ExecuteWithResiliencePipelineAsync` (`:1623-1629`) catches a send failure, so the loop continues and the topic trips.

## Scope Notes
**Suggested fix: PARTIAL.** Log, trip and continue is right for the sweeper, wrong for all three methods.

- **In scope:** `BulkDispatchAsync` (sweeper only) and `DispatchAsync` when `clearSource` is `Sweeper`. Also record the error on the clear span, as a failed send does.
- **Not in scope:** explicit `ClearOutbox`/`ClearOutboxAsync`/`Post`. The exception is the caller's only signal that the message cannot be routed. `Dispatch` is never reached by the sweeper.
- **Empty registry** must still fail the sweep. `catch (ConfigurationException) when (_producerRegistry.Producers.Any())` separates it without a new public type or matching on message text.
- **Consequence:** the sweep now reports `completed`, so without a breaker the failed-sweep health signal goes away and only the Error log remains. Failed sends already behave this way. Belongs in the release note.

**Separate defects, not fixed here**
- Bulk lookup ignores `Header.Type` (`:1221`, compare `:1129`), so a typed publication keyed by `ProducerKey` never matches in a bulk sweep although its producer is registered. Reproduced: non-bulk sends, bulk throws. After this fix it is logged and skipped rather than aborting the sweep.
- Without a breaker, a page full of unroutable rows still starves the rest. Permanently failing sends have the same limit.
- A producer without bulk support under `UseBulk` (`:1236`), and `CreateBatchesAsync` throwing (`:1251`), also abort the sweep.

**Conflict with open PR #4725** (spec 0041): its test `When_sweeping_a_message_with_no_producer_should_throw_as_before_and_raise_nothing` pins today's throwing sweep. Whichever merges second must change it.

## Regression Test
`tests/Paramore.Brighter.Core.Tests/Sweeping/When_sweeping_a_message_with_no_matching_producer_should_dispatch_the_rest.cs`

- **Red before the fix** (bulk and non-bulk): the routable message behind the unroutable one is dispatched, the unroutable topic is tripped and its message stays outstanding; one Error naming the topic is logged.
- **Guards, green before the fix:** a sweep over an empty registry still throws (bulk and non-bulk); an explicit `ClearOutboxAsync` still throws and trips nothing. Each was shown to fail under a mutation of the fix, since reverted: dropping the empty-registry condition, and dropping the sweeper-only condition.

## Fix
`src/Paramore.Brighter/OutboxProducerMediator.cs`: both sweep paths now look the producer up through `LookupProducerOrSkipInSweep`. During a sweep over a non-empty registry, a failed lookup is logged at Error with the topic, recorded on the clear span, and trips the wire topic; the sweep moves on. Anywhere else it throws as before.
