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

using System.Threading;

namespace Paramore.Brighter.Base.Test.CircuitBreaker;

/// <summary>
/// A thread-safe count of the backend operations a trip store makes. Each provider increments it at the boundary its
/// backend offers: commands for SQL, command events for MongoDb, requests for DynamoDB and RPCs for Firestore.
/// </summary>
public sealed class TrippedTopicStoreOperationCounter
{
    private int _count;

    /// <summary>
    /// The number of operations counted since creation or the last <see cref="Reset"/>.
    /// </summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>
    /// Counts one backend operation.
    /// </summary>
    public void Increment() => Interlocked.Increment(ref _count);

    /// <summary>
    /// Sets the count back to zero.
    /// </summary>
    public void Reset() => Interlocked.Exchange(ref _count, 0);
}
