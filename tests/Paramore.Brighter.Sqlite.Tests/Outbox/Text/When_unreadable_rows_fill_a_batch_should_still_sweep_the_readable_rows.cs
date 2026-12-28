#region Licence
/* The MIT License (MIT)
Copyright © 2026 Pratik C. Ghag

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
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Paramore.Brighter.Extensions;
using Paramore.Brighter.Observability;
using Paramore.Brighter.Outbox.Sqlite;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Sqlite.Tests.Outbox.Text;

[Property("Category", "Sqlite")]
[NotInParallel("SqliteTextOutbox")]
public class SqliteUnreadableOutboxBatchTests
{
    private const int BATCH_SIZE = 2;

    private readonly RelationalDatabaseConfiguration _configuration = new(
        Configuration.ConnectionString,
        databaseName: "brightertests",
        outBoxTableName: $"table_{Uuid.New():N}",
        binaryMessagePayload: false);

    private readonly RequestContext _context = new();
    private readonly RoutingKey _topic = new($"unreadable-batch-{Uuid.New():N}");
    private readonly SqliteOutbox _outbox;
    private readonly Message[] _unreadable;
    private readonly Message[] _readable;

    public SqliteUnreadableOutboxBatchTests()
    {
        _outbox = new SqliteOutbox(_configuration);
        _readable = [NewMessage(minutesOld: 30), NewMessage(minutesOld: 29), NewMessage(minutesOld: 28)];
        _unreadable = [NewMessage(minutesOld: 20), NewMessage(minutesOld: 19)];
    }

    [Before(HookType.Test)]
    public async Task InitializeAsync()
    {
        await ExecuteAsync(SqliteOutboxBuilder.GetDDL(_configuration.OutBoxTableName));
        await _outbox.AddAsync([.. _readable, .. _unreadable], _context);
    }

    [After(HookType.Test)]
    public Task DisposeAsync() => ExecuteAsync($"DROP TABLE IF EXISTS {_configuration.OutBoxTableName}");

    [Test]
    public async Task When_unreadable_rows_fill_a_batch_should_still_sweep_the_readable_rows()
    {
        //Arrange
        await MakeUnreadableAsync(_unreadable);
        var bus = new InternalBus();
        var mediator = CreateMediator(bus);

        //Act
        for (var sweep = 0; sweep < _readable.Length; sweep++)
            await mediator.ClearOutstandingFromOutboxAsync(BATCH_SIZE, TimeSpan.Zero, useBulk: false, new RequestContext());

        //Assert
        await Assert.That(Ids(bus.Stream(_topic))).IsEquivalentTo(Ids(_readable), CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_unreadable_rows_fill_a_batch_should_still_archive_the_readable_rows()
    {
        //Arrange
        await _outbox.MarkDispatchedAsync([.. _readable.Concat(_unreadable).Select(message => message.Id)], _context, DateTimeOffset.UtcNow.AddMinutes(-10));
        await MakeUnreadableAsync(_unreadable);
        var archive = new InMemoryArchiveProvider();
        var archiver = new OutboxArchiver<Message, DbTransaction>(_outbox, archive, archiveBatchSize: BATCH_SIZE);

        //Act
        for (var run = 0; run < _readable.Length; run++)
            await archiver.ArchiveAsync(TimeSpan.Zero, new RequestContext());

        //Assert
        await Assert.That(Ids(archive.ArchivedMessages.Values)).IsEquivalentTo(Ids(_readable), CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_unreadable_rows_fill_a_page_should_return_a_full_page_of_readable_rows()
    {
        //Arrange
        await MakeUnreadableAsync(_unreadable);
        var expected = Ids(_readable[1..]);

        //Act
        var page = _outbox.OutstandingMessages(TimeSpan.Zero, _context, pageSize: BATCH_SIZE).ToArray();
        var pageAsync = (await _outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: BATCH_SIZE)).ToArray();

        //Assert
        await Assert.That(Ids(page)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        await Assert.That(Ids(pageAsync)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_a_message_arrives_while_a_page_is_filled_should_not_return_a_message_twice()
    {
        //Arrange
        await MakeUnreadableAsync([_unreadable[1]]);
        var connections = new CallbackSqliteConnectionProvider(_configuration);
        var outbox = new SqliteOutbox(_configuration, connections);
        connections.BeforeConnection(2, () => _outbox.AddAsync(NewMessage(minutesOld: 1), _context));

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: BATCH_SIZE);

        //Assert
        await Assert.That(Ids(page)).IsEquivalentTo(Ids([_unreadable[0], _readable[2]]), CollectionOrdering.Matching);
    }

    [Test]
    public async Task When_every_row_in_a_page_is_readable_should_read_the_store_once()
    {
        //Arrange
        var connections = new CountingSqliteConnectionProvider(_configuration);
        var outbox = new SqliteOutbox(_configuration, connections);

        //Act
        var page = await outbox.OutstandingMessagesAsync(TimeSpan.Zero, _context, pageSize: BATCH_SIZE);

        //Assert
        await Assert.That(Ids(page)).IsEquivalentTo(Ids(_unreadable), CollectionOrdering.Matching);
        await Assert.That(connections.AsyncConnections).IsEqualTo(1);
    }

    private OutboxProducerMediator<Message, DbTransaction> CreateMediator(InternalBus bus)
    {
        var producers = new ProducerRegistry(new Dictionary<RoutingKey, IAmAMessageProducer>
        {
            { _topic, new InMemoryMessageProducer(bus, new Publication { Topic = _topic }) }
        });

        return new OutboxProducerMediator<Message, DbTransaction>(
            producers,
            new ResiliencePipelineRegistry<string>().AddBrighterDefault(),
            new MessageMapperRegistry(new SimpleMessageMapperFactory(_ => throw new InvalidOperationException("No mapper should be requested.")), null),
            new EmptyMessageTransformerFactory(),
            new EmptyMessageTransformerFactoryAsync(),
            new BrighterTracer(),
            new FindPublicationByPublicationTopicOrRequestType(),
            _outbox);
    }

    private async Task MakeUnreadableAsync(IEnumerable<Message> messages)
    {
        foreach (var message in messages)
            await ExecuteAsync($"UPDATE {_configuration.OutBoxTableName} SET MessageType = 'MT_FUTURE' WHERE MessageId = '{message.Id.Value}'");
    }

    private async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqliteConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private Message NewMessage(int minutesOld) =>
        new(new MessageHeader(Id.Random(), _topic, MessageType.MT_EVENT, timeStamp: DateTimeOffset.UtcNow.AddMinutes(-minutesOld)), new MessageBody("{}"));

    private static string[] Ids(IEnumerable<Message> messages) =>
        [.. messages.Select(message => message.Id.Value).Order(StringComparer.Ordinal)];
}
