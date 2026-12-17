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
/// Decrypts a body encrypted by <see cref="EncryptAttribute"/>, using <see cref="EncryptPayloadTransformer"/>.
/// The encryption headers on the message name the algorithm, key id and key version, so this attribute takes no
/// further parameters. A message without the encryption headers passes through unchanged.
/// </summary>
/// <param name="step">The order in which to perform decryption</param>
public class DecryptAttribute(int step) : UnwrapWithAttribute(step)
{
    /// <summary>
    /// The runtime type that implements this middleware step
    /// </summary>
    /// <returns>The type for the decryption middleware</returns>
    public override Type GetHandlerType() => typeof(EncryptPayloadTransformer);
}
