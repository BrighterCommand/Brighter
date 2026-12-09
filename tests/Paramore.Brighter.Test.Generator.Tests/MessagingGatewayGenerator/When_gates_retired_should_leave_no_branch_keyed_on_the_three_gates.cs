using System;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.MessagingGatewayGenerator;

/// <summary>
/// Gate test for the ADR 0066 "Step C" cleanup: <see cref="Generators.MessagingGatewayGenerator"/>
/// has no branch keyed on the three retired gates, the retained gates still skip their templates,
/// and a canonical template whose name contains the legacy substrings is still generated.
/// </summary>
public class WhenGatesRetiredShouldLeaveNoBranchKeyedOnTheThreeGates : IDisposable
{
    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;
    private readonly string _repoRoot;

    public WhenGatesRetiredShouldLeaveNoBranchKeyedOnTheThreeGates()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"MessagingGatewayGeneratorTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();

        _repoRoot = FindRepoRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException(
                "Could not locate repo root from AppContext.BaseDirectory. " +
                "Expected to walk up and find 'tests/Paramore.Brighter.Kafka.Tests'.");
    }

    [Fact]
    public void When_gates_retired_should_leave_no_branch_keyed_on_the_three_gates()
    {
        // Arrange
        var generatorSource = Path.Combine(
            _repoRoot,
            "tools", "Paramore.Brighter.Test.Generator",
            "Generators", "MessagingGatewayGenerator.cs");

        Assert.True(File.Exists(generatorSource),
            $"Source file not found at expected path: {generatorSource}");

        // Act
        var sourceText = File.ReadAllText(generatorSource);

        // Assert
        Assert.False(sourceText.Contains("HasSupportToDelayedMessages"),
            "HasSupportToDelayedMessages must not appear — its gate branches are retired (ADR 0066 Step C)");

        Assert.False(sourceText.Contains("HasSupportToDeadLetterQueue"),
            "HasSupportToDeadLetterQueue must not appear — its gate branch is retired (ADR 0066 Step C)");

        Assert.False(sourceText.Contains("HasSupportToRequeue"),
            "HasSupportToRequeue must not appear — its gate branch is retired (ADR 0066 Step C)");

        Assert.False(sourceText.Contains("LegacyGatedTemplates"),
            "LegacyGatedTemplates array must be deleted along with the branches it guarded (ADR 0066 Step C)");
    }

    [Fact]
    public async Task When_retained_gate_flags_are_false_should_still_skip_retained_gate_templates()
    {
        // Arrange
        var configuration = new TestConfiguration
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
                HasSupportToPublishConfirmation = false,
                HasSupportToValidateBrokerExistence = false,
                HasSupportToValidateInfrastructure = false,
            }
        };
        var generator = new Generators.MessagingGatewayGenerator(_logger);
        var reactorOutput = Path.Combine(_testDirectory, "MessagingGateway", "Test", "Generated", "Reactor");

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        Assert.True(
            File.Exists(Path.Combine(reactorOutput,
                "When_posting_a_message_via_the_messaging_gateway_should_be_received.cs")),
            "ungated template must still be generated — otherwise the skip assertions prove nothing");

        Assert.False(
            File.Exists(Path.Combine(reactorOutput,
                "When_confirming_posting_a_message_should_receive_publish_confirmation.cs")),
            "confirming_posting template must remain gated by HasSupportToPublishConfirmation");

        Assert.False(
            File.Exists(Path.Combine(reactorOutput,
                "When_posting_a_message_but_no_broker_created_should_throw_exception.cs")),
            "no_broker_created template must remain gated by HasSupportToValidateBrokerExistence");

        Assert.False(
            File.Exists(Path.Combine(reactorOutput,
                "When_infrastructure_missing_and_assume_channel_should_throw_exception.cs")),
            "assume_channel template must remain gated by HasSupportToValidateInfrastructure");

        Assert.False(
            File.Exists(Path.Combine(reactorOutput,
                "When_infrastructure_missing_and_validate_channel_should_throw_exception.cs")),
            "validate_channel template must remain gated by HasSupportToValidateInfrastructure");
    }

    /// <summary>
    /// HasSupportToDetectMissingInfrastructureOnAssume is deliberately narrower than
    /// HasSupportToValidateInfrastructure: it skips assume_channel alone and leaves validate_channel
    /// generated, as Kafka's KIP-848 consumer needs. HasSupportToValidateInfrastructure keeps its
    /// default of true.
    /// </summary>
    [Fact]
    public async Task When_assume_detection_is_unsupported_should_skip_assume_channel_but_still_emit_validate_channel()
    {
        // Arrange
        var configuration = new TestConfiguration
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
                HasSupportToDetectMissingInfrastructureOnAssume = false,
            }
        };
        var generator = new Generators.MessagingGatewayGenerator(_logger);
        var reactorOutput = Path.Combine(_testDirectory, "MessagingGateway", "Test", "Generated", "Reactor");

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        Assert.False(
            File.Exists(Path.Combine(reactorOutput,
                "When_infrastructure_missing_and_assume_channel_should_throw_exception.cs")),
            "assume_channel must be skipped when the transport cannot detect missing infrastructure " +
            "under OnMissingChannel.Assume");

        Assert.True(
            File.Exists(Path.Combine(reactorOutput,
                "When_infrastructure_missing_and_validate_channel_should_throw_exception.cs")),
            "validate_channel must still be generated — the narrow gate must not suppress the " +
            "explicit-validate test the way HasSupportToValidateInfrastructure does");
    }

    /// <summary>
    /// Reintroducing gating by substring would silently gate off a canonical template whose name
    /// contains "requeuing" and "with_delay", as the real requeue-with-delay template does (ADR 0066).
    /// This plants such a template and proves it is emitted.
    /// </summary>
    [Fact]
    public async Task When_a_canonical_template_name_contains_legacy_substrings_should_still_be_generated()
    {
        // Arrange
        var plantedTemplate = Path.Combine(
            AppContext.BaseDirectory, "Templates", "MessagingGateway", "Reactor",
            "When_requeuing_a_canonical_message_with_delay_should_confirm_redelivery.cs.liquid");
        File.WriteAllText(plantedTemplate, "// canonical template placeholder");

        var configuration = new TestConfiguration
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
                HasSupportToPublishConfirmation = false,
                HasSupportToValidateBrokerExistence = false,
                HasSupportToValidateInfrastructure = false,
            }
        };
        var generator = new Generators.MessagingGatewayGenerator(_logger);
        var reactorOutput = Path.Combine(_testDirectory, "MessagingGateway", "Test", "Generated", "Reactor");

        try
        {
            // Act
            await generator.GenerateAsync(configuration);

            // Assert
            Assert.True(
                File.Exists(Path.Combine(reactorOutput,
                    "When_requeuing_a_canonical_message_with_delay_should_confirm_redelivery.cs")),
                "Canonical template containing 'requeuing' and 'with_delay' must not be gated — " +
                "substring matching must never determine gate applicability");
        }
        finally
        {
            File.Delete(plantedTemplate);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, true);
        }
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static string? FindRepoRoot(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            var marker = Path.Combine(dir.FullName, "tests", "Paramore.Brighter.Kafka.Tests");
            if (Directory.Exists(marker))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
