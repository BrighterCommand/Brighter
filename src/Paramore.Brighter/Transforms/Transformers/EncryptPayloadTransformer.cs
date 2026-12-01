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
using System.Net.Mime;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Paramore.Brighter.Transforms.Transformers;

/// <summary>
/// Envelope-encrypts the body of a message. On wrap it asks a key store for a new data key, encrypts the body with it,
/// and writes the key id, key version, wrapped data key and original content type to the header bag. On unwrap it
/// asks the key store to unwrap the data key, decrypts the body and restores the original content type.
/// </summary>
public class EncryptPayloadTransformer : IAmAMessageTransform, IAmAMessageTransformAsync
{
    private const string KEY_ID_HEADER = "encryption_key_id";
    private const string KEY_VERSION_HEADER = "encryption_key_version";
    private const string WRAPPED_KEY_HEADER = "encryption_wrapped_key";
    private const string ORIGINAL_CONTENT_TYPE_HEADER = "encryption_original_content_type";

    private const int A256GCM_KEY_SIZE_IN_BYTES = 32;
    private const int A256GCM_NONCE_SIZE_IN_BYTES = 12;
    private const int A256GCM_TAG_SIZE_IN_BYTES = 16;
    private const string A256GCM_NOT_SUPPORTED = "A256GCM is not supported on netstandard2.0; use A256CBC-HS512";

    private readonly IAmAKeyStore _keyStore;
    private readonly IAmAKeyStoreAsync _keyStoreAsync;
    private string _keyId = string.Empty;

    /// <summary>
    /// Gets or sets the context. Usually the context is given to you by the pipeline and you do not need to set this
    /// </summary>
    /// <value>The context.</value>
    public IRequestContext? Context { get; set; }

    /// <summary>
    /// Creates a transformer that encrypts and decrypts message bodies with data keys from the given key store.
    /// </summary>
    /// <param name="keyStore">The <see cref="IAmAKeyStore"/> that generates and unwraps data keys.</param>
    /// <param name="keyStoreAsync">The <see cref="IAmAKeyStoreAsync"/> that generates and unwraps data keys asynchronously.</param>
    public EncryptPayloadTransformer(IAmAKeyStore keyStore, IAmAKeyStoreAsync keyStoreAsync)
    {
        _keyStore = keyStore;
        _keyStoreAsync = keyStoreAsync;
    }

    /// <summary>
    /// Dispose of this transform; a no-op
    /// </summary>
    public void Dispose() { }

    /// <summary>
    /// Initializes from the <see cref="TransformAttribute"/> wrap attribute parameters.
    /// We assume that the initializer list contains
    /// [0] - the <see cref="string"/> id of the key encryption key that wraps each data key
    /// </summary>
    /// <param name="initializerList">The initialization for the encryption</param>
    /// <exception cref="PlatformNotSupportedException">On netstandard2.0, which has no AES-GCM.</exception>
    public void InitializeWrapFromAttributeParams(params object?[] initializerList)
    {
        _keyId = (string)initializerList[0]!;
        EnsureA256GcmIsSupported();
    }

    /// <summary>
    /// Initializes from the <see cref="TransformAttribute"/> unwrap attribute parameters; a no-op, as the
    /// encryption headers on the message say how to decrypt it
    /// </summary>
    /// <param name="initializerList">The initialization for the decryption; not used</param>
    public void InitializeUnwrapFromAttributeParams(params object?[] initializerList) { }

    /// <summary>
    /// Encrypts the body of the message with a new data key from the key store
    /// </summary>
    /// <param name="message">The message whose body we want to encrypt</param>
    /// <param name="publication">The publication for the channel that the message is being published to; useful for metadata</param>
    /// <returns>The message, with an encrypted body and the encryption headers in its bag</returns>
    public Message Wrap(Message message, Publication publication)
    {
        var dataKey = _keyStore.GenerateDataKey(_keyId, A256GCM_KEY_SIZE_IN_BYTES);
        return Encrypt(message, dataKey);
    }

    /// <summary>
    /// Encrypts the body of the message with a new data key from the key store
    /// </summary>
    /// <param name="message">The message whose body we want to encrypt</param>
    /// <param name="publication">The publication for the channel that the message is being published to; useful for metadata</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the call to the key store. Optional.</param>
    /// <returns>The message, with an encrypted body and the encryption headers in its bag</returns>
    public async Task<Message> WrapAsync(Message message, Publication publication, CancellationToken cancellationToken = default)
    {
        var dataKey = await _keyStoreAsync.GenerateDataKeyAsync(_keyId, A256GCM_KEY_SIZE_IN_BYTES, cancellationToken);
        return Encrypt(message, dataKey);
    }

    /// <summary>
    /// Decrypts the body of the message with the data key named by the encryption headers in its bag
    /// </summary>
    /// <param name="message">The message whose body we want to decrypt</param>
    /// <returns>The message, with a decrypted body and its original content type</returns>
    public Message Unwrap(Message message)
    {
        var headers = EncryptionHeaders.Read(message);
        var dataKey = _keyStore.UnwrapDataKey(headers.KeyId, headers.KeyVersion, headers.WrappedKey);
        return Decrypt(message, headers, dataKey);
    }

    /// <summary>
    /// Decrypts the body of the message with the data key named by the encryption headers in its bag
    /// </summary>
    /// <param name="message">The message whose body we want to decrypt</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the call to the key store. Optional.</param>
    /// <returns>The message, with a decrypted body and its original content type</returns>
    public async Task<Message> UnwrapAsync(Message message, CancellationToken cancellationToken = default)
    {
        var headers = EncryptionHeaders.Read(message);
        var dataKey = await _keyStoreAsync.UnwrapDataKeyAsync(headers.KeyId, headers.KeyVersion, headers.WrappedKey, cancellationToken);
        return Decrypt(message, headers, dataKey);
    }

    private Message Encrypt(Message message, DataKey dataKey)
    {
        var ciphertext = EncryptWithA256Gcm(dataKey.PlaintextKey, message.Body.Memory.Span);
        var originalContentType = message.Header.ContentType
                                  ?? new ContentType(MediaTypeNames.Text.Plain) { CharSet = "utf-8" };

        message.Header.Bag[KEY_ID_HEADER] = _keyId;
        message.Header.Bag[KEY_VERSION_HEADER] = dataKey.KeyVersion;
        message.Header.Bag[WRAPPED_KEY_HEADER] = Convert.ToBase64String(dataKey.WrappedKey);
        message.Header.Bag[ORIGINAL_CONTENT_TYPE_HEADER] = originalContentType.ToString();
        message.Body = new MessageBody(ciphertext, message.Body.ContentType, CharacterEncoding.Raw);

        return message;
    }

    private static Message Decrypt(Message message, EncryptionHeaders headers, byte[] dataKey)
    {
        var plaintext = DecryptWithA256Gcm(dataKey, message.Body.Memory.Span);

        message.Header.ContentType = new ContentType(headers.OriginalContentType);
        message.Body = new MessageBody(plaintext, new ContentType(headers.OriginalContentType));

        return message;
    }

    private sealed class EncryptionHeaders(string keyId, string keyVersion, byte[] wrappedKey, string originalContentType)
    {
        public string KeyId { get; } = keyId;
        public string KeyVersion { get; } = keyVersion;
        public byte[] WrappedKey { get; } = wrappedKey;
        public string OriginalContentType { get; } = originalContentType;

        public static EncryptionHeaders Read(Message message)
        {
            var bag = message.Header.Bag;
            return new EncryptionHeaders(
                (string)bag[KEY_ID_HEADER],
                (string)bag[KEY_VERSION_HEADER],
                Convert.FromBase64String((string)bag[WRAPPED_KEY_HEADER]),
                (string)bag[ORIGINAL_CONTENT_TYPE_HEADER]);
        }
    }

#if NETSTANDARD2_0
    private static void EnsureA256GcmIsSupported() => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);

    private static byte[] EncryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> plaintext)
        => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);

    private static byte[] DecryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> body)
        => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);
#else
    private static void EnsureA256GcmIsSupported() { }

    private static byte[] EncryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> plaintext)
    {
        var body = new byte[A256GCM_NONCE_SIZE_IN_BYTES + plaintext.Length + A256GCM_TAG_SIZE_IN_BYTES];
        var nonce = body.AsSpan(0, A256GCM_NONCE_SIZE_IN_BYTES);
        var ciphertext = body.AsSpan(A256GCM_NONCE_SIZE_IN_BYTES, plaintext.Length);
        var tag = body.AsSpan(A256GCM_NONCE_SIZE_IN_BYTES + plaintext.Length, A256GCM_TAG_SIZE_IN_BYTES);
        RandomNumberGenerator.Fill(nonce);

        using var aesGcm = new AesGcm(key, A256GCM_TAG_SIZE_IN_BYTES);
        aesGcm.Encrypt(nonce, plaintext, ciphertext, tag);
        return body;
    }

    private static byte[] DecryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> body)
    {
        var ciphertextLength = body.Length - A256GCM_NONCE_SIZE_IN_BYTES - A256GCM_TAG_SIZE_IN_BYTES;
        var nonce = body.Slice(0, A256GCM_NONCE_SIZE_IN_BYTES);
        var ciphertext = body.Slice(A256GCM_NONCE_SIZE_IN_BYTES, ciphertextLength);
        var tag = body.Slice(A256GCM_NONCE_SIZE_IN_BYTES + ciphertextLength, A256GCM_TAG_SIZE_IN_BYTES);
        var plaintext = new byte[ciphertextLength];

        using var aesGcm = new AesGcm(key, A256GCM_TAG_SIZE_IN_BYTES);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext);
        return plaintext;
    }
#endif
}
