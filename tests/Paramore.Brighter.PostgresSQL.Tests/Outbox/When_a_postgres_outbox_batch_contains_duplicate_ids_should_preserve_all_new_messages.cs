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

using System.Threading.Tasks;
using Paramore.Brighter.Outbox.PostgreSql;

namespace Paramore.Brighter.PostgresSQL.Tests.Outbox;

[Property("Category", "PostgresSql")]
public class PostgreSqlBulkDuplicatePreservationTests
{
    [Test]
    [Arguments(false, false, false, false, false)]
    [Arguments(false, false, false, false, true)]
    [Arguments(false, false, false, true, false)]
    [Arguments(false, false, false, true, true)]
    [Arguments(false, false, true, false, false)]
    [Arguments(false, false, true, false, true)]
    [Arguments(false, false, true, true, false)]
    [Arguments(false, false, true, true, true)]
    [Arguments(false, true, false, false, false)]
    [Arguments(false, true, false, false, true)]
    [Arguments(false, true, false, true, false)]
    [Arguments(false, true, false, true, true)]
    [Arguments(false, true, true, false, false)]
    [Arguments(false, true, true, false, true)]
    [Arguments(false, true, true, true, false)]
    [Arguments(false, true, true, true, true)]
    [Arguments(true, false, false, false, false)]
    [Arguments(true, false, false, false, true)]
    [Arguments(true, false, false, true, false)]
    [Arguments(true, false, false, true, true)]
    [Arguments(true, false, true, false, false)]
    [Arguments(true, false, true, false, true)]
    [Arguments(true, false, true, true, false)]
    [Arguments(true, false, true, true, true)]
    [Arguments(true, true, false, false, false)]
    [Arguments(true, true, false, false, true)]
    [Arguments(true, true, false, true, false)]
    [Arguments(true, true, false, true, true)]
    [Arguments(true, true, true, false, false)]
    [Arguments(true, true, true, false, true)]
    [Arguments(true, true, true, true, false)]
    [Arguments(true, true, true, true, true)]
    public async Task When_a_postgres_outbox_batch_contains_duplicate_ids_should_preserve_all_new_messages(
        bool useAsync, bool binaryPayload, bool hasCausation, bool alreadyStored, bool hasDataRef)
    {
        //Arrange
        using var store = new PostgreSqlOutboxTestStore(binaryPayload, hasCausation, hasDataRef);
        var outbox = new PostgreSqlOutbox(store.Configuration);
        var originalContext = new RequestContext();
        originalContext.Bag[RequestContextBagNames.CausationId] = "original-causation";
        var batchContext = new RequestContext();
        batchContext.Bag[RequestContextBagNames.CausationId] = "batch-causation";
        var original = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "original body", dataRef: "claim://original");
        var duplicate = PostgreSqlOutboxTestStore.MessageWith(original.Id, "replacement body", dataRef: "claim://replacement");
        var before = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "before duplicate", dataRef: "claim://before");
        var after = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "after duplicate");
        if (alreadyStored)
        {
            if (useAsync)
                await outbox.AddAsync(original, originalContext);
            else
                outbox.Add(original, originalContext);
        }

        Message[] batch = alreadyStored
            ? [before, duplicate, after]
            : [before, original, duplicate, after];

        //Act
        if (useAsync)
            await outbox.AddAsync(batch, batchContext);
        else
            outbox.Add(batch, batchContext);

        //Assert
        var storedBefore = useAsync
            ? await outbox.GetAsync(before.Id, batchContext)
            : outbox.Get(before.Id, batchContext);
        var storedAfter = useAsync
            ? await outbox.GetAsync(after.Id, batchContext)
            : outbox.Get(after.Id, batchContext);
        var storedOriginal = useAsync
            ? await outbox.GetAsync(original.Id, batchContext)
            : outbox.Get(original.Id, batchContext);
        await Assert.That(storedBefore.Id).IsEqualTo(before.Id);
        await Assert.That(storedBefore.Body.Value).IsEqualTo(before.Body.Value);
        await Assert.That(storedAfter.Id).IsEqualTo(after.Id);
        await Assert.That(storedAfter.Body.Value).IsEqualTo(after.Body.Value);
        await Assert.That(storedOriginal.Id).IsEqualTo(original.Id);
        await Assert.That(storedOriginal.Body.Value).IsEqualTo(original.Body.Value);
        await Assert.That(storedBefore.Header.DataRef).IsEqualTo(hasDataRef ? before.Header.DataRef : null);
        await Assert.That(storedAfter.Header.DataRef).IsNull();
        await Assert.That(storedOriginal.Header.DataRef).IsEqualTo(hasDataRef ? original.Header.DataRef : null);
        await Assert.That(store.Count()).IsEqualTo(3L);
        if (hasCausation)
        {
            await Assert.That(store.ReadCausationId(before.Id)).IsEqualTo("batch-causation");
            await Assert.That(store.ReadCausationId(after.Id)).IsEqualTo("batch-causation");
            await Assert.That(store.ReadCausationId(original.Id)).IsEqualTo(alreadyStored ? "original-causation" : "batch-causation");
        }
    }
}
