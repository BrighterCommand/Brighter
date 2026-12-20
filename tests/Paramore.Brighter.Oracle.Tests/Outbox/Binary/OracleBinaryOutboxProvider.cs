using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading.Tasks;
using Oracle.ManagedDataAccess.Client;
using Paramore.Brighter.Base.Test.Outbox;
using Paramore.Brighter.Oracle.Tests.Outbox.Binary.Async;
using Paramore.Brighter.Oracle.Tests.Outbox.Binary.OutstandingCount;
using Paramore.Brighter.Oracle.Tests.Outbox.Binary.Sync;
using Paramore.Brighter.Outbox.Oracle;

namespace Paramore.Brighter.Oracle.Tests.Outbox.Binary;

public class OracleBinaryOutboxProvider : IAmAnOutboxProviderSync, IAmAnOutboxProviderAsync, IAmAnOutstandingCountOutboxProvider
{
    private readonly RelationalDatabaseConfiguration _configuration = new(
        Const.DefaultConnectingString,
        outBoxTableName: $"{Const.TablePrefix}{Uuid.New():N}",
        binaryMessagePayload: true);

    public IAmAnOutboxSync<Message, DbTransaction> CreateOutbox()
    {
        return new OracleOutbox(_configuration);
    }

    public IAmAnOutboxAsync<Message, DbTransaction> CreateOutboxAsync()
    {
        return new OracleOutbox(_configuration);
    }

    public void CreateStore()
    {
        using var connection = new OracleConnection(_configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = OracleOutboxBuilder.GetDDL(_configuration.OutBoxTableName, true);
        command.ExecuteNonQuery();
    }

    public async Task CreateStoreAsync()
    {
        await using var connection = new OracleConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = OracleOutboxBuilder.GetDDL(_configuration.OutBoxTableName, true);
        await command.ExecuteNonQueryAsync();
    }

    public IAmABoxTransactionProvider<DbTransaction> CreateTransactionProvider()
    {
        return new OracleTransactionProvider(_configuration);
    }

    public void DeleteStore(IEnumerable<Message> messages)
    {
        using var connection = new OracleConnection(_configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {_configuration.OutBoxTableName}";
        command.ExecuteNonQuery();
    }

    public async Task DeleteStoreAsync(IEnumerable<Message> messages)
    {
        await using var connection = new OracleConnection(_configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {_configuration.OutBoxTableName}";
        await command.ExecuteNonQueryAsync();
    }

    public IEnumerable<Message> GetAllMessages()
    {
        var outbox = new OracleOutbox(_configuration);
        return outbox.Get(new RequestContext());
    }

    public async Task<IEnumerable<Message>> GetAllMessagesAsync()
    {
        var outbox = new OracleOutbox(_configuration);
        return await outbox.GetAsync(new RequestContext());
    }

    public IAmAnOutboxAsync<Message, DbTransaction> CreateOutstandingCountStore()
    {
        CreateStore();
        return new OracleOutbox(_configuration);
    }

    public void DeleteOutstandingCountStore()
    {
        try
        {
            DeleteStore(Array.Empty<Message>());
        }
        catch (Exception)
        {
        }
    }

    public Task<OutstandingCountCancellationSetup<DbTransaction>> PrepareCancellationAsync(TimeSpan holdFor) =>
        HeldOracleOutstandingCountStore.PrepareAsync(binaryMessagePayload: true, holdFor);
}
