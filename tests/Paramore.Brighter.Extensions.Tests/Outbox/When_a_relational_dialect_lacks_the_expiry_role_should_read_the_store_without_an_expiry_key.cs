#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.Observability;

namespace Paramore.Brighter.Extensions.Tests.Outbox;

public class RelationalDialectWithoutExpiryRoleReadsStoreTests
{
    [Test]
    public async Task When_a_relational_dialect_lacks_the_expiry_role_should_read_the_store_without_an_expiry_key()
    {
        //Arrange
        var store = new TestBrighterExtension.CountingSqlConnectionProvider();
        var outbox = new TestBrighterExtension.StubSqlOutbox(
            DbSystem.Sqlite,
            new TestBrighterExtension.StubSqlDbConfiguration(),
            store,
            new TestBrighterExtension.StubPagedOutstandingQueries(),
            NullLogger<TestBrighterExtension.StubSqlOutbox>.Instance);
        var args = new Dictionary<string, object> { ["Topic"] = "orders" };

        //Act
        TestExceptionRecorder.Capture(() =>
            outbox.OutstandingMessages(TimeSpan.Zero, new RequestContext(), args: args));
        var connectionsAfterTheSyncRead = store.ConnectionsRequested;
        await TestExceptionRecorder.CaptureAsync(() =>
            outbox.OutstandingMessagesAsync(TimeSpan.Zero, new RequestContext(), args: args));

        //Assert
        await Assert.That(connectionsAfterTheSyncRead).IsEqualTo(1);
        await Assert.That(store.ConnectionsRequested).IsEqualTo(2);
    }
}
