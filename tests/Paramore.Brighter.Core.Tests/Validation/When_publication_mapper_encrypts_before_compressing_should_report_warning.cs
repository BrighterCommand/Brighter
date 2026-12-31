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

using System.Linq;
using System.Threading.Tasks;
using Paramore.Brighter.Core.Tests.Validation.TestDoubles;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Core.Tests.Validation;

public class CompressBeforeEncryptTests
{
    private static MessageMapperRegistry EmptyRegistry() =>
        new(new SimpleMessageMapperFactory(_ => null!), new SimpleMessageMapperFactoryAsync(_ => null!));

    private static Publication PublicationFor<TRequest>() =>
        new() { Topic = new RoutingKey("greeting"), RequestType = typeof(TRequest) };

    [Test]
    public async Task When_publication_mapper_encrypts_before_compressing_should_report_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
        await Assert.That(results[0].Error!.Severity).IsEqualTo(ValidationSeverity.Warning);
        await Assert.That(results[0].Error!.Source).IsEqualTo("Publication 'greeting'");
        await Assert.That(results[0].Error!.Message).Contains(nameof(MyMisorderedEncryptionCommandMessageMapper));
        await Assert.That(results[0].Error!.Message).Contains("encrypts (step 5)");
        await Assert.That(results[0].Error!.Message).Contains("compresses (step 3)");
    }

    [Test]
    public async Task When_publication_async_only_mapper_encrypts_before_compressing_should_report_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.RegisterAsync<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapperAsync>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
        await Assert.That(results[0].Error!.Message).Contains(nameof(MyMisorderedEncryptionCommandMessageMapperAsync));
    }

    [Test]
    public async Task When_publication_sync_and_async_mappers_are_both_misordered_should_report_a_warning_for_each()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapperAsync>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results.Count).IsEqualTo(2);
    }

    [Test]
    public async Task When_publication_has_one_misordered_mapper_for_sync_and_async_should_report_one_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyDualMapperEncryptionCommand, MyDualMapperEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyDualMapperEncryptionCommand, MyDualMapperEncryptionCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyDualMapperEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsFalse();
        await Assert.That(results).HasSingleItem();
    }

    [Test]
    public async Task When_publication_sync_and_async_mappers_are_each_in_order_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapperAsync>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyOrderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_publication_mapper_gives_both_transforms_the_same_step_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MySameStepEncryptionCommand, MySameStepEncryptionCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MySameStepEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_publication_mapper_only_encrypts_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyEncryptOnlyCommand, MyEncryptOnlyCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyEncryptOnlyCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_publication_mapper_only_compresses_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyCompressOnlyCommand, MyCompressOnlyCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyCompressOnlyCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_publication_has_no_mapper_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(PublicationFor<MyMisorderedEncryptionCommand>());
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }

    [Test]
    public async Task When_publication_has_no_request_type_should_report_no_warning()
    {
        //Arrange
        var registry = EmptyRegistry();
        registry.Register<MyMisorderedEncryptionCommand, MyMisorderedEncryptionCommandMessageMapper>();
        var spec = ProducerValidationRules.CompressBeforeEncrypt(registry);

        //Act
        var satisfied = spec.IsSatisfiedBy(new Publication { Topic = new RoutingKey("greeting"), RequestType = null });
        var results = spec.Accept(new ValidationResultCollector<Publication>()).ToList();

        //Assert
        await Assert.That(satisfied).IsTrue();
        await Assert.That(results).IsEmpty();
    }
}
