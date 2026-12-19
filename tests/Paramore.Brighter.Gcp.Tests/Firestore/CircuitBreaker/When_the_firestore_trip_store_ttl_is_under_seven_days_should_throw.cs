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
using Paramore.Brighter.Firestore;
using Paramore.Brighter.Gcp.Tests.TestDoubles;
using Paramore.Brighter.Outbox.Firestore;
using Xunit;

namespace Paramore.Brighter.Gcp.Tests.Firestore.CircuitBreaker;

[Trait("Category", "Firestore")]
public class FirestoreTrippedTopicStoreTtlGuardTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_the_firestore_trip_store_ttl_is_under_seven_days_should_throw(bool throughConfigurationConstructor)
    {
        // Arrange
        var configuration = ConfigurationWithTtl(TimeSpan.FromDays(7) - TimeSpan.FromSeconds(1));
        var connectionProvider = new CountingFirestoreConnectionProvider();

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, connectionProvider, configuration));

        // Assert
        Assert.IsType<ConfigurationException>(thrown);
        Assert.Equal(0, connectionProvider.Requests);
    }

    [Theory]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    [InlineData(false, 30)]
    [InlineData(true, 30)]
    public void When_the_firestore_trip_store_ttl_is_at_least_seven_days_should_accept_it(bool throughConfigurationConstructor, int days)
    {
        // Arrange
        var configuration = ConfigurationWithTtl(TimeSpan.FromDays(days));

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, new CountingFirestoreConnectionProvider(), configuration));

        // Assert
        Assert.Null(thrown);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void When_the_firestore_trip_store_has_no_ttl_should_accept_it(bool throughConfigurationConstructor)
    {
        // Arrange
        var configuration = ConfigurationWithTtl(null);

        // Act
        var thrown = Record.Exception(() => Build(throughConfigurationConstructor, new CountingFirestoreConnectionProvider(), configuration));

        // Assert
        Assert.Null(thrown);
    }

    private static FirestoreConfiguration ConfigurationWithTtl(TimeSpan? ttl)
    {
        var configuration = Configuration.CreateTrippedTopics("trips");
        configuration.TrippedTopics = new FirestoreCollection { Name = "trips", Ttl = ttl };
        return configuration;
    }

    private static FirestoreTrippedTopicStore Build(
        bool throughConfigurationConstructor, IAmAFirestoreConnectionProvider connectionProvider, FirestoreConfiguration configuration) =>
        throughConfigurationConstructor
            ? new FirestoreTrippedTopicStore(configuration)
            : new FirestoreTrippedTopicStore(connectionProvider, configuration);
}
