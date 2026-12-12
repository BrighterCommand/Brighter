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

// Forwards the first Commit, then replaces its reply after the server has completed the write.
internal sealed class LostCommitReplyHandler() : DelegatingHandler(new SocketsHttpHandler())
{
    private int _commits;

    public int Commits => Volatile.Read(ref _commits);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var response = await base.SendAsync(request, cancellationToken);
        if (request.RequestUri?.AbsolutePath != "/google.firestore.v1.Firestore/Commit" || Interlocked.Increment(ref _commits) != 1)
            return response;

        using (response)
            await response.Content.LoadIntoBufferAsync(cancellationToken);

        var lostReply = new HttpResponseMessage(HttpStatusCode.OK) { Version = HttpVersion.Version20, Content = new ByteArrayContent([]) };
        lostReply.Content.Headers.TryAddWithoutValidation("Content-Type", "application/grpc");
        lostReply.Headers.TryAddWithoutValidation("grpc-status", "14");
        return lostReply;
    }
}
