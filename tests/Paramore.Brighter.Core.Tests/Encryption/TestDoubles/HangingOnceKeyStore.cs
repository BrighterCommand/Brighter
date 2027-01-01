#region Licence
/* The MIT License (MIT)
Copyright © 2026 Furkan Tasci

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
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

/// <summary>
/// A key store whose first asynchronous unwrap never answers; it only ends when its token is cancelled
/// </summary>
public class HangingOnceKeyStore(InMemoryKeyStore inner) : IAmAKeyStore, IAmAKeyStoreAsync
{
    private readonly TaskCompletionSource _hung = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int UnwrapDataKeyCalls { get; private set; }

    /// <summary>Completes once the first asynchronous unwrap has stopped answering</summary>
    public Task WhenHungAsync() => _hung.Task.WaitAsync(TimeSpan.FromSeconds(5));

    public DataKey GenerateDataKey(string keyId, int keySizeInBytes) => inner.GenerateDataKey(keyId, keySizeInBytes);

    public byte[] UnwrapDataKey(string keyId, string keyVersion, byte[] wrappedKey) => inner.UnwrapDataKey(keyId, keyVersion, wrappedKey);

    public Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default)
        => inner.GenerateDataKeyAsync(keyId, keySizeInBytes, cancellationToken);

    public async Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default)
    {
        if (++UnwrapDataKeyCalls == 1)
        {
            _hung.TrySetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, cancellationToken);
        }

        return await inner.UnwrapDataKeyAsync(keyId, keyVersion, wrappedKey, cancellationToken);
    }
}
