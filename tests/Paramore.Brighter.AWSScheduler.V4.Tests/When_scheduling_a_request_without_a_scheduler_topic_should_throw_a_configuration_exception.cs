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

#nullable enable

using Amazon;
using Amazon.Runtime;
using Paramore.Brighter.AWSScheduler.V4.Tests.TestDoubles;
using Paramore.Brighter.MessageScheduler.AWS.V4;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Paramore.Brighter.Scheduler;

namespace Paramore.Brighter.AWSScheduler.V4.Tests;

public class AwsSchedulerRequestWithoutSchedulerTopicTests
{
    private readonly InMemoryDeadlineHttpClientFactory _http = new();

    [Test]
    public async Task When_scheduling_a_request_without_a_scheduler_topic_should_throw_a_configuration_exception()
    {
        //Arrange
        var factory = new AWSClientFactory(new BasicAWSCredentials("test-access-key", "test-secret-key"),
            RegionEndpoint.USEast1, config => config.HttpClientFactory = _http);
        var scheduler = new AwsScheduler(factory, TimeProvider.System, _ => "message-id", _ => "request-id",
            new Paramore.Brighter.MessageScheduler.AWS.V4.Scheduler
            {
                RoleArn = "arn:aws:iam::123456789012:role/scheduler",
                UseMessageTopicAsTarget = true,
                SchedulerTopic = RoutingKey.Empty
            },
            new SchedulerGroup { MakeSchedulerGroup = OnMissingSchedulerGroup.Assume });

        //Act
        var exception = await TestExceptionRecorder.CaptureAsync(() =>
            scheduler.ScheduleAsync(new MyCommand(), RequestSchedulerType.Post, TimeSpan.FromMinutes(1)));

        //Assert
        await Assert.That(exception).IsTypeOf<ConfigurationException>();
        await Assert.That(_http.Handler.Requests).IsEmpty();
    }
}
