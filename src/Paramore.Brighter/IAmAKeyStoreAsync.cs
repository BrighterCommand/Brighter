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

namespace Paramore.Brighter;

/// <summary>
/// A key store that generates and unwraps data keys for envelope encryption of a message body, asynchronously.
/// The store holds the key encryption keys, identified by a key id and a version, and never hands them out.
/// </summary>
public interface IAmAKeyStoreAsync
{
    /// <summary>
    /// Generates a new data key and wraps it with the current version of the key encryption key <paramref name="keyId"/>.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wraps the data key.</param>
    /// <param name="keySizeInBytes">The <see cref="int"/> size of the data key to generate, in bytes.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the call. Optional.</param>
    /// <returns>A <see cref="DataKey"/> holding the plaintext data key, the wrapped data key and the key version that wrapped it.</returns>
    Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default);

    /// <summary>
    /// Unwraps a data key with the given version of the key encryption key <paramref name="keyId"/>.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wrapped the data key.</param>
    /// <param name="keyVersion">The <see cref="string"/> version of the key encryption key that wrapped the data key.</param>
    /// <param name="wrappedKey">The wrapped data key, as a <see cref="byte"/> array.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the call. Optional.</param>
    /// <returns>The plaintext data key, as a <see cref="byte"/> array.</returns>
    /// <exception cref="EncryptionKeyNotFoundException">The store holds no key <paramref name="keyId"/> at <paramref name="keyVersion"/>.</exception>
    Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default);
}
