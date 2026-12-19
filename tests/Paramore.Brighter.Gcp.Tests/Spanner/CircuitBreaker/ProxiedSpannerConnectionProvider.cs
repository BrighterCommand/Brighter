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


using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Google.Cloud.Spanner.Data;

namespace Paramore.Brighter.Gcp.Tests.Spanner.CircuitBreaker;

public sealed class ProxiedSpannerConnectionProvider(string connectionString, int proxyPort) : IAmARelationalDbConnectionProvider
{
    private readonly SpannerConnectionStringBuilder _builder = new(connectionString, ChannelCredentials.Insecure)
    {
        Host = "127.0.0.1",
        Port = proxyPort
    };

    public DbConnection GetConnection()
    {
        var connection = new SpannerConnection(_builder);
        connection.Open();
        return connection;
    }

    public async Task<DbConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SpannerConnection(_builder);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }
}
