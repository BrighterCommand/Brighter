using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Paramore.Brighter.Test.Generator;
using Paramore.Brighter.Test.Generator.Configuration;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// A single violation found during the two-direction ledger–Skip cross-check.
/// </summary>
/// <param name="Kind">
/// <c>"SkipWithoutLedgerRow"</c> — a Skip issue number has no matching Deferred ledger cell; or
/// <c>"LedgerMissingField"</c> — a Deferred ledger cell is missing its issue link or sign-off.
/// </param>
/// <param name="Detail">Human-readable description of the specific violation.</param>
public sealed record LedgerCrossCheckViolation(string Kind, string Detail);

/// <summary>
/// The aggregate result of a ledger–Skip cross-check run.
/// </summary>
/// <param name="LedgerDataRowsFound">Total matrix data rows parsed from the conformance ledger.</param>
/// <param name="DeferredCellsFound">Ledger cells whose trimmed value starts with "Deferred".</param>
/// <param name="DistinctSkipIssueNumbers">
/// Distinct issue numbers found in in-tree <c>Deferred: #&lt;n&gt;</c> Skip markers.
/// </param>
/// <param name="Violations">All violations found across both cross-check directions.</param>
public sealed record CrossCheckResult(
    int LedgerDataRowsFound,
    int DeferredCellsFound,
    int DistinctSkipIssueNumbers,
    IReadOnlyList<LedgerCrossCheckViolation> Violations);

/// <summary>
/// A generated test whose Skip disagrees with its own (LedgerKey × FR column) ledger cell.
/// </summary>
/// <param name="FilePath">The generated test file.</param>
/// <param name="LedgerKey">The configuration row the file belongs to, e.g. "AWS / SqsFifo".</param>
/// <param name="FrColumn">The conformance-ledger behaviour column the file is judged against,
/// e.g. "FR-16", the Nack-redelivers behaviour.</param>
/// <param name="ExpectedSkip">What the generator would emit for that cell ("" means no Skip).</param>
/// <param name="ActualSkip">What the file actually carries ("" means no Skip).</param>
public sealed record CellAgreementViolation(
    string FilePath,
    string LedgerKey,
    string FrColumn,
    string ExpectedSkip,
    string ActualSkip);

/// <summary>
/// The aggregate result of a cell-agreement run.
/// </summary>
/// <param name="LedgerKeysResolved">Configurations whose Generated directory was found on disk.</param>
/// <param name="FilesChecked">Canonical generated test files compared against a ledger cell.</param>
/// <param name="ExpectedSkipCount">Files whose cell required a Skip (Deferred).</param>
/// <param name="ExpectedNoSkipCount">Files whose cell required no Skip (Pass/Fixed).</param>
/// <param name="Violations">Every file that disagreed with its cell.</param>
public sealed record CellAgreementResult(
    int LedgerKeysResolved,
    int FilesChecked,
    int ExpectedSkipCount,
    int ExpectedNoSkipCount,
    IReadOnlyList<CellAgreementViolation> Violations);

/// <summary>
/// The aggregate result of a ledger-resolution run.
/// </summary>
/// <param name="ConfigurationsResolved">Declared LedgerKeys that found a row in the ledger.</param>
/// <param name="CellsChecked">Canonical (LedgerKey x FR column) cells read and understood.</param>
/// <param name="Violations">Every configuration whose ledger lookup would fail open.</param>
public sealed record LedgerResolutionResult(
    int ConfigurationsResolved,
    int CellsChecked,
    IReadOnlyList<LedgerCrossCheckViolation> Violations);

/// <summary>
/// Read-only, network-free cross-check audit between in-tree Deferred Skip markers and the
/// conformance ledger (ADR 0067).
///
/// Two directions are enforced:
/// <list type="number">
///   <item><description>
///     <b>Skip → Ledger</b> — every distinct issue number in a generated/template
///     <c>Skip = "Deferred: #&lt;n&gt; …"</c> must appear in at least one ledger cell as
///     <c>Deferred -&gt; #&lt;n&gt;</c>. A Skip whose number has no such cell is a violation.
///   </description></item>
///   <item><description>
///     <b>Ledger → Trail</b> — every ledger cell whose value starts with "Deferred" must carry
///     both a real issue link (<c>#&lt;digits&gt;</c>) and a sign-off token
///     (<c>sign-off: @&lt;handle&gt;</c>) naming an accountable maintainer. A Deferred cell missing
///     either is a violation, and so is one whose handle is a placeholder (<c>@maintainer</c>,
///     <c>@m</c>) - that has the shape of a sign-off while naming nobody.
///   </description></item>
/// </list>
///
/// The build deliberately does <em>not</em> query the live issue tracker — issue-open state and
/// sign-off provenance are the maintainer-review gate's responsibility (ADR 0067,
/// <em>Implementation Approach</em> step 7). The artifacts scanned are those
/// <see cref="GatewaySkipConventionAudit.EnumerateGatewayArtifacts"/> yields.
/// </summary>
public static class LedgerSkipCrossCheckAudit
{
    private static readonly Regex ISSUE_LINK_PATTERN =
        new(@"#(\d+)", RegexOptions.Compiled);

    // sign-off: @<handle> — required in every Deferred ledger cell, and the handle must name a
    // person. GitHub's own shape: 2-39 chars of alphanumerics and single inner hyphens. Two chars
    // is the floor rather than GitHub's one, because a single letter is an abbreviation in practice
    // and never an identification.
    private static readonly Regex SIGN_OFF_PATTERN =
        new(@"sign-off:\s*@(?<handle>[A-Za-z0-9](?:-?[A-Za-z0-9]){1,38})\b", RegexOptions.Compiled);

    // Tells "no sign-off at all" from "a sign-off whose handle names nobody" when reporting.
    private static readonly Regex SIGN_OFF_TOKEN_PATTERN =
        new(@"sign-off:", RegexOptions.Compiled);

    // Handles that satisfy the shape above while naming nobody, leaving the deferral with no owner.
    private static readonly HashSet<string> PLACEHOLDER_HANDLES =
        new(System.StringComparer.OrdinalIgnoreCase)
        {
            "maintainer", "maintainers", "owner", "owners", "name", "username", "handle",
            "you", "user", "someone", "somebody", "anyone", "tbd", "tba", "todo",
            "placeholder", "example", "xxx", "yyy", "zzz", "foo", "bar"
        };

    private static readonly Regex SKIP_DEFERRED_PREFIX =
        new(@"^Deferred:\s*#(\d+)", RegexOptions.Compiled);

    /// <summary>
    /// Returns <c>true</c> when <paramref name="cellValue"/> starts with "Deferred" and carries
    /// both a real issue link (<c>#&lt;digits&gt;</c>) and an accountable sign-off
    /// (<c>sign-off: @&lt;handle&gt;</c>).
    /// </summary>
    public static bool IsValidDeferredCell(string cellValue) =>
        cellValue.TrimStart().StartsWith("Deferred", System.StringComparison.Ordinal)
        && ISSUE_LINK_PATTERN.IsMatch(cellValue)
        && HasAccountableSignOff(cellValue);

    // One accountable handle is enough when a cell carries several sign-offs.
    private static bool HasAccountableSignOff(string cellValue) =>
        SIGN_OFF_PATTERN.Matches(cellValue)
            .Any(m => !PLACEHOLDER_HANDLES.Contains(m.Groups["handle"].Value));

    /// <summary>
    /// Runs the two-direction cross-check over the in-tree artifacts rooted at
    /// <paramref name="repoRoot"/> and the conformance ledger at <paramref name="ledgerPath"/>.
    /// Returns the aggregate result. Never makes network calls or spawns subprocesses.
    /// </summary>
    /// <exception cref="System.InvalidOperationException">
    /// Thrown by <see cref="ConformanceLedger"/> when the matrix cannot be found in the ledger, or
    /// is found but holds no rows. The audit does not soften that into an empty result: a ledger
    /// nothing can read is the case where every cell means "run without a Skip", so reporting zero
    /// violations against it would be the most misleading answer available.
    /// </exception>
    public static CrossCheckResult CrossCheck(string repoRoot, string ledgerPath)
    {
        var violations = new List<LedgerCrossCheckViolation>();

        var (dataRowsFound, deferredCells, ledgerIssueNumbers) = ReadLedger(ledgerPath);
        violations.AddRange(CheckLedgerToTrail(deferredCells));

        var skipIssueNumbers = ScanTreeForDeferredIssueNumbers(repoRoot);
        violations.AddRange(CheckSkipToLedger(skipIssueNumbers, ledgerIssueNumbers));

        return new CrossCheckResult(
            dataRowsFound,
            deferredCells.Count,
            skipIssueNumbers.Count,
            violations);
    }

    private static IEnumerable<LedgerCrossCheckViolation> CheckLedgerToTrail(IEnumerable<string> deferredCells)
    {
        foreach (var cell in deferredCells)
        {
            if (IsValidDeferredCell(cell))
                continue;

            var hasIssue   = ISSUE_LINK_PATTERN.IsMatch(cell);
            var hasSignOff = HasAccountableSignOff(cell);
            var signOffFault = SignOffFault(cell);

            var missing    = (!hasIssue && !hasSignOff) ? $"issue link and {signOffFault}"
                           : !hasIssue                  ? "issue link (#<digits>)"
                                                        : signOffFault;
            yield return new LedgerCrossCheckViolation(
                "LedgerMissingField",
                $"Deferred ledger cell is missing {missing}: \"{cell}\"");
        }
    }

    // A sign-off token with no usable handle is a different fault from no sign-off at all, and needs
    // a different fix — say which.
    private static string SignOffFault(string cell) =>
        SIGN_OFF_TOKEN_PATTERN.IsMatch(cell)
            ? "an accountable sign-off: the handle given is a placeholder or too short to name anyone"
            : "sign-off (sign-off: @<handle>)";

    private static IEnumerable<LedgerCrossCheckViolation> CheckSkipToLedger(
        IEnumerable<string> skipIssueNumbers, HashSet<string> ledgerIssueNumbers)
    {
        foreach (var number in skipIssueNumbers.OrderBy(n => n))
        {
            if (!ledgerIssueNumbers.Contains(number))
                yield return new LedgerCrossCheckViolation(
                    "SkipWithoutLedgerRow",
                    $"Skip marker references issue #{number} but no Deferred ledger cell carries '#{number}'");
        }
    }

    // Through ConformanceLedger, the generator's own parser: one reader, so the audit cannot
    // disagree with the generator about what the ledger says.
    private static (int dataRowsFound, List<string> deferredCells, HashSet<string> ledgerIssueNumbers)
        ReadLedger(string ledgerPath)
    {
        var ledger             = new ConformanceLedger(ledgerPath);
        var deferredCells      = new List<string>();
        var ledgerIssueNumbers = new HashSet<string>();

        foreach (var (_, _, cellValue) in ledger.Cells)
        {
            if (!cellValue.StartsWith("Deferred", System.StringComparison.Ordinal))
                continue;

            deferredCells.Add(cellValue);

            var issueMatch = ISSUE_LINK_PATTERN.Match(cellValue);
            if (issueMatch.Success)
                ledgerIssueNumbers.Add(issueMatch.Groups[1].Value);
        }

        return (ledger.RowCount, deferredCells, ledgerIssueNumbers);
    }

    // Borrows GatewaySkipConventionAudit's artifact set and Skip extraction, so both audits scan the same files.
    private static HashSet<string> ScanTreeForDeferredIssueNumbers(string repoRoot)
    {
        var numbers = new HashSet<string>();

        foreach (var file in GatewaySkipConventionAudit.EnumerateGatewayArtifacts(repoRoot))
        {
            foreach (var (_, value) in GatewaySkipConventionAudit.ExtractSkipValues(file))
            {
                var issueMatch = SKIP_DEFERRED_PREFIX.Match(value);
                if (issueMatch.Success)
                    numbers.Add(issueMatch.Groups[1].Value);
            }
        }

        return numbers;
    }

    /// <summary>
    /// Checks every canonical generated test against ITS OWN ledger cell — the exact
    /// (LedgerKey × FR column) intersection — in both directions: a cell that defers must have a
    /// Skip, a cell that passes must not, and a Skip that exists must be character-for-character
    /// what the generator would emit for that cell.
    /// </summary>
    /// <remarks>
    /// The expected value comes from <see cref="ConformanceLedger.GetSkip"/>, the generator's own
    /// emitter, so this detects regeneration drift: a cell flipped without re-running
    /// <c>./generate-test.sh</c> fails here.
    /// </remarks>
    public static CellAgreementResult CheckCellAgreement(string repoRoot, string ledgerPath)
    {
        var violations         = new List<CellAgreementViolation>();
        var ledger             = new ConformanceLedger(ledgerPath);
        var ledgerKeysResolved = 0;
        var filesChecked       = 0;
        var expectedSkip       = 0;
        var expectedNoSkip     = 0;

        foreach (var (generatedDir, ledgerKey) in EnumerateGeneratedDirectories(repoRoot))
        {
            ledgerKeysResolved++;

            foreach (var file in Directory.EnumerateFiles(generatedDir, "*.cs", SearchOption.AllDirectories))
            {
                var frColumn = CanonicalBehaviours.FrColumnFor(Path.GetFileNameWithoutExtension(file));
                if (frColumn == null)
                    continue;

                var expected = ledger.GetSkip(ledgerKey, frColumn, CanonicalBehaviours.BehaviourFor(frColumn));

                var actual = ActualSkipOf(file);

                filesChecked++;
                if (expected.Length == 0) expectedNoSkip++; else expectedSkip++;

                if (expected != actual)
                    violations.Add(new CellAgreementViolation(file, ledgerKey, frColumn, expected, actual));
            }
        }

        return new CellAgreementResult(
            ledgerKeysResolved, filesChecked, expectedSkip, expectedNoSkip, violations);
    }

    // A generated file carries the same Skip on every fact it declares (Reactor files declare two).
    // Collapsing to distinct values reports a file whose facts disagree rather than judging it on its first.
    private static string ActualSkipOf(string file)
    {
        var distinctSkips = GatewaySkipConventionAudit.ExtractSkipValues(file)
                                                      .Select(s => s.Value)
                                                      .Distinct()
                                                      .ToArray();
        return distinctSkips.Length switch
        {
            0 => string.Empty,
            1 => distinctSkips[0],
            _ => string.Join(" / ", distinctSkips)
        };
    }

    /// <summary>
    /// Checks that every wired configuration's ledger lookup can actually resolve, so that the
    /// cell-agreement audit which shares that lookup cannot silently be checking nothing.
    /// </summary>
    /// <param name="repoRoot">The repository root holding <c>tests/</c>.</param>
    /// <param name="ledgerPath">The conformance ledger to resolve against.</param>
    /// <returns>The configurations resolved, cells understood, and any violations.</returns>
    /// <remarks>
    /// <see cref="ConformanceLedger.GetSkip"/> answers with the empty string - meaning <em>run,
    /// no Skip</em> - for an absent row, an absent column and an unrecognised cell alike, and
    /// <see cref="CheckCellAgreement"/> derives its expectation from that same call. So a
    /// misspelled <c>LedgerKey</c>, a renamed row or a hand-typed cell makes both sides agree on
    /// "no Skip" and the drift is invisible. This is the mirror invariant: no silent un-skips.
    /// </remarks>
    public static LedgerResolutionResult CheckLedgerResolution(string repoRoot, string ledgerPath)
    {
        var violations = new List<LedgerCrossCheckViolation>();
        var ledger = new ConformanceLedger(ledgerPath);
        var configurationsResolved = 0;
        var cellsChecked = 0;

        foreach (var (projectName, prefix, gateway) in EnumerateConfiguredGateways(repoRoot))
        {
            if (string.IsNullOrEmpty(gateway.LedgerKey))
            {
                violations.Add(new LedgerCrossCheckViolation("MissingLedgerKey",
                    $"{projectName} gateway '{prefix}' declares no LedgerKey, so its whole canonical "
                    + "suite drops out of the cell-agreement audit unnoticed"));
                continue;
            }

            if (!ledger.HasRow(gateway.LedgerKey))
            {
                violations.Add(new LedgerCrossCheckViolation("UnresolvedLedgerKey",
                    $"{projectName} gateway '{prefix}' declares LedgerKey '{gateway.LedgerKey}', "
                    + "which matches no row in the ledger - every lookup against it returns no Skip"));
                continue;
            }

            configurationsResolved++;

            foreach (var frColumn in CanonicalBehaviours.TEMPLATE_FR_COLUMNS.Values.Distinct())
            {
                if (!ledger.TryGetCell(gateway.LedgerKey, frColumn, out var cellValue))
                {
                    violations.Add(new LedgerCrossCheckViolation("MissingFrColumn",
                        $"'{gateway.LedgerKey}' has no {frColumn} column, so the "
                        + $"{CanonicalBehaviours.BehaviourFor(frColumn)} behaviour resolves to no Skip"));
                    continue;
                }

                cellsChecked++;

                if (!ConformanceLedger.IsRecognisedCellValue(cellValue))
                {
                    violations.Add(new LedgerCrossCheckViolation("UnrecognisedCellValue",
                        $"'{gateway.LedgerKey}' {frColumn} reads '{cellValue}', which is none of "
                        + "Pass, Fixed, Unknown or 'Deferred ->' and so is read as no Skip"));
                }
            }
        }

        return new LedgerResolutionResult(configurationsResolved, cellsChecked, violations);
    }

    // Wider than EnumerateGeneratedDirectories, which skips a gateway with no LedgerKey: the very
    // case reported here.
    private static IEnumerable<(string ProjectName, string Prefix, MessagingGatewayConfiguration Gateway)>
        EnumerateConfiguredGateways(string repoRoot)
    {
        var testsRoot = Path.Combine(repoRoot, "tests");
        if (!Directory.Exists(testsRoot))
            yield break;

        foreach (var projectDir in Directory.EnumerateDirectories(testsRoot, "Paramore.Brighter.*.Tests"))
        {
            var configPath = Path.Combine(projectDir, "test-configuration.json");
            if (!File.Exists(configPath))
                continue;

            TestConfiguration? configuration;
            try
            {
                configuration = JsonSerializer.Deserialize<TestConfiguration>(File.ReadAllText(configPath));
            }
            catch (JsonException)
            {
                continue; // a malformed configuration is the generator's problem to report, not ours
            }

            if (configuration == null)
                continue;

            foreach (var (prefix, gateway) in EnumerateGateways(configuration))
                yield return (Path.GetFileName(projectDir), prefix, gateway);
        }
    }

    // This mirrors the generator's output path, MessagingGateway/{Prefix, or the gateway's key}/Generated.
    // The live-tree fact asserts a non-zero resolved count, so a changed convention fails loudly.
    private static IEnumerable<(string GeneratedDir, string LedgerKey)> EnumerateGeneratedDirectories(string repoRoot)
    {
        var testsRoot = Path.Combine(repoRoot, "tests");
        if (!Directory.Exists(testsRoot))
            yield break;

        foreach (var projectDir in Directory.EnumerateDirectories(testsRoot, "Paramore.Brighter.*.Tests"))
        {
            var configPath = Path.Combine(projectDir, "test-configuration.json");
            if (!File.Exists(configPath))
                continue;

            TestConfiguration? configuration;
            try
            {
                configuration = JsonSerializer.Deserialize<TestConfiguration>(File.ReadAllText(configPath));
            }
            catch (JsonException)
            {
                continue; // a malformed configuration is the generator's problem to report, not ours
            }

            if (configuration == null)
                continue;

            foreach (var (prefix, gateway) in EnumerateGateways(configuration))
            {
                if (string.IsNullOrEmpty(gateway.LedgerKey))
                    continue;

                var generatedDir = Path.Combine(projectDir, "MessagingGateway", prefix, "Generated");
                if (Directory.Exists(generatedDir))
                    yield return (generatedDir, gateway.LedgerKey);
            }
        }
    }

    private static IEnumerable<(string Prefix, MessagingGatewayConfiguration Gateway)> EnumerateGateways(
        TestConfiguration configuration)
    {
        if (configuration.MessagingGateway != null)
            yield return (configuration.MessagingGateway.Prefix, configuration.MessagingGateway);

        if (configuration.MessagingGateways == null)
            yield break;

        foreach (var (key, gateway) in configuration.MessagingGateways)
            yield return (string.IsNullOrEmpty(gateway.Prefix) ? key : gateway.Prefix, gateway);
    }
}
