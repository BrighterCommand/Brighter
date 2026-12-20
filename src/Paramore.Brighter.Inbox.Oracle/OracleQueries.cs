// The MIT License (MIT)
// Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>
//
// Permission is hereby granted, free of charge, to any person obtaining a copy
//  of this software and associated documentation files (the "Software"), to deal
//  in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
//  The above copyright notice and this permission notice shall be included in
// all copies or substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
// THE SOFTWARE.

namespace Paramore.Brighter.Inbox.Oracle;

/// <summary>
/// Oracle-specific SQL queries for the Brighter Inbox.
/// Uses named bind variables prefixed with <c>:</c>; parameter names are matched by name
/// via <see cref="global::Oracle.ManagedDataAccess.Client.OracleCommand.BindByName"/>.
/// </summary>
public class OracleQueries : IRelationalDatabaseInboxQueries, IRelationalDatabaseInboxCausationQueries
{
    /// <inheritdoc />
    public string AddCommand { get; } =
        "INSERT INTO {0} (CommandId,CommandType,CommandBody,Timestamp,ContextKey) " +
        "VALUES (:CommandID,:CommandType,:CommandBody,:Timestamp,:ContextKey)";

    /// <inheritdoc />
    public string ExistsCommand { get; } =
        "SELECT CommandId FROM {0} WHERE CommandId = :CommandID AND ContextKey = :ContextKey " +
        "FETCH FIRST 1 ROW ONLY";

    /// <inheritdoc />
    public string GetCommand { get; } =
        "SELECT * FROM {0} WHERE CommandId = :CommandID AND ContextKey = :ContextKey";

    /// <inheritdoc />
    public string AddCausationCommand { get; } =
        "INSERT INTO {0} (CommandId,CommandType,CommandBody,Timestamp,ContextKey,CausationId) " +
        "VALUES (:CommandID,:CommandType,:CommandBody,:Timestamp,:ContextKey,:CausationId)";

    /// <inheritdoc />
    public string GetCausationIdCommand { get; } =
        "SELECT CausationId FROM {0} WHERE CommandId = :CommandID AND ContextKey = :ContextKey " +
        "FETCH FIRST 1 ROW ONLY";

    /// <inheritdoc />
    public string CausationColumnExistsCommand { get; } =
        "SELECT 1 FROM ALL_TAB_COLUMNS WHERE OWNER = SYS_CONTEXT('USERENV','CURRENT_SCHEMA') " +
        "AND TABLE_NAME = UPPER('{0}') AND COLUMN_NAME = 'CAUSATIONID'";
}
