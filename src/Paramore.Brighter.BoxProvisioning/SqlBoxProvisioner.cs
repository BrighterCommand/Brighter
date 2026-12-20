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

using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Paramore.Brighter.BoxProvisioning;

/// <summary>
/// Abstract base class for the eight relational <see cref="IAmABoxProvisioner"/> implementations
/// (MSSQL/PostgreSQL/MySQL/SQLite × Outbox/Inbox). Owns the orchestration body
/// (<see cref="ProvisionAsync"/> + pre-lock detection + payload-mode validation); derived classes
/// supply only the irreducibly-backend-specific hooks (connection factory and payload column name).
/// </summary>
/// <remarks>
/// Spanner's pair (<c>SpannerOutboxProvisioner</c>, <c>SpannerInboxProvisioner</c>) does NOT
/// derive from this base — the ctor requires
/// <see cref="IAmAVersionDetectingMigrationHelper{TConnection,TTransaction}"/>, which Spanner
/// cannot honestly implement (no V_k chain per ADR 0057 §6 / §A.1). Spanner stays free-standing
/// with the same exemption shape used by <c>SqlBoxMigrationRunner</c>.
/// </remarks>
/// <typeparam name="TConnection">The backend-specific <see cref="DbConnection"/> subtype
/// (e.g. <c>SqlConnection</c>, <c>NpgsqlConnection</c>, <c>MySqlConnection</c>, <c>SqliteConnection</c>).</typeparam>
/// <typeparam name="TTransaction">The backend-specific <see cref="DbTransaction"/> subtype
/// (e.g. <c>SqlTransaction</c>, <c>NpgsqlTransaction</c>, <c>MySqlTransaction</c>, <c>SqliteTransaction</c>).</typeparam>
public abstract class SqlBoxProvisioner<TConnection, TTransaction>
    : IAmABoxProvisioner
    where TConnection : DbConnection
    where TTransaction : DbTransaction
{
    private readonly ILogger _logger;
    private readonly IAmAVersionDetectingMigrationHelper<TConnection, TTransaction> _detectionHelper;
    private readonly IAmABoxMigrationCatalog _catalog;
    private readonly IAmABoxPayloadModeValidator<TConnection> _payloadValidator;
    private readonly IAmARelationalDatabaseConfiguration _configuration;
    private readonly IAmABoxMigrationRunner _migrationRunner;

    /// <summary>
    /// Initialises the provisioner with logging disabled.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="boxType"/> is neither <see cref="BoxProvisioning.BoxType.Outbox"/> nor
    /// <see cref="BoxProvisioning.BoxType.Inbox"/>, the only tables this provisioner knows how to name and provision.
    /// </exception>
    protected SqlBoxProvisioner(
        IAmAVersionDetectingMigrationHelper<TConnection, TTransaction> detectionHelper,
        IAmABoxMigrationCatalog catalog,
        IAmABoxPayloadModeValidator<TConnection> payloadValidator,
        IAmARelationalDatabaseConfiguration configuration,
        IAmABoxMigrationRunner migrationRunner,
        BoxType boxType)
        : this(detectionHelper, catalog, payloadValidator, configuration, migrationRunner, boxType, logger: null)
    {
    }

    /// <summary>
    /// Initialises the provisioner with an optional logger for pre-lock detection failures.
    /// </summary>
    protected SqlBoxProvisioner(
        IAmAVersionDetectingMigrationHelper<TConnection, TTransaction> detectionHelper,
        IAmABoxMigrationCatalog catalog,
        IAmABoxPayloadModeValidator<TConnection> payloadValidator,
        IAmARelationalDatabaseConfiguration configuration,
        IAmABoxMigrationRunner migrationRunner,
        BoxType boxType,
        ILogger? logger = null)
    {
        _detectionHelper = detectionHelper;
        _catalog = catalog;
        _payloadValidator = payloadValidator;
        _configuration = configuration;
        _migrationRunner = migrationRunner;
        BoxType = RequireOutboxOrInbox(boxType);
        _logger = logger ?? NullLogger.Instance;
    }

    private static BoxType RequireOutboxOrInbox(BoxType boxType) => boxType switch
    {
        BoxType.Outbox or BoxType.Inbox => boxType,
        _ => throw new ArgumentOutOfRangeException(
            nameof(boxType), boxType, "SqlBoxProvisioner provisions an outbox or an inbox table only")
    };

    /// <inheritdoc />
    public BoxType BoxType { get; }

    /// <inheritdoc />
    public BoxTableName BoxTableName => BoxType == BoxType.Outbox
        ? _configuration.OutBoxTableName
        : _configuration.InBoxTableName;

    /// <inheritdoc />
    public async Task ProvisionAsync(CancellationToken cancellationToken = default)
    {
        GuardIdentifiers();

        var migrations = _catalog.All(_configuration);

        var tableState = await DetectAndValidateAsync(migrations, cancellationToken);

        await _migrationRunner.MigrateAsync(
            BoxTableName,
            _configuration.SchemaName,
            BoxType,
            tableState,
            cancellationToken);
    }

    // Validates identifiers from configuration before they reach a live connection, rather than
    // relying on the catalog to have done so.
    private void GuardIdentifiers()
    {
        var boxTableNameParam = BoxType == BoxType.Outbox
            ? nameof(IAmARelationalDatabaseConfiguration.OutBoxTableName)
            : nameof(IAmARelationalDatabaseConfiguration.InBoxTableName);
        Identifiers.AssertSafe(BoxTableName.Value, boxTableNameParam);
        if (_configuration.SchemaName is not null)
        {
            Identifiers.AssertSafe(
                _configuration.SchemaName, nameof(IAmARelationalDatabaseConfiguration.SchemaName));
        }
    }

    // Sync `using`: DbConnection has no DisposeAsync on netstandard2.0.
    private async Task<BoxTableState> DetectAndValidateAsync(
        IReadOnlyList<IAmABoxMigration> migrations,
        CancellationToken cancellationToken)
    {
        using var connection = CreateConnection(_configuration.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        var tableState = await DetectTableStateAsync(connection, migrations, cancellationToken);

        if (tableState.TableExists)
        {
            await _payloadValidator.ValidateAsync(
                connection, BoxTableName.Value, EffectiveSchemaName,
                PayloadColumnName, _configuration.BinaryMessagePayload, cancellationToken);
        }

        return tableState;
    }

    // Pre-lock detection is only a hint: the runner re-detects authoritatively under the lock and
    // resolves the history schema there (ADR 0060). So history reads use the backend-default
    // schema, a DbException from them (commonly tenant credentials lacking SELECT on that schema)
    // is logged at Debug and treated as "no history", and a negative detected version is clamped
    // to 0 rather than rejected.
    private async Task<BoxTableState> DetectTableStateAsync(
        TConnection connection,
        IReadOnlyList<IAmABoxMigration> migrations,
        CancellationToken cancellationToken)
    {
        var tableExists = await _detectionHelper.DoesTableExistAsync(
            connection, BoxTableName.Value, EffectiveSchemaName, cancellationToken);
        if (!tableExists)
            return new BoxTableState(TableExists: false, HistoryExists: false, CurrentVersion: 0);

        var historyExists = await ReadHistoryExistsHintAsync(connection, cancellationToken);

        if (!historyExists)
        {
            var detectedVersion = await _detectionHelper.DetectCurrentVersionAsync(
                connection, BoxTableName.Value, EffectiveSchemaName,
                BoxType, migrations, cancellationToken);
            return new BoxTableState(
                TableExists: true, HistoryExists: false,
                CurrentVersion: detectedVersion < 0 ? 0 : detectedVersion);
        }

        var maxVersion = await ReadMaxVersionHintAsync(connection, cancellationToken);
        return new BoxTableState(TableExists: true, HistoryExists: true, CurrentVersion: maxVersion);
    }

    private async Task<bool> ReadHistoryExistsHintAsync(TConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return await _detectionHelper.DoesHistoryExistAsync(
                connection, BoxTableName.Value, EffectiveSchemaName, historySchema: null, cancellationToken);
        }
        catch (DbException ex)
        {
            _logger.LogDebug(ex,
                "Pre-lock historyExists hint for '{Schema}.{Table}' unavailable; deferring to the runner's under-lock authoritative detection.",
                EffectiveSchemaName, BoxTableName);
            return false;
        }
    }

    private async Task<int> ReadMaxVersionHintAsync(TConnection connection, CancellationToken cancellationToken)
    {
        try
        {
            return await _detectionHelper.GetMaxVersionAsync(
                connection, BoxTableName.Value, EffectiveSchemaName, historySchema: null, cancellationToken);
        }
        catch (DbException ex)
        {
            _logger.LogDebug(ex,
                "Pre-lock maxVersion hint for '{Schema}.{Table}' unavailable; deferring to the runner's under-lock authoritative detection.",
                EffectiveSchemaName, BoxTableName);
            return 0;
        }
    }

    /// <summary>
    /// Backend-specific connection factory. Implementations typically return
    /// <c>new {Backend}Connection(connectionString)</c>.
    /// </summary>
    /// <param name="connectionString">The connection string from
    /// <see cref="IAmARelationalDatabaseConfiguration.ConnectionString"/>.</param>
    protected abstract TConnection CreateConnection(string connectionString);

    /// <summary>
    /// The payload column name to validate against the configured payload mode.
    /// Outbox: <c>"Body"</c> (most backends) or <c>"body"</c> (PostgreSQL lower-case convention).
    /// Inbox: <c>"CommandBody"</c> / <c>"commandbody"</c>.
    /// </summary>
    protected abstract string PayloadColumnName { get; }

    /// <summary>
    /// The schema name to pass to the detection helper and payload validator. Defaults to the
    /// configured schema; SQLite overrides to <c>null</c> (no schema concept per ADR 0057 §6).
    /// The runner call inside <see cref="ProvisionAsync"/> always uses
    /// <see cref="IAmARelationalDatabaseConfiguration.SchemaName"/> directly — only the
    /// detection-helper and payload-validator calls observe this property.
    /// </summary>
    protected virtual string? EffectiveSchemaName => _configuration.SchemaName;
}
