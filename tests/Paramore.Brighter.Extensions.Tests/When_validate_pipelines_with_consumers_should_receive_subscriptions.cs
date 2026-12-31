#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

using System.Threading.Tasks;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.ServiceActivator;
using Paramore.Brighter.ServiceActivator.Extensions.DependencyInjection;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Extensions.Tests;

public class ValidatePipelinesWithConsumersTests
{
    [Test]
    public async Task When_validate_pipelines_with_consumers_should_detect_missing_handler()
    {
        // Arrange — set up a subscription for a request type with no handler registered
        var services = new ServiceCollection();
        services.AddConsumers(options =>
        {
            options.Subscriptions =
            [
                new Subscription<UnhandledEvent>(
                    new SubscriptionName("unhandled-sub"),
                    new ChannelName("unhandled-channel"),
                    new RoutingKey("unhandled.event"),
                    messagePumpType: MessagePumpType.Proactor)
            ];
        })
        .ValidatePipelines();

        var provider = services.BuildServiceProvider();

        // Act — resolve validator and validate
        var validators = provider.GetServices<IAmAPipelineValidator>();
        var result = PipelineValidationResult.Combine(validators.Select(v => v.Validate()).ToArray());

        // Assert — should detect the subscription has no handler registered
        await Assert.That(result.IsValid).IsFalse();
        await Assert.That((result.Errors).Any(e => e.Message.Contains("No handler registered"))).IsTrue();
    }

    [Test]
    public async Task When_add_consumers_should_register_consumer_validation_specs()
    {
        // Arrange
        var services = new ServiceCollection();
        services.AddConsumers();

        var provider = services.BuildServiceProvider();

        // Act — resolve consumer validation specs
        var specs = provider.GetServices<ISpecification<Subscription>>().ToList();

        // Assert — AddConsumers should register 9 consumer validation specs, including the
        // channel-factory compatibility rule (AC-16, FR-6), the three delivery-budget rules (ADR 0077)
        // and the decrypt-before-decompress rule (ADR 0093)
        await Assert.That(specs.Count).IsEqualTo(9);
    }

    [Test]
    public async Task When_add_consumers_without_validate_pipelines_the_unwrap_transform_spec_is_inert()
    {
        // Arrange — AddConsumers WITHOUT ValidatePipelines: the transformer-resolvability probe is never
        // registered, so the unwrap-transform spec must be inert (yield nothing) and must not throw when
        // resolved and evaluated.
        var services = new ServiceCollection();
        services.AddConsumers();
        var provider = services.BuildServiceProvider();

        var specs = provider.GetServices<ISpecification<Subscription>>().ToList();
        var subscription = new Subscription<UnhandledEvent>(
            new SubscriptionName("sub"),
            new ChannelName("ch"),
            new RoutingKey("rk"),
            messagePumpType: MessagePumpType.Proactor);

        // Act — evaluating every consumer spec (incl. the inert unwrap-transform spec) must not throw
        var findings = specs
            .Where(spec => !spec.IsSatisfiedBy(subscription))
            .SelectMany(spec => spec.Accept(new ValidationResultCollector<Subscription>()).Where(r => !r.Success))
            .ToList();

        // Assert — no unwrap-transform finding is produced (the spec is inert without a probe); only the
        // pre-existing "no handler registered" Error appears
        await Assert.That((findings).Any(r => r.Error!.Message.Contains("unwrap transform"))).IsFalse();
    }

    private class UnhandledEvent : Event
    {
        public UnhandledEvent() : base(Guid.NewGuid()) { }
    }
}
