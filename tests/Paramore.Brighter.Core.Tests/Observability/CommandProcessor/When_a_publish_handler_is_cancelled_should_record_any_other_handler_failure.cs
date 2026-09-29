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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Observability;
using Polly.Registry;
using Xunit;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor;

[Collection("Observability")]
public class PublishCancellationTracingTests
{
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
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
            new PolicyRegistry(), pipelines, new InMemorySchedulerFactory(NullLoggerFactory.Instance), NullLoggerFactory.Instance, tracer: tracer,
            instrumentationOptions: InstrumentationOptions.RequestInformation);
        var message = new MyEvent();

        // Act
        var exception = await Assert.ThrowsAsync<AggregateException>(() =>
            processor.PublishAsync(message, cancellationToken: callerToken));

        // Assert
        Assert.True(provider.ForceFlush());
        var parent = Assert.Single(spans, span => span.DisplayName == "MyEvent create"
            && Equals(span.GetTagItem(BrighterSemanticConventions.RequestId), message.Id.Value));
        var children = spans.Where(span => span.ParentSpanId == parent.SpanId).ToArray();
        Assert.Equal(cancellingSubscriptions + (anotherHandlerFails ? 1 : 0), children.Length);
        var cancelled = children.Where(span => span.Events.Any(e => e.Name == "paramore.brighter.cancelled")).ToArray();
        Assert.Equal(cancellingSubscriptions, cancelled.Length);
        Assert.All(cancelled, child =>
        {
            Assert.Equal(ActivityStatusCode.Unset, child.Status);
            Assert.DoesNotContain(child.Events, e => e.Name == "exception");
            Assert.Null(child.GetTagItem("error.type"));
        });
        if (anotherHandlerFails)
        {
            Assert.Contains(failure, exception.InnerExceptions);
            Assert.Equal(ActivityStatusCode.Error, parent.Status);
            Assert.Equal(failure.Message, parent.StatusDescription);
            var faulted = Assert.Single(children, span => span.Status == ActivityStatusCode.Error);
            Assert.Contains(faulted.Events, e => e.Name == "exception");
        }
        else
        {
            Assert.IsAssignableFrom<OperationCanceledException>(Assert.Single(exception.InnerExceptions));
            Assert.Equal(ActivityStatusCode.Unset, parent.Status);
            Assert.Contains(parent.Events, e => e.Name == "paramore.brighter.cancelled");
            Assert.DoesNotContain(parent.Events, e => e.Name == "exception");
        }
    }

    [Fact]
    public void When_a_synchronous_publish_handler_throws_cancellation_should_export_the_handler_and_publish_spans_as_errors()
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
            new PolicyRegistry(), pipelines, new InMemorySchedulerFactory(NullLoggerFactory.Instance), NullLoggerFactory.Instance, tracer: tracer,
            instrumentationOptions: InstrumentationOptions.RequestInformation);
        var message = new MyEvent();

        // Act
        var exception = Assert.Throws<AggregateException>(() => processor.Publish(message));

        // Assert
        Assert.Same(failure, Assert.Single(exception.InnerExceptions));
        Assert.True(provider.ForceFlush());
        var parent = Assert.Single(spans, span => span.DisplayName == "MyEvent create"
            && Equals(span.GetTagItem(BrighterSemanticConventions.RequestId), message.Id.Value));
        var child = Assert.Single(spans, span => span.ParentSpanId == parent.SpanId);
        Assert.All(new[] { parent, child }, span =>
        {
            Assert.Equal(ActivityStatusCode.Error, span.Status);
            Assert.Contains(span.Events, e => e.Name == "exception");
            Assert.DoesNotContain(span.Events, e => e.Name == "paramore.brighter.cancelled");
        });
    }
}
