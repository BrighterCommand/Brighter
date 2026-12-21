#nullable enable

using System;
using System.IO;
using System.Linq;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// Canary for <see cref="DeadLetterPollContractAudit"/>, run against a synthetic tree.
/// </summary>
/// <remarks>
/// <para>
/// One test proves the scan reports a helper that retries internally, the other that it stays quiet
/// on one that does not: a scan that reported everything, or nothing, would pass only one of them.
/// The compliant helper's doc comment mentions a <c>while</c> loop and <c>Task.Delay</c>, so a scan
/// that read comments as code would report it.
/// </para>
/// <para>
/// The repository-facing test is <see cref="RealTreePollContractTests"/>.
/// </para>
/// </remarks>
public class DeadLetterPollContractAuditTests : IDisposable
{
    private readonly string _testDirectory;

    public DeadLetterPollContractAuditTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), $"PollContractTests_{Guid.NewGuid()}");
        Directory.CreateDirectory(_testDirectory);
    }

    [Test]
    public async Task When_a_provider_helper_retries_internally_should_fail_audit()
    {
        // Arrange
        WriteProvider("Pollster", """
            public class PollsterMessageGatewayProvider
            {
                public Message GetMessageFromDeadLetterQueue(Subscription subscription)
                {
                    for (var i = 0; i < 10; i++)
                    {
                        var messages = _consumer.Receive(TimeSpan.FromSeconds(5));
                        var message = messages.First();
                        if (message.Header.MessageType != MessageType.MT_NONE)
                        {
                            return message;
                        }
                        Thread.Sleep(1000);
                    }

                    return new Message();
                }
            }
            """);

        // Act
        var result = DeadLetterPollContractAudit.Audit(_testDirectory);

        // Assert
        await Assert.That(result.HelpersScanned).IsEqualTo(1);
        await Assert.That(System.Linq.Enumerable.Any(result.Violations, v => v.Kind == "InternalRetryLoop")).IsTrue();
        await Assert.That(System.Linq.Enumerable.Any(result.Violations, v => v.Kind == "InternalPollBackoff")).IsTrue();
        foreach (var v in result.Violations)
            await Assert.That(v.Helper).IsEqualTo("GetMessageFromDeadLetterQueue");
    }

    [Test]
    public async Task When_a_provider_helper_makes_a_single_bounded_receive_should_pass_audit()
    {
        // Arrange
        WriteProvider("SingleShot", """
            public class SingleShotMessageGatewayProvider
            {
                /// <summary>One bounded receive; the caller's while loop owns the retry and the
                /// Task.Delay between attempts.</summary>
                public async Task<Message> GetMessageFromInvalidChannelAsync(Subscription subscription)
                {
                    var messages = await _consumer.ReceiveAsync(TimeSpan.FromSeconds(5));
                    var message = messages.First();
                    if (message.Header.MessageType != MessageType.MT_NONE)
                    {
                        await _consumer.AcknowledgeAsync(message);
                    }

                    return message;
                }
            }
            """);

        // Act
        var result = DeadLetterPollContractAudit.Audit(_testDirectory);

        // Assert
        await Assert.That(result.HelpersScanned).IsEqualTo(1);
        await Assert.That(result.Violations.Count == 0).IsTrue().Because("a single bounded receive is the shape the contract asks for, but the audit reported: "
            + string.Join("; ", result.Violations.Select(v => $"{v.Kind} — {v.Detail}")));
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private void WriteProvider(string name, string source)
    {
        var directory = Path.Combine(_testDirectory, "tests", $"Fake.{name}.Tests", "MessagingGateway");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, $"{name}MessageGatewayProvider.cs"), source);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }
}
