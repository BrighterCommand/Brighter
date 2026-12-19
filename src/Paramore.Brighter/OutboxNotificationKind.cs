#region Licence

/* The MIT License (MIT)
Copyright © 2026 Guilherme Appel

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
/// The kinds of outbox event a notification can report.
/// </summary>
[Flags]
public enum OutboxNotificationKind
{
    /// <summary>
    /// No kind. Not a valid choice for <see cref="OutboxNotificationOptions.Kinds"/>.
    /// </summary>
    None = 0,

    /// <summary>
    /// A producer failed to send a message.
    /// </summary>
    SendFailed = 1,

    /// <summary>
    /// A producer's confirmation reported that a message was not delivered.
    /// </summary>
    ConfirmationFailed = 2,

    /// <summary>
    /// A message was sent but could not be marked as dispatched in the outbox.
    /// </summary>
    MarkDispatchedFailed = 4,

    /// <summary>
    /// The archiver moved a message that outlived its maximum age to the archive.
    /// </summary>
    Expired = 8,

    /// <summary>
    /// Every kind.
    /// </summary>
    All = SendFailed | ConfirmationFailed | MarkDispatchedFailed | Expired
}
