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

namespace Paramore.Brighter.Core.Tests.Validation;

public class DescribeTransformsByMapperTests
{
    [Test]
    public async Task When_describing_transforms_by_mapper_should_describe_each_mapper_separately()
    {
        //Arrange
        var registry = new MessageMapperRegistry(
            new SimpleMessageMapperFactory(_ => null!), new SimpleMessageMapperFactoryAsync(_ => null!));
        registry.Register<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapper>();
        registry.RegisterAsync<MyOrderedEncryptionCommand, MyOrderedEncryptionCommandMessageMapperAsync>();

        //Act
        var descriptions = TransformPipelineBuilder.DescribeTransformsByMapper(registry, typeof(MyOrderedEncryptionCommand));

        //Assert
        await Assert.That(descriptions.Count).IsEqualTo(2);
        await Assert.That(descriptions[0].MapperType).IsEqualTo(typeof(MyOrderedEncryptionCommandMessageMapper));
        await Assert.That(descriptions[0].WrapTransforms.Select(step => step.Step).SequenceEqual([2, 1])).IsTrue();
        await Assert.That(descriptions[0].UnwrapTransforms.Select(step => step.Step).SequenceEqual([2, 1])).IsTrue();
        await Assert.That(descriptions[1].MapperType).IsEqualTo(typeof(MyOrderedEncryptionCommandMessageMapperAsync));
        await Assert.That(descriptions[1].WrapTransforms.Select(step => step.Step).SequenceEqual([4, 3])).IsTrue();
        await Assert.That(descriptions[1].UnwrapTransforms.Select(step => step.Step).SequenceEqual([4, 3])).IsTrue();
    }
}
