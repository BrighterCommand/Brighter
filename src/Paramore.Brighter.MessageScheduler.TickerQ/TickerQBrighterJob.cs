#region License
/* The MIT License (MIT)
Copyright © 2025 Aboubakr Nasef <aboubakrnasef@gmail.com>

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

using System.Text.Json;
using Paramore.Brighter.JsonConverters;
using Paramore.Brighter.Scheduler.Events;
using TickerQ.Utilities.Base;

namespace Paramore.Brighter.MessageScheduler.TickerQ
{
    /// <summary>
    /// The TickerQ Message scheduler Job
    /// </summary>
    /// <param name="processor"></param>
    public class BrighterTickerQSchedulerJob(IAmACommandProcessor processor)
    {
        [TickerFunction(nameof(FireSchedulerMessageAsync))]
        public async Task FireSchedulerMessageAsync(TickerFunctionContext<SchedulerPayload> tickerContext, CancellationToken cancellationToken)
        {
            await WaitUntilScheduledTimeAsync(tickerContext.ScheduledFor, cancellationToken);
            var schedulerRequest = JsonSerializer.Deserialize<FireSchedulerMessage>(RequirePayload(tickerContext), JsonSerialisationOptions.Options)!;
            await processor.SendAsync(schedulerRequest);
        }

        [TickerFunction(nameof(FireSchedulerRequestAsync))]
        public async Task FireSchedulerRequestAsync(TickerFunctionContext<SchedulerPayload> tickerContext, CancellationToken cancellationToken)
        {
            await WaitUntilScheduledTimeAsync(tickerContext.ScheduledFor, cancellationToken);
            var schedulerRequest = JsonSerializer.Deserialize<FireSchedulerRequest>(RequirePayload(tickerContext), JsonSerialisationOptions.Options)!;
            await processor.SendAsync(schedulerRequest);
        }

        private static string RequirePayload(TickerFunctionContext<SchedulerPayload> tickerContext)
        {
            // TickerQ passes a null request when the stored payload cannot be bound to the declared
            // request type. Tickers persisted before the object-rooted SchedulerPayload envelope carry
            // a bare JSON string as their request and cannot be bound; the descriptive failure lets
            // TickerQ apply its retry policy instead of a null-reference deep in the handler.
            return tickerContext.Request?.Payload
                ?? throw new InvalidOperationException(
                    $"No request payload could be bound for TickerQ function '{tickerContext.FunctionName}'. " +
                    "Tickers persisted by releases before the object-rooted request envelope carry a bare JSON string payload that cannot be bound; cancel or let them expire.");
        }

        private static async Task WaitUntilScheduledTimeAsync(DateTime scheduledFor, CancellationToken cancellationToken)
        {
            var delay = scheduledFor - DateTime.UtcNow;
            while (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
                delay = scheduledFor - DateTime.UtcNow;
            }
        }
    }
}
