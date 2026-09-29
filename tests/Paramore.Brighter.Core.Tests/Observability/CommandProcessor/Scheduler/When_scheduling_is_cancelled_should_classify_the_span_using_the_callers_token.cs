#region Licence

/* The MIT License (MIT)
Copyright © 2026 Irakli Gabisonia <irakli.gabisonia94@gmail.com>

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

using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Observability;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor.Scheduler;

[Collection("Observability")]
public class SchedulerCancellationTracingTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task When_scheduling_is_cancelled_should_classify_the_span_using_the_callers_token(bool isAsync, bool callerCancels)
    {
        // Arrange
        var spans = new List<Activity>();
        using var provider = Sdk.CreateTracerProviderBuilder().AddSource(BrighterSemanticConventions.SourceName)
            .AddInMemoryExporter(spans).Build();
        using var tracer = new BrighterTracer();
        using var pipelines = new ResiliencePipelineRegistry<string>();
        var caller = new CancellationToken(canceled: callerCancels);
        var schedulerToken = callerCancels ? caller : new CancellationToken(canceled: true);
        var scheduler = new InMemorySchedulerFactory(NullLoggerFactory.Instance)
        {
            GetOrCreateRequestSchedulerId = request =>
            {
                schedulerToken.ThrowIfCancellationRequested();
                return request.Id.Value;
            }
        };
        var processor = new Brighter.CommandProcessor(new SubscriberRegistry(), new SimpleHandlerFactoryAsync(_ => throw new InvalidOperationException()),
            new InMemoryRequestContextFactory(), new PolicyRegistry(), pipelines, scheduler, tracer: tracer, loggerFactory: NullLoggerFactory.Instance);
        var command = new MyCommand();
        var delay = TimeSpan.FromMinutes(1);

        // Act
        if (isAsync)
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => processor.SendAsync(delay, command, cancellationToken: caller));
        else
            Assert.ThrowsAny<OperationCanceledException>(() => processor.Send(delay, command));

        // Assert
        var span = Assert.Single(spans, activity => Equals(activity.GetTagItem(BrighterSemanticConventions.RequestId), command.Id.Value));
        Assert.Equal(callerCancels ? ActivityStatusCode.Unset : ActivityStatusCode.Error, span.Status);
        Assert.Contains(span.Events, e => e.Name == (callerCancels ? "paramore.brighter.cancelled" : "exception"));
        Assert.DoesNotContain(span.Events, e => e.Name == (callerCancels ? "exception" : "paramore.brighter.cancelled"));
    }
}
