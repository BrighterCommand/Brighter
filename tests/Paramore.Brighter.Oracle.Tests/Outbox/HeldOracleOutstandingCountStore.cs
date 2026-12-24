using System;
using System.Data.Common;
using System.Threading.Tasks;
using Oracle.ManagedDataAccess.Client;
using Paramore.Brighter.Base.Test.Outbox;
using Paramore.Brighter.Outbox.Oracle;

namespace Paramore.Brighter.Oracle.Tests.Outbox;

/// <summary>
/// Builds the outbox and the store for the cancellation case of the overall outstanding count: a table of its
/// own. Oracle readers never block on a table lock, because reads are multi-version, so the store cannot be held
/// and the case cancels the token before the count starts.
/// </summary>
public static class HeldOracleOutstandingCountStore
{
    public static async Task<OutstandingCountCancellationSetup<DbTransaction>> PrepareAsync(bool binaryMessagePayload, TimeSpan holdFor)
    {
        var configuration = new RelationalDatabaseConfiguration(Const.DefaultConnectingString,
            outBoxTableName: $"Held{Uuid.New():N}",
            binaryMessagePayload: binaryMessagePayload);

        await ExecuteAsync(configuration.ConnectionString, OracleOutboxBuilder.GetDDL(configuration.OutBoxTableName, binaryMessagePayload));

        return new OutstandingCountCancellationSetup<DbTransaction>(
            new OracleOutbox(configuration),
            storeHeld: false,
            clientCancellationException: typeof(OracleException),
            release: async () => await ExecuteAsync(configuration.ConnectionString, $"DROP TABLE {configuration.OutBoxTableName}"),
            holdFor);
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new OracleConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }
}
