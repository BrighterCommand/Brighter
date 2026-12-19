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

namespace Paramore.Brighter;

/// <summary>
/// The settings of the outbox notification channels.
/// </summary>
public sealed class OutboxNotificationOptions
{
    /// <summary>
    /// The capacity of each channel when none is set.
    /// </summary>
    public const int DefaultCapacity = 1024;

    /// <summary>
    /// The largest capacity a channel can have.
    /// </summary>
    public const int MaxCapacity = 1_048_576;

    /// <summary>
    /// The most undelivered notifications each channel holds, from 1 to <see cref="MaxCapacity"/>.
    /// </summary>
    public int Capacity { get; set; } = DefaultCapacity;

    /// <summary>
    /// The kinds of outbox event to report. Defaults to <see cref="OutboxNotificationKind.All"/>.
    /// </summary>
    public OutboxNotificationKind Kinds { get; set; } = OutboxNotificationKind.All;

    /// <summary>
    /// Checks the settings.
    /// </summary>
    /// <exception cref="ConfigurationException">
    /// Thrown when <see cref="Capacity"/> is outside 1 to <see cref="MaxCapacity"/>,
    /// or when <see cref="Kinds"/> is <see cref="OutboxNotificationKind.None"/> or holds an undefined kind.
    /// </exception>
    public void Validate()
    {
        if (Capacity < 1 || Capacity > MaxCapacity)
        {
            throw new ConfigurationException(
                $"Capacity must be from 1 to {MaxCapacity}, but was {Capacity}.");
        }

        if (Kinds == OutboxNotificationKind.None || (Kinds & ~OutboxNotificationKind.All) != 0)
        {
            throw new ConfigurationException(
                $"Kinds must be one or more of SendFailed, ConfirmationFailed, MarkDispatchedFailed and Expired, but was {Kinds}.");
        }
    }
}
