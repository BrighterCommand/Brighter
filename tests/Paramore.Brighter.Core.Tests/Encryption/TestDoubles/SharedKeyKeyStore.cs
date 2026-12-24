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

using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

public class SharedKeyKeyStore : IAmAKeyStore, IAmAKeyStoreAsync
{
    private const string SHARED_KEY_ID = "shared";
    private const string SHARED_KEY_VERSION = "1";

    private readonly InMemoryKeyStore _inner = new();

    public DataKey GenerateDataKey(string keyId, int keySizeInBytes)
    {
        var dataKey = _inner.GenerateDataKey(SHARED_KEY_ID, keySizeInBytes);
        return new DataKey(dataKey.PlaintextKey, dataKey.WrappedKey, SHARED_KEY_VERSION);
    }

    public byte[] UnwrapDataKey(string keyId, string keyVersion, byte[] wrappedKey)
        => _inner.UnwrapDataKey(SHARED_KEY_ID, SHARED_KEY_VERSION, wrappedKey);

    public Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default)
        => Task.FromResult(GenerateDataKey(keyId, keySizeInBytes));

    public Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default)
        => Task.FromResult(UnwrapDataKey(keyId, keyVersion, wrappedKey));
}
