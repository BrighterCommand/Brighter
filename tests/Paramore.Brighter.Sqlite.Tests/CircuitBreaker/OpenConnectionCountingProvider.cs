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

using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Sqlite.Tests.CircuitBreaker;

public sealed class OpenConnectionCountingProvider(IAmARelationalDbConnectionProvider inner) : IAmARelationalDbConnectionProvider
{
    private int _open;
    private int _mostOpenAtOnce;

    public int MostOpenAtOnce => Volatile.Read(ref _mostOpenAtOnce);

    public DbConnection GetConnection() => Counted(inner.GetConnection());

    public async Task<DbConnection> GetConnectionAsync(CancellationToken cancellationToken) =>
        Counted(await inner.GetConnectionAsync(cancellationToken));

    private DbConnection Counted(DbConnection connection)
    {
        RecordOpened();
        connection.StateChange += (_, change) =>
        {
            if (change.CurrentState == ConnectionState.Closed)
                Interlocked.Decrement(ref _open);
        };
        return connection;
    }

    private void RecordOpened()
    {
        var open = Interlocked.Increment(ref _open);
        int most;
        while (open > (most = Volatile.Read(ref _mostOpenAtOnce)))
            Interlocked.CompareExchange(ref _mostOpenAtOnce, open, most);
    }
}
