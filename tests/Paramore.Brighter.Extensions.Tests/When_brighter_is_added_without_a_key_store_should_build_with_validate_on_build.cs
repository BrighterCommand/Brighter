#region Licence
/* The MIT License (MIT)
Copyright © 2026 Furkan Tasci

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
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Transforms.Transformers;

namespace Paramore.Brighter.Extensions.Tests;

public class EncryptTransformerWithoutKeyStoreTests
{
    [Test]
    public async Task When_brighter_is_added_without_a_key_store_should_build_with_validate_on_build()
    {
        //Arrange
        var services = new ServiceCollection();
        services.AddBrighter();

        //Act
        var validationErrors = ValidationErrors(services);

        using var provider = services.BuildServiceProvider();
        using var transformerFactory = new ServiceProviderTransformerFactory(provider);
        var creationException = TestExceptionRecorder.Capture(() => transformerFactory.Create(typeof(EncryptPayloadTransformer)));

        //Assert
        await Assert.That(validationErrors).DoesNotContain(error => error.Contains(nameof(EncryptPayloadTransformer)));
        await Assert.That(creationException).IsTypeOf<InvalidOperationException>();
    }

    // Other scanned test types can fail validation for reasons of their own, so only the inner errors are inspected
    private static IReadOnlyList<string> ValidationErrors(IServiceCollection services)
    {
        try
        {
            using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
            return [];
        }
        catch (AggregateException exception)
        {
            return exception.InnerExceptions.Select(inner => inner.Message).ToList();
        }
    }
}
