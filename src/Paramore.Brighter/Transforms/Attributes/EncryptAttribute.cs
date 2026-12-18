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
using Paramore.Brighter.Transforms.Transformers;

namespace Paramore.Brighter.Transforms.Attributes;

/// <summary>
/// Encrypts the body of a message with a new data key from the registered key store, using <see cref="EncryptPayloadTransformer"/>.
/// Place it on <c>MapToMessage</c>, and <see cref="DecryptAttribute"/> on <c>MapToRequest</c> of the consuming mapper.
/// </summary>
/// <param name="step">The order in which to perform encryption</param>
/// <param name="keyId">The id of the key encryption key in the key store that wraps each data key</param>
/// <param name="algorithm">The <see cref="EncryptionAlgorithm"/> that encrypts the body. Defaults to <see cref="EncryptionAlgorithm.A256GCM"/></param>
public class EncryptAttribute(int step, string keyId, EncryptionAlgorithm algorithm = EncryptionAlgorithm.A256GCM)
    : WrapWithAttribute(step)
{
    /// <summary>
    /// Passes the parameters used to configure this attribute to the runtime type that implements it
    /// </summary>
    /// <returns>The key id and the algorithm</returns>
    public override object[] InitializerParams() => [keyId, algorithm];

    /// <summary>
    /// The runtime type that implements this middleware step
    /// </summary>
    /// <returns>The type for the encryption middleware</returns>
    public override Type GetHandlerType() => typeof(EncryptPayloadTransformer);
}
