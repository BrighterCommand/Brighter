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
using Npgsql;
using Paramore.Brighter.Outbox.PostgreSql;

namespace Paramore.Brighter.PostgresSQL.Tests.Outbox;

[Property("Category", "PostgresSql")]
public class PostgreSqlOutboxUniqueConstraintFailureTests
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
    public async Task When_a_postgres_outbox_write_violates_another_unique_constraint_should_report_failure(
        bool useAsync, bool binaryPayload, bool hasCausation, bool useBatch, bool hasDataRef)
    {
        //Arrange
        using var store = new PostgreSqlOutboxTestStore(binaryPayload, hasCausation, hasDataRef);
        var constraintName = $"unique_topic_{store.TableName}";
        store.Execute($"ALTER TABLE \"{store.TableName}\" ADD CONSTRAINT {constraintName} UNIQUE (topic)");
        var outbox = new PostgreSqlOutbox(store.Configuration);
        var context = new RequestContext();
        var original = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "existing", "same-topic");
        outbox.Add(original, context);
        var conflicting = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "conflicting", "same-topic");
        var fresh = PostgreSqlOutboxTestStore.MessageWith(Id.Random(), "new", "new-topic");

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(async () =>
        {
            if (useAsync)
            {
                if (useBatch)
                    await outbox.AddAsync(new[] { fresh, conflicting }, context);
                else
                    await outbox.AddAsync(conflicting, context);
            }
            else
            {
                if (useBatch)
                    outbox.Add(new[] { fresh, conflicting }, context);
                else
                    outbox.Add(conflicting, context);
            }
        });

        //Assert
        var postgresException = await Assert.That(exception).IsTypeOf<PostgresException>();
        await Assert.That(postgresException.SqlState).IsEqualTo(PostgresErrorCodes.UniqueViolation);
        await Assert.That(postgresException.ConstraintName).IsEqualTo(constraintName);
        await Assert.That(store.Count()).IsEqualTo(1L);
        await Assert.That(outbox.Get(original.Id, context).Body.Value).IsEqualTo(original.Body.Value);
    }
}
