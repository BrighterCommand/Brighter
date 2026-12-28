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

using Paramore.Brighter.Extensions;
using Polly;
using Polly.Registry;

namespace Paramore.Brighter.InMemory.Tests.TestDoubles;

/// <summary>
/// Creates a <see cref="ResiliencePipelineRegistry{TKey}"/> holding Brighter's default resilience pipelines, built to
/// run on a <see cref="DelaySkippingTimeProvider"/> so that their retry delays pass without the test waiting for them.
/// </summary>
public static class DefaultResiliencePipelines
{
    /// <summary>
    /// Brighter's default pipelines on a clock of their own that skips every retry delay.
    /// </summary>
    public static ResiliencePipelineRegistry<string> SkippingRetryDelays() =>
        SkippingRetryDelays(new DelaySkippingTimeProvider());

    /// <summary>
    /// Brighter's default pipelines on the given clock, for a test that also moves the clock itself, such as past a
    /// timeout.
    /// </summary>
    public static ResiliencePipelineRegistry<string> SkippingRetryDelays(DelaySkippingTimeProvider clock) =>
        new ResiliencePipelineRegistry<string>(new ResiliencePipelineRegistryOptions<string>
        {
            BuilderFactory = () => new ResiliencePipelineBuilder { TimeProvider = clock }
        }).AddBrighterDefault();
}
