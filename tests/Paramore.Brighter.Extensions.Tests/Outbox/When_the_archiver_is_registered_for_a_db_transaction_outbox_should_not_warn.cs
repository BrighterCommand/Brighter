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
using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Extensions.DependencyInjection;
using Paramore.Brighter.Extensions.Tests.TestDoubles;
using Paramore.Brighter.Outbox.Hosting;
using Paramore.Brighter.Outbox.Sqlite;
using Paramore.Brighter.Sqlite;

namespace Paramore.Brighter.Extensions.Tests.Outbox;

public class DbTransactionArchiverMaxAgeWarningTests
{
    [Test]
    public async Task When_the_archiver_is_registered_for_a_db_transaction_outbox_should_not_warn()
    {
        //Arrange
        var orders = new RoutingKey("orders");
        var producerRegistry = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            {
                orders,
                new InMemoryMessageProducer(new InternalBus(), new Publication { Topic = orders, MaxAge = TimeSpan.FromMinutes(10) })
            }
        });
        var capturingProvider = new CapturingLoggerProvider();
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddProvider(capturingProvider));
        services.AddBrighter()
            .AddProducers(configure =>
            {
                configure.ProducerRegistry = producerRegistry;
                configure.Outbox = new SqliteOutbox(new RelationalDatabaseConfiguration("Data Source=:memory:"));
                configure.TransactionProvider = typeof(SqliteTransactionProvider);
            })
            .UseOutboxArchiver<DbTransaction>(new NullOutboxArchiveProvider());
        using var provider = services.BuildServiceProvider();

        //Act
        var mediator = provider.GetRequiredService<IAmAnOutboxProducerMediator>();

        //Assert
        await Assert.That(mediator).IsTypeOf<OutboxProducerMediator<Message, DbTransaction>>();
        await Assert.That(capturingProvider.Entries).DoesNotContain(entry => entry.Level == LogLevel.Warning);
    }
}
