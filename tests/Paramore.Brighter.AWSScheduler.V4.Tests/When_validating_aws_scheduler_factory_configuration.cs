#region Licence
/* The MIT License (MIT)
Copyright © 2026 Pratik C. Ghag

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

using System.Threading.Tasks;
using Amazon;
using Amazon.Runtime;
using Paramore.Brighter.MessageScheduler.AWS.V4;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.AWSScheduler.V4.Tests;

public class AwsSchedulerFactoryValidationTests
{
    private static AWSMessagingGatewayConnection CreateConnection() =>
        new(new BasicAWSCredentials("test-access-key", "test-secret-key"), RegionEndpoint.USEast1);

    [Test]
    public async Task When_use_message_topic_as_target_is_false_and_scheduler_topic_is_empty_should_return_validation_error()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = RoutingKey.Empty
        };

        var result = factory.Validate();

        await Assert.That(result.IsValid).IsFalse();
        var error = await Assert.That(result.Errors).HasSingleItem();
        await Assert.That(error.Severity).IsEqualTo(ValidationSeverity.Error);
        await Assert.That(error.Source).IsEqualTo(nameof(AwsSchedulerFactory));
        await Assert.That(error.Message).Contains("SchedulerTopicOrQueue");
    }

    [Test]
    public async Task When_use_message_topic_as_target_is_false_and_scheduler_topic_is_whitespace_should_return_validation_error()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = new RoutingKey("   ")
        };

        var result = factory.Validate();

        await Assert.That(result.IsValid).IsFalse();
        await Assert.That(result.Errors).HasSingleItem();
    }

    [Test]
    public async Task When_use_message_topic_as_target_is_false_and_scheduler_topic_is_set_should_be_valid()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = new RoutingKey("my-scheduler-topic")
        };

        var result = factory.Validate();

        await Assert.That(result.IsValid).IsTrue();
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Warnings).IsEmpty();
    }

    [Test]
    public async Task When_use_message_topic_as_target_is_true_and_scheduler_topic_is_empty_should_return_warning_and_remain_valid()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = true,
            SchedulerTopicOrQueue = RoutingKey.Empty
        };

        var result = factory.Validate();

        await Assert.That(result.IsValid).IsTrue();
        await Assert.That(result.Errors).IsEmpty();
        var warning = await Assert.That(result.Warnings).HasSingleItem();
        await Assert.That(warning.Severity).IsEqualTo(ValidationSeverity.Warning);
        await Assert.That(warning.Source).IsEqualTo(nameof(AwsSchedulerFactory));
        await Assert.That(warning.Message).Contains("SchedulerTopicOrQueue");
    }

    [Test]
    public async Task When_use_message_topic_as_target_is_true_and_scheduler_topic_is_set_should_have_no_errors_or_warnings()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = true,
            SchedulerTopicOrQueue = new RoutingKey("my-scheduler-topic")
        };

        var result = factory.Validate();

        await Assert.That(result.IsValid).IsTrue();
        await Assert.That(result.Errors).IsEmpty();
        await Assert.That(result.Warnings).IsEmpty();
    }
}
