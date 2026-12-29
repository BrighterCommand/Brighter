# Known Flaky Tests

<!-- crave:begin about -->
This file lists the tests that fail at random, for reasons that have nothing to do with the change
under test. `/pr:merge-train` reads it when a pull request's CI fails, to decide whether it may
rerun the failed jobs and carry on, or must stop and report. Its script,
`.agents/crave/scripts/pr/merge_train.cs`, does the matching.

A failure counts as a known flake only when all three hold:

1. its test name matches an entry's **Test**;
2. its failure message or stack trace contains that entry's **Signature**;
3. the pull request changes none of the paths in that entry's **Covers**.

Then the train reruns the failed jobs once. A second failure, or any failure that misses one of the
three, stops the train. A failed job that names no failing test (a build or setup failure) is never
a flake.

Listing a test here is a stopgap, not a fix. Each entry names the issue that tracks fixing it, and
the row goes when that issue closes.
<!-- crave:end about -->

## Known flaky tests

<!-- crave:begin flaky-format -->
One row per flaky test. The columns are:

- **Test**: the test's name as the test runner reports it in a failed job. A `*` stands for any run
  of characters, so `Orders.Tests.When_the_sweeper_runs*` covers each case of a parameterised test.
- **Signature**: text that appears in that test's failure message or stack trace when it fails for
  the known reason, for example `Expected 1 but was 0` or `TimeoutException`. A failure without it
  is a different failure. Pick text that is specific to the flake.
- **Covers**: the paths, each in backticks and separated by commas, of the test's own file and the
  code under it. A file matches itself; a path ending in `/` matches everything below it. A pull
  request that changes one of them could be causing the failure, so it cannot be passed off as a
  flake.
- **Issue**: the issue that tracks the flake, as `#123`. A pull request that closes it is ordered
  first in a merge train.

| Test | Signature | Covers | Issue |
|---|---|---|---|
<!-- crave:end flaky-format -->
| `*When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file*` | `database is locked` | `tests/Paramore.Brighter.Sqlite.Tests/CircuitBreaker/When_a_sqlite_trip_store_is_built_from_a_configuration_should_share_trips_with_another_store_over_the_file.cs`, `src/Paramore.Brighter.Outbox.Sqlite/SqliteTrippedTopicStore.cs` | #4939 |
| `*When_a_count_throws_should_log_it_and_measure_the_next_due_time*` | `outbox.CountCalls.Select(call => call.CalledAt)` | `tests/Paramore.Brighter.Core.Tests/Observability/StaleMessages/`, `src/Paramore.Brighter.Outbox.Hosting/TimedOutboxStaleMessageMonitor.cs` | #4939 |
| `*When_refresh_requests_are_closer_than_half_a_timer_interval_should_ignore_them*` | `The late sweep did not request a refresh` | `tests/Paramore.Brighter.Core.Tests/Sweeping/When_refresh_requests_are_closer_than_half_a_timer_interval_should_ignore_them.cs`, `src/Paramore.Brighter/OutboxSweeper.cs`, `src/Paramore.Brighter/CircuitBreaker/DistributedOutboxCircuitBreaker.cs` | #4939 |
| `*When_async_confirmation_is_on_should_fan_out_a_batch*` | `bus.Stream(new RoutingKey(topic))` | `tests/Paramore.Brighter.InMemory.Tests/Confirmation/`, `src/Paramore.Brighter/InMemoryMessageProducer.cs`, `src/Paramore.Brighter/InternalBus.cs` | #4939 |
| `*When_two_starts_race_to_create_the_queue_should_converge_on_one_table*` | `No index leading on Topic exists` | `tests/Paramore.Brighter.MSSQL.Tests/MessagingGateway/Provisioning/When_two_starts_race_to_create_the_queue_should_converge_on_one_table.cs`, `src/Paramore.Brighter.MessagingGateway.MsSql/MsSqlMessagingGateway.cs` | #4939 |
| `*When_postgres_per_schema_scope_is_selected_it_should_create_history_table_in_configured_schema*` | `relation "public.__BrighterMigrationHistory" does not exist` | `tests/Paramore.Brighter.PostgresSQL.Tests/BoxProvisioning/When_postgres_per_schema_scope_is_selected_it_should_create_history_table_in_configured_schema.cs`, `src/Paramore.Brighter.BoxProvisioning.PostgreSql/` | #4939 |
| `*When_mysql_migration_is_cancelled_mid_flight_it_should_release_get_lock*` | `RollbackAsync should have been invoked after the mid-flight cancellation` | `tests/Paramore.Brighter.MySQL.Tests/BoxProvisioning/When_mysql_migration_is_cancelled_mid_flight_it_should_release_get_lock.cs`, `src/Paramore.Brighter.BoxProvisioning.MySql/` | #4939 |
| `*When_two_posts_run_in_one_request_they_should_share_one_scoped_mapper*` | `recorder.Constructed[0].DisposeCount` | `tests/Paramore.Brighter.Extensions.AspNetCore.Tests/When_two_posts_run_in_one_request_they_should_share_one_scoped_mapper.cs`, `tests/Paramore.Brighter.Extensions.AspNetCore.Tests/TestDoubles/`, `src/Paramore.Brighter.Extensions.AspNetCore/` | #4939 |

Not listed, because no signature specific enough is known yet: #4939's sweeper allocation test (seen
only locally), its async confirmation pump test, and its abandoned store-call guard test (an
equality failure that could be any of several assertions). Add a row when one fails in CI and its
failure message is seen.
