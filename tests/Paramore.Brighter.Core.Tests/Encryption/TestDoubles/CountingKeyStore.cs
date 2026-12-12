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

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Core.Tests.Encryption.TestDoubles;

public class CountingKeyStore(InMemoryKeyStore inner) : IAmAKeyStore, IAmAKeyStoreAsync
{
    public List<int> GeneratedKeySizes { get; } = new();

    public int UnwrapDataKeyCalls { get; private set; }

    public DataKey GenerateDataKey(string keyId, int keySizeInBytes)
    {
        GeneratedKeySizes.Add(keySizeInBytes);
        return inner.GenerateDataKey(keyId, keySizeInBytes);
    }

    public byte[] UnwrapDataKey(string keyId, string keyVersion, byte[] wrappedKey)
    {
        UnwrapDataKeyCalls++;
        return inner.UnwrapDataKey(keyId, keyVersion, wrappedKey);
    }

    public Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default)
    {
        GeneratedKeySizes.Add(keySizeInBytes);
        return inner.GenerateDataKeyAsync(keyId, keySizeInBytes, cancellationToken);
    }

    public Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default)
    {
        UnwrapDataKeyCalls++;
        return inner.UnwrapDataKeyAsync(keyId, keyVersion, wrappedKey, cancellationToken);
    }
}
