using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Paramore.Brighter.Test.Generator;

namespace Paramore.Brighter.Test.Generator.Tests.CanonicalTemplates;

/// <summary>
/// After a full regeneration, every wired configuration's Generated/Reactor and Generated/Proactor directories
/// hold the whole canonical suite, and each canonical test carries the Deferred Skip exactly when its ledger
/// cell is not yet Pass or Fixed. The expectation is read from the same ledger the generator reads. Whether
/// the generated tests compile or pass is for the solution build and the brokers. See ADR 0067, How master
/// stays green.
/// </summary>
public class GeneratingEverywhereShouldEmitSkippedCanonicalSuiteTests
{
    private readonly string _repoRoot;
    private readonly IReadOnlyList<string> _reactorGeneratedDirs;
    private readonly IReadOnlyList<string> _proactorGeneratedDirs;

    public GeneratingEverywhereShouldEmitSkippedCanonicalSuiteTests()
    {
        _repoRoot = TestRepository.FindRepoRoot();

        var testsRoot = Path.Combine(_repoRoot, "tests");

        _reactorGeneratedDirs = FindGeneratedVariantDirs(testsRoot, "Reactor");
        _proactorGeneratedDirs = FindGeneratedVariantDirs(testsRoot, "Proactor");
    }

    [Test]
    public async Task When_generating_everywhere_should_find_all_wired_configurations()
    {
        // Assert
        await Assert.That(_reactorGeneratedDirs.Count).IsEqualTo(TestRepository.EXPECTED_WIRED_CONFIGURATION_COUNT);
        await Assert.That(_proactorGeneratedDirs.Count).IsEqualTo(TestRepository.EXPECTED_WIRED_CONFIGURATION_COUNT);
    }

    [Test]
    public async Task When_generating_everywhere_all_wired_reactor_directories_should_contain_canonical_suite()
    {
        // Assert
        var missing = CanonicalSuitePresence.FindMissingCanonicalFiles(_reactorGeneratedDirs, "Reactor");

        await Assert.That(missing.Count == 0).IsTrue().Because($"Canonical Reactor files absent after regeneration — run ./generate-test.sh and rebuild:\n" +
            string.Join("\n", missing));
    }

    [Test]
    public async Task When_generating_everywhere_all_wired_proactor_directories_should_contain_canonical_suite()
    {
        // Assert
        var missing = CanonicalSuitePresence.FindMissingCanonicalFiles(_proactorGeneratedDirs, "Proactor");

        await Assert.That(missing.Count == 0).IsTrue().Because($"Canonical Proactor files absent after regeneration — run ./generate-test.sh and rebuild:\n" +
            string.Join("\n", missing));
    }

    [Test]
    public async Task When_generating_everywhere_all_canonical_reactor_tests_should_match_ledger_skip()
    {
        await AssertCanonicalSkipMatchesLedger(_reactorGeneratedDirs, "Reactor");
    }

    [Test]
    public async Task When_generating_everywhere_all_canonical_proactor_tests_should_match_ledger_skip()
    {
        await AssertCanonicalSkipMatchesLedger(_proactorGeneratedDirs, "Proactor");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static async Task AssertCanonicalSkipMatchesLedger(
        IReadOnlyList<string> variantDirs, string variant)
    {
        var ledger = LoadRealLedger();
        var violations = new List<string>();

        foreach (var dir in variantDirs)
        {
            var ledgerKey = LedgerKeyForGeneratedDir(dir);

            foreach (var (templateName, frColumn) in CanonicalBehaviours.TEMPLATE_FR_COLUMNS)
            {
                var filePath = Path.Combine(dir, $"{templateName}.cs");
                if (!File.Exists(filePath))
                    continue;

                var expectSkip = ledger.GetSkip(ledgerKey, frColumn, templateName).Length > 0;
                var hasSkip = File.ReadAllText(filePath).Contains("Skip(\"Deferred:");

                if (expectSkip && !hasSkip)
                    violations.Add(
                        $"  {variant} missing Skip (ledger '{ledgerKey}' / {frColumn} is not Pass/Fixed): {filePath}");
                else if (!expectSkip && hasSkip)
                    violations.Add(
                        $"  {variant} unexpected Skip (ledger '{ledgerKey}' / {frColumn} is Pass/Fixed): {filePath}");
            }
        }

        await Assert.That(violations.Count == 0).IsTrue().Because($"Canonical {variant} tests' Skip state disagrees with the conformance ledger:\n" +
            string.Join("\n", violations));
    }

    private static Paramore.Brighter.Test.Generator.ConformanceLedger LoadRealLedger()
    {
        var ledgerPath =
            Paramore.Brighter.Test.Generator.ConformanceLedger.FindLedgerPath(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException(
                "Could not locate the conformance ledger from AppContext.BaseDirectory.");
        return new Paramore.Brighter.Test.Generator.ConformanceLedger(ledgerPath);
    }

    // variantDir is <project>/MessagingGateway[/<Config>]/Generated/<variant>; read the row key from the
    // owning project's test-configuration.json, in its single- or multi-configuration shape.
    private static string LedgerKeyForGeneratedDir(string variantDir)
    {
        var generatedDir = Directory.GetParent(variantDir)!.FullName;
        var configOrGatewayDir = Directory.GetParent(generatedDir)!.FullName;
        var configName = Path.GetFileName(configOrGatewayDir);

        var isSingleConfig = string.Equals(configName, "MessagingGateway", StringComparison.Ordinal);

        var projectDir = FindProjectDir(configOrGatewayDir)
            ?? throw new InvalidOperationException(
                $"Could not find test-configuration.json above {variantDir}");

        using var json = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(projectDir, "test-configuration.json")));
        var gateway = isSingleConfig
            ? json.RootElement.GetProperty("MessagingGateway")
            : json.RootElement.GetProperty("MessagingGateways").GetProperty(configName);

        return gateway.GetProperty("LedgerKey").GetString()
            ?? throw new InvalidOperationException(
                $"test-configuration.json for {projectDir} ({configName}) has no LedgerKey.");
    }

    private static string? FindProjectDir(string startDir)
    {
        var dir = new DirectoryInfo(startDir);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "test-configuration.json")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    private static IReadOnlyList<string> FindGeneratedVariantDirs(string testsRoot, string variant)
    {
        var results = new List<string>();

        foreach (var testProject in Directory.EnumerateDirectories(testsRoot, "Paramore.Brighter.*.Tests"))
        {
            var gatewayRoot = Path.Combine(testProject, "MessagingGateway");
            if (!Directory.Exists(gatewayRoot))
                continue;

            foreach (var generatedDir in Directory.EnumerateDirectories(
                         gatewayRoot, "Generated", SearchOption.AllDirectories))
            {
                var variantDir = Path.Combine(generatedDir, variant);
                if (Directory.Exists(variantDir))
                    results.Add(variantDir);
            }
        }

        return results.OrderBy(d => d).ToList();
    }
}
