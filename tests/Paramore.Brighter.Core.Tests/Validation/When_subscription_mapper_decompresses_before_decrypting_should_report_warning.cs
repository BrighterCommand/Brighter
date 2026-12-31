#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ahmed Shaban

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
using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.Core.Tests.Validation.TestDoubles;
using Paramore.Brighter.ServiceActivator.Validation;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Core.Tests.Validation;

public class DecryptBeforeDecompressTests
{
    private static MessageMapperRegistry EmptyRegistry() =>
        new(new SimpleMessageMapperFactory(_ => null!), new SimpleMessageMapperFactoryAsync(_ => null!));

    private static Subscription SubscriptionFor<TRequest>() =>
        new(
            subscriptionName: new SubscriptionName("greeting"),
            channelName: new ChannelName("test-channel"),
            routingKey: new RoutingKey("test.routing.key"),
            requestType: typeof(TRequest),
            messagePumpType: MessagePumpType.Reactor);

    [Test]
    public async Task When_subscription_mapper_decompresses_before_decrypting_should_report_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
        await Assert.That(results[0].Error!.Severity).IsEqualTo(ValidationSeverity.Warning);
        await Assert.That(results[0].Error!.Source).IsEqualTo("Subscription 'greeting'");
        await Assert.That(results[0].Error!.Message).Contains(nameof(MyMisorderedEncryptionCommandMessageMapper));
        await Assert.That(results[0].Error!.Message).Contains("decompresses (step 4)");
        await Assert.That(results[0].Error!.Message).Contains("decrypts (step 2)");
    }

    [Test]
    public async Task When_subscription_async_only_mapper_decompresses_before_decrypting_should_report_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.RegisterAsync<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapperAsync>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
        await Assert.That(results[0].Error!.Message).Contains(nameof(MyMisorderedEncryptionCommandMessageMapperAsync));
    }

    [Test]
    public async Task When_subscription_sync_and_async_mappers_are_both_misordered_should_report_a_warning_for_each()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapperAsync>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results.Count).IsEqualTo(2);
    }

    [Test]
    public async Task When_subscription_has_one_misordered_mapper_for_sync_and_async_should_report_one_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyDualMapperEncryptionCommand, MyDualMapperEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyDualMapperEncryptionCommand, MyDualMapperEncryptionCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyDualMapperEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
    }

    [Test]
    public async Task When_subscription_sync_and_async_mappers_are_each_in_order_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapperAsync>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyOrderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_subscription_mapper_gives_both_transforms_the_same_step_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MySameStepEncryptionCommand, MySameStepEncryptionCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MySameStepEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_subscription_mapper_only_decrypts_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyEncryptOnlyCommand, MyEncryptOnlyCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyEncryptOnlyCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_subscription_mapper_only_decompresses_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyCompressOnlyCommand, MyCompressOnlyCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyCompressOnlyCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_subscription_has_no_mapper_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(SubscriptionFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_subscription_has_no_request_type_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(new Subscription(
            subscriptionName: new SubscriptionName("datatype-subscription"),
            channelName: new ChannelName("test-channel"),
            routingKey: new RoutingKey("test.routing.key"),
            getRequestType: _ => typeof(MyMisorderedEncryptionCommand),
            messagePumpType: MessagePumpType.Reactor));
        var results = spec.Accept(new ValidationResultCollector<Subscription>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_the_specification_is_disposed_should_dispose_the_registry_it_owns()
    {
        //Arrange
        var factory = new DisposeTrackingMapperFactory();
        var spec = ConsumerValidationRules.DecryptBeforeDecompress(() => new MessageMapperRegistry(factory, null));

        //Act
        ((IDisposable)spec).Dispose();

        //Assert
        await Assert.That(factory.Disposed).IsTrue();
    }

    private sealed class DisposeTrackingMapperFactory : IAmAMessageMapperFactory, IDisposable
    {
        public bool Disposed { get; private set; }

        public IAmAScope? CreatePipelineScope() => null;

        public Lease<IAmAMessageMapper>? Create(Type messageMapperType, IAmAScope? scope = null) => null;

        public void Release(Lease<IAmAMessageMapper>? lease) { }

        public void Dispose() => Disposed = true;
    }
}
