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
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.TrippedTopicStoreGenerator;

public class TripStoreGapGenerationTests : IDisposable
{
    private const int GAP_ISSUE = 4711;

    private static readonly string[] s_cases =
    [
        "When_a_trip_is_written_should_keep_the_later_stamp_and_return_the_prior",
        "When_an_ended_trip_is_written_should_revive_it_only_with_a_later_stamp",
        "When_readers_race_over_an_expired_trip_should_end_it_for_exactly_one_caller",
        "When_a_live_read_runs_should_change_nothing_and_delete_no_row",
        "When_the_store_is_recreated_over_the_same_table_should_keep_its_trips",
        "When_a_read_runs_over_many_ended_trips_should_make_the_same_number_of_operations",
        "When_a_trip_store_call_is_cancelled_should_end_the_call",
    ];

    private readonly string _testDirectory = Path.Combine(Path.GetTempPath(), $"TrippedTopicStoreGeneratorTests_{Guid.NewGuid()}");

    public static IEnumerable<object[]> Gaps() =>
    [
        [(Action<TrippedTopicStoreConfiguration>)(store => store.LaterStampGap = GAP_ISSUE), s_cases[0]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.ReviveGap = GAP_ISSUE), s_cases[1]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.RacingEndGap = GAP_ISSUE), s_cases[2]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.LiveReadGap = GAP_ISSUE), s_cases[3]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.RestartGap = GAP_ISSUE), s_cases[4]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.ReadCostGap = GAP_ISSUE), s_cases[5]],
        [(Action<TrippedTopicStoreConfiguration>)(store => store.CancellationGap = GAP_ISSUE), s_cases[6]],
    ];

    [Test]
    [MethodDataSource(nameof(Gaps))]
    public async Task When_a_trip_store_gap_is_marked_should_render_that_case_as_a_deferred_skip(
        Action<TrippedTopicStoreConfiguration> markGap, string markedCase)
    {
        // Arrange
        var store = new TrippedTopicStoreConfiguration();
        markGap(store);

        // Act
        await GenerateAsync(store);

        // Assert
        await Assert.That(await RenderedAsync(markedCase)).Contains($"[Skip(\"Deferred: #{GAP_ISSUE} ");
        foreach (var otherCase in s_cases.Where(name => name != markedCase))
        {
            await Assert.That(await RenderedAsync(otherCase)).DoesNotContain("Skip");
        }
    }

    [Test]
    public async Task When_no_trip_store_gap_is_marked_should_render_every_case_without_a_skip()
    {
        // Arrange
        var store = new TrippedTopicStoreConfiguration();

        // Act
        await GenerateAsync(store);

        // Assert
        await Assert.That(File.Exists(Path.Combine(RenderedFolder, "IAmATrippedTopicStoreProvider.cs"))).IsTrue();
        foreach (var name in s_cases)
        {
            await Assert.That(await RenderedAsync(name)).DoesNotContain("Skip");
        }
    }

    private string RenderedFolder => Path.Combine(_testDirectory, "CircuitBreaker", "Generated", "TrippedTopics");

    private Task<string> RenderedAsync(string caseName) => File.ReadAllTextAsync(Path.Combine(RenderedFolder, $"{caseName}.cs"));

    private Task GenerateAsync(TrippedTopicStoreConfiguration store) =>
        new Generators.TrippedTopicStoreGenerator(NullLogger<Generators.TrippedTopicStoreGenerator>.Instance)
            .GenerateAsync(new TestConfiguration
            {
                Namespace = "My.Tests",
                DestinationFolder = _testDirectory,
                TrippedTopicStore = store,
            });

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }
}
