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
using System.IO;
using System.Net.Mime;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Polly;
using Polly.Registry;

namespace Paramore.Brighter.Transforms.Transformers;

/// <summary>
/// Envelope-encrypts the body of a message. On wrap it asks a key store for a new data key, encrypts the body with it,
/// and writes the key id, key version, wrapped data key and original content type to the header bag. On unwrap it
/// asks the key store to unwrap the data key, decrypts the body and restores the original content type.
/// </summary>
/// <remarks>
/// The registry given to the constructor must contain the <see cref="KeyStorePipeline"/>; call
/// <see cref="Extensions.ResiliencePipelineRegistryExtensions.AddBrighterDefault"/> to register it. Otherwise the
/// constructor throws a <see cref="KeyNotFoundException"/>.
/// </remarks>
public class EncryptPayloadTransformer : IAmAMessageTransform, IAmAMessageTransformAsync
{
    /// <summary>
    /// The name of the resilience pipeline that calls to the key store run through. <see cref="Extensions.ResiliencePipelineRegistryExtensions.AddBrighterDefault"/>
    /// registers a default under this name; register your own pipeline under this name first to replace it.
    /// </summary>
    public const string KeyStorePipeline = "Paramore.Brighter.Transforms.Transformers.EncryptPayloadTransformer.KeyStore";

    private const string ALGORITHM_HEADER = "encryption_algorithm";
    private const string KEY_ID_HEADER = "encryption_key_id";
    private const string KEY_VERSION_HEADER = "encryption_key_version";
    private const string WRAPPED_KEY_HEADER = "encryption_wrapped_key";
    private const string ORIGINAL_CONTENT_TYPE_HEADER = "encryption_original_content_type";

    private const string A256GCM = "A256GCM";
    private const int A256GCM_KEY_SIZE_IN_BYTES = 32;
    private const int A256GCM_NONCE_SIZE_IN_BYTES = 12;
    private const int A256GCM_TAG_SIZE_IN_BYTES = 16;
    private const string A256GCM_NOT_SUPPORTED = "A256GCM is not supported on netstandard2.0; use A256CBC-HS512";

    private readonly IAmAKeyStore _keyStore;
    private readonly IAmAKeyStoreAsync _keyStoreAsync;
    private readonly ResiliencePipeline _keyStorePipeline;
    private string _keyId = string.Empty;
    private EncryptionAlgorithm _algorithm = EncryptionAlgorithm.A256GCM;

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
    /// <param name="registry">The <see cref="ResiliencePipelineRegistry{TKey}"/> that holds the <see cref="KeyStorePipeline"/> the key store calls run through.</param>
    public EncryptPayloadTransformer(IAmAKeyStore keyStore, IAmAKeyStoreAsync keyStoreAsync, ResiliencePipelineRegistry<string> registry)
    {
        _keyStore = keyStore;
        _keyStoreAsync = keyStoreAsync;
        _keyStorePipeline = registry.GetPipeline(KeyStorePipeline);
    }

    /// <summary>
    /// Dispose of this transform; a no-op
    /// </summary>
    public void Dispose() { }

    /// <summary>
    /// Initializes from the <see cref="TransformAttribute"/> wrap attribute parameters.
    /// We assume that the initializer list contains
    /// [0] - the <see cref="string"/> id of the key encryption key that wraps each data key
    /// [1] - optional, the <see cref="EncryptionAlgorithm"/> that encrypts the body; defaults to <see cref="EncryptionAlgorithm.A256GCM"/>
    /// </summary>
    /// <param name="initializerList">The initialization for the encryption</param>
    /// <exception cref="PlatformNotSupportedException">On netstandard2.0, which has no AES-GCM, when the algorithm is <see cref="EncryptionAlgorithm.A256GCM"/>.</exception>
    public void InitializeWrapFromAttributeParams(params object?[] initializerList)
    {
        _keyId = (string)initializerList[0]!;
        _algorithm = initializerList.Length > 1 && initializerList[1] is EncryptionAlgorithm algorithm
            ? algorithm
            : EncryptionAlgorithm.A256GCM;

        if (_algorithm == EncryptionAlgorithm.A256GCM)
        {
            EnsureA256GcmIsSupported();
        }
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
        var dataKey = _keyStorePipeline.Execute(() => _keyStore.GenerateDataKey(_keyId, DataKeySizeInBytes()));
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
        var dataKey = await _keyStorePipeline.ExecuteAsync(
            async token => await _keyStoreAsync.GenerateDataKeyAsync(_keyId, DataKeySizeInBytes(), token),
            cancellationToken);
        return Encrypt(message, dataKey);
    }

    /// <summary>
    /// Decrypts the body of the message with the data key named by the encryption headers in its bag.
    /// A message without the encryption_algorithm entry in its bag is treated as plaintext and returned unchanged
    /// </summary>
    /// <param name="message">The message whose body we want to decrypt</param>
    /// <returns>The message, with a decrypted body and its original content type</returns>
    /// <exception cref="NotSupportedException">The encryption_algorithm entry names an algorithm this transformer does not know.</exception>
    /// <exception cref="InvalidOperationException">The message has an encryption_algorithm entry but lacks another encryption entry.</exception>
    /// <exception cref="FormatException">The encryption_wrapped_key entry is not base64.</exception>
    public Message Unwrap(Message message)
    {
        if (!IsEncrypted(message))
        {
            return message;
        }

        var headers = EncryptionHeaders.Read(message);
        var dataKey = _keyStorePipeline.Execute(() => _keyStore.UnwrapDataKey(headers.KeyId, headers.KeyVersion, headers.WrappedKey));
        return Decrypt(message, headers, dataKey);
    }

    /// <summary>
    /// Decrypts the body of the message with the data key named by the encryption headers in its bag.
    /// A message without the encryption_algorithm entry in its bag is treated as plaintext and returned unchanged
    /// </summary>
    /// <param name="message">The message whose body we want to decrypt</param>
    /// <param name="cancellationToken">A <see cref="CancellationToken"/> to cancel the call to the key store. Optional.</param>
    /// <returns>The message, with a decrypted body and its original content type</returns>
    /// <exception cref="NotSupportedException">The encryption_algorithm entry names an algorithm this transformer does not know.</exception>
    /// <exception cref="InvalidOperationException">The message has an encryption_algorithm entry but lacks another encryption entry.</exception>
    /// <exception cref="FormatException">The encryption_wrapped_key entry is not base64.</exception>
    public async Task<Message> UnwrapAsync(Message message, CancellationToken cancellationToken = default)
    {
        if (!IsEncrypted(message))
        {
            return message;
        }

        var headers = EncryptionHeaders.Read(message);
        var dataKey = await _keyStorePipeline.ExecuteAsync(
            async token => await _keyStoreAsync.UnwrapDataKeyAsync(headers.KeyId, headers.KeyVersion, headers.WrappedKey, token),
            cancellationToken);
        return Decrypt(message, headers, dataKey);
    }

    private static bool IsEncrypted(Message message) => message.Header.Bag.ContainsKey(ALGORITHM_HEADER);

    /// <summary>
    /// Is this the name of a header bag entry that the transform writes? Their values are text and must be read
    /// back exactly as written: a key id or key version can look like a <see cref="Guid"/> or a date, and it is
    /// part of the data that the body is authenticated with.
    /// </summary>
    internal static bool IsEncryptionHeader(string name)
        => name is ALGORITHM_HEADER or KEY_ID_HEADER or KEY_VERSION_HEADER or WRAPPED_KEY_HEADER or ORIGINAL_CONTENT_TYPE_HEADER;

    private int DataKeySizeInBytes() => _algorithm == EncryptionAlgorithm.A256CBC_HS512
        ? A256CbcHs512.KEY_SIZE_IN_BYTES
        : A256GCM_KEY_SIZE_IN_BYTES;

    private string AlgorithmName() => _algorithm == EncryptionAlgorithm.A256CBC_HS512 ? A256CbcHs512.NAME : A256GCM;

    private Message Encrypt(Message message, DataKey dataKey)
    {
        var algorithmName = AlgorithmName();
        var additionalData = AdditionalData(algorithmName, _keyId, dataKey.KeyVersion);
        var ciphertext = _algorithm == EncryptionAlgorithm.A256CBC_HS512
            ? A256CbcHs512.Encrypt(dataKey.PlaintextKey, message.Body.Memory.ToArray(), additionalData)
            : EncryptWithA256Gcm(dataKey.PlaintextKey, message.Body.Memory.Span, additionalData);
        var originalContentType = message.Header.ContentType
                                  ?? new ContentType(MediaTypeNames.Text.Plain) { CharSet = "utf-8" };
        var contentType = new ContentType(MediaTypeNames.Application.Octet);

        message.Header.Bag[ALGORITHM_HEADER] = algorithmName;
        message.Header.Bag[KEY_ID_HEADER] = _keyId;
        message.Header.Bag[KEY_VERSION_HEADER] = dataKey.KeyVersion;
        message.Header.Bag[WRAPPED_KEY_HEADER] = Convert.ToBase64String(dataKey.WrappedKey);
        message.Header.Bag[ORIGINAL_CONTENT_TYPE_HEADER] = originalContentType.ToString();
        message.Header.ContentType = contentType;
        message.Body = new MessageBody(ciphertext, contentType, CharacterEncoding.Raw);

        return message;
    }

    private static Message Decrypt(Message message, EncryptionHeaders headers, byte[] dataKey)
    {
        var additionalData = AdditionalData(headers.Algorithm, headers.KeyId, headers.KeyVersion);
        var plaintext = headers.Algorithm == A256CbcHs512.NAME
            ? A256CbcHs512.Decrypt(dataKey, message.Body.Memory.ToArray(), additionalData)
            : DecryptWithA256Gcm(dataKey, message.Body.Memory.Span, additionalData);

        message.Header.ContentType = new ContentType(headers.OriginalContentType);
        message.Body = new MessageBody(plaintext, new ContentType(headers.OriginalContentType));
        EncryptionHeaders.Remove(message);

        return message;
    }

    // Each value is written as a 4-byte big-endian length then its UTF-8 bytes, so "orders" + "12" differs from "orders1" + "2"
    private static byte[] AdditionalData(params string[] values)
    {
        using var additionalData = new MemoryStream();
        foreach (var value in values)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            additionalData.WriteByte((byte)(bytes.Length >> 24));
            additionalData.WriteByte((byte)(bytes.Length >> 16));
            additionalData.WriteByte((byte)(bytes.Length >> 8));
            additionalData.WriteByte((byte)bytes.Length);
            additionalData.Write(bytes, 0, bytes.Length);
        }

        return additionalData.ToArray();
    }

    private sealed class EncryptionHeaders(string algorithm, string keyId, string keyVersion, byte[] wrappedKey, string originalContentType)
    {
        public string Algorithm { get; } = algorithm;
        public string KeyId { get; } = keyId;
        public string KeyVersion { get; } = keyVersion;
        public byte[] WrappedKey { get; } = wrappedKey;
        public string OriginalContentType { get; } = originalContentType;

        public static EncryptionHeaders Read(Message message)
        {
            var bag = message.Header.Bag;
            return new EncryptionHeaders(
                SupportedAlgorithm((string)bag[ALGORITHM_HEADER]),
                RequiredEntry(bag, KEY_ID_HEADER),
                RequiredEntry(bag, KEY_VERSION_HEADER),
                Convert.FromBase64String(RequiredEntry(bag, WRAPPED_KEY_HEADER)),
                RequiredEntry(bag, ORIGINAL_CONTENT_TYPE_HEADER));
        }

        private static string RequiredEntry(Dictionary<string, object> bag, string name)
            => bag.TryGetValue(name, out var value)
                ? (string)value
                : throw new InvalidOperationException($"The encrypted message has no '{name}' entry in its header bag");

        private static string SupportedAlgorithm(string algorithm)
        {
            if (algorithm != A256GCM && algorithm != A256CbcHs512.NAME)
            {
                throw new NotSupportedException(
                    $"The encryption algorithm '{algorithm}' is not supported; use {A256GCM} or {A256CbcHs512.NAME}");
            }

            return algorithm;
        }

        public static void Remove(Message message)
        {
            var bag = message.Header.Bag;
            bag.Remove(ALGORITHM_HEADER);
            bag.Remove(KEY_ID_HEADER);
            bag.Remove(KEY_VERSION_HEADER);
            bag.Remove(WRAPPED_KEY_HEADER);
            bag.Remove(ORIGINAL_CONTENT_TYPE_HEADER);
        }
    }

#if NETSTANDARD2_0
    private static void EnsureA256GcmIsSupported() => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);

    private static byte[] EncryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> plaintext, byte[] additionalData)
        => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);

    private static byte[] DecryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> body, byte[] additionalData)
        => throw new PlatformNotSupportedException(A256GCM_NOT_SUPPORTED);
#else
    private static void EnsureA256GcmIsSupported() { }

    private static byte[] EncryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> plaintext, byte[] additionalData)
    {
        var body = new byte[A256GCM_NONCE_SIZE_IN_BYTES + plaintext.Length + A256GCM_TAG_SIZE_IN_BYTES];
        var nonce = body.AsSpan(0, A256GCM_NONCE_SIZE_IN_BYTES);
        var ciphertext = body.AsSpan(A256GCM_NONCE_SIZE_IN_BYTES, plaintext.Length);
        var tag = body.AsSpan(A256GCM_NONCE_SIZE_IN_BYTES + plaintext.Length, A256GCM_TAG_SIZE_IN_BYTES);
        RandomNumberGenerator.Fill(nonce);

        using var aesGcm = new AesGcm(key, A256GCM_TAG_SIZE_IN_BYTES);
        aesGcm.Encrypt(nonce, plaintext, ciphertext, tag, additionalData);
        return body;
    }

    private static byte[] DecryptWithA256Gcm(byte[] key, ReadOnlySpan<byte> body, byte[] additionalData)
    {
        var ciphertextLength = body.Length - A256GCM_NONCE_SIZE_IN_BYTES - A256GCM_TAG_SIZE_IN_BYTES;
        var nonce = body.Slice(0, A256GCM_NONCE_SIZE_IN_BYTES);
        var ciphertext = body.Slice(A256GCM_NONCE_SIZE_IN_BYTES, ciphertextLength);
        var tag = body.Slice(A256GCM_NONCE_SIZE_IN_BYTES + ciphertextLength, A256GCM_TAG_SIZE_IN_BYTES);
        var plaintext = new byte[ciphertextLength];

        using var aesGcm = new AesGcm(key, A256GCM_TAG_SIZE_IN_BYTES);
        aesGcm.Decrypt(nonce, ciphertext, tag, plaintext, additionalData);
        return plaintext;
    }
#endif
}
