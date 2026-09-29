#region Licence

/* The MIT License (MIT)
Copyright © 2014 Francesco Pighi <francesco.pighi@gmail.com>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

using System;
using System.Data;
using System.Linq;
using Microsoft.Extensions.Logging;
using Npgsql;
using Paramore.Brighter.Observability;
using Paramore.Brighter.PostgreSql;

namespace Paramore.Brighter.Outbox.PostgreSql;

/// <summary>
/// Implements an outbox using PostgreSQL as a backing store
/// </summary>
public class PostgreSqlOutbox : RelationDatabaseOutbox, IAmATopicCountingOutbox
{
    /// <summary>
    /// Initializes a new instance of the <see cref="PostgreSqlOutbox" /> class.
    /// </summary>
    /// <param name="configuration">The configuration to connect to this data store</param>
    /// <param name="connectionProvider">Provides a connection to the Db that allows us to enlist in an ambient transaction</param>
    /// <param name="logger">The logger to use.</param>
    public PostgreSqlOutbox(
        IAmARelationalDatabaseConfiguration configuration,
        IAmARelationalDbConnectionProvider connectionProvider,
        ILogger<PostgreSqlOutbox> logger)
        : base(DbSystem.Postgresql, configuration, connectionProvider,
            new PostgreSqlQueries(), logger)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PostgreSqlOutbox" /> class.
    /// </summary>
    /// <param name="configuration">The configuration to connect to this data store</param>
    /// <param name="dataSource">From v7.0 Npgsql uses an Npgsql data source, leave null to have Brighter manage
    /// connections; Brighter will not manage type mapping for you in this case so you must register them
    /// globally</param>
    /// <param name="logger">The logger to use.</param>
    public PostgreSqlOutbox(
        IAmARelationalDatabaseConfiguration configuration,
        ILogger<PostgreSqlOutbox> logger,
        NpgsqlDataSource? dataSource = null)
        : this(configuration, new PostgreSqlConnectionProvider(configuration, dataSource), logger)
    {
    }

    /// <inheritdoc />
    /// <remarks>
    /// Inserts handle message-ID conflicts in SQL. Any remaining error must propagate so a failed
    /// write is not reported as successful, including violations of other unique constraints.
    /// </remarks>
    protected override bool IsExceptionUniqueOrDuplicateIssue(Exception ex)
        => false;

    /// <inheritdoc />
    protected override IDbDataParameter CreateSqlParameter(string parameterName, object? value)
    {
        return new NpgsqlParameter { ParameterName = parameterName, Value = value ?? DBNull.Value };
    }

    /// <inheritdoc />
    protected override IDbDataParameter CreateSqlParameter(string parameterName, DbType dbType, object? value)
    {
        return new NpgsqlParameter { ParameterName = parameterName, Value = value ?? DBNull.Value, DbType = dbType };
    }

    /// <summary>
    /// Lowercase-then-quote the configured outbox table name so reserved-keyword names
    /// (Order, User, Group, …) parse cleanly and mixed-case configured values resolve to
    /// the same physical table as PG's natural case-fold of the legacy unquoted form would
    /// have produced.
    /// </summary>
    protected override string GenerateSqlText(string sqlFormat, params string[] orderedParams)
        => string.Format(
            sqlFormat,
            orderedParams.Prepend(PgIdentifier.Quote(DatabaseConfiguration.OutBoxTableName)).ToArray());
}
