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

namespace Paramore.Brighter.Transforms.Transformers;

/// <summary>
/// The content encryption algorithm <see cref="EncryptPayloadTransformer"/> uses to encrypt a message body.
/// The names follow the JOSE content encryption names of RFC 7518, which are what the encryption_algorithm header carries.
/// </summary>
public enum EncryptionAlgorithm
{
    /// <summary>
    /// AES-256-GCM, written as A256GCM. The default. Not available on netstandard2.0.
    /// </summary>
    A256GCM,

    /// <summary>
    /// AES-256-CBC with HMAC-SHA-512, encrypt-then-MAC, written as A256CBC-HS512. Available on every target, including netstandard2.0.
    /// </summary>
    A256CBC_HS512
}
