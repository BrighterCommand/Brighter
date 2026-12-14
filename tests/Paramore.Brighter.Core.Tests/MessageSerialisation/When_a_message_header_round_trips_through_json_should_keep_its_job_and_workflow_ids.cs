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

using System.Text.Json;
using Paramore.Brighter.JsonConverters;

namespace Paramore.Brighter.Core.Tests.MessageSerialisation;

public class MessageHeaderJobAndWorkflowIdTests
{
    [Test]
    public async Task When_a_message_header_round_trips_through_json_should_keep_its_job_and_workflow_ids()
    {
        //Arrange
        var header = new MessageHeader(Id.Random(), new RoutingKey("orders"), MessageType.MT_EVENT,
            workflowId: new Id("workflow-7"), jobId: new Id("job-7"));
        var json = JsonSerializer.Serialize(header, JsonSerialisationOptions.Options);

        //Act
        var deserialized = JsonSerializer.Deserialize<MessageHeader>(json, JsonSerialisationOptions.Options);

        //Assert
        await Assert.That(deserialized!.WorkflowId).IsEqualTo(new Id("workflow-7"));
        await Assert.That(deserialized.JobId).IsEqualTo(new Id("job-7"));
    }
}
