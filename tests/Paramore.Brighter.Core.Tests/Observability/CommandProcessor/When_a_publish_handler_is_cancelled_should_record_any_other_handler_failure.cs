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

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Observability;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor;

[NotInParallel("Observability")]
public class PublishCancellationTracingTests
{
    [Test]
    [Arguments(false, 1)]
    [Arguments(true, 1)]
    [Arguments(false, 2)]
    [Arguments(true, 2)]
    public async Task When_a_publish_handler_is_cancelled_should_record_any_other_handler_failure(bool anotherHandlerFails, int cancellingSubscriptions)
    {
        // Arrange
        var spans = new List<Activity>();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(BrighterSemanticConventions.SourceName)
            .AddInMemoryExporter(spans)
            .Build();
        using var tracer = new BrighterTracer();
        var callerToken = new CancellationToken(canceled: true);
        var registry = new SubscriberRegistry();
        for (var i = 0; i < cancellingSubscriptions; i++)
            registry.RegisterAsync<MyEvent, MyThrowingEventHandlerAsync>();
        var failure = new InvalidOperationException("Handler failed");
        if (anotherHandlerFails)
            registry.RegisterAsync<MyEvent, ReceivedRequestHandlerAsync<MyEvent>>();
        var factory = new SimpleHandlerFactoryAsync(type => type == typeof(MyThrowingEventHandlerAsync)
            ? new MyThrowingEventHandlerAsync()
            : new ReceivedRequestHandlerAsync<MyEvent>((_, _) => Task.FromException(failure)));
        using var pipelines = new ResiliencePipelineRegistry<string>();
        var processor = new Brighter.CommandProcessor(registry, factory, new InMemoryRequestContextFactory(),
            new PolicyRegistry(), pipelines, new InMemorySchedulerFactory(), tracer: tracer,
            instrumentationOptions: InstrumentationOptions.RequestInformation);
        var message = new MyEvent();

        // Act
        var exception = await Assert.That(() =>
            processor.PublishAsync(message, cancellationToken: callerToken)).ThrowsExactly<AggregateException>();

        // Assert
        await Assert.That(provider.ForceFlush()).IsTrue();
        var parent = await Assert.That(System.Linq.Enumerable.Where(spans, span => span.DisplayName == "MyEvent create"
            && Equals(span.GetTagItem(BrighterSemanticConventions.RequestId), message.Id.Value))).HasSingleItem();
        var children = spans.Where(span => span.ParentSpanId == parent.SpanId).ToArray();
        await Assert.That(children.Length).IsEqualTo(cancellingSubscriptions + (anotherHandlerFails ? 1 : 0));
        var cancelled = children.Where(span => span.Events.Any(e => e.Name == "paramore.brighter.cancelled")).ToArray();
        await Assert.That(cancelled.Length).IsEqualTo(cancellingSubscriptions);
        foreach (var child in cancelled)
            {
            await Assert.That(child.Status).IsEqualTo(ActivityStatusCode.Unset);
            await Assert.That(System.Linq.Enumerable.Any(child.Events, e => e.Name == "exception")).IsFalse();
            await Assert.That(child.GetTagItem("error.type")).IsNull();
        }
        if (anotherHandlerFails)
        {
            await Assert.That(exception.InnerExceptions).Contains(failure);
            await Assert.That(parent.Status).IsEqualTo(ActivityStatusCode.Error);
            await Assert.That(parent.StatusDescription).IsEqualTo(failure.Message);
            var faulted = await Assert.That(System.Linq.Enumerable.Where(children, span => span.Status == ActivityStatusCode.Error)).HasSingleItem();
            await Assert.That(System.Linq.Enumerable.Any(faulted.Events, e => e.Name == "exception")).IsTrue();
        }
        else
        {
            await Assert.That(await Assert.That(exception.InnerExceptions).HasSingleItem()).IsAssignableTo<OperationCanceledException>();
            await Assert.That(parent.Status).IsEqualTo(ActivityStatusCode.Unset);
            await Assert.That(System.Linq.Enumerable.Any(parent.Events, e => e.Name == "paramore.brighter.cancelled")).IsTrue();
            await Assert.That(System.Linq.Enumerable.Any(parent.Events, e => e.Name == "exception")).IsFalse();
        }
    }

    [Test]
    public async Task When_a_synchronous_publish_handler_throws_cancellation_should_export_the_handler_and_publish_spans_as_errors()
    {
        // Arrange
        var spans = new List<Activity>();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(BrighterSemanticConventions.SourceName).AddInMemoryExporter(spans).Build();
        using var tracer = new BrighterTracer();
        var registry = new SubscriberRegistry();
        registry.Register<MyEvent, ReceivedRequestHandler<MyEvent>>();
        var failure = new OperationCanceledException("handler deadline");
        var factory = new SimpleHandlerFactorySync(_ => new ReceivedRequestHandler<MyEvent>((_, _) => throw failure));
        using var pipelines = new ResiliencePipelineRegistry<string>();
        var processor = new Brighter.CommandProcessor(registry, factory, new InMemoryRequestContextFactory(),
            new PolicyRegistry(), pipelines, new InMemorySchedulerFactory(), tracer: tracer,
            instrumentationOptions: InstrumentationOptions.RequestInformation);
        var message = new MyEvent();

        // Act
        var exception = await Assert.That(() => processor.Publish(message)).ThrowsExactly<AggregateException>();

        // Assert
        await Assert.That(await Assert.That(exception.InnerExceptions).HasSingleItem()).IsSameReferenceAs(failure);
        await Assert.That(provider.ForceFlush()).IsTrue();
        var parent = await Assert.That(System.Linq.Enumerable.Where(spans, span => span.DisplayName == "MyEvent create"
            && Equals(span.GetTagItem(BrighterSemanticConventions.RequestId), message.Id.Value))).HasSingleItem();
        var child = await Assert.That(System.Linq.Enumerable.Where(spans, span => span.ParentSpanId == parent.SpanId)).HasSingleItem();
        foreach (var span in new[] { parent, child })
            {
            await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Error);
            await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "exception")).IsTrue();
            await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "paramore.brighter.cancelled")).IsFalse();
        }
    }
}
