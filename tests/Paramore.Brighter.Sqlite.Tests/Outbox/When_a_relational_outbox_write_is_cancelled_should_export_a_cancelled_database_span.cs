#region Licence
/* The MIT License (MIT)
Copyright © 2026 gabisonia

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
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite.Tests.TestHelpers;

namespace Paramore.Brighter.Sqlite.Tests.Outbox;

[Property("Category", "Sqlite")]
public class RelationalWriteCancellationTracingTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_a_relational_outbox_write_is_cancelled_should_export_a_cancelled_database_span(bool bulk)
    {
        // Arrange
        using var database = new SqliteConstraintDatabase(inbox: false, binary: false, constraint: "PRIMARY KEY");
        using var tracer = new BrighterTracer();
        using var caller = new CancellationTokenSource();
        var spans = new List<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source == tracer.ActivitySource,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStarted = _ => caller.Cancel(),
            ActivityStopped = spans.Add
        };
        ActivitySource.AddActivityListener(listener);
        var outbox = new SqliteOutbox(database.Configuration) { Tracer = tracer };
        var message = new Message(new MessageHeader(Id.Random(), new RoutingKey("sqlite-cancel"), MessageType.MT_EVENT), new MessageBody("event"));

        // Act
        await Assert.That(() => bulk
            ? outbox.AddAsync([message], new RequestContext(), cancellationToken: caller.Token)
            : outbox.AddAsync(message, new RequestContext(), cancellationToken: caller.Token)).Throws<OperationCanceledException>();

        // Assert
        var span = await Assert.That(spans).HasSingleItem();
        await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
        await Assert.That(System.Linq.Enumerable.Where(span.Events, e => e.Name == "paramore.brighter.cancelled")).HasSingleItem();
        await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "exception")).IsFalse();
        await Assert.That(database.RowCount()).IsEqualTo(0L);
    }
}
