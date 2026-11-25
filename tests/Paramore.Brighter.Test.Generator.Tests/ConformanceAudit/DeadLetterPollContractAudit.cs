#nullable enable

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Paramore.Brighter.Test.Generator.Tests.ConformanceAudit;

/// <summary>
/// A single violation of the rejection-destination poll contract.
/// </summary>
/// <param name="Kind">
/// <c>"InternalRetryLoop"</c> — the helper wraps its receive in a loop of its own; or
/// <c>"InternalPollBackoff"</c> — the helper sleeps between attempts. Either makes the helper a
/// retry loop rather than the single bounded receive its callers are written against.
/// </param>
/// <param name="Provider">Provider file the helper was found in, repository-relative.</param>
/// <param name="Helper">The helper method, e.g. <c>GetMessageFromDeadLetterQueueAsync</c>.</param>
/// <param name="Detail">Human-readable description of the specific violation.</param>
public sealed record HelperPollViolation(string Kind, string Provider, string Helper, string Detail);

/// <summary>
/// The aggregate result of a rejection-destination poll-contract audit.
/// </summary>
/// <param name="HelpersScanned">Helper bodies found and read across every provider.</param>
/// <param name="Violations">Every contract violation found.</param>
public sealed record PollContractResult(
    int HelpersScanned,
    IReadOnlyList<HelperPollViolation> Violations);

/// <summary>
/// Read-only, network-free audit that a provider's rejection-destination helpers neither loop nor
/// sleep: each attempts one bounded receive and returns, leaving the retrying to the caller.
/// </summary>
/// <remarks>
/// <para>The generated test polls for an arrival and makes a single bounded receive for an absence
/// (ADR 0066, <em>Conventions the canonical templates follow</em>); both assume a helper that returns.
/// A helper that retries internally overruns the caller's ceiling, so the caller's loop never runs a
/// second iteration, and it makes every absence check burn its whole ceiling.</para>
/// <para>Reads provider source as text rather than reflecting over it: the generator's test project
/// does not reference the transport test projects.</para>
/// </remarks>
public static class DeadLetterPollContractAudit
{
    /// <summary>The helper methods the contract governs.</summary>
    /// <remarks>
    /// Both are rejection *destinations* — the places a message goes when the pump gives up on it.
    /// The channel receives a test does itself are not in scope: those already sit inside the
    /// caller's bounded loop with nothing in between.
    /// </remarks>
    public static readonly IReadOnlyList<string> GOVERNED_HELPERS =
        new[] { "GetMessageFromDeadLetterQueue", "GetMessageFromInvalidChannel" };

    // A helper signature, sync or async. The body is located by brace-matching from here rather
    // than by regex, because a regex cannot balance braces and these bodies nest.
    private static readonly Regex HELPER_SIGNATURE = new(
        @"public\s+(?:async\s+)?(?:Task<Message>|Message)\s+"
        + @"(?<name>GetMessageFrom(?:DeadLetterQueue|InvalidChannel))(?<async>Async)?\s*\(",
        RegexOptions.Compiled);

    // `do` is matched without a trailing delimiter: `do {` and `do` on its own line both count.
    private static readonly Regex RETRY_LOOP = new(
        @"\b(?<keyword>for|foreach|while)\b\s*\(|\bdo\b\s*\{",
        RegexOptions.Compiled);

    private static readonly Regex POLL_BACKOFF = new(
        @"\b(?<call>Thread\.Sleep|Task\.Delay)\s*\(",
        RegexOptions.Compiled);

    /// <summary>
    /// Audits every gateway provider under <paramref name="repoRoot"/>'s <c>tests/</c> tree.
    /// </summary>
    /// <param name="repoRoot">Repository root holding the <c>tests/</c> tree.</param>
    /// <returns>The helper bodies scanned, and every violation found.</returns>
    public static PollContractResult Audit(string repoRoot)
    {
        var violations = new List<HelperPollViolation>();
        var scanned = 0;

        foreach (var path in EnumerateProviderFiles(repoRoot))
        {
            var source = StripCommentsAndStrings(File.ReadAllText(path));
            var provider = Relative(repoRoot, path);

            foreach (var (helper, body) in EnumerateHelperBodies(source))
            {
                scanned++;
                violations.AddRange(Inspect(provider, helper, body));
            }
        }

        return new PollContractResult(scanned, violations);
    }

    private static IEnumerable<HelperPollViolation> Inspect(string provider, string helper, string body)
    {
        var loop = RETRY_LOOP.Match(body);
        if (loop.Success)
        {
            var keyword = loop.Groups["keyword"].Success ? loop.Groups["keyword"].Value : "do";
            yield return new HelperPollViolation(
                "InternalRetryLoop", provider, helper,
                $"the body opens a '{keyword}' loop. The helper must attempt one bounded receive "
                + "and return; the retry belongs to the caller's NFR-2 loop, which is the only "
                + "place the ceiling and the poll interval can be read.");
        }

        var backoff = POLL_BACKOFF.Match(body);
        if (backoff.Success)
        {
            yield return new HelperPollViolation(
                "InternalPollBackoff", provider, helper,
                $"the body calls {backoff.Groups["call"].Value}. A helper that sleeps is polling, "
                + "and it overruns the caller's ceiling while doing so.");
        }
    }

    // Skips generated output and build artefacts: the contract binds the providers a maintainer edits.
    private static IEnumerable<string> EnumerateProviderFiles(string repoRoot)
    {
        var testsRoot = Path.Combine(repoRoot, "tests");
        if (!Directory.Exists(testsRoot))
        {
            yield break;
        }

        foreach (var path in Directory.EnumerateFiles(testsRoot, "*Provider.cs", SearchOption.AllDirectories))
        {
            if (IsExcluded(path))
            {
                continue;
            }

            yield return path;
        }
    }

    private static bool IsExcluded(string path)
    {
        var parts = path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Any(p =>
            string.Equals(p, "obj", StringComparison.Ordinal)
            || string.Equals(p, "bin", StringComparison.Ordinal)
            || string.Equals(p, "Generated", StringComparison.Ordinal));
    }

    private static IEnumerable<(string Helper, string Body)> EnumerateHelperBodies(string source)
    {
        foreach (Match signature in HELPER_SIGNATURE.Matches(source))
        {
            var name = signature.Groups["name"].Value + signature.Groups["async"].Value;

            var open = source.IndexOf('{', signature.Index + signature.Length);
            if (open < 0)
            {
                continue;
            }

            var close = MatchingBrace(source, open);
            if (close < 0)
            {
                continue;
            }

            yield return (name, source.Substring(open, close - open + 1));
        }
    }

    // -1 when the brace is never closed.
    private static int MatchingBrace(string source, int open)
    {
        var depth = 0;
        for (var i = open; i < source.Length; i++)
        {
            if (source[i] == '{')
            {
                depth++;
            }
            else if (source[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    return i;
                }
            }
        }

        return -1;
    }

    // Blanks rather than removes, so offsets and lines survive. Without it an interpolated $"{count}"
    // unbalances the brace matcher, and "while" in a doc comment reads as a loop.
    private static string StripCommentsAndStrings(string source)
    {
        var result = new StringBuilder(source);
        var i = 0;

        while (i < source.Length)
        {
            // line comment
            if (Matches(source, i, "//"))
            {
                while (i < source.Length && source[i] != '\n')
                {
                    result[i] = ' ';
                    i++;
                }

                continue;
            }

            // block comment
            if (Matches(source, i, "/*"))
            {
                while (i < source.Length && !Matches(source, i, "*/"))
                {
                    if (source[i] != '\n')
                    {
                        result[i] = ' ';
                    }

                    i++;
                }

                for (var k = 0; k < 2 && i < source.Length; k++, i++)
                {
                    result[i] = ' ';
                }

                continue;
            }

            // verbatim string, interpolated or not
            if (Matches(source, i, "@\"") || Matches(source, i, "$@\"") || Matches(source, i, "@$\""))
            {
                var quote = source.IndexOf('"', i);
                result[quote] = ' ';
                i = quote + 1;

                while (i < source.Length)
                {
                    if (source[i] == '"' && Matches(source, i, "\"\""))
                    {
                        result[i] = ' ';
                        result[i + 1] = ' ';
                        i += 2;
                        continue;
                    }

                    if (source[i] == '"')
                    {
                        result[i] = ' ';
                        i++;
                        break;
                    }

                    if (source[i] != '\n')
                    {
                        result[i] = ' ';
                    }

                    i++;
                }

                continue;
            }

            // regular string or char literal
            if (source[i] == '"' || source[i] == '\'')
            {
                var terminator = source[i];
                result[i] = ' ';
                i++;

                while (i < source.Length && source[i] != terminator)
                {
                    if (source[i] == '\\' && i + 1 < source.Length)
                    {
                        result[i] = ' ';
                        result[i + 1] = ' ';
                        i += 2;
                        continue;
                    }

                    if (source[i] == '\n')
                    {
                        break;
                    }

                    result[i] = ' ';
                    i++;
                }

                if (i < source.Length && source[i] == terminator)
                {
                    result[i] = ' ';
                    i++;
                }

                continue;
            }

            i++;
        }

        return result.ToString();
    }

    private static bool Matches(string source, int index, string token) =>
        index + token.Length <= source.Length
        && string.CompareOrdinal(source, index, token, 0, token.Length) == 0;

    private static string Relative(string repoRoot, string path) =>
        path.StartsWith(repoRoot, StringComparison.Ordinal)
            ? path.Substring(repoRoot.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            : path;
}
