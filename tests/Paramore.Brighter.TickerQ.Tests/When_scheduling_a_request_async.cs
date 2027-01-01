using System;
using System.Linq;
using Paramore.Brighter.TickerQ.Tests.TestDoubles;

namespace Paramore.Brighter.TickerQ.Tests
{
    [ClassDataSource<TickerQTestHost>(Shared = SharedType.PerAssembly)]
    public class TickerQSchedulerRequestAsyncTests(TickerQTestHost host)
    {
        #region Scheduler

        [Test]
        public async Task When_scheduler_send_request_with_a_datetimeoffset_async()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var scheduledAt = host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(1));
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Send, scheduledAt);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, scheduledAt);

            await host.Handled.WaitForAsync(req.Id);
            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        public async Task When_scheduler_send_request_with_a_timespan_asc()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var delay = TimeSpan.FromSeconds(1);
            var earliestExecution = host.TimeProvider.GetUtcNow().Add(delay);
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Send, delay);
            var latestExecution = host.TimeProvider.GetUtcNow().Add(delay);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, earliestExecution, latestExecution);

            await host.Handled.WaitForAsync(req.Id);
            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        public async Task When_scheduler_publish_request_with_a_datetimeoffset_async()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var scheduledAt = host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(1));
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Publish, scheduledAt);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, scheduledAt);

            await host.Handled.WaitForAsync(req.Id);
            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        public async Task When_scheduler_publish_request_with_a_timespan()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var delay = TimeSpan.FromSeconds(1);
            var earliestExecution = host.TimeProvider.GetUtcNow().Add(delay);
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Publish, delay);
            var latestExecution = host.TimeProvider.GetUtcNow().Add(delay);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, earliestExecution, latestExecution);

            await host.Handled.WaitForAsync(req.Id);
            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        public async Task When_scheduler_post_request_with_a_datetimeoffset_async()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var scheduledAt = host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(1));
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Post, scheduledAt);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, scheduledAt);

            await host.InternalBus.Arrivals.WaitForAsync(req.Id);
            await Assert.That(await host.Outbox.GetAsync(req.Id, new RequestContext())).IsNotEqualTo(Message.Empty);
        }

        [Test]
        public async Task When_scheduler_post_request_with_a_timespan_async()
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var delay = TimeSpan.FromSeconds(1);
            var earliestExecution = host.TimeProvider.GetUtcNow().Add(delay);
            var id = await scheduler.ScheduleAsync(req, RequestSchedulerType.Post, delay);
            var latestExecution = host.TimeProvider.GetUtcNow().Add(delay);

            await Assert.That((id)?.Any()).IsTrue();
            await host.AssertScheduledAt(id, earliestExecution, latestExecution);

            await host.InternalBus.Arrivals.WaitForAsync(req.Id);
            await Assert.That(await host.Outbox.GetAsync(req.Id, new RequestContext())).IsNotEqualTo(Message.Empty);
        }

        #endregion

        #region Rescheduler

        [Test]
        [Arguments(RequestSchedulerType.Send)]
        [Arguments(RequestSchedulerType.Publish)]
        public async Task When_reschedule_request_with_a_datetimeoffset_async(RequestSchedulerType type)
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var id = await scheduler.ScheduleAsync(req, type, host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(2)));

            await Assert.That((id)?.Any()).IsTrue();
            var rescheduledAt = host.TimeProvider.GetUtcNow();
            await scheduler.ReSchedulerAsync(id, host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(5)));

            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            var arrivedAt = await host.Handled.WaitForAsync(req.Id);
            await Assert.That(arrivedAt - rescheduledAt).IsGreaterThan(TimeSpan.FromSeconds(3));
            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        [Arguments(RequestSchedulerType.Send)]
        [Arguments(RequestSchedulerType.Publish)]
        public async Task When_reschedule_send_request_with_a_timespan_async(RequestSchedulerType type)
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var id = await scheduler.ScheduleAsync(req, type, TimeSpan.FromSeconds(2));

            await Assert.That((id)?.Any()).IsTrue();
            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            var rescheduledAt = host.TimeProvider.GetUtcNow();
            await scheduler.ReSchedulerAsync(id, TimeSpan.FromSeconds(5));

            var arrivedAt = await host.Handled.WaitForAsync(req.Id);
            await Assert.That(arrivedAt - rescheduledAt).IsGreaterThan(TimeSpan.FromSeconds(3));
            await host.AssertOutboxEmptyForId(req.Id);
        }

        #endregion

        #region Cancel

        [Test]
        [Arguments(RequestSchedulerType.Send)]
        [Arguments(RequestSchedulerType.Post)]
        [Arguments(RequestSchedulerType.Publish)]
        public async Task When_cancel_scheduler_request_with_a_datetimeoffset(RequestSchedulerType type)
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var id = await scheduler.ScheduleAsync(req, type,
                host.TimeProvider.GetUtcNow().Add(TimeSpan.FromSeconds(2)));

            await Assert.That((id)?.Any()).IsTrue();
            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            await scheduler.CancelAsync(id);

            await Task.Delay(TimeSpan.FromSeconds(3));
            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            await host.AssertOutboxEmptyForId(req.Id);
        }

        [Test]
        [Arguments(RequestSchedulerType.Send)]
        [Arguments(RequestSchedulerType.Post)]
        [Arguments(RequestSchedulerType.Publish)]
        public async Task When_cancel_scheduler_request_with_a_timespan_async(RequestSchedulerType type)
        {
            var req = new MyEvent();
            var scheduler = host.SchedulerFactory.CreateAsync(host.Processor);
            var id = await scheduler.ScheduleAsync(req, type, TimeSpan.FromSeconds(2));

            await Assert.That((id)?.Any()).IsTrue();
            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            await scheduler.CancelAsync(id);

            await Task.Delay(TimeSpan.FromSeconds(3));
            await Assert.That(host.ReceivedMessages).DoesNotContainKey(req.Id);

            await host.AssertOutboxEmptyForId(req.Id);
        }

        #endregion
    }
}
