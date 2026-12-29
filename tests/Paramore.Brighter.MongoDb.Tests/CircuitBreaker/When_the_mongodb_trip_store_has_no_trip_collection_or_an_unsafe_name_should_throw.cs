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

#nullable enable
using System;
using MongoDB.Driver;
using Paramore.Brighter.MongoDb;
using Paramore.Brighter.Outbox.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class MongoDbTrippedTopicStoreConfigurationGuardTests
{
    private const string UNSAFE_NAME = "trips; DROP TABLE x";

    private static MongoDbConfiguration UnreachableConfiguration(MongoDbCollectionConfiguration? trippedTopics) =>
        new(new MongoClient("mongodb://unreachable.invalid:1/?serverSelectionTimeoutMS=100"), "unreachable")
        {
            TrippedTopics = trippedTopics
        };

    [Test]
    public async Task When_the_mongodb_trip_store_has_no_trip_collection_should_throw_from_the_provider_constructor()
    {
        // Arrange
        var configuration = UnreachableConfiguration(null);

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new MongoDbTrippedTopicStore(new MongoDbConnectionProvider(configuration), configuration));

        // Assert
        await Assert.That(thrown).IsTypeOf<ArgumentException>();
    }

    [Test]
    public async Task When_the_mongodb_trip_store_has_no_trip_collection_should_throw_from_the_configuration_constructor()
    {
        // Arrange
        var configuration = UnreachableConfiguration(null);

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new MongoDbTrippedTopicStore(configuration));

        // Assert
        await Assert.That(thrown).IsTypeOf<ArgumentException>();
    }

    [Test]
    public async Task When_the_mongodb_trip_store_is_given_an_unsafe_name_should_throw_from_the_provider_constructor()
    {
        // Arrange
        var configuration = UnreachableConfiguration(new MongoDbCollectionConfiguration { Name = UNSAFE_NAME });

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new MongoDbTrippedTopicStore(new MongoDbConnectionProvider(configuration), configuration));

        // Assert
        await Assert.That(thrown).IsTypeOf<ConfigurationException>();
    }

    [Test]
    public async Task When_the_mongodb_trip_store_is_given_an_unsafe_name_should_throw_from_the_configuration_constructor()
    {
        // Arrange
        var configuration = UnreachableConfiguration(new MongoDbCollectionConfiguration { Name = UNSAFE_NAME });

        // Act
        var thrown = TestExceptionRecorder.Capture(() => new MongoDbTrippedTopicStore(configuration));

        // Assert
        await Assert.That(thrown).IsTypeOf<ConfigurationException>();
    }
}
