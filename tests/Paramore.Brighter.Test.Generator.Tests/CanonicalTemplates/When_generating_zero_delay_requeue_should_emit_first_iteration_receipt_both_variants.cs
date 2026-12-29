using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.CanonicalTemplateSetup;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.GeneratedPollLoops;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Pins the zero-delay requeue templates, both variants: Requeue with TimeSpan.Zero returns true, and the
/// message is polled for with no before-delay absence check and arrives within 5 s, timed from Requeue
/// returning; the Skip is supplied by the ledger. See ADR 0066, Conventions the canonical templates follow.
/// </summary>
public class WhenGeneratingZeroDelayRequeueShouldEmitFirstIterationReceiptBothVariants : IDisposable
{
    private const string TEMPLATE_NAME =
        "When_requeuing_a_failed_message_with_zero_delay_should_redeliver_immediately";

    private const string LEDGER_KEY = "Kafka / Classic";
    private const string FR_COLUMN = "FR-15";

    private const string STOPWATCH_START = "Stopwatch.StartNew()";
    private const string REACTOR_ZERO_DELAY_REQUEUE_CALL = "Requeue(received, TimeSpan.Zero)";
    private const string PROACTOR_ZERO_DELAY_REQUEUE_CALL = "RequeueAsync(received, TimeSpan.Zero)";

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;

    public WhenGeneratingZeroDelayRequeueShouldEmitFirstIterationReceiptBothVariants()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"ZeroDelayRequeueTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_zero_delay_requeue_file_should_exist_with_correct_name(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var path = OutputPath(_testDirectory, variant, TEMPLATE_NAME);
        await Assert.That(File.Exists(path)).IsTrue().Because($"{variant} canonical zero-delay-requeue file not found at {path}");
    }

    [Test]
    [Arguments(REACTOR, "Requeue(")]
    [Arguments(PROACTOR, "RequeueAsync(")]
    public async Task When_generating_zero_delay_requeue_should_call_requeue_with_timespanzero(
        string variant, string requeueCall)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("TimeSpan.Zero");
        await Assert.That(content).Contains(requeueCall);
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_zero_delay_requeue_should_assert_requeue_returns_true(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("Assert.That(");
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_zero_delay_requeue_should_use_bounded_retry_loop(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        var pollLoops = GeneratedPollLoops.In(content);
        await Assert.That(pollLoops).IsNotEmpty();
        foreach (var loop in pollLoops)
            await Assert.That(loop).IsEqualTo(ChannelArrival);
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_zero_delay_requeue_should_assert_elapsed_under_five_seconds(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("TimeSpan.FromSeconds(5)");
    }

    [Test]
    [Arguments(REACTOR, REACTOR_ZERO_DELAY_REQUEUE_CALL)]
    [Arguments(PROACTOR, PROACTOR_ZERO_DELAY_REQUEUE_CALL)]
    public async Task When_generating_zero_delay_requeue_should_start_the_stopwatch_after_requeue_returns(
        string variant, string zeroDelayRequeueCall)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        var requeueIndex = content.IndexOf(zeroDelayRequeueCall, StringComparison.Ordinal);
        var stopwatchIndex = content.IndexOf(STOPWATCH_START, StringComparison.Ordinal);

        await Assert.That(requeueIndex >= 0).IsTrue().Because($"Expected the generated {variant} file to call {zeroDelayRequeueCall}");
        await Assert.That(stopwatchIndex >= 0).IsTrue().Because($"Expected the generated {variant} file to start a {STOPWATCH_START}");
        await Assert.That(requeueIndex < stopwatchIndex).IsTrue().Because($"Expected {STOPWATCH_START} to appear AFTER {zeroDelayRequeueCall}, so the requeue "
            + $"call's own duration is excluded from the elapsed window; found the stopwatch at {stopwatchIndex} "
            + $"and the requeue at {requeueIndex}.");
    }

    [Test]
    public async Task When_generating_zero_delay_requeue_reactor_should_not_have_negative_arm_before_loop()
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, REACTOR, TEMPLATE_NAME));
        await Assert.That(content).DoesNotContain("IsEqualTo(MessageType.MT_NONE");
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
                [(LEDGER_KEY, FR_COLUMN)] = "Deferred -> #9876 (sign-off: @iancooper)"
            });
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, REACTOR, TEMPLATE_NAME));
        await Assert.That(content).Contains("Skip(\"Deferred: #9876");
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }
}
