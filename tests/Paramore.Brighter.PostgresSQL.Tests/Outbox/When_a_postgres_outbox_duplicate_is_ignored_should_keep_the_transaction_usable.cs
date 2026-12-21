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

using System.Threading;
using System.Threading.Tasks;
using Paramore.Brighter.Outbox.PostgreSql;
using Paramore.Brighter.PostgreSql;

namespace Paramore.Brighter.PostgresSQL.Tests.Outbox;

[Property("Category", "PostgresSql")]
public class PostgreSqlOutboxDuplicateTransactionTests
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
    public async Task When_a_postgres_outbox_duplicate_is_ignored_should_keep_the_transaction_usable(
        bool useAsync, bool binaryPayload, bool hasCausation, bool useBatch, bool hasDataRef)
    {
        //Arrange
        using var store = new PostgreSqlOutboxTestStore(binaryPayload, hasCausation, hasDataRef);
        var outbox = new PostgreSqlOutbox(store.Configuration);
        var context = new RequestContext();
        var original = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "original body", dataRef: "claim://original");
        var duplicate = PostgreSqlOutboxTestStore.MessageWith(original.Id, "replacement body");
        var fresh = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "new body", dataRef: "claim://fresh");
        outbox.Add(original, context);
        var transaction = new PostgreSqlTransactionProvider(store.Configuration);
        try
        {
            if (useAsync)
                await transaction.GetTransactionAsync();
            else
                transaction.GetTransaction();

            //Act
            if (useAsync)
            {
                if (useBatch)
                    await outbox.AddAsync(new[] { duplicate }, context, transactionProvider: transaction);
                else
                    await outbox.AddAsync(duplicate, context, transactionProvider: transaction);
                await outbox.AddAsync(fresh, context, transactionProvider: transaction);
                await transaction.CommitAsync(CancellationToken.None);
            }
            else
            {
                if (useBatch)
                    outbox.Add(new[] { duplicate }, context, transactionProvider: transaction);
                else
                    outbox.Add(duplicate, context, transactionProvider: transaction);
                outbox.Add(fresh, context, transactionProvider: transaction);
                transaction.Commit();
            }
        }
        finally
        {
            transaction.Dispose();
        }

        //Assert
        await Assert.That(store.Count()).IsEqualTo(2L);
        var storedOriginal = outbox.Get(original.Id, context);
        var storedFresh = outbox.Get(fresh.Id, context);
        await Assert.That(storedOriginal.Body.Value).IsEqualTo(original.Body.Value);
        await Assert.That(storedFresh.Body.Value).IsEqualTo(fresh.Body.Value);
        await Assert.That(storedOriginal.Header.DataRef).IsEqualTo(hasDataRef ? original.Header.DataRef : null);
        await Assert.That(storedFresh.Header.DataRef).IsEqualTo(hasDataRef ? fresh.Header.DataRef : null);
    }
}
