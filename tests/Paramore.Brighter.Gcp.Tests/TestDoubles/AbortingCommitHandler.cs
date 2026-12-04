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

#nullable enable
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Gcp.Tests.TestDoubles;

/// <summary>
/// Answers the first calls of Firestore's Commit with a gRPC trailers-only ABORTED response and passes every other call
/// through to the real database.
/// </summary>
internal sealed class AbortingCommitHandler(int abortedCommits) : DelegatingHandler(new SocketsHttpHandler())
{
    private const string CommitPath = "/google.firestore.v1.Firestore/Commit";
    private const string AbortedStatus = "10";
    private int _remaining = abortedCommits;
    private int _commits;

    /// <summary>
    /// The number of Commit calls the handler has seen, aborted or not.
    /// </summary>
    public int Commits => Volatile.Read(ref _commits);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri?.AbsolutePath != CommitPath)
            return base.SendAsync(request, cancellationToken);

        Interlocked.Increment(ref _commits);
        if (Interlocked.Decrement(ref _remaining) < 0)
            return base.SendAsync(request, cancellationToken);

        var response = new HttpResponseMessage(HttpStatusCode.OK) { Version = HttpVersion.Version20, Content = new ByteArrayContent([]) };
        response.Content.Headers.TryAddWithoutValidation("Content-Type", "application/grpc");
        response.Headers.TryAddWithoutValidation("grpc-status", AbortedStatus);
        response.Headers.TryAddWithoutValidation("grpc-message", "Transaction was aborted");
        return Task.FromResult(response);
    }
}
