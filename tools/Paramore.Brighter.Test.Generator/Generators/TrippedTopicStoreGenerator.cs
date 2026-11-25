#region Licence
/* The MIT License (MIT)
Copyright © 2026 Ian Cooper <ian_hammond_cooper@yahoo.co.uk>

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

using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Generators;

/// <summary>
/// Generates trip store test code from Liquid templates based on <see cref="TrippedTopicStoreConfiguration"/>.
/// </summary>
/// <param name="logger">The logger instance used for diagnostic output during generation.</param>
public class TrippedTopicStoreGenerator(ILogger<TrippedTopicStoreGenerator> logger) : BaseGenerator(logger)
{
    /// <summary>
    /// Generates the trip store test files for the configured trip store in the provided <paramref name="configuration"/>.
    /// </summary>
    /// <param name="configuration">The root test configuration containing trip store settings and destination folder.</param>
    public async Task GenerateAsync(TestConfiguration configuration)
    {
        foreach (var suite in Suites(configuration))
        {
            await GenerateAsync(
                configuration,
                suite.Prefix,
                suite.TemplateFolderName,
                suite.Model,
                suite.Ignore
            );
        }
    }

    /// <summary>
    /// Computes every file <see cref="GenerateAsync(TestConfiguration)"/> would write for
    /// <paramref name="configuration"/>, without writing any of them.
    /// </summary>
    /// <param name="configuration">The root test configuration containing trip store settings and destination folder.</param>
    /// <returns>The trip store test files this configuration owns.</returns>
    public IReadOnlyList<PlannedFile> Plan(TestConfiguration configuration)
    {
        var planned = new List<PlannedFile>();
        foreach (var suite in Suites(configuration))
        {
            planned.AddRange(Plan(configuration, suite.Prefix, suite.TemplateFolderName, suite.Ignore));
        }

        return planned;
    }

    private IReadOnlyList<GenerationSuite> Suites(TestConfiguration configuration)
    {
        var suites = new List<GenerationSuite>();

        if (configuration.TrippedTopicStore != null)
        {
            var model = configuration.TrippedTopicStore.WithPrefix(string.Empty).WithDefaultsFrom(configuration);

            suites.Add(new GenerationSuite(
                Path.Combine("CircuitBreaker", "Generated", "TrippedTopics"),
                "TrippedTopics",
                model));
        }
        else if (configuration.TrippedTopicStores != null)
        {
            foreach (var (name, storeConfiguration) in configuration.TrippedTopicStores)
            {
                logger.LogInformation("Describing trip store test suite for {TripStoreName}", name);
                var model = storeConfiguration.WithPrefix($".{name}").WithDefaultsFrom(configuration);

                suites.Add(new GenerationSuite(
                    Path.Combine("CircuitBreaker", name, "Generated", "TrippedTopics"),
                    "TrippedTopics",
                    model));
            }
        }
        else
        {
            logger.LogInformation("No trip store configured");
        }

        return suites;
    }
}
