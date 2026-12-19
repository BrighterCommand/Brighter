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

#nullable enable

using System;

namespace Paramore.Brighter.Extensions.Tests.TestDoubles;

public partial class TestBrighterExtension
{
    public class StubPagedOutstandingQueries : IRelationDatabaseOutboxQueries
    {
        public string PagedDispatchedCommand => throw new NotImplementedException();

        public string PagedReadCommand => throw new NotImplementedException();

        public string PagedOutstandingCommand => "SELECT * FROM {0} WHERE [Dispatched] IS NULL AND [Timestamp] < @TimestampSince{1}";

        public string PagedOutstandingCommandInStatement => throw new NotImplementedException();

        public string AddCommand => throw new NotImplementedException();

        public string BulkAddCommand => throw new NotImplementedException();

        public string MarkDispatchedCommand => throw new NotImplementedException();

        public string MarkMultipleDispatchedCommand => throw new NotImplementedException();

        public string GetMessageCommand => throw new NotImplementedException();

        public string GetMessagesCommand => throw new NotImplementedException();

        public string DeleteMessagesCommand => throw new NotImplementedException();

        public string GetNumberOfOutstandingMessagesCommand => throw new NotImplementedException();
    }
}
