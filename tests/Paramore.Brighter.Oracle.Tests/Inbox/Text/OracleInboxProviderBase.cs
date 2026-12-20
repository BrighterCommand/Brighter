using System;
using System.Threading.Tasks;
using Oracle.ManagedDataAccess.Client;
using Paramore.Brighter.Inbox.Oracle;

namespace Paramore.Brighter.Oracle.Tests.Inbox.Text;

public abstract class OracleInboxProviderBase
{
    protected RelationalDatabaseConfiguration Configuration;

    protected OracleInboxProviderBase(bool binaryMessagePayload, bool jsonMessagePayload)
    {
        var connectionString = Environment.GetEnvironmentVariable("CONNECTION_STRING");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = Const.DefaultConnectingString;
        }

        Configuration = new RelationalDatabaseConfiguration(connectionString,
            databaseName: "brightertests",
            inboxTableName: $"{Const.TablePrefix}{Uuid.New():N}",
            binaryMessagePayload: binaryMessagePayload,
            jsonMessagePayload: jsonMessagePayload);
    }

    public IAmAnInboxSync CreateInbox()
    {
        return new OracleInbox(Configuration);
    }

    public IAmAnInboxAsync CreateInboxAsync()
    {
        return new OracleInbox(Configuration);
    }

    public void CreateStore()
    {
        using var connection = new OracleConnection(Configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = OracleInboxBuilder.GetDDL(
            Configuration.InBoxTableName,
            Configuration.BinaryMessagePayload,
            Configuration.JsonMessagePayload);
        command.ExecuteNonQuery();
    }

    public async Task CreateStoreAsync()
    {
        await using var connection = new OracleConnection(Configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = OracleInboxBuilder.GetDDL(
            Configuration.InBoxTableName,
            Configuration.BinaryMessagePayload,
            Configuration.JsonMessagePayload);
        await command.ExecuteNonQueryAsync();
    }

    public void DeleteStore()
    {
        using var connection = new OracleConnection(Configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {Configuration.InBoxTableName}";
        command.ExecuteNonQuery();
    }

    public async Task DeleteStoreAsync()
    {
        await using var connection = new OracleConnection(Configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {Configuration.InBoxTableName}";
        await command.ExecuteNonQueryAsync();
    }
}
