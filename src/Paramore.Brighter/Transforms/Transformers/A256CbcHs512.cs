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
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace Paramore.Brighter.Transforms.Transformers;

// AES-256-CBC with HMAC-SHA-512 as RFC 7518 sections 5.2.2.1 and 5.2.5 define it; only APIs present on netstandard2.0, so one code path runs on every target
internal static class A256CbcHs512
{
    public const string NAME = "A256CBC-HS512";
    public const int KEY_SIZE_IN_BYTES = 64;

    private const int MAC_KEY_SIZE_IN_BYTES = 32;
    private const int ENCRYPTION_KEY_SIZE_IN_BYTES = 32;
    private const int IV_SIZE_IN_BYTES = 16;
    private const int TAG_SIZE_IN_BYTES = 32;

    public static byte[] Encrypt(byte[] key, byte[] plaintext, byte[] additionalData)
    {
        var iv = RandomIv();
        byte[] ciphertext;
        using (var aes = CreateAes(key, iv))
        using (var encryptor = aes.CreateEncryptor())
        {
            ciphertext = encryptor.TransformFinalBlock(plaintext, 0, plaintext.Length);
        }

        var tag = Tag(key, additionalData, iv, ciphertext);

        var body = new byte[IV_SIZE_IN_BYTES + ciphertext.Length + TAG_SIZE_IN_BYTES];
        Buffer.BlockCopy(iv, 0, body, 0, IV_SIZE_IN_BYTES);
        Buffer.BlockCopy(ciphertext, 0, body, IV_SIZE_IN_BYTES, ciphertext.Length);
        Buffer.BlockCopy(tag, 0, body, IV_SIZE_IN_BYTES + ciphertext.Length, TAG_SIZE_IN_BYTES);
        return body;
    }

    public static byte[] Decrypt(byte[] key, byte[] body, byte[] additionalData)
    {
        var ciphertextLength = body.Length - IV_SIZE_IN_BYTES - TAG_SIZE_IN_BYTES;
        var iv = new byte[IV_SIZE_IN_BYTES];
        var ciphertext = new byte[ciphertextLength];
        var tag = new byte[TAG_SIZE_IN_BYTES];
        Buffer.BlockCopy(body, 0, iv, 0, IV_SIZE_IN_BYTES);
        Buffer.BlockCopy(body, IV_SIZE_IN_BYTES, ciphertext, 0, ciphertextLength);
        Buffer.BlockCopy(body, IV_SIZE_IN_BYTES + ciphertextLength, tag, 0, TAG_SIZE_IN_BYTES);

        if (!FixedTimeEquals(tag, Tag(key, additionalData, iv, ciphertext)))
        {
            throw new CryptographicException("The authentication tag does not match; the message has been changed or the key is wrong");
        }

        using var aes = CreateAes(key, iv);
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(ciphertext, 0, ciphertext.Length);
    }

    // The first 32 bytes of HMAC-SHA-512, keyed with the first half of the key, over AAD || IV || ciphertext || AL
    private static byte[] Tag(byte[] key, byte[] additionalData, byte[] iv, byte[] ciphertext)
    {
        var macKey = new byte[MAC_KEY_SIZE_IN_BYTES];
        Buffer.BlockCopy(key, 0, macKey, 0, MAC_KEY_SIZE_IN_BYTES);
        var additionalDataLength = AdditionalDataLengthInBits(additionalData);

        using var hmac = new HMACSHA512(macKey);
        hmac.TransformBlock(additionalData, 0, additionalData.Length, null, 0);
        hmac.TransformBlock(iv, 0, iv.Length, null, 0);
        hmac.TransformBlock(ciphertext, 0, ciphertext.Length, null, 0);
        hmac.TransformFinalBlock(additionalDataLength, 0, additionalDataLength.Length);

        var tag = new byte[TAG_SIZE_IN_BYTES];
        Buffer.BlockCopy(hmac.Hash!, 0, tag, 0, TAG_SIZE_IN_BYTES);
        return tag;
    }

    // AL: the length of the additional authenticated data in bits, as a 64-bit big-endian integer
    private static byte[] AdditionalDataLengthInBits(byte[] additionalData)
    {
        var bits = (ulong)additionalData.Length * 8;
        var length = new byte[8];
        for (var i = 0; i < length.Length; i++)
        {
            length[i] = (byte)(bits >> (56 - 8 * i));
        }

        return length;
    }

    private static Aes CreateAes(byte[] key, byte[] iv)
    {
        var encryptionKey = new byte[ENCRYPTION_KEY_SIZE_IN_BYTES];
        Buffer.BlockCopy(key, MAC_KEY_SIZE_IN_BYTES, encryptionKey, 0, ENCRYPTION_KEY_SIZE_IN_BYTES);

        var aes = Aes.Create();
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        aes.Key = encryptionKey;
        aes.IV = iv;
        return aes;
    }

    private static byte[] RandomIv()
    {
        var iv = new byte[IV_SIZE_IN_BYTES];
        using var random = RandomNumberGenerator.Create();
        random.GetBytes(iv);
        return iv;
    }

    // Compares every byte whatever the first difference, so the time taken does not reveal how much of the tag matched
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.NoOptimization)]
    private static bool FixedTimeEquals(byte[] left, byte[] right)
    {
        if (left.Length != right.Length)
        {
            return false;
        }

        var difference = 0;
        for (var i = 0; i < left.Length; i++)
        {
            difference |= left[i] ^ right[i];
        }

        return difference == 0;
    }
}
