using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.CanonicalTemplateSetup;
using static Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates.GeneratedPollLoops;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// Pins the requeue-with-delay templates, both variants: Requeue/RequeueAsync with a 5 s delay returns true,
/// a single receive before the delay sees nothing, a bounded poll after it, no scheduler or broker
/// mechanism, and a Skip supplied by the ledger.
/// </summary>
public class WhenGeneratingRequeueWithDelayShouldEmitBeforeAndAfterArmsBothVariants : IDisposable
{
    private const string TEMPLATE_NAME =
        "When_requeuing_a_failed_message_with_delay_should_redeliver_after_delay";

    private const string LEDGER_KEY = "Kafka / Classic";
    private const string FR_COLUMN = "FR-2";

    private readonly string _testDirectory;
    private readonly ILogger<Generators.MessagingGatewayGenerator> _logger;

    public WhenGeneratingRequeueWithDelayShouldEmitBeforeAndAfterArmsBothVariants()
    {
        _testDirectory = Path.Combine(
            Path.GetTempPath(),
            $"RequeueWithDelayTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);

        var factory = LoggerFactory.Create(builder => builder.AddConsole());
        _logger = factory.CreateLogger<Generators.MessagingGatewayGenerator>();
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_requeue_with_delay_file_should_exist_with_correct_name(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var path = OutputPath(_testDirectory, variant, TEMPLATE_NAME);
        await Assert.That(File.Exists(path)).IsTrue().Because($"{variant} canonical requeue-with-delay file not found at {path}");
    }

    [Test]
    [Arguments(REACTOR, "Requeue(")]
    [Arguments(PROACTOR, "RequeueAsync(")]
    public async Task When_generating_requeue_with_delay_should_pass_positive_timespan_to_requeue(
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
        await Assert.That(content).Contains("TimeSpan.FromSeconds(5)");
        await Assert.That(content).Contains(requeueCall);
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_requeue_with_delay_should_assert_requeue_returns_true(string variant)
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
    [Arguments(REACTOR, "Receive(")]
    [Arguments(PROACTOR, "ReceiveAsync(")]
    public async Task When_generating_requeue_with_delay_should_emit_single_before_delay_receive(
        string variant, string receiveCall)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).Contains("MT_NONE");
        await Assert.That(content).Contains(receiveCall);
    }

    [Test]
    [Arguments(REACTOR)]
    [Arguments(PROACTOR)]
    public async Task When_generating_requeue_with_delay_should_use_bounded_retry_loop_for_after_arm(string variant)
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
    public async Task When_generating_requeue_with_delay_should_not_reference_scheduler_or_mechanism(string variant)
    {
        // Arrange
        var ledger = PassLedger(LEDGER_KEY, FR_COLUMN);
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, variant, TEMPLATE_NAME));
        await Assert.That(content).DoesNotContain("scheduler");
        await Assert.That(content).DoesNotContain("RedrivePolicy");
        await Assert.That(content).DoesNotContain("ModifyAckDeadline");
        await Assert.That(content).DoesNotContain("ChangeInvisibleDuration");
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
        await Assert.That(content).DoesNotContain("Skip =");
    }

    [Test]
    public async Task When_ledger_is_deferred_reactor_should_emit_skip_on_fact()
    {
        // Arrange
        var ledger = new InMemoryConformanceLedger(
            new Dictionary<(string, string), string>
            {
                [(LEDGER_KEY, FR_COLUMN)] = "Deferred -> #4567 (sign-off: @iancooper)"
            });
        var configuration = BuildConfiguration(_testDirectory, LEDGER_KEY);
        var generator = new Generators.MessagingGatewayGenerator(_logger, ledger);

        // Act
        await generator.GenerateAsync(configuration);

        // Assert
        var content = await File.ReadAllTextAsync(OutputPath(_testDirectory, REACTOR, TEMPLATE_NAME));
        await Assert.That(content).Contains("Skip(\"Deferred: #4567");
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
            Directory.Delete(_testDirectory, true);
    }
}
