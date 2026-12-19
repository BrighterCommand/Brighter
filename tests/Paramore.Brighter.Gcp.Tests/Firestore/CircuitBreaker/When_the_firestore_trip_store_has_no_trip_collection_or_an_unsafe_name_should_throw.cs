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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Google.Api.Gax.Grpc;
using Google.Cloud.Firestore.V1;
using Paramore.Brighter.Firestore;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Paramore.Brighter.Outbox.Firestore;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreTrippedTopicStoreCollectionNameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_the_firestore_trip_store_has_no_trip_collection_should_throw(bool throughConfigurationConstructor)
    {
        // Arrange
        var configuration = Configuration.CreateTrippedTopics("trips");
        configuration.TrippedTopics = null;
        var connectionProvider = new CountingFirestoreConnectionProvider();

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, connectionProvider, configuration));

        // Assert
        Assert.IsType<ArgumentException>(thrown);
        Assert.Equal(0, connectionProvider.Requests);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("", true)]
    [InlineData(null, false)]
    [InlineData(null, true)]
    public void When_the_firestore_trip_store_has_an_unnamed_trip_collection_should_throw(string? name, bool throughConfigurationConstructor)
    {
        // Arrange
        var configuration = Configuration.CreateTrippedTopics("trips");
        configuration.TrippedTopics = new FirestoreCollection { Name = name! };
        var connectionProvider = new CountingFirestoreConnectionProvider();

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, connectionProvider, configuration));

        // Assert
        Assert.IsType<ArgumentException>(thrown);
        Assert.Equal(0, connectionProvider.Requests);
    }

    [Theory]
    [InlineData("trips; DROP TABLE x", false)]
    [InlineData("trips; DROP TABLE x", true)]
    [InlineData("trips/other", false)]
    [InlineData("trips/other", true)]
    [InlineData("1trips", true)]
    public void When_the_firestore_trip_store_has_an_unsafe_trip_collection_name_should_throw(string name, bool throughConfigurationConstructor)
    {
        // Arrange
        var requests = new CountingRequestHandler();
        var configuration = Configuration.CreateTrippedTopics(name);
        var configure = configuration.Configure;
        configuration.Configure = builder =>
        {
            configure?.Invoke(builder);
            builder.GrpcAdapter = GrpcNetClientAdapter.Default.WithAdditionalOptions(options => options.HttpHandler = requests);
        };
        var connectionProvider = new CountingFirestoreConnectionProvider();

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, connectionProvider, configuration));

        // Assert
        Assert.IsType<ConfigurationException>(thrown);
        Assert.Equal(0, connectionProvider.Requests);
        Assert.Equal(0, requests.Requests);
    }

    private static FirestoreTrippedTopicStore Build(
        bool throughConfigurationConstructor, IAmAFirestoreConnectionProvider connectionProvider, FirestoreConfiguration configuration) =>
        throughConfigurationConstructor
            ? new FirestoreTrippedTopicStore(configuration)
            : new FirestoreTrippedTopicStore(connectionProvider, configuration);
}
