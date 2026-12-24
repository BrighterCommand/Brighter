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

using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Base.Test.CircuitBreaker;

public class RecordingConnectionProvider : IAmARelationalDbConnectionProvider
{
    private readonly IAmARelationalDbConnectionProvider _inner;
    private readonly TrippedTopicStoreOperationCounter? _counter;
    private readonly List<RecordedCommand> _executed = [];

    public RecordingConnectionProvider(IAmARelationalDbConnectionProvider inner)
    {
        _inner = inner;
    }

    public RecordingConnectionProvider(IAmARelationalDbConnectionProvider inner, TrippedTopicStoreOperationCounter counter)
    {
        _inner = inner;
        _counter = counter;
    }

    public IReadOnlyList<RecordedCommand> ExecutedCommands => _executed;

    public DbConnection GetConnection() => new RecordingDbConnection(_inner.GetConnection(), _executed, _counter);

    public async Task<DbConnection> GetConnectionAsync(CancellationToken cancellationToken) =>
        new RecordingDbConnection(await _inner.GetConnectionAsync(cancellationToken), _executed, _counter);
}
