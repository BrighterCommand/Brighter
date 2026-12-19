#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia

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

/// <summary>The current message cannot be represented by its configured wire mapping.</summary>
/// <remarks>Retrying the same content and mapping will repeat the failure. A dispatcher can retain the original message for repair.</remarks>
public sealed class WireMappingException : Exception
{
    /// <summary>Describes a value or destination that cannot be encoded.</summary>
    /// <param name="message">The field or payload that failed encoding.</param>
    public WireMappingException(string message) : base(message) { }

    /// <summary>Preserves the underlying encoder error for diagnostics.</summary>
    /// <param name="message">The field or payload that failed encoding.</param>
    /// <param name="innerException">The underlying encoding failure.</param>
    public WireMappingException(string message, Exception innerException) : base(message, innerException) { }
}
