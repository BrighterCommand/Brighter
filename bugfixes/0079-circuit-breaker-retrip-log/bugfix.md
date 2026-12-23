# Bugfix: Fresh circuit-breaker trip logged as a Debug re-trip when it races CoolDown

**Linked Issue**: #4847
**Status**: Verified

## Symptom

**Observed**: When `InMemoryOutboxCircuitBreaker.TripTopic` races a `CoolDown` that evicts the same
topic, the topic can end up freshly tripped while being announced as a re-trip:

- The log is Debug `Circuit breaker re-tripped for topic ...`, and no Warning is written.
- The exported span is `ReTrip`, not `Trip`.
- The log shows "re-tripped" followed by "reset (cooldown)", yet the topic is still tripped at the end.

**Expected**: ADR 0058 (`docs/adr/0058-outbox-circuit-breaker-trip-logging.md`) requires:

- A fresh trip (healthy topic becomes tripped) logs a Warning, the signal an operator should act on.
- A re-trip (topic already tripped) logs at Debug.
- The breaker stays correct under concurrent `TripTopic`/`CoolDown` calls.

**Impact**: Observability only, according to the issue; the breaker state is correct. Three signals
are affected: the log level and message, the span operation, and the
`paramore.brighter.circuit_breaker.trips` counter (derived from the span, so the event is counted as
`re_trip` instead of `trip`). An alert on the Warning, or on `trip` events, misses a topic that heals
and immediately breaks again.

**Reproduction** (from the issue, not re-run during triage):

- PawPrint: seeds 5 and 20 of 0-39.
- CoreCLR: 16 of 20,000 iterations, with no injected delays.

## Suspected Location

Primary: `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:180-205`, `TripTopic`.

- `:185` declares the captured `isReTrip = false`, once per call.
- `:189-195` is the `AddOrUpdate` call. `addValueFactory` (`:190`) does not touch the flag;
  `updateValueFactory` (`:191-195`) sets it to `true` at `:193`.
- `:197-199` picks the span operation from the flag, and `:201-204` picks the log.

Code that can evict the entry during the race, in the same file:

- `:133-142` `CoolDown`, through `TryDecrement` (`:144-155`) and `TryEvictAndAnnounceReset` (`:157-163`).
- `:109-116` `EndExpiredTrips`, called by `TrippedTopics` (`:104`), `CoolDown` (`:135`) and
  `TripTopic` (`:182`). The issue names only `CoolDown`, but by reading, a maximum-trip-duration
  eviction on another thread could open the same window.
- `:165-174` `RemoveAndAnnounceReset`, the shared conditional remove and Reset announcement.

Downstream and callers:

- `src/Paramore.Brighter/Observability/BrighterMetricsFromTracesProcessor.cs:91-92` and
  `src/Paramore.Brighter/Observability/MessagingMeter.cs:210`: turn the span into the counter.
- `src/Paramore.Brighter/OutboxProducerMediator.cs:773` calls `CoolDown`; `:1903-1910` calls `TripTopic`.

Existing tests, under `tests/Paramore.Brighter.Core.Tests/CircuitBreaker/`, cover trip
classification only without concurrency. The concurrent tests
(`When_cooldown_runs_concurrently_should_be_atomic.cs`,
`When_a_trip_races_the_ending_call_should_restart_the_cooldown_at_the_trip.cs`,
`When_two_cooldowns_run_concurrently_at_expiry_should_produce_one_reset.cs`) assert state, or Reset
count, not how a racing trip is classified.

## Root-Cause Hypothesis

**Hypothesis**: `isReTrip` records that `updateValueFactory` ran at least once during the call, not
that the update is what finally committed. `ConcurrentDictionary.AddOrUpdate` runs its factories
outside its locks and retries when its conditional write fails, so a factory's side effect survives a
discarded attempt.

Suspected interleaving, for a topic whose next cooldown evicts it:

1. Thread A, in `TripTopic`, finds the existing entry. `updateValueFactory` runs and sets `isReTrip = true`.
2. Thread B, in `CoolDown`, evicts the entry (it may first replace it with a decremented one).
3. Thread A's conditional update fails, because the entry it observed is gone.
4. `AddOrUpdate` retries, finds no key, and commits through `addValueFactory`. Nothing resets the flag.
5. Thread A announces `ReTrip` at Debug, although it committed a fresh trip. Thread B announces the Reset.

**Confirmed if**: forcing an eviction between the `updateValueFactory` call and the commit makes
`addValueFactory` run in the same `TripTopic` call, and that call then emits `ReTrip`/Debug with the
topic still tripped.

**Refuted if**: a misclassified trip occurs in a call where `addValueFactory` did not commit the
entry, or the interleaving above still yields `Trip`/Warning.

**Points for confirm to settle**:

- **Log order alone does not prove the bug.** A genuine re-trip can commit after the decrement but
  before the conditional remove; the remove then fails and no Reset is announced for that entry. ADR
  0058 also accepts that log lines may appear out of order across threads. The evidence should tie the
  announcement to which operation committed.
- **Timing.** The window is inside `AddOrUpdate`, and the breaker exposes no obvious hook there, so a
  deterministic reproduction may be hard. The issue's CoreCLR rate is about 0.08% of iterations.
- **Origin.** The flag pattern came in with `260b896fc8` (per triage, not re-checked). ADR 0058's own
  sample code has the same pattern.

**Suggested fix from the issue** (**UNVERIFIED — to be proven or refuted in /bugfix:confirm**): set
`isReTrip = false` in the `addValueFactory`, or classify the trip with an explicit
`TryAdd`/`TryUpdate` loop.

## Confirmed Root Cause

`TripTopic` (`src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs:180-205`) classifies
the trip from a side effect in a factory that `ConcurrentDictionary.AddOrUpdate` may run and then
discard. `AddOrUpdate` calls its factories outside its locks and loops when the conditional write
fails. If the entry is evicted after the lookup finds it:

1. `updateValueFactory` sets `isReTrip = true` (`:193`).
2. The update fails and the loop retries.
3. `addValueFactory` (`:190`) commits a new entry without clearing the flag.
4. `:197-204` announce `ReTrip` at Debug for a healthy-to-tripped transition.

The final breaker state is correct; only the telemetry is wrong.

## Evidence

- [x] Code-trace (no test or repro run; the issue's seed and iteration rates were not re-checked)
  - `isReTrip` is declared at `:185`, set only at `:193`, never cleared, and read at `:197` (span) and
    `:201` (log).
  - Eviction by cooldown: `:133-142` to `:144-155` to `:165-174` to `:123-125`.
  - Eviction by expiry: `:109-116`, reached from another thread through `TrippedTopics` (`:104`),
    `CoolDown` (`:135`) or `TripTopic` for any topic (`:182`).
  - `TripEntry` compares by reference (`:92`), so there is no ABA case. After a decrement alone, the
    retry commits an update, which is a genuine re-trip.
  - The retry loop with factories outside locks was read in the IL for net10.0, net11.0 and Mono.
    .NET Framework (a possible `netstandard2.0` host) was not checked on disk.
- [ ] Red repro (designed, not yet run): deterministic and single-threaded, with no production change.
  - `RoutingKey` is unsealed and `Equals(object)` is virtual. The dictionary lookup calls it without a
    lock, so a `RoutingKey` subclass can call `CoolDown()` from inside it.
  - With `CooldownCount = 0`: trip, arm the key, trip again with the same key instance.
  - Expected spans `[Trip, Reset, Trip]`; predicted today `[Trip, Reset, ReTrip]`.
  - Also assert the topic is still tripped and the callback fired.
  - Run the callback on the same thread and only on the first `Equals` (later calls hold the bucket
    lock).

**Suggested fix: CONFIRMED.** Setting `isReTrip = false` in `addValueFactory` is sufficient. Each loop
iteration runs exactly one factory before its write, so the last factory to run is the one that
committed. An explicit `TryAdd`/`TryUpdate` loop would also work but is a larger change.

## Scope Notes

- **In scope:** the sample code in `docs/adr/0058-outbox-circuit-breaker-trip-logging.md:257-274` has
  the same flag pattern and should be corrected with the fix.
- **Out of scope (owner approved):** an entry that passes the maximum trip duration after `EndExpiredTrips`
  (`:182`) but before the commit is overwritten and announced as `ReTrip` with no Reset. The call
  straddles the end time, so whether this breaches FR-1.4 (spec 0039) is debatable. The one-line fix
  does not cover it.
- `DistributedOutboxCircuitBreaker` is not affected. The other implementations are test doubles.
- No other `AddOrUpdate`/`GetOrAdd` call in `src` was seen driving telemetry from a captured flag
  (grep listing; not every factory body was opened).
- Unrelated and not investigated: `GcpPubSubConsumerFactory.cs:102,108` creates a consumer inside
  `GetOrAdd`, so a losing racer might leave an extra one.

## Regression Test

`tests/Paramore.Brighter.Core.Tests/CircuitBreaker/When_a_trip_races_the_cooldown_that_evicts_its_topic_should_announce_a_fresh_trip.cs`

Red before the fix on net10.0 and net11.0: spans `trip, reset, re_trip`, expected `trip, reset, trip`.

## Fix

`TripTopic`'s `addValueFactory` now sets `isReTrip = false`, so the trip is classified by the factory
whose write committed.

- `src/Paramore.Brighter/CircuitBreaker/InMemoryOutboxCircuitBreaker.cs`
- `docs/adr/0058-outbox-circuit-breaker-trip-logging.md` (same correction in the sample code)
