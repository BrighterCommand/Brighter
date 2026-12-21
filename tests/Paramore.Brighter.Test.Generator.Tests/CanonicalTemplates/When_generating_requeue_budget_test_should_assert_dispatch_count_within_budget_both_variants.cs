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
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;
using TUnit.Assertions.Enums;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Pins the too-many-requeues dead-letter templates, both variants: the dispatch count, keyed by
/// ConformanceDeferredPump.KeyOf(message) and read after the pump is awaited, stays within RequeueCount;
/// DeliveryError is asserted inside the StampsRejectionMetadata guard; the HandledCount lower bound is kept.
/// See ADR 0077, What the FR-23 harness can assert.
/// </summary>
public class WhenGeneratingRequeueBudgetTestShouldAssertDispatchCountWithinBudgetBothVariants : IDisposable
{
    private const string LEDGER_KEY = "Kafka / Classic";
    private const string FR23_TEMPLATE =
        "When_requeuing_a_message_too_many_times_should_move_to_dead_letter_queue";

    private const string GET_DISPATCH_COUNT = "GetDispatchCount";
    private const string KEY_OF_MESSAGE = "ConformanceDeferredPump.KeyOf(message)";
    private const string DISPATCH_WITHIN_BUDGET = "<= _subscription.RequeueCount";

    private const string AWAIT_PUMPING = "await pumping";

    private const string STAMPS_REJECTION_METADATA = "keys.StampsRejectionMetadata";
    private const string KEYS_REJECTION_REASON = "keys.RejectionReason";
    private const string DELIVERY_ERROR_VALUE = "\"DeliveryError\"";

    // deliveriesExpected is RequeueCount - 1 (ADR 0077, What the FR-23 harness can assert).
    private const string HANDLED_COUNT_BOUND = "HandledCount >= deliveriesExpected";

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;

    public WhenGeneratingRequeueBudgetTestShouldAssertDispatchCountWithinBudgetBothVariants()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"RequeueBudgetTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();
    }

    [Test]
    public async Task When_generating_requeue_budget_test_should_assert_dispatch_count_within_budget_both_variants()
    {
        // Arrange
        var ledger = PassLedger("FR-23");
        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var reactor = await File.ReadAllTextAsync(ReactorFr23Path());
        await AssertVariantObligations(reactor, "Reactor");

        var proactor = await File.ReadAllTextAsync(ProactorFr23Path());
        await AssertVariantObligations(proactor, "Proactor");
    }

    [Test]
    public async Task When_generating_requeue_budget_test_should_wait_for_the_dead_letter_queue_in_a_bounded_poll()
    {
        // Arrange
        var ledger = PassLedger("FR-23");
        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var reactor = GeneratedPollLoops.In(await File.ReadAllTextAsync(ReactorFr23Path()));
        await Assert.That(reactor).IsEquivalentTo(new[] { GeneratedPollLoops.RejectionArrival }, CollectionOrdering.Matching);

        var proactor = GeneratedPollLoops.In(await File.ReadAllTextAsync(ProactorFr23Path()));
        await Assert.That(proactor).IsEquivalentTo(new[] { GeneratedPollLoops.RejectionArrival }, CollectionOrdering.Matching);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task AssertVariantObligations(string content, string label)
    {
        await AssertReadsDispatchCountKeyedBySentMessage(content, label);
        await AssertDispatchCountWithinBudget(content, label);
        await AssertDispatchCountReadAfterPumpAwaited(content, label);
        await AssertRejectionReasonInsideStampsGuard(content, label);
        await AssertKeepsHandledCountLowerBound(content, label);
    }

    private static async Task AssertReadsDispatchCountKeyedBySentMessage(string content, string label)
    {
        await Assert.That(content.Contains(GET_DISPATCH_COUNT)).IsTrue().Because($"{label}: generated file must call {GET_DISPATCH_COUNT}");
        await Assert.That(content.Contains(KEY_OF_MESSAGE)).IsTrue().Because($"{label}: dispatch count key must use {KEY_OF_MESSAGE}");
    }

    private static async Task AssertDispatchCountWithinBudget(string content, string label) =>
        await Assert.That(content.Contains(DISPATCH_WITHIN_BUDGET)).IsTrue().Because($"{label}: must assert dispatch count {DISPATCH_WITHIN_BUDGET}");

    private static async Task AssertDispatchCountReadAfterPumpAwaited(string content, string label)
    {
        var awaitPumpingIndex = content.IndexOf(AWAIT_PUMPING, StringComparison.Ordinal);
        var dispatchCountIndex = content.IndexOf(GET_DISPATCH_COUNT, StringComparison.Ordinal);

        await Assert.That(awaitPumpingIndex >= 0).IsTrue().Because($"{label}: '{AWAIT_PUMPING}' not found");
        await Assert.That(dispatchCountIndex >= 0).IsTrue().Because($"{label}: '{GET_DISPATCH_COUNT}' not found");
        await Assert.That(dispatchCountIndex > awaitPumpingIndex).IsTrue().Because($"{label}: {GET_DISPATCH_COUNT} (at {dispatchCountIndex}) must appear after " +
            $"'{AWAIT_PUMPING}' (at {awaitPumpingIndex})");
    }

    private static async Task AssertRejectionReasonInsideStampsGuard(string content, string label)
    {
        await Assert.That(content.Contains(STAMPS_REJECTION_METADATA)).IsTrue().Because($"{label}: must contain {STAMPS_REJECTION_METADATA} guard");
        await Assert.That(content.Contains(KEYS_REJECTION_REASON)).IsTrue().Because($"{label}: must assert via {KEYS_REJECTION_REASON}");
        await Assert.That(content.Contains(DELIVERY_ERROR_VALUE)).IsTrue().Because($"{label}: must assert {DELIVERY_ERROR_VALUE}");

        var stampsIndex = content.IndexOf(STAMPS_REJECTION_METADATA, StringComparison.Ordinal);
        var rejectionReasonIndex = content.IndexOf(KEYS_REJECTION_REASON, StringComparison.Ordinal);
        await Assert.That(rejectionReasonIndex > stampsIndex).IsTrue().Because($"{label}: {KEYS_REJECTION_REASON} (at {rejectionReasonIndex}) must appear after " +
            $"{STAMPS_REJECTION_METADATA} (at {stampsIndex}) — assertion must be inside the guard");
    }

    private static async Task AssertKeepsHandledCountLowerBound(string content, string label) =>
        await Assert.That(content.Contains(HANDLED_COUNT_BOUND)).IsTrue().Because($"{label}: must retain '{HANDLED_COUNT_BOUND}' assertion");

    private static InMemoryConformanceLedger PassLedger(string frColumn) =>
        new(new Dictionary<(string, string), string>
        {
            [(LEDGER_KEY, frColumn)] = "Pass"
        });

    private TestConfiguration BuildConfiguration() =>
        new()
        {
            Namespace = "MyApp.Tests",
            DestinationFolder = _testDirectory,
            MessageBuilder = "TestMessageBuilder",
            MessageAssertion = "TestMessageAssertion",
            MessagingGateway = new MessagingGatewayConfiguration
            {
                Prefix = "Test",
                Namespace = "MyApp.Tests",
                MessageGatewayProvider = "TestProvider",
                Publication = "Publication",
                Subscription = "Subscription",
                LedgerKey = LEDGER_KEY,
            }
        };

    private string ReactorFr23Path() =>
        Path.Combine(
            _testDirectory, "MessagingGateway", "Test", "Generated", "Reactor",
            $"{FR23_TEMPLATE}.cs");

    private string ProactorFr23Path() =>
        Path.Combine(
            _testDirectory, "MessagingGateway", "Test", "Generated", "Proactor",
            $"{FR23_TEMPLATE}.cs");

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }
}
