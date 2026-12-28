using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Paramore.Brighter.Test.Generator.Configuration;


namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Verifies that the generator reads the conformance ledger and emits a Deferred Skip on a
/// canonical test only when the ledger cell is not yet Pass/Fixed. Legacy templates are never
/// given a Skip by the ledger mechanism. Against the real ledger, the expected Skip is read from that
/// ledger too, so the fact holds as the rollout proves behaviours.
/// </summary>
public class WhenLedgerMarksACellShouldEmitSkipOnlyWhenNotProven : IDisposable
{
    // Maps to FR_COLUMN in the generator's canonical map.
    private const string CANONICAL_TEMPLATE_NAME =
        "When_requeuing_a_failed_message_should_be_redelivered";

    private const string LEDGER_KEY = "TestTransport / TestConfig";

    private const string FR_COLUMN = "FR-22";

    private const string NON_CANONICAL_TEMPLATE_NAME = "When_non_canonical_template_should_not_get_skip";

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;
    private readonly string _canonicalTemplatePath;
    private readonly string? _canonicalTemplateOriginalContent;
    private readonly string _nonCanonicalTemplatePath;

    public WhenLedgerMarksACellShouldEmitSkipOnlyWhenNotProven()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"LedgerSkipTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();

        var reactorTemplatesDir = Path.Combine(
            AppContext.BaseDirectory, "Templates", "MessagingGateway", "Reactor");

        _canonicalTemplatePath = Path.Combine(
            reactorTemplatesDir, $"{CANONICAL_TEMPLATE_NAME}.cs.liquid");
        _canonicalTemplateOriginalContent = File.Exists(_canonicalTemplatePath)
            ? File.ReadAllText(_canonicalTemplatePath)
            : null;
        File.WriteAllText(_canonicalTemplatePath,
            "[Test]\n{% if Skip != empty %}[Skip(\"{{ Skip }}\")]{% endif %}\n" +
            $"public void {CANONICAL_TEMPLATE_NAME}() {{ }}\n");

        _nonCanonicalTemplatePath = Path.Combine(
            reactorTemplatesDir, $"{NON_CANONICAL_TEMPLATE_NAME}.cs.liquid");
        File.WriteAllText(_nonCanonicalTemplatePath,
            "[Test]\n{% if Skip != empty %}[Skip(\"{{ Skip }}\")]{% endif %}\n" +
            $"public void {NON_CANONICAL_TEMPLATE_NAME}() {{ }}\n");
    }

    [Test]
    public async Task When_ledger_cell_is_pass_should_not_emit_skip()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Pass"
            });

        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        await Assert.That(generatedContent).DoesNotContain("Skip");
    }

    [Test]
    public async Task When_ledger_cell_is_fixed_should_not_emit_skip()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Fixed (#PR42)"
            });

        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        await Assert.That(generatedContent).DoesNotContain("Skip");
    }

    [Test]
    public async Task When_ledger_cell_is_unknown_should_emit_skip_with_placeholder_number()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Unknown"
            });

        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        await Assert.That(generatedContent).Contains("Skip(\"Deferred: #NNNN");
        await Assert.That(generatedContent).Contains("(maintainer sign-off)");
    }

    [Test]
    public async Task When_ledger_cell_is_deferred_should_emit_skip_with_real_issue_number()
    {
        // Arrange
        const string REAL_ISSUE_NUMBER = "1234";
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = $"Deferred -> #{REAL_ISSUE_NUMBER} (sign-off: @iancooper)"
            });

        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        await Assert.That(generatedContent).Contains($"Skip(\"Deferred: #{REAL_ISSUE_NUMBER}");
        await Assert.That(generatedContent).DoesNotContain("#NNNN");
    }

    [Test]
    public async Task When_template_is_not_canonical_should_not_emit_skip_regardless_of_ledger()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Deferred -> #9999 (sign-off: @iancooper)"
            });

        var configuration = BuildConfiguration();
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var nonCanonicalOutput = Path.Combine(
            _testDirectory, "MessagingGateway", "Test", "Generated", "Reactor",
            $"{NON_CANONICAL_TEMPLATE_NAME}.cs");
        await Assert.That(File.Exists(nonCanonicalOutput)).IsTrue().Because("Non-canonical template must still be generated");
        var nonCanonicalContent = await File.ReadAllTextAsync(nonCanonicalOutput);
        await Assert.That(nonCanonicalContent).DoesNotContain("Skip");
    }

    [Test]
    public async Task When_no_ledger_key_is_set_should_not_emit_skip()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Unknown"
            });

        var configuration = BuildConfiguration(ledgerKey: null);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        await Assert.That(generatedContent).DoesNotContain("Skip");
    }

    [Test]
    public async Task When_ledger_is_loaded_from_repo_root_it_matches_an_independently_parsed_ledger()
    {
        // Arrange
        const string REAL_LEDGER_ROW = "Redis / RedisMessagingGateway";
        const string FR22_BEHAVIOUR = "canonical plain requeue"; // generator's label for FR-22

        var ledgerPath = ConformanceLedger.FindLedgerPath(AppContext.BaseDirectory);
        await Assert.That(ledgerPath).IsNotNull();
        var expectedSkip = new ConformanceLedger(ledgerPath!)
            .GetSkip(REAL_LEDGER_ROW, FR_COLUMN, FR22_BEHAVIOUR);

        var configuration = BuildConfiguration(ledgerKey: REAL_LEDGER_ROW);
        var generator = new Generators.MessagingGatewayGenerator(_logger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var generatedContent = await ReadGeneratedCanonicalFile(configuration);
        if (expectedSkip.Length == 0)
            await Assert.That(generatedContent).DoesNotContain("Skip(\"Deferred:");
        else
            await Assert.That(generatedContent).Contains(expectedSkip);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private TestConfiguration BuildConfiguration(string? ledgerKey = LEDGER_KEY) =>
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
                LedgerKey = ledgerKey,
            }
        };

    private async Task<string> ReadGeneratedCanonicalFile(TestConfiguration configuration)
    {
        var outputPath = Path.Combine(
            _testDirectory, "MessagingGateway", "Test", "Generated", "Reactor",
            $"{CANONICAL_TEMPLATE_NAME}.cs");
        await Assert.That(File.Exists(outputPath)).IsTrue().Because($"Generated file not found at {outputPath}");
        return await File.ReadAllTextAsync(outputPath);
    }

    // The constructor overwrote a real template in the build output with a stub; later tests generate from it.
    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);

        if (_canonicalTemplateOriginalContent != null)
            File.WriteAllText(_canonicalTemplatePath, _canonicalTemplateOriginalContent);
        else if (File.Exists(_canonicalTemplatePath))
            File.Delete(_canonicalTemplatePath);

        if (File.Exists(_nonCanonicalTemplatePath))
            File.Delete(_nonCanonicalTemplatePath);
    }
}
