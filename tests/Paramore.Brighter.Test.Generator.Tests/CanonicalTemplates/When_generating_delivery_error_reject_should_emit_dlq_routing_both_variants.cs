using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.CanonicalTemplateSetup;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.GeneratedPollLoops;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Pins the delivery-error reject templates, both variants: a subscription with a dead-letter routing key,
/// Reject with DeliveryError, DLQ arrival polled in a bounded loop, the original-topic and rejection-reason
/// metadata asserted, and a Skip supplied by the ledger.
/// </summary>
public class WhenGeneratingDeliveryErrorRejectShouldEmitDlqRoutingBothVariants : IDisposable
{
    private const string TEMPLATE_NAME =
        "When_rejecting_message_with_delivery_error_should_send_to_dlq";

    private const string LEDGER_KEY = "Kafka / Classic";
    private const string FR_COLUMN = "FR-4";

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;

    public WhenGeneratingDeliveryErrorRejectShouldEmitDlqRoutingBothVariants()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"DeliveryErrorRejectTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_delivery_error_reject_file_should_exist_with_correct_name(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var path = OutputPath(_testDirectory, variant, TEMPLATE_NAME);
        await Assert.That(File.Exists(path)).IsTrue().Because($"{variant} canonical delivery-error reject file not found at {path}");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_delivery_error_reject_should_create_subscription_with_dlq_routing_key(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("deadLetterRoutingKey:");
    }

    [Test]
    [Arguments(REACTOR, "Reject(")]
    [Arguments(PROACTOR, "RejectAsync(")]
    public async Task When_generating_delivery_error_reject_should_reject_with_delivery_error_reason(
        string variant, string rejectCall)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains(rejectCall);
        await Assert.That(content).Contains("DeliveryError");
    }

    [Test]
    [Arguments(REACTOR, "GetMessageFromDeadLetterQueue")]
    [Arguments(PROACTOR, "GetMessageFromDeadLetterQueueAsync")]
    public async Task When_generating_delivery_error_reject_should_poll_dlq_inside_bounded_retry_loop(
        string variant, string deadLetterQueueRead)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains(deadLetterQueueRead);
        var pollLoops = GeneratedPollLoops.In(content);
        await Assert.That(pollLoops).IsNotEmpty();
        foreach (var loop in pollLoops)
            await Assert.That(loop).IsEqualTo(RejectionArrival);
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_delivery_error_reject_should_assert_original_topic_equals_data_topic(
        string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("keys.OriginalTopic");
        await Assert.That(content).Contains("_publication.Topic!.Value");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_delivery_error_reject_should_assert_rejection_reason_key_present(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("keys.RejectionReason");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_ledger_is_pass_should_emit_fact_without_skip(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("[Test]");
        await Assert.That(content).DoesNotContain("[Skip(");
    }

    [Test]
    public async Task When_ledger_is_deferred_reactor_should_emit_skip_on_fact()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Deferred -> #5678 (sign-off: @iancooper)"
            });
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, REACTOR, TEMPLATE_NAME));
        await Assert.That(content).Contains("Skip(\"Deferred: #5678");
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }
}
