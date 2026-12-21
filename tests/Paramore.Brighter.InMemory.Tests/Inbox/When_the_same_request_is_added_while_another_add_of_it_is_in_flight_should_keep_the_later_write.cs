#region Licence
/* The MIT License (MIT)
Copyright © 2026 Stuart Lang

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

using System.Threading.Tasks;
using Paramore.Brighter.InMemory.Tests.TestDoubles;

namespace Paramore.Brighter.InMemory.Tests.Inbox;

[Property("Category", "InMemory")]
public class InMemoryInboxConcurrentAddTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_same_request_is_added_while_another_add_of_it_is_in_flight_should_keep_the_later_write(bool useAsync)
    {
        //Arrange
        var clock = new InterleavingTimeProvider();
        var inbox = new InMemoryInbox(clock) { EntryLimit = -1 };
        const string contextKey = "concurrent-add-handler";

        var readsBefore = clock.Reads;
        inbox.Add(new InboxSerializationCommand(), contextKey, null);
        var clockReadsPerAdd = clock.Reads - readsBefore;

        var command = new InboxSerializationCommand { Value = "later payload" };
        var laterContext = ContextWithCausation("later-causation");

        var competingCommand = new InboxSerializationCommand { Id = command.Id, Value = "competing payload" };
        var competingContext = ContextWithCausation("competing-causation");
        clock.InterleaveOnRead(clockReadsPerAdd, () => inbox.Add(competingCommand, contextKey, competingContext));

        //Act
        var exception = useAsync
            ? await TestExceptionRecorder.CaptureAsync(() => inbox.AddAsync(command, contextKey, laterContext))
            : TestExceptionRecorder.Capture(() => inbox.Add(command, contextKey, laterContext));

        //Assert
        await Assert.That(clock.Interleaved).IsTrue();
        await Assert.That(exception).IsNull();
        var stored = inbox.Get<InboxSerializationCommand>(command.Id, contextKey, null);
        await Assert.That(stored.Value).IsEqualTo("later payload");
        await Assert.That(inbox.GetCausationId(command.Id, contextKey, null)).IsEqualTo("later-causation");
    }

    private static RequestContext ContextWithCausation(string causationId)
    {
        var context = new RequestContext();
        context.Bag[RequestContextBagNames.CausationId] = causationId;
        return context;
    }
}
