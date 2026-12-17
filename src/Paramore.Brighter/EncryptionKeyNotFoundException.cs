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

namespace Paramore.Brighter;

/// <summary>
/// Thrown by an <see cref="IAmAKeyStore"/> or <see cref="IAmAKeyStoreAsync"/> when it holds no key encryption key
/// with the given key id and version. The failure is permanent: retrying will not find the key.
/// </summary>
/// <param name="keyId">The <see cref="string"/> id of the key encryption key that was not found.</param>
/// <param name="keyVersion">The <see cref="string"/> version of the key encryption key that was not found.</param>
public class EncryptionKeyNotFoundException(string keyId, string keyVersion)
    : Exception($"The key store holds no key '{keyId}' at version '{keyVersion}'");
