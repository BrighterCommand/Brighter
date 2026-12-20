#region Licence
/* The MIT License (MIT)
Copyright © 2026 dirtyvanity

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

using Quartz;
using Paramore.Brighter;
using Paramore.Brighter.Scheduler;
using Paramore.Brighter.MessageScheduler.Quartz;
using ParamoreBrighter.Quartz.Tests.TestDoubles;
using Assert = Xunit.Assert;

namespace ParamoreBrighter.Quartz.Tests;

[Xunit.Collection("Scheduler")]
public class QuartzSchedulerDuplicateIdTests : Xunit.IAsyncLifetime
{
    private readonly Message _message = new(
        new MessageHeader(Id.Random(), new RoutingKey("duplicate"), MessageType.MT_DOCUMENT),
        new MessageBody("duplicate payload"));
    private readonly MyEvent _request = new MyEvent();
    private IScheduler _backend = null!;
    private QuartzScheduler _scheduler = null!;

    public async Task InitializeAsync()
    {
        _backend = await QuartzTestScheduler.CreateAsync(
            $"duplicate-{Guid.NewGuid():N}", useBrighterResolver: false);
        _scheduler = new QuartzScheduler(_backend, null, TimeProvider.System, _ => "duplicate-id", _ => "duplicate-id");
    }

    public async Task DisposeAsync() => await _backend.Shutdown();

    [Xunit.Theory]
    [Xunit.InlineData("message", false)]
    [Xunit.InlineData("message", true)]
    [Xunit.InlineData("request", false)]
    [Xunit.InlineData("request", true)]
    public async Task When_scheduling_an_id_that_is_already_scheduled_should_throw(string operation, bool isAsync)
    {
        //Arrange
        await InvokeAsync(operation, isAsync);

        //Act
        var exception = await Xunit.Record.ExceptionAsync(() => InvokeAsync(operation, isAsync));

        //Assert
        Assert.IsType<ObjectAlreadyExistsException>(exception);
    }

    private async Task<string> InvokeAsync(string operation, bool isAsync)
    {
        var delay = TimeSpan.FromHours(1);
        if (isAsync)
        {
            return operation == "message"
                ? await _scheduler.ScheduleAsync(_message, delay)
                : await _scheduler.ScheduleAsync(_request, RequestSchedulerType.Post, delay);
        }

        return operation == "message"
            ? _scheduler.Schedule(_message, delay)
            : _scheduler.Schedule(_request, RequestSchedulerType.Post, delay);
    }
}
