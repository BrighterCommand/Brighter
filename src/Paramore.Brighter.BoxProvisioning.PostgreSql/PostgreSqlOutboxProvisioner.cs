#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Paramore.Brighter.BoxProvisioning.PostgreSql;

/// <summary>
/// Provisions a PostgreSQL outbox table. Pre-lock detection and payload-mode validation are
/// owned by the <see cref="SqlBoxProvisioner{TConnection,TTransaction}"/> base; this class
/// supplies only the abstract hooks for the PostgreSQL connection factory and the lower-case
/// outbox payload column name.
/// </summary>
public class PostgreSqlOutboxProvisioner : SqlBoxProvisioner<NpgsqlConnection, NpgsqlTransaction>
{
    /// <summary>Initialises the outbox provisioner with logging disabled.</summary>
    public PostgreSqlOutboxProvisioner(
        IAmAVersionDetectingMigrationHelper<NpgsqlConnection, NpgsqlTransaction> detectionHelper,
        IAmABoxMigrationCatalog catalog,
        IAmABoxPayloadModeValidator<NpgsqlConnection> payloadValidator,
        IAmARelationalDatabaseConfiguration configuration,
        IAmABoxMigrationRunner migrationRunner)
        : this(detectionHelper, catalog, payloadValidator, configuration, migrationRunner, logger: null)
    {
    }

    /// <summary>Initialises the outbox provisioner with an optional logger for pre-lock detection failures.</summary>
    [ActivatorUtilitiesConstructor]
    public PostgreSqlOutboxProvisioner(
        IAmAVersionDetectingMigrationHelper<NpgsqlConnection, NpgsqlTransaction> detectionHelper,
        IAmABoxMigrationCatalog catalog,
        IAmABoxPayloadModeValidator<NpgsqlConnection> payloadValidator,
        IAmARelationalDatabaseConfiguration configuration,
        IAmABoxMigrationRunner migrationRunner,
        ILogger? logger = null)
        : base(detectionHelper, catalog, payloadValidator, configuration, migrationRunner, BoxType.Outbox, logger)
    {
    }

    /// <inheritdoc />
    protected override NpgsqlConnection CreateConnection(string connectionString)
        => new NpgsqlConnection(connectionString);

    /// <inheritdoc />
    protected override string PayloadColumnName => "body";
}
