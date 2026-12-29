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
using System.Threading;
using System.Threading.Tasks;
using OpenTelemetry;
using OpenTelemetry.Trace;
using Paramore.Brighter.Core.Tests.CommandProcessors.TestDoubles;
using Paramore.Brighter.Core.Tests.MessageDispatch.TestDoubles;
using Paramore.Brighter.Observability;
using Polly.Registry;

namespace Paramore.Brighter.Core.Tests.Observability.CommandProcessor.Send;

[NotInParallel("Observability")]
public class SendCancellationTracingTests
{
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task When_a_send_is_cancelled_should_record_an_error_only_if_the_caller_did_not_cancel(bool callerCancels)
    {
        // Arrange
        var spans = new List<Activity>();
        using var provider = Sdk.CreateTracerProviderBuilder()
            .AddSource(BrighterSemanticConventions.SourceName)
            .AddInMemoryExporter(spans)
            .Build();
        using var tracer = new BrighterTracer();
        using var caller = new CancellationTokenSource();
        using var handlerTimeout = new CancellationTokenSource();
        var cancellation = callerCancels ? caller : handlerTimeout;
        var handler = new ReceivedRequestHandlerAsync<MyCommand>((_, _) =>
        {
            cancellation.Cancel();
            return Task.FromCanceled(cancellation.Token);
        });
        var registry = new SubscriberRegistry();
        registry.RegisterAsync<MyCommand, ReceivedRequestHandlerAsync<MyCommand>>();
        using var pipelines = new ResiliencePipelineRegistry<string>();
        var processor = new Brighter.CommandProcessor(registry, new SimpleHandlerFactoryAsync(_ => handler),
            new InMemoryRequestContextFactory(), new PolicyRegistry(), pipelines, new InMemorySchedulerFactory(),
            tracer: tracer, instrumentationOptions: InstrumentationOptions.RequestInformation);
        var command = new MyCommand();

        // Act
        var exception = await Assert.That(() =>
            processor.SendAsync(command, cancellationToken: caller.Token)).Throws<OperationCanceledException>();

        // Assert
        await Assert.That(exception.CancellationToken).IsEqualTo(cancellation.Token);
        await Assert.That(provider.ForceFlush()).IsTrue();
        var span = await Assert.That(System.Linq.Enumerable.Where(spans, activity =>
            Equals(activity.GetTagItem(BrighterSemanticConventions.RequestId), command.Id.Value))).HasSingleItem();
        if (callerCancels)
        {
            await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Unset);
            await Assert.That(span.StatusDescription).IsNull();
            await Assert.That(span.GetTagItem("error.type")).IsNull();
            await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "exception")).IsFalse();
            await Assert.That(System.Linq.Enumerable.Where(span.Events, e => e.Name == "paramore.brighter.cancelled")).HasSingleItem();
        }
        else
        {
            await Assert.That(span.Status).IsEqualTo(ActivityStatusCode.Error);
            await Assert.That(span.StatusDescription).IsEqualTo(exception.Message);
            await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "exception")).IsTrue();
            await Assert.That(System.Linq.Enumerable.Any(span.Events, e => e.Name == "paramore.brighter.cancelled")).IsFalse();
        }
    }
}
