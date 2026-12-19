using System.Threading.Tasks;
using System;
using MySqlConnector;
using Paramore.Brighter.Inbox.MySql;

namespace Paramore.Brighter.MySQL.Tests.Inbox.Text;

public abstract class MySqlInboxProviderBase
{
    protected RelationalDatabaseConfiguration Configuration;

    protected MySqlInboxProviderBase(bool binaryMessagePayload, bool jsonMessagePayload)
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

    public void CreateStore()
    {
        using var connection = new MySqlConnection(Configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = MySqlInboxBuilder.GetDDL(Configuration.InBoxTableName, Configuration.BinaryMessagePayload, Configuration.JsonMessagePayload);
        command.ExecuteNonQuery();
    }

    public void DeleteStore()
    {
        using var connection = new MySqlConnection(Configuration.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {Configuration.InBoxTableName}";
        command.ExecuteNonQuery();
    }

    public IAmAnInboxSync CreateInbox()
    {
        return new MySqlInbox(Configuration);
    }

    public async Task CreateStoreAsync()
    {
        await using var connection = new MySqlConnection(Configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = MySqlInboxBuilder.GetDDL(Configuration.InBoxTableName, Configuration.BinaryMessagePayload, Configuration.JsonMessagePayload);
        await command.ExecuteNonQueryAsync();
    }

    public async Task DeleteStoreAsync()
    {
        await using var connection = new MySqlConnection(Configuration.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"DROP TABLE {Configuration.InBoxTableName}";
        await command.ExecuteNonQueryAsync();
    }

    public IAmAnInboxAsync CreateInboxAsync()
    {
        return new MySqlInbox(Configuration);
    }
}
