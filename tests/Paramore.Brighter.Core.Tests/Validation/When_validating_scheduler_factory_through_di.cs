#region Licence
/* The MIT License (MIT)
Copyright © 2026 Pratik C. Ghag

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Core.Tests.Validation;

public class WhenValidatingSchedulerFactoryThroughDi
{
    private static ServiceCollectionBrighterBuilder CreateBuilder(ServiceCollection services)
    {
        services.AddLogging();
        var subscriberRegistry = new ServiceCollectionSubscriberRegistry(services);
        var mapperRegistry = new ServiceCollectionMessageMapperRegistryBuilder(services);
        services.AddSingleton(subscriberRegistry);
        services.AddSingleton(mapperRegistry);
        return new ServiceCollectionBrighterBuilder(services, subscriberRegistry, mapperRegistry);
    }

    [Test]
    public async Task When_invalid_scheduler_factory_registered_via_use_scheduler_should_fail_startup()
    {
        var services = new ServiceCollection();
        CreateBuilder(services)
            .UseScheduler(new InvalidSchedulerFactory())
            .ValidatePipelines();

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        var exception = await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsExactly<PipelineValidationException>();

        var error = await Assert.That(exception!.ValidationResult.Errors).HasSingleItem();
        await Assert.That(error.Source).IsEqualTo("TestSchedulerFactory");
        await Assert.That(error.Message).Contains("SchedulerTopicOrQueue");
    }

    [Test]
    public async Task When_invalid_scheduler_factory_registered_via_factory_delegate_should_report_single_error()
    {
        var services = new ServiceCollection();
        CreateBuilder(services)
            .UseScheduler(_ => new InvalidSchedulerFactory())
            .ValidatePipelines();

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        var exception = await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsExactly<PipelineValidationException>();

        await Assert.That(exception!.ValidationResult.Errors).HasSingleItem();
    }

    [Test]
    public async Task When_invalid_scheduler_factory_registered_via_use_message_scheduler_should_fail_startup()
    {
        var services = new ServiceCollection();
        CreateBuilder(services)
            .UseMessageScheduler(new InvalidSchedulerFactory())
            .ValidatePipelines();

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        var exception = await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsExactly<PipelineValidationException>();

        await Assert.That(exception!.ValidationResult.Errors).HasSingleItem();
    }

    [Test]
    public async Task When_invalid_scheduler_factory_registered_via_use_request_scheduler_should_fail_startup()
    {
        var services = new ServiceCollection();
        CreateBuilder(services)
            .UseRequestScheduler(new InvalidSchedulerFactory())
            .ValidatePipelines();

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        var exception = await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsExactly<PipelineValidationException>();

        await Assert.That(exception!.ValidationResult.Errors).HasSingleItem();
    }

    [Test]
    public async Task When_valid_scheduler_factory_registered_should_pass_startup_validation()
    {
        var services = new ServiceCollection();
        CreateBuilder(services)
            .UseScheduler(new ValidSchedulerFactory())
            .ValidatePipelines();

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsNothing();
    }

    [Test]
    public async Task When_throw_on_error_is_false_should_log_error_and_not_throw_for_invalid_scheduler_factory()
    {
        var logEntries = new List<(LogLevel Level, string Message)>();
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddProvider(new CapturingLoggerProvider(logEntries)));
        var subscriberRegistry = new ServiceCollectionSubscriberRegistry(services);
        var mapperRegistry = new ServiceCollectionMessageMapperRegistryBuilder(services);
        services.AddSingleton(subscriberRegistry);
        services.AddSingleton(mapperRegistry);
        new ServiceCollectionBrighterBuilder(services, subscriberRegistry, mapperRegistry)
            .UseScheduler(new InvalidSchedulerFactory())
            .ValidatePipelines(throwOnError: false);

        using var provider = services.BuildServiceProvider();
        var hostedService = provider.GetServices<IHostedService>()
            .OfType<BrighterValidationHostedService>()
            .Single();

        await Assert.That(
            () => hostedService.StartAsync(CancellationToken.None)).ThrowsNothing();
        await Assert.That(logEntries).Contains(e => e.Level == LogLevel.Error && e.Message.Contains("SchedulerTopicOrQueue"));
    }

    private sealed class CapturingLoggerProvider(List<(LogLevel Level, string Message)> entries) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new CapturingLogger(entries);
        public void Dispose() { }
    }

    private sealed class CapturingLogger(List<(LogLevel Level, string Message)> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class InvalidSchedulerFactory
        : IAmAMessageSchedulerFactory, IAmARequestSchedulerFactory, IAmAPipelineValidator
    {
        public IAmAMessageScheduler Create(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public IAmARequestSchedulerSync CreateSync(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public IAmARequestSchedulerAsync CreateAsync(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public PipelineValidationResult Validate() =>
            new(
                [
                    new ValidationError(
                        ValidationSeverity.Error,
                        "TestSchedulerFactory",
                        "UseMessageTopicAsTarget is false, but SchedulerTopicOrQueue is not set.")
                ],
                []);
    }

    private sealed class ValidSchedulerFactory
        : IAmAMessageSchedulerFactory, IAmARequestSchedulerFactory, IAmAPipelineValidator
    {
        public IAmAMessageScheduler Create(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public IAmARequestSchedulerSync CreateSync(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public IAmARequestSchedulerAsync CreateAsync(IAmACommandProcessor processor) =>
            throw new InvalidOperationException("Validation must not instantiate the scheduler.");

        public PipelineValidationResult Validate() => new([], []);
    }
}
