using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Paramore.Brighter.Test.Generator.Tests.Cleanup;

/// <summary>
/// Gate test for the ADR 0066 "Step C" cleanup: the legacy gated templates are gone from the
/// Reactor and Proactor folders, no generated copy of them remains in any test project's
/// <c>Generated/</c> tree at any depth, and no template that purports to exercise delayed requeue
/// calls Requeue/RequeueAsync without a TimeSpan.
/// </summary>
public class WhenLegacyTemplatesDeletedShouldLeaveNoTemplateOrGeneratedCopy
{
    // A closed list matched exactly: a glob like *with_delay* would also match the canonical
    // requeue-with-delay template (ADR 0066 substring-matching hazard). The budget-exhaustion
    // template is deliberately absent: it has returned as a canonical behaviour, so asserting its
    // absence would assert the coverage gap rather than the cleanup.
    private static readonly string[] LEGACY_TEMPLATE_NAMES =
    [
        "When_reading_a_delayed_message_via_the_messaging_gateway_should_delay_delivery",
        "When_requeuing_a_failed_message_should_receive_message_again",
        "When_requeuing_a_failed_message_with_delay_should_receive_message_again",
    ];

    // The plain-requeue and zero-delay templates legitimately call Requeue without a delay, and
    // neither name contains these substrings.
    private static readonly string[] DELAYED_REQUEUE_NAME_INDICATORS =
    [
        "with_delay",
        "delayed_message",
    ];

    private readonly string _repoRoot;
    private readonly string _templateRoot;
    private readonly string _testsRoot;

    public WhenLegacyTemplatesDeletedShouldLeaveNoTemplateOrGeneratedCopy()
    {
        _repoRoot = FindRepoRoot(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException(
                "Could not locate repo root from AppContext.BaseDirectory. " +
                "Expected to walk up and find 'tests/Paramore.Brighter.Kafka.Tests'.");

        _templateRoot = Path.Combine(
            _repoRoot, "tools", "Paramore.Brighter.Test.Generator",
            "Templates", "MessagingGateway");

        _testsRoot = Path.Combine(_repoRoot, "tests");
    }

    [Fact]
    public void When_legacy_templates_deleted_should_not_find_legacy_template_files_under_reactor_or_proactor()
    {
        var reactorDir = Path.Combine(_templateRoot, "Reactor");
        var proactorDir = Path.Combine(_templateRoot, "Proactor");
        var found = new System.Collections.Generic.List<string>();

        foreach (var name in LEGACY_TEMPLATE_NAMES)
        {
            var reactorPath = Path.Combine(reactorDir, $"{name}.cs.liquid");
            var proactorPath = Path.Combine(proactorDir, $"{name}.cs.liquid");

            if (File.Exists(reactorPath))
                found.Add(reactorPath);
            if (File.Exists(proactorPath))
                found.Add(proactorPath);
        }

        Assert.True(found.Count == 0,
            $"Legacy template files still present — delete them (ADR 0066 Step C):\n" +
            string.Join("\n", found.Select(f => $"  {f}")));
    }

    [Fact]
    public void When_legacy_templates_deleted_should_not_find_generated_copies_under_any_test_project()
    {
        var found = new System.Collections.Generic.List<string>();

        foreach (var testProject in Directory.EnumerateDirectories(_testsRoot, "Paramore.Brighter.*.Tests"))
        {
            foreach (var generatedDir in Directory.EnumerateDirectories(
                         testProject, "Generated", SearchOption.AllDirectories))
            {
                foreach (var name in LEGACY_TEMPLATE_NAMES)
                {
                    found.AddRange(Directory.EnumerateFiles(
                        generatedDir, $"{name}.cs", SearchOption.AllDirectories));
                }
            }
        }

        Assert.True(found.Count == 0,
            $"Generated copies of legacy templates still present — manually delete them " +
            $"(ADR 0066 Step C; the generator never deletes stale files):\n" +
            string.Join("\n", found.Select(f => $"  {f}")));
    }

    [Fact]
    public void When_legacy_templates_deleted_every_delayed_requeue_template_should_pass_non_null_timespan()
    {
        var violations = new System.Collections.Generic.List<string>();
        var allTemplates = Directory.EnumerateFiles(
            _templateRoot, "*.cs.liquid", SearchOption.AllDirectories).ToList();

        foreach (var templatePath in allTemplates)
        {
            var baseName = Path.GetFileNameWithoutExtension(
                Path.GetFileNameWithoutExtension(templatePath));

            if (!NameImpliesDelayedRequeue(baseName))
                continue;

            if (CallsRequeueWithoutTimeSpan(File.ReadAllText(templatePath)))
            {
                violations.Add(
                    $"  {templatePath}\n    → calls Requeue/RequeueAsync without a non-null TimeSpan (AC-12)");
            }
        }

        Assert.True(violations.Count == 0,
            $"Messaging-gateway template(s) that purport to exercise delayed requeue call " +
            $"Requeue/RequeueAsync without a non-null TimeSpan:\n" +
            string.Join("\n", violations));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static bool NameImpliesDelayedRequeue(string baseName) =>
        DELAYED_REQUEUE_NAME_INDICATORS
            .Any(indicator => baseName.Contains(indicator, StringComparison.OrdinalIgnoreCase));

    // File-level content, not individual call sites: a file that calls Requeue and mentions TimeSpan conforms.
    private static bool CallsRequeueWithoutTimeSpan(string content) =>
        (content.Contains("Requeue(") || content.Contains("RequeueAsync(")) && !content.Contains("TimeSpan");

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
