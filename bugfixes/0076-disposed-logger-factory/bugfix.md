# Disposing a second host breaks Brighter logging in the first host

**Linked issue** [#4880](https://github.com/BrighterCommand/Brighter/issues/4880)

**Status** Verified

## Symptom

On 10.8.2, host A handles an in-memory message. Build host B in the same process with
`AddBrighter()`, resolve `IAmACommandProcessor`, then dispose B. A handles neither of two
subsequent messages. Its `StopAsync` and `Dispose` throw `ObjectDisposedException` for
`LoggerFactory`. A send-only host also fails on subsequent `SendAsync` calls. A should keep
processing messages and shut down cleanly, as reported on 10.8.1 and with B omitted.

## Suspected Location

- `src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:783–788` selects the processor's host factory.
- `src/Paramore.Brighter.ServiceActivator.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:126–135` does the same for the dispatcher.
- `src/Paramore.Brighter/Logging/ApplicationLogging.cs:12–25,49–78` stores the process-wide factory and refreshes forwarding loggers.
- `src/Paramore.Brighter/CommandProcessor.cs:55,382` and `src/Paramore.Brighter.ServiceActivator/Dispatcher.cs:49,238,306` log during sends and shutdown.

## Root-Cause Hypothesis

Resolving B's processor may leave the process-wide factory pointing at B's disposed
`ILoggerFactory`. A logger previously bound to A or first used after B's disposal would
then fail when it tries to create a logger at `ApplicationLogging.cs:77`.

## Confirmed Root Cause

Resolving B's processor replaces A's factory. Disposing B leaves the process-wide
reference intact. Brighter's forwarding loggers request a logger from the disposed
factory when their binding is missing or still points at A. A category already bound
to B can skip that request, so the timing of the last log call matters.

Commit `2ee50fdf7` (#4722) introduced the refresh on factory changes. Previously,
an existing logger kept its original binding.

## Evidence

Code trace at `54f0281ad` on the local branch.

1. The singleton registration at `src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs:184`
   runs `BuildCommandProcessor` on resolution. The two assignments above are the only
   production writes to the property. Neither arranges to withdraw B's factory on disposal.
2. .NET [registers a singleton factory](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/Microsoft.Extensions.Logging/src/LoggingServiceCollectionExtensions.cs#L34)
   and [disposes services owned by the provider](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/Microsoft.Extensions.DependencyInjection/src/ServiceLookup/ServiceProviderEngineScope.cs#L108-L125).
   [LoggerFactory.CreateLogger](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/Microsoft.Extensions.Logging/src/LoggerFactory.cs#L125-L131)
   throws after disposal, even for an existing category.
3. `ApplicationLogging.cs:33–42,49–78` routes generic and runtime-type categories through
   the same binding check. `IsEnabled`, `Log` and `BeginScope` can all reach the failing
   call at line 77. A failed refresh leaves the previous binding in place, so it retries.
4. `CommandProcessor.cs:382–387` logs before calling the handler.
   `src/Paramore.Brighter.ServiceActivator/MessagePump.cs:75` supplies the logger used by
   `Proactor.cs:111,150–162` before dispatch and receive. The receive log precedes the
   receive exception handler.
5. `src/Paramore.Brighter.ServiceActivator.Extensions.Hosting/ServiceActivatorHostedService.cs:84–87`
   calls `Dispatcher.End()`. A running dispatcher logs before stopping consumers
   (`Dispatcher.cs:352–369`). Disposal calls `End()` and logs again on failure
   (lines 233–238 and 298–306), matching the reported stack.

After a successful send on A, resolving B's processor and disposing B caused A's next
send to throw before the handler ran.

## Scope Notes

Sharing an externally owned factory works while it outlives both hosts. That workaround
doesn't protect hosts with independent factories.

Cover both DI entry points, existing and newly used loggers, and either disposal order.
Preserve late initialization, deliberate factory replacement and filtering covered by
`tests/Paramore.Brighter.Extensions.Tests/When_a_logger_precedes_command_processor_resolution_should_use_the_host_logging_factory.cs:50,82,111`.
Per-host log routing while multiple hosts are alive is outside the reported 10.x regression.

## Regression Test

All three cases failed on both .NET 9 and .NET 10 at `ApplicationLogging.cs:77` with
`ObjectDisposedException` for `LoggerFactory` before production changes.

- `tests/Paramore.Brighter.Extensions.Tests/When_a_second_host_is_disposed_the_first_should_still_send_commands_async.cs`
  uses two generic hosts. The second send fails at `CommandProcessor.cs:382`.
- `tests/Paramore.Brighter.Extensions.Tests/When_hosts_are_disposed_in_either_order_should_log_to_the_remaining_factory.cs`
  checks log delivery after disposing the sender and dispatcher in both orders. The
  first use of a fresh logger after both providers are gone throws in both cases.

## Fix

`src/Paramore.Brighter/Logging/ApplicationLogging.cs` tracks host registrations in
resolution order. Removing a registration selects the newest surviving factory, falling
back to the explicitly configured factory or the initial default. Direct assignment
supersedes earlier registrations. If a factory is disposed during logger creation,
the forwarding logger retries only when the selected factory has changed.

`src/Paramore.Brighter.Extensions.DependencyInjection/ServiceCollectionExtensions.cs`
registers and resolves the singleton. The dispatcher in
`src/Paramore.Brighter.ServiceActivator.Extensions.DependencyInjection/ServiceCollectionExtensions.cs`
resolves the same singleton. The container releases the registration before disposing
its factory. Neither Brighter nor the registration disposes the factory. The nested
`ApplicationLogging.FactoryRegistration` type is public so both extension assemblies
can resolve the same service without exposing the list of registrations.

## Verification

The three regression cases and five existing factory replacement and late logging cases
passed on each framework. The full suites include those cases. Debug and Release
produced the same totals below, with 6,843 passes and 14 skips per configuration.

| Suite | .NET 9 passed | .NET 10 passed | Skipped per framework | Failed |
| --- | ---: | ---: | ---: | ---: |
| Core | 2,453 | 2,453 | 7 | 0 |
| Extensions | 862 | 859 | 0 | 0 |
| ASP.NET Core Extensions | 108 | 108 | 0 | 0 |

The affected libraries built in Release for .NET Standard 2.0 and .NET 8, 9 and 10
with zero warnings or errors.

### Two-host reproduction

The same standalone program ran against a clean export of `54f0281ad` and the local
changes in Release. A ran a hosted dispatcher with an in-memory subscription and an
async handler. After the first message reached the handler, B resolved its command
processor and was disposed. The program enqueued two more messages and gave A three
seconds to process them before shutdown. It checked `StopAsync` and
`Dispose` independently.

| Build | Runtime | Handled after B closed | StopAsync | Dispose |
| --- | --- | ---: | --- | --- |
| Base | .NET 9 | 0 of 2 | ObjectDisposedException | ObjectDisposedException |
| Base | .NET 10 | 0 of 2 | ObjectDisposedException | ObjectDisposedException |
| Local | .NET 9 | 2 of 2 | OK | OK |
| Local | .NET 10 | 2 of 2 | OK | OK |

### Additional local checks

On each runtime, four workers sent 10,000 commands in total while four other workers
created and disposed 500 providers. Every send reached the handler. All six disposal
orders for three providers preserved the latest live factory, with both synchronous
and asynchronous disposal. Additional checks covered a provider without logging, two
providers sharing an externally owned factory, and an explicit factory override.

To exercise the race in `RefreshLogger`, a temporary factory paused a category's
`CreateLogger` call until its provider had been disposed. The call then threw
`ObjectDisposedException` and the forwarding logger successfully retried with the
surviving factory. These stress and reproduction programs ran outside the repository.
