// MIT License
//
// Copyright (c) 2025 Ian Cooper
//
// Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
// associated documentation files (the "Software"), to deal in the Software without restriction,
// including without limitation the rights to use, copy, modify, merge, publish, distribute,
// sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
//
// The above copyright notice and this permission notice shall be included in all copies or
// substantial portions of the Software.
//
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING
// BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
// NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
// DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.CanonicalTemplateSetup;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.GeneratedMessageAssertions;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Pins the redelivery arm of the plain, zero-delay, delayed and nack requeue templates, both variants:
/// assert the redelivered HandledCount is at least the sent one, normalise it, then call the transport's
/// message assertion, in that order. The posting template's first receive keeps its exact equality check.
/// See ADR 0077, Conformance oracle change for the redelivery arms.
/// </summary>
public class WhenGeneratingRedeliveryArmsShouldAssertHandledCountAtLeastSentBothVariants : IDisposable
{
    private const string LEDGER_KEY = "Kafka / Classic";

    private const string PLAIN_REQUEUE_TEMPLATE =
        "When_requeuing_a_failed_message_should_be_redelivered";

    private const string ZERO_DELAY_TEMPLATE =
        "When_requeuing_a_failed_message_with_zero_delay_should_redeliver_immediately";

    private const string DELAY_TEMPLATE =
        "When_requeuing_a_failed_message_with_delay_should_redeliver_after_delay";

    private const string NACK_TEMPLATE = "When_nacking_a_message_it_should_be_redelivered";

    private const string POSTING_TEMPLATE =
        "When_posting_a_message_via_the_messaging_gateway_should_be_received";

    private static readonly string[] REDELIVERY_STEPS =
        { CHECK_COUNT_AT_LEAST_SENT, COPY_SENT_COUNT, MESSAGE_ASSERTION };

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;

    public WhenGeneratingRedeliveryArmsShouldAssertHandledCountAtLeastSentBothVariants()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"RedeliveryArmsHandledCountTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_plain_requeue_should_assert_redelivered_handled_count_is_at_least_sent_count(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, "FR-22");
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, PLAIN_REQUEUE_TEMPLATE));
        await AssertRedeliveryArmShape(content, $"{variant} plain-requeue");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_zero_delay_requeue_should_assert_redelivered_handled_count_is_at_least_sent_count(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, "FR-15");
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, ZERO_DELAY_TEMPLATE));
        await AssertRedeliveryArmShape(content, $"{variant} zero-delay requeue");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_delay_requeue_should_assert_redelivered_handled_count_is_at_least_sent_count(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, "FR-2");
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, DELAY_TEMPLATE));
        await AssertRedeliveryArmShape(content, $"{variant} delayed requeue");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_nack_should_assert_redelivered_handled_count_is_at_least_sent_count(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, "FR-16");
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, NACK_TEMPLATE));
        await AssertRedeliveryArmShape(content, $"{variant} nack redelivery");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_posting_should_not_add_handled_count_ge_check_to_first_receive(string variant)
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(new Dictionary<(string, string), string>());
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, POSTING_TEMPLATE));
        var arms = GeneratedMessageAssertions.StepsIn(content);
        foreach (var steps in arms)
            {
            await Assert.That(steps).DoesNotContain(CHECK_COUNT_AT_LEAST_SENT);
            await Assert.That(steps).DoesNotContain(COPY_SENT_COUNT);
        }
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_posting_should_still_call_equality_assertion_on_first_received_message(
        string variant)
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(new Dictionary<(string, string), string>());
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, POSTING_TEMPLATE));
        await AssertFirstReceiveIntact(content, $"{variant} posting");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task AssertRedeliveryArmShape(string content, string label)
    {
        var arms = GeneratedMessageAssertions.StepsIn(content);

        await Assert.That(arms.Any(steps => steps.SequenceEqual(REDELIVERY_STEPS))).IsTrue().Because($"{label}: expected the >= check, then the HandledCount copy, then the message assertion. Found: "
            + string.Join(" | ", arms.Select(steps => string.Join(", ", steps))));
    }

    private static async Task AssertFirstReceiveIntact(string content, string label)
    {
        var arms = GeneratedMessageAssertions.StepsIn(content);

        await Assert.That(arms.Count > 0).IsTrue().Because($"{label}: expected a message assertion on the first received message");
        foreach (var steps in arms)
            await Assert.That(steps).IsEquivalentTo(new[] { MESSAGE_ASSERTION }, TUnit.Assertions.Enums.CollectionOrdering.Matching);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }
}
