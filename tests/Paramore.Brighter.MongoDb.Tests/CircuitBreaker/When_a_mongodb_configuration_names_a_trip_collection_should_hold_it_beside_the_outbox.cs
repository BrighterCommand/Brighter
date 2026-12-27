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
using Paramore.Brighter.MongoDb;

namespace Paramore.Brighter.MongoDb.Tests.CircuitBreaker;

[Property("Category", "MongoDB")]
public class MongoDbTrippedTopicsConfigurationTests
{
    [Test]
    public async Task When_a_mongodb_configuration_names_a_trip_collection_should_hold_it_beside_the_outbox()
    {
        //Arrange
        var configuration = new MongoDbConfiguration(Const.Client, Const.DatabaseName);
        var unsetByDefault = configuration.TrippedTopics;
        var outbox = new MongoDbCollectionConfiguration { Name = "outbox" };
        var inbox = new MongoDbCollectionConfiguration { Name = "inbox" };
        var locking = new MongoDbCollectionConfiguration { Name = "locking" };
        var tripped = new MongoDbCollectionConfiguration { Name = "tripped_topics" };

        //Act
        configuration.Outbox = outbox;
        configuration.Inbox = inbox;
        configuration.Locking = locking;
        configuration.TrippedTopics = tripped;
        IAmAMongoDbConfiguration readBack = configuration;

        //Assert
        await Assert.That(unsetByDefault).IsNull();
        await Assert.That(readBack.TrippedTopics).IsSameReferenceAs(tripped);
        await Assert.That(readBack.Outbox).IsSameReferenceAs(outbox);
        await Assert.That(readBack.Inbox).IsSameReferenceAs(inbox);
        await Assert.That(readBack.Locking).IsSameReferenceAs(locking);
    }
}
