#region Licence
/* The MIT License (MIT)
Copyright © 2014 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the “Software”), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED “AS IS”, WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN
THE SOFTWARE. */

#endregion

namespace Paramore.Brighter.Inbox
{
    /// <summary>
    /// Response to a completed inbox duplicate or an in-flight duplicate on a direct call.
    /// </summary>
    /// <remarks>Receiving pumps request redelivery of in-flight duplicates for every action.</remarks>
    public enum OnceOnlyAction
    {
        /// <summary>
        /// Throw OnceOnlyException when OnceOnly is true
        /// </summary>
        Throw,
        /// <summary>
        /// Log a WARN message when OnceOnly is true
        /// </summary>
        Warn,
        /// <summary>
        /// When OnceOnly is true and a duplicate is detected, replay the outbox messages produced during the
        /// original handling (by clearing their dispatched state so the sweeper resends them) instead of
        /// re-running the handler. A duplicate that arrives during handling on the same inbox instance
        /// skips both handling and replay. Requires causation-tracking inbox and outbox support.
        /// </summary>
        Replay
    }
}
