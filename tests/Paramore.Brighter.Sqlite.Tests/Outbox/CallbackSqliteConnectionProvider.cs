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

using System;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Sqlite.Tests.Outbox;

/// <summary>
/// A <see cref="SqliteConnectionProvider"/> that runs a callback before it hands out a chosen asynchronous connection,
/// so a test can change the store between two reads.
/// </summary>
public sealed class CallbackSqliteConnectionProvider(IAmARelationalDatabaseConfiguration configuration)
    : SqliteConnectionProvider(configuration)
{
    private int _connections;
    private int _callbackAt;
    private Func<Task> _callback = () => Task.CompletedTask;

    /// <summary>
    /// Sets the callback to run before the given asynchronous connection is handed out, counting from one.
    /// </summary>
    public void BeforeConnection(int connection, Func<Task> callback)
    {
        _callbackAt = connection;
        _callback = callback;
    }

    /// <inheritdoc />
    public override async Task<DbConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        if (++_connections == _callbackAt)
            await _callback();

        return await base.GetConnectionAsync(cancellationToken);
    }
}
