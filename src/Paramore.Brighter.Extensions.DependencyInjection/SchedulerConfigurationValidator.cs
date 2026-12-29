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

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Paramore.Brighter.Validation;

namespace Paramore.Brighter.Extensions.DependencyInjection;

/// <summary>
/// Validates registered scheduler factories that implement <see cref="IAmAPipelineValidator"/>
/// at startup without instantiating schedulers or performing network I/O.
/// </summary>
internal sealed class SchedulerConfigurationValidator(IServiceProvider serviceProvider) : IAmAPipelineValidator
{
    public PipelineValidationResult Validate()
    {
        var messageFactory = serviceProvider.GetService<IAmAMessageSchedulerFactory>();
        var requestFactory = serviceProvider.GetService<IAmARequestSchedulerFactory>();

        var results = new List<PipelineValidationResult>();

        if (messageFactory is IAmAPipelineValidator messageValidator)
            results.Add(messageValidator.Validate());

        if (requestFactory is IAmAPipelineValidator requestValidator
            && !ReferenceEquals(messageFactory, requestFactory))
        {
            results.Add(requestValidator.Validate());
        }

        if (results.Count == 0)
            return new PipelineValidationResult([], []);

        var combined = PipelineValidationResult.Combine([.. results]);
        return Deduplicate(combined);
    }

    private static PipelineValidationResult Deduplicate(PipelineValidationResult result)
    {
        var errors = result.Errors
            .GroupBy(e => (e.Severity, e.Source, e.Message))
            .Select(g => g.First());
        var warnings = result.Warnings
            .GroupBy(w => (w.Severity, w.Source, w.Message))
            .Select(g => g.First());
        return new PipelineValidationResult(errors, warnings);
    }
}
