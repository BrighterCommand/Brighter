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

using System;
using System.Collections.Generic;
using Microsoft.Extensions.Time.Testing;
using Paramore.Brighter.InMemory.Tests.TestDoubles;
using Paramore.Brighter.Scheduler.Events;
using Paramore.Brighter.Scheduler.Handlers;
using Polly.Registry;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.InMemory.Tests.Scheduler;

[Property("Category", "InMemory")]
[NotInParallel("CommandProcess")]
public class InMemorySchedulerFailedRequestFireTests
{
    private readonly InMemorySchedulerFactory _schedulerFactory;
    private readonly IAmACommandProcessor _processor;
    private readonly FakeTimeProvider _timeProvider;
    private readonly List<string> _handlerAttempts = [];

    public InMemorySchedulerFailedRequestFireTests()
    {
        _timeProvider = new FakeTimeProvider();
        _timeProvider.SetUtcNow(DateTimeOffset.UtcNow);

        _schedulerFactory = new InMemorySchedulerFactory { TimeProvider = _timeProvider };

        var handlerFactory = new SimpleHandlerFactory(
            _ => new MyFailingCommandHandler(_handlerAttempts),
            _ => new FireSchedulerRequestHandler(_processor!));

        var subscriberRegistry = new SubscriberRegistry();
        subscriberRegistry.Register<MyFailingCommand, MyFailingCommandHandler>();
        subscriberRegistry.RegisterAsync<FireSchedulerRequest, FireSchedulerRequestHandler>();

        _processor = new CommandProcessor(
            subscriberRegistry,
            handlerFactory,
            new InMemoryRequestContextFactory(),
            new PolicyRegistry(),
            new ResiliencePipelineRegistry<string>(),
            _schedulerFactory);
    }

    [Test]
    public async Task When_a_scheduled_request_handler_throws_should_contain_the_failure_and_not_retry()
    {
        //Arrange
        var command = new MyFailingCommand();
        var scheduler = _schedulerFactory.CreateSync(_processor);
        scheduler.Schedule(command, RequestSchedulerType.Send, TimeSpan.FromSeconds(1));

        //Act
        var fireException = TestExceptionRecorder.Capture(() => _timeProvider.Advance(TimeSpan.FromSeconds(2)));
        _timeProvider.Advance(TimeSpan.FromHours(1));

        //Assert
        await Assert.That(fireException).IsNull();
        await Assert.That(_handlerAttempts).IsEquivalentTo([command.Id.Value], CollectionOrdering.Matching);
    }
}
