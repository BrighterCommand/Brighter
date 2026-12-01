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
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter;

/// <summary>
/// A key store that keeps its key encryption keys in process memory. It creates a key encryption key for a key id
/// the first time it is asked for a data key under that id.
/// </summary>
public class InMemoryKeyStore : IAmAKeyStore, IAmAKeyStoreAsync
{
    private const int KEY_ENCRYPTION_KEY_SIZE_IN_BYTES = 64;
    private const int AES_KEY_SIZE_IN_BYTES = 32;
    private const int AES_BLOCK_SIZE_IN_BYTES = 16;

    private readonly Dictionary<string, List<byte[]>> _keyEncryptionKeys = new();
    private readonly object _lock = new();

    /// <summary>
    /// Generates a new data key and wraps it with the current version of the key encryption key <paramref name="keyId"/>,
    /// creating that key encryption key, at version 1, if the store does not hold it yet.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wraps the data key.</param>
    /// <param name="keySizeInBytes">The <see cref="int"/> size of the data key to generate, in bytes.</param>
    /// <returns>A <see cref="DataKey"/> holding the plaintext data key, the wrapped data key and the key version that wrapped it.</returns>
    public DataKey GenerateDataKey(string keyId, int keySizeInBytes)
    {
        var (keyVersion, keyEncryptionKey) = CurrentKeyEncryptionKey(keyId);
        var plaintextKey = RandomBytes(keySizeInBytes);
        return new DataKey(plaintextKey, Wrap(keyEncryptionKey, plaintextKey), keyVersion);
    }

    /// <summary>
    /// Generates a new data key and wraps it with the current version of the key encryption key <paramref name="keyId"/>,
    /// creating that key encryption key, at version 1, if the store does not hold it yet. Completes synchronously.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wraps the data key.</param>
    /// <param name="keySizeInBytes">The <see cref="int"/> size of the data key to generate, in bytes.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/>; not used.</param>
    /// <returns>A <see cref="DataKey"/> holding the plaintext data key, the wrapped data key and the key version that wrapped it.</returns>
    public Task<DataKey> GenerateDataKeyAsync(string keyId, int keySizeInBytes, CancellationToken cancellationToken = default)
        => Task.FromResult(GenerateDataKey(keyId, keySizeInBytes));

    /// <summary>
    /// Unwraps a data key with the given version of the key encryption key <paramref name="keyId"/>.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wrapped the data key.</param>
    /// <param name="keyVersion">The <see cref="string"/> version of the key encryption key that wrapped the data key.</param>
    /// <param name="wrappedKey">The wrapped data key, as a <see cref="byte"/> array.</param>
    /// <returns>The plaintext data key, as a <see cref="byte"/> array.</returns>
    /// <exception cref="EncryptionKeyNotFoundException">The store holds no key <paramref name="keyId"/> at <paramref name="keyVersion"/>.</exception>
    public byte[] UnwrapDataKey(string keyId, string keyVersion, byte[] wrappedKey)
        => Unwrap(KeyEncryptionKey(keyId, keyVersion), wrappedKey);

    /// <summary>
    /// Unwraps a data key with the given version of the key encryption key <paramref name="keyId"/>. Completes synchronously.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key that wrapped the data key.</param>
    /// <param name="keyVersion">The <see cref="string"/> version of the key encryption key that wrapped the data key.</param>
    /// <param name="wrappedKey">The wrapped data key, as a <see cref="byte"/> array.</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/>; not used.</param>
    /// <returns>The plaintext data key, as a <see cref="byte"/> array.</returns>
    /// <exception cref="EncryptionKeyNotFoundException">The store holds no key <paramref name="keyId"/> at <paramref name="keyVersion"/>.</exception>
    public Task<byte[]> UnwrapDataKeyAsync(string keyId, string keyVersion, byte[] wrappedKey, CancellationToken cancellationToken = default)
        => Task.FromResult(UnwrapDataKey(keyId, keyVersion, wrappedKey));

    /// <summary>
    /// Adds a new version of the key encryption key <paramref name="keyId"/> and makes it the current version.
    /// The store keeps the older versions, so data keys they wrapped still unwrap.
    /// </summary>
    /// <param name="keyId">The <see cref="string"/> id of the key encryption key to rotate.</param>
    public void Rotate(string keyId)
    {
        lock (_lock)
        {
            Versions(keyId).Add(RandomBytes(KEY_ENCRYPTION_KEY_SIZE_IN_BYTES));
        }
    }

    private (string keyVersion, byte[] keyEncryptionKey) CurrentKeyEncryptionKey(string keyId)
    {
        lock (_lock)
        {
            var versions = Versions(keyId);
            if (versions.Count == 0)
            {
                versions.Add(RandomBytes(KEY_ENCRYPTION_KEY_SIZE_IN_BYTES));
            }

            return (versions.Count.ToString(CultureInfo.InvariantCulture), versions[versions.Count - 1]);
        }
    }

    private List<byte[]> Versions(string keyId)
    {
        if (!_keyEncryptionKeys.TryGetValue(keyId, out var versions))
        {
            versions = new List<byte[]>();
            _keyEncryptionKeys.Add(keyId, versions);
        }

        return versions;
    }

    private byte[] KeyEncryptionKey(string keyId, string keyVersion)
    {
        lock (_lock)
        {
            if (_keyEncryptionKeys.TryGetValue(keyId, out var versions)
                && int.TryParse(keyVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                && version >= 1 && version <= versions.Count)
            {
                return versions[version - 1];
            }
        }

        throw new EncryptionKeyNotFoundException(keyId, keyVersion);
    }

    private static byte[] Wrap(byte[] keyEncryptionKey, byte[] plaintextKey)
    {
        using var aes = CreateAes(keyEncryptionKey);
        aes.GenerateIV();
        using var encryptor = aes.CreateEncryptor();
        var ciphertext = encryptor.TransformFinalBlock(plaintextKey, 0, plaintextKey.Length);

        var wrappedKey = new byte[AES_BLOCK_SIZE_IN_BYTES + ciphertext.Length];
        Buffer.BlockCopy(aes.IV, 0, wrappedKey, 0, AES_BLOCK_SIZE_IN_BYTES);
        Buffer.BlockCopy(ciphertext, 0, wrappedKey, AES_BLOCK_SIZE_IN_BYTES, ciphertext.Length);
        return wrappedKey;
    }

    private static byte[] Unwrap(byte[] keyEncryptionKey, byte[] wrappedKey)
    {
        using var aes = CreateAes(keyEncryptionKey);
        var iv = new byte[AES_BLOCK_SIZE_IN_BYTES];
        Buffer.BlockCopy(wrappedKey, 0, iv, 0, AES_BLOCK_SIZE_IN_BYTES);
        aes.IV = iv;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(wrappedKey, AES_BLOCK_SIZE_IN_BYTES, wrappedKey.Length - AES_BLOCK_SIZE_IN_BYTES);
    }

    private static Aes CreateAes(byte[] keyEncryptionKey)
    {
        var aesKey = new byte[AES_KEY_SIZE_IN_BYTES];
        Buffer.BlockCopy(keyEncryptionKey, KEY_ENCRYPTION_KEY_SIZE_IN_BYTES - AES_KEY_SIZE_IN_BYTES, aesKey, 0, AES_KEY_SIZE_IN_BYTES);

        var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = aesKey;
        return aes;
    }

    private static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(bytes);
        return bytes;
    }
}
