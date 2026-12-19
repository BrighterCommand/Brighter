using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// A single Skip-convention violation found during the tree scan.
/// </summary>
/// <param name="FilePath">Absolute path of the offending file.</param>
/// <param name="LineNumber">1-based line number of the violating Skip attribute.</param>
/// <param name="SkipValue">The literal value that failed the Deferred: #&lt;n&gt; check.</param>
public sealed record SkipViolation(string FilePath, int LineNumber, string SkipValue);

/// <summary>
/// The result of a tree scan.
/// </summary>
/// <param name="FilesScanned">Total files visited (templates + generated copies).</param>
/// <param name="ConformingSkipsFound">Count of Skip values that matched Deferred: #&lt;n&gt;.</param>
/// <param name="Violations">Every Skip value that failed the pattern check.</param>
public sealed record ScanResult(
    int FilesScanned,
    int ConformingSkipsFound,
    IReadOnlyList<SkipViolation> Violations);

/// <summary>
/// Read-only, network-free audit of the greppable linked-issue Skip convention (ADR 0067,
/// <em>Implementation Approach</em> step 7): every Skip in a messaging-gateway artifact starts with
/// "Deferred: #" and an issue number. A bare reason ("flaky"), an empty value, or the NNNN
/// placeholder is a violation.
/// </summary>
/// <remarks>
/// The artifacts are those <see cref="EnumerateGatewayArtifacts"/> yields. The generated outbox
/// suites defer through marks of their own, and a Skip on a hand-written gateway test is a
/// maintainer's explicit choice rather than something the ledger emitted, so both are out of scope.
/// </remarks>
public static class GatewaySkipConventionAudit
{
    private static readonly Regex DEFERRED_PATTERN =
        new(@"^Deferred: #\d+", RegexOptions.Compiled);

    // Whitespace around '=' is optional, as Skip="flaky" is valid C#; [^"]* lets an empty Skip = ""
    // surface as a violation rather than slip past the extractor.
    private static readonly Regex SKIP_EXTRACTOR =
        new(@"Skip\s*=\s*""([^""]*)""", RegexOptions.Compiled);

    private const string LIQUID_SKIP_PLACEHOLDER = "{{ Skip }}";

    /// <summary>
    /// Returns <c>true</c> when <paramref name="value"/> satisfies the Deferred: #&lt;n&gt; pattern.
    /// </summary>
    public static bool IsConformingSkipValue(string value)
        => !string.IsNullOrEmpty(value) && DEFERRED_PATTERN.IsMatch(value);

    /// <summary>
    /// Scans all in-tree messaging-gateway artifacts under <paramref name="repoRoot"/> and returns
    /// the aggregate result. Never makes network calls or spawns subprocesses.
    /// </summary>
    public static ScanResult ScanTree(string repoRoot)
    {
        var violations = new List<SkipViolation>();
        var filesScanned = 0;
        var conformingSkipsFound = 0;

        foreach (var file in EnumerateGatewayArtifacts(repoRoot))
        {
            filesScanned++;
            foreach (var (lineNumber, value) in ExtractSkipValues(file))
            {
                if (IsConformingSkipValue(value))
                    conformingSkipsFound++;
                else
                    violations.Add(new SkipViolation(file, lineNumber, value));
            }
        }

        return new ScanResult(filesScanned, conformingSkipsFound, violations);
    }

    /// <summary>
    /// Enumerates every in-tree messaging-gateway artifact the conformance audits scan: the
    /// gateway templates and every generated copy under a <c>MessagingGateway</c> folder. This is
    /// the single definition of that scope —
    /// <see cref="LedgerSkipCrossCheckAudit"/> walks the same set through this method, so a change
    /// to the artifact layout cannot silently desync the two audits.
    /// </summary>
    public static IEnumerable<string> EnumerateGatewayArtifacts(string repoRoot)
        => EnumerateGatewayTemplates(repoRoot).Concat(EnumerateGeneratedGatewayCopies(repoRoot));

    private static IEnumerable<string> EnumerateGatewayTemplates(string repoRoot)
    {
        var templateRoot = Path.Combine(
            repoRoot, "tools", "Paramore.Brighter.Test.Generator",
            "Templates", "MessagingGateway");

        if (!Directory.Exists(templateRoot))
            yield break;

        foreach (var file in Directory.EnumerateFiles(
                     templateRoot, "*.cs.liquid", SearchOption.AllDirectories))
            yield return file;
    }

    private static IEnumerable<string> EnumerateGeneratedGatewayCopies(string repoRoot)
    {
        var testsRoot = Path.Combine(repoRoot, "tests");
        if (!Directory.Exists(testsRoot))
            yield break;

        foreach (var testProject in Directory.EnumerateDirectories(
                     testsRoot, "Paramore.Brighter.*.Tests"))
        {
            foreach (var generatedDir in Directory.EnumerateDirectories(
                         testProject, "Generated", SearchOption.AllDirectories))
            {
                if (!IsUnderMessagingGateway(testProject, generatedDir))
                    continue;

                foreach (var file in Directory.EnumerateFiles(
                             generatedDir, "*.cs", SearchOption.AllDirectories))
                    yield return file;
            }
        }
    }

    private static bool IsUnderMessagingGateway(string testProject, string generatedDir)
        => Path.GetRelativePath(testProject, generatedDir)
            .Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Contains("MessagingGateway");

    /// <summary>
    /// Yields every real Skip value in <paramref name="filePath"/> as a 1-based line number and
    /// its literal value. The Liquid <c>{{ Skip }}</c> placeholder is template syntax rendered at
    /// generation time, not a value, so it is not yielded.
    /// </summary>
    public static IEnumerable<(int LineNumber, string Value)> ExtractSkipValues(string filePath)
    {
        var lines = File.ReadAllLines(filePath);
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (Match match in SKIP_EXTRACTOR.Matches(lines[i]))
            {
                var value = match.Groups[1].Value;
                if (value == LIQUID_SKIP_PLACEHOLDER)
                    continue;

                yield return (i + 1, value);
            }
        }
    }
}
