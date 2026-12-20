#region Licence
/* The MIT License (MIT)
Copyright © 2026 Avtandil Ushikishvili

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

#nullable enable

using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;

namespace Paramore.Brighter.MSSQL.Tests.MessagingGateway.TestDoubles;

// Relays a connection to SQL Server, and can hold back the server's replies or refuse connections.
internal sealed class SqlServerFaultProxy : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly ConcurrentBag<TcpClient> _connections = [];
    private readonly string _serverHost;
    private readonly int _serverPort;
    private volatile TaskCompletionSource _repliesReleased = new();
    private volatile bool _isDown;

    public SqlServerFaultProxy(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var server = builder.DataSource.Split(',');
        _serverHost = server[0];
        _serverPort = server.Length > 1 ? int.Parse(server[1]) : 1433;

        _repliesReleased.SetResult();
        _listener.Start();
        _ = AcceptConnectionsAsync();

        builder.DataSource = $"127.0.0.1,{((IPEndPoint)_listener.LocalEndpoint).Port}";
        builder.ConnectTimeout = 5;
        builder.ConnectRetryCount = 0;
        builder.PoolBlockingPeriod = PoolBlockingPeriod.NeverBlock;
        ConnectionString = builder.ConnectionString;
    }

    public string ConnectionString { get; }

    public void HoldReplies() => _repliesReleased = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void ReleaseReplies() => _repliesReleased.TrySetResult();

    public void GoDown()
    {
        _isDown = true;
        foreach (var connection in _connections)
            connection.Dispose();
    }

    public void ComeBack() => _isDown = false;

    public void Dispose()
    {
        ReleaseReplies();
        _listener.Stop();
        GoDown();
    }

    private async Task AcceptConnectionsAsync()
    {
        try
        {
            while (true)
            {
                var client = await _listener.AcceptTcpClientAsync();
                if (_isDown)
                    client.Dispose();
                else
                    _ = RelayAsync(client);
            }
        }
        catch (Exception exception) when (exception is SocketException or ObjectDisposedException)
        {
        }
    }

    private async Task RelayAsync(TcpClient client)
    {
        using var server = new TcpClient();
        _connections.Add(client);
        using (client)
        {
            await server.ConnectAsync(_serverHost, _serverPort);
            await Task.WhenAny(
                CopyAsync(client.GetStream(), server.GetStream(), () => Task.CompletedTask),
                CopyAsync(server.GetStream(), client.GetStream(), () => _repliesReleased.Task));
        }
    }

    private static async Task CopyAsync(NetworkStream source, NetworkStream destination, Func<Task> beforeWrite)
    {
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer)) > 0)
        {
            await beforeWrite();
            await destination.WriteAsync(buffer.AsMemory(0, read));
        }
    }
}
