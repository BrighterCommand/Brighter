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

using Amazon;
using Amazon.Runtime;
using Paramore.Brighter.MessageScheduler.AWS.V4;
using Paramore.Brighter.MessagingGateway.AWSSQS.V4;
using Paramore.Brighter.Validation;
using Xunit;

namespace Paramore.Brighter.AWSScheduler.V4.Tests;

public class AwsSchedulerFactoryValidationTests
{
    private static AWSMessagingGatewayConnection CreateConnection() =>
        new(new BasicAWSCredentials("test-access-key", "test-secret-key"), RegionEndpoint.USEast1);

    [Fact]
    public void When_use_message_topic_as_target_is_false_and_scheduler_topic_is_empty_should_return_validation_error()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = RoutingKey.Empty
        };

        var result = factory.Validate();

        Assert.False(result.IsValid);
        var error = Assert.Single(result.Errors);
        Assert.Equal(ValidationSeverity.Error, error.Severity);
        Assert.Equal(nameof(AwsSchedulerFactory), error.Source);
        Assert.Contains("SchedulerTopicOrQueue", error.Message);
    }

    [Fact]
    public void When_use_message_topic_as_target_is_false_and_scheduler_topic_is_whitespace_should_return_validation_error()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = new RoutingKey("   ")
        };

        var result = factory.Validate();

        Assert.False(result.IsValid);
        Assert.Single(result.Errors);
    }

    [Fact]
    public void When_use_message_topic_as_target_is_false_and_scheduler_topic_is_set_should_be_valid()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = false,
            SchedulerTopicOrQueue = new RoutingKey("my-scheduler-topic")
        };

        var result = factory.Validate();

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void When_use_message_topic_as_target_is_true_and_scheduler_topic_is_empty_should_return_warning_and_remain_valid()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = true,
            SchedulerTopicOrQueue = RoutingKey.Empty
        };

        var result = factory.Validate();

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        var warning = Assert.Single(result.Warnings);
        Assert.Equal(ValidationSeverity.Warning, warning.Severity);
        Assert.Equal(nameof(AwsSchedulerFactory), warning.Source);
        Assert.Contains("SchedulerTopicOrQueue", warning.Message);
    }

    [Fact]
    public void When_use_message_topic_as_target_is_true_and_scheduler_topic_is_set_should_have_no_errors_or_warnings()
    {
        var factory = new AwsSchedulerFactory(CreateConnection(), "scheduler-role")
        {
            UseMessageTopicAsTarget = true,
            SchedulerTopicOrQueue = new RoutingKey("my-scheduler-topic")
        };

        var result = factory.Validate();

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.Empty(result.Warnings);
    }
}
