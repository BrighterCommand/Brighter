#nullable enable
using System.Diagnostics;
using System.Runtime.CompilerServices;

// The sibling test script for modules_api_diff.cs. No test framework: it is a plain file-based app
// that builds a scratch git repository from a fixture case under .work/tests/, runs the API diff
// script as a child process from that repository's root, and checks each row's assertions against
// the exit status, standard output and standard error.

const string ApiDiffScript = ".claude/commands/refactor/modules_api_diff.cs";
int[] ApiDiffExitStatuses = [0, 2, 70];
const string OutputArgument = ".work/modules/out.json";
const string UsageLine = "usage: dotnet run .claude/commands/refactor/modules_api_diff.cs -- --out .work/modules/api-candidates.json --baseline specs/{dir}/baseline.json --base {sha} [--head {sha}] [--path {path}]...";
const string WarningPrefix = "modules-api-diff: warning ";
const string ValidBaseline = """{"schema":"refactor-modules-record","schema_version":1,"types":[]}""";
string[] ValidOptions = ["--out", OutputArgument, "--baseline", "b.json", "--base", "abc"];
string[] CommitOptions = ["--out", OutputArgument, "--baseline", "b.json", "--base", "HEAD"];

var repositoryRoot = RepositoryLocator.Root();
var apiDiffPath = Path.Combine(repositoryRoot, ApiDiffScript);
var failedRows = 0;
var passedRows = 0;

var preCheck = ProcessRun.Invoke(repositoryRoot, apiDiffPath, []);
var preCheckFailures = PreCheckFailures(preCheck).ToList();
if (preCheckFailures.Count > 0)
{
    Console.WriteLine($"FAIL api-diff-runs: the API diff script did not run: {string.Join("; ", preCheckFailures)}");
    failedRows++;
}
else
{
    passedRows++;
}

if (failedRows == 0)
{
    RunRows();
}

Console.WriteLine(failedRows == 0
    ? $"{passedRows} row(s) passed."
    : $"{failedRows} row(s) failed, {passedRows} passed.");
return failedRows == 0 ? 0 : 1;

void RunRows()
{
    Row("scratch-repository", ScratchRepositoryFailures);
    Row("usage-options-missing-out", () => UsageFailures(["--baseline", "b.json", "--base", "abc"], "--out"));
    Row("usage-options-missing-baseline", () => UsageFailures(["--out", OutputArgument, "--base", "abc"], "--baseline"));
    Row("usage-options-missing-base", () => UsageFailures(["--out", OutputArgument, "--baseline", "b.json"], "--base"));
    Row("usage-options-repeated-out", () => UsageFailures(["--out", OutputArgument, "--out", OutputArgument, "--baseline", "b.json", "--base", "abc"], "--out"));
    Row("usage-options-repeated-head", () => UsageFailures([.. ValidOptions, "--head", "abc", "--head", "def"], "--head"));
    Row("usage-options-unknown", () => UsageFailures([.. ValidOptions, "--bogus", "x"], "--bogus"));
    Row("usage-options-valueless", () => UsageFailures(["--out", "--baseline", "b.json", "--base", "abc"], "--out"));
    Row("usage-options-valueless-last", () => UsageFailures([.. ValidOptions, "--path"], "--path"));
    Row("usage-options-repeated-path-accepted", () => NoUsageErrorFailures([.. CommitOptions, "--path", "src/A", "--path", "src/B", "--head", "HEAD"]));
    Row("usage-out-cwd", () => OutRefusedFailures(root => Path.Combine(root, "x.json"), _ => { }));
    Row("usage-out-specs", () => OutRefusedFailures(root => Path.Combine(root, "specs", "x.json"), root => Directory.CreateDirectory(Path.Combine(root, "specs"))));
    Row("usage-out-temp", () => OutRefusedFailures(_ => Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.json"), _ => { }));
    Row("usage-out-not-json", () => OutRefusedFailures(root => Path.Combine(root, ".work", "modules", "x.txt"), MakeModulesDirectory));
    Row("usage-out-no-parent", () => OutRefusedFailures(root => Path.Combine(root, ".work", "modules", "missing", "x.json"), MakeModulesDirectory));
    Row("usage-out-directory", () => OutRefusedFailures(root => Path.Combine(root, ".work", "modules", "d.json"), root => Directory.CreateDirectory(Path.Combine(root, ".work", "modules", "d.json"))));
    Row("usage-root", RootRefusedFailures);
    Row("usage-out-accepted", () => OutAcceptedFailures(root => Path.Combine(root, ".work", "modules", "x.json"), MakeModulesDirectory));
    Row("usage-baseline-missing", () => BaselineRefusedFailures(null));
    Row("usage-baseline-unparsable", () => BaselineRefusedFailures("{ not json"));
    Row("usage-baseline-other-schema", () => BaselineRefusedFailures("""{"schema":"something-else","schema_version":1,"types":[]}"""));
    Row("usage-baseline-schema-version-2", () => BaselineRefusedFailures("""{"schema":"refactor-modules-record","schema_version":2,"types":[]}"""));
    Row("usage-revision-base-unknown", () => RevisionRefusedFailures(["--base", "0000000000000000000000000000000000000000"], "--base"));
    Row("usage-revision-head-unknown", () => RevisionRefusedFailures(["--base", "HEAD", "--head", "no-such-revision"], "--head"));
    Row("usage-path-tests", () => PathRefusedFailures("tests/"));
    Row("usage-path-docs", () => PathRefusedFailures("docs/"));
    Row("usage-path-outside-root", () => PathRefusedFailures("../x"));
    Row("usage-path-src-accepted", () => PathAcceptedFailures("src/"));
    Row("usage-path-dot-slash-accepted", () => PathAcceptedFailures("./src/A/"));
    Row("usage-path-file-accepted", () => PathAcceptedFailures("src/A/X.cs"));
    Row("empty-scope", EmptyScopeFailures);
    Row("internal-fault", InternalFaultFailures);
    Row("files-working-tree", FilesWorkingTreeFailures);
    Row("files-untracked", FilesUntrackedFailures);
    Row("generated-files", GeneratedFilesFailures);
    Row("untracked", () => CaseCandidatesFailures("untracked", ["    {\"path\":\"src/Acme/Widget.Extra.cs\",\"status\":\"added\"}"]));
    Row("paths", () => CaseCandidatesFailures("paths", extraOptions: ["--path", "src/Alpha"]));
    Row("abstract-member-added", () => CaseCandidatesFailures("abstract-member-added"));
    Row("interface-member-added", () => CaseCandidatesFailures("interface-member-added"));
    Row("accessor-list", () => CaseCandidatesFailures("accessor-list"));
    Row("return-type", () => CaseCandidatesFailures("return-type"));
    Row("type-modifiers", () => CaseCandidatesFailures("type-modifiers"));
    Row("base-list", () => CaseCandidatesFailures("base-list"));
    Row("narrowing", () => CaseCandidatesFailures("narrowing"));
    Row("moves", () => CaseCandidatesFailures("moves"));
    Row("obsolete", () => CaseCandidatesFailures("obsolete"));
    Row("type-removed", () => CaseCandidatesFailures("type-removed"));
    Row("type-header", () => CaseCandidatesFailures("type-header"));
    Row("interface-member-removed", () => CaseCandidatesFailures("interface-member-removed"));
    Row("property-field-event-removed", () => CaseCandidatesFailures("property-field-event-removed"));
    Row("enum-members", () => CaseCandidatesFailures("enum-members"));
    Row("operator-keys", () => CaseCandidatesFailures("operator-keys"));
    Row("operator-greater-than", () => CaseCandidatesFailures("operator-greater-than"));
    Row("tuple-return", () => CaseCandidatesFailures("tuple-return"));
    Row("tuple-in-generic", () => CaseCandidatesFailures("tuple-in-generic"));
    Row("delegate-tuple-return", () => CaseCandidatesFailures("delegate-tuple-return"));
    Row("tuple-parameter", () => CaseCandidatesFailures("tuple-parameter"));
    Row("default-value-comparison", () => CaseCandidatesFailures("default-value-comparison"));
    Row("conversion-target-pairing", () => CaseCandidatesFailures("conversion-target-pairing"));
    Row("primary-constructor", () => CaseCandidatesFailures("primary-constructor"));
    Row("property-added-method-removed", () => CaseCandidatesFailures("property-added-method-removed"));
    Row("multiline-signature", () => CaseCandidatesFailures("multiline-signature"));
    Row("noise", () => CaseCandidatesFailures("noise", ["    {\"path\":\"src/Acme/Sprocket.cs\",\"status\":\"modified\"}"]));
    Row("nested", () => CaseCandidatesFailures("nested", ["    {\"path\":\"src/Acme/Sprocket.cs\",\"status\":\"modified\"}"]));
    Row("if-directive", () => CaseCandidatesFailures("if-directive", ["    {\"path\":\"src/Acme/Sprocket.cs\",\"status\":\"modified\"}"]));
    Row("not-api", () => CaseCandidatesFailures("not-api"));
    Row("not-in-baseline", () => CaseCandidatesFailures("not-in-baseline"));
    Row("const-field-values", () => CaseCandidatesFailures("const-field-values"));
    Row("field-declarators", () => CaseCandidatesFailures("field-declarators"));
    Row("event-declarators", () => CaseCandidatesFailures("event-declarators"));
    Row("interface-static-field", () => CaseCandidatesFailures("interface-static-field"));
    Row("default-interface-implementation", () => CaseCandidatesFailures("default-interface-implementation"));
    Row("array-parameter", () => CaseCandidatesFailures("array-parameter"));
    Row("tuple-first-narrowing", () => CaseCandidatesFailures("tuple-first-narrowing"));
    Row("static-constructor", () => CaseCandidatesFailures("static-constructor"));
    Row("accessor-narrowing", () => CaseCandidatesFailures("accessor-narrowing"));
    Row("abstract-primary-constructor", () => CaseCandidatesFailures("abstract-primary-constructor"));
    Row("if-directive-branch-removal", () => CaseCandidatesFailures("if-directive-branch-removal"));
    Row("if-directive-branch-narrowing", () => CaseCandidatesFailures("if-directive-branch-narrowing"));
    Row("if-directive-unchanged-branches", () => CaseCandidatesFailures("if-directive-unchanged-branches", ["    {\"path\":\"src/Acme/Widget.cs\",\"status\":\"modified\"}"]));
    Row("if-directive-abstract-branch", () => CaseCandidatesFailures("if-directive-abstract-branch"));
    Row("if-directive-obsolete-branch", () => CaseCandidatesFailures("if-directive-obsolete-branch"));
    Row("if-directive-type-branch", () => CaseCandidatesFailures("if-directive-type-branch"));
    Row("if-directive-nested", () => CaseCandidatesFailures("if-directive-nested"));
    Row("if-directive-many-symbols", () => CaseCandidatesFailures("if-directive-many-symbols"));
    Row("parse-diagnostics", () => CaseCandidatesFailures("parse-diagnostics"));
    Row("stray-directive", () => CaseCandidatesFailures("stray-directive"));
    Row("extension-block", () => CaseCandidatesFailures("extension-block"));
    Row("files-range", FilesRangeFailures);
    Row("files-paths", FilesPathsFailures);
    Row("range", RangeCandidatesFailures);
    Row("determinism-narrowing", () => DeterminismFailures("narrowing"));
    Row("determinism-if-directive-nested", () => DeterminismFailures("if-directive-nested"));
    Row("determinism-if-directive-many-symbols", () => DeterminismFailures("if-directive-many-symbols"));
    Row("determinism-stray-directive", () => DeterminismFailures("stray-directive"));
}

IEnumerable<string> RangeCandidatesFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "range");
    using var repository = FixtureRepository(caseDirectory, commitHead: true);
    var scopeBase = repository.Git("rev-parse", "HEAD~1").Trim();
    var scopeHead = repository.Git("rev-parse", "HEAD").Trim();
    string[] rangeOptions = ["--out", OutputArgument, "--baseline", "b.json", "--base", scopeBase];

    foreach (var failure in RangeCandidateFailures(repository.Root, [.. rangeOptions, "--head", scopeHead], ExpectedCandidates(caseDirectory)))
    {
        yield return $"with --head: {failure}";
    }

    foreach (var failure in RangeCandidateFailures(repository.Root, rangeOptions, []))
    {
        yield return $"without --head: {failure}";
    }
}

IEnumerable<string> RangeCandidateFailures(string root, string[] options, string[] expectedCandidates)
{
    var run = ProcessRun.Invoke(root, apiDiffPath, options);
    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    var lines = File.ReadAllLines(Path.Combine(root, ".work", "modules", "out.json"));
    var actualCandidates = Section(lines, "  \"candidates\": [", "  ]", trimmed: true);
    foreach (var failure in SequenceFailures("candidates", expectedCandidates, actualCandidates))
    {
        yield return failure;
    }
}

IEnumerable<string> FilesPathsFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "paths");
    using var repository = FixtureRepository(caseDirectory, commitHead: false);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, [.. CommitOptions, "--path", "src/Alpha"]);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var lines = File.Exists(output) ? File.ReadAllLines(output) : [];
    var actualFiles = Section(lines, "  \"files\": [", "  ],");
    string[] expectedFiles = ["    {\"path\":\"src/Alpha/IAlpha.cs\",\"status\":\"modified\"}"];
    foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
    {
        yield return failure;
    }

    if (!lines.Any(line => line.StartsWith("  \"scope\": ", StringComparison.Ordinal) && line.EndsWith("\"paths\":[\"src/Alpha\"]},", StringComparison.Ordinal)))
    {
        yield return "expected scope.paths to echo src/Alpha";
    }
}

IEnumerable<string> FilesRangeFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "range");
    using var repository = FixtureRepository(caseDirectory, commitHead: true);
    var scopeBase = repository.Git("rev-parse", "HEAD~1").Trim();
    var scopeHead = repository.Git("rev-parse", "HEAD").Trim();
    string[] rangeOptions = ["--out", OutputArgument, "--baseline", "b.json", "--base", scopeBase];

    foreach (var failure in RangeSideFailures(repository.Root, [.. rangeOptions, "--head", scopeHead], $"\"{scopeHead}\"", ["    {\"path\":\"src/Acme/IWidget.cs\",\"status\":\"modified\"}"]))
    {
        yield return $"with --head: {failure}";
    }

    foreach (var failure in RangeSideFailures(repository.Root, rangeOptions, "null", []))
    {
        yield return $"without --head: {failure}";
    }
}

IEnumerable<string> RangeSideFailures(string root, string[] options, string expectedHead, string[] expectedFiles)
{
    var run = ProcessRun.Invoke(root, apiDiffPath, options);
    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    var lines = File.ReadAllLines(Path.Combine(root, ".work", "modules", "out.json"));
    var actualFiles = Section(lines, "  \"files\": [", "  ],");
    foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
    {
        yield return failure;
    }

    if (!lines.Any(line => line.StartsWith("  \"scope\": ", StringComparison.Ordinal) && line.Contains($"\"head\":{expectedHead},", StringComparison.Ordinal)))
    {
        yield return $"expected scope.head {expectedHead}";
    }
}


IEnumerable<string> DeterminismFailures(string caseName)
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", caseName);
    var workTests = Path.GetFullPath(ScratchRepository.PrepareWorkDirectory(repositoryRoot));
    using var first = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: true, reverseCreationOrder: false, fixedCommitIdentity: true);
    using var second = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: true, reverseCreationOrder: true, fixedCommitIdentity: true);

    foreach (var repository in new[] { first, second })
    {
        if (!Path.GetFullPath(repository.Root).StartsWith(workTests + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            yield return $"expected the root under {workTests}, got {repository.Root}";
        }
    }

    var firstRun = DeterminismRun(first, caseDirectory, "en_US.UTF-8");
    var secondRun = DeterminismRun(second, caseDirectory, "tr_TR.UTF-8");
    foreach (var failure in new[] { firstRun.Failure, secondRun.Failure }.OfType<string>())
    {
        yield return failure;
    }

    if (firstRun.Failure != null || secondRun.Failure != null)
    {
        yield break;
    }

    if (!firstRun.Bytes!.SequenceEqual(secondRun.Bytes!))
    {
        yield return "expected byte-identical candidate files from the two repositories";
    }

    if (firstRun.Stderr != secondRun.Stderr)
    {
        yield return $"expected identical standard error from the two repositories, got {firstRun.Stderr.Replace("\n", "\\n")} and {secondRun.Stderr.Replace("\n", "\\n")}";
    }
}

DeterminismResult DeterminismRun(ScratchRepository repository, string caseDirectory, string locale)
{
    PrepareFixture(repository, caseDirectory);
    var environment = new Dictionary<string, string>
    {
        ["LANG"] = locale,
        ["LC_ALL"] = locale,
        ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "0",
    };
    var run = ProcessRun.Run("dotnet", repository.Root, ["run", apiDiffPath, "--", "--out", OutputArgument, "--baseline", "b.json", "--base", "HEAD~1", "--head", "HEAD"], environment);
    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var failure = run.ExitCode == 0 && File.Exists(output) ? null : $"expected exit 0 and an output file, got {run.ExitCode}: {run.Stderr}";
    return new DeterminismResult(failure == null ? File.ReadAllBytes(output) : null, run.Stderr, failure);
}

IEnumerable<string> CaseCandidatesFailures(string caseName, string[]? expectedFiles = null, string[]? extraOptions = null)
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", caseName);
    using var repository = FixtureRepository(caseDirectory, commitHead: false);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, [.. CommitOptions, .. extraOptions ?? []]);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var lines = File.Exists(output) ? File.ReadAllLines(output) : [];
    var actualCandidates = Section(lines, "  \"candidates\": [", "  ]", trimmed: true);
    var expectedCandidates = ExpectedCandidates(caseDirectory);
    foreach (var failure in SequenceFailures("candidates", expectedCandidates, actualCandidates))
    {
        yield return failure;
    }

    var actualNotInBaseline = Section(lines, "  \"not_in_baseline\": [", "  ],", trimmed: true);
    var expectedNotInBaseline = ExpectedNotInBaseline(caseDirectory);
    foreach (var failure in SequenceFailures("not_in_baseline", expectedNotInBaseline, actualNotInBaseline))
    {
        yield return failure;
    }

    var actualWarnings = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(line => line.TrimEnd('\r'))
        .Where(line => line.StartsWith(WarningPrefix, StringComparison.Ordinal))
        .Select(line => line[WarningPrefix.Length..])
        .ToArray();
    var expectedWarnings = ExpectedWarnings(caseDirectory);
    foreach (var failure in SequenceFailures("warnings", expectedWarnings, actualWarnings))
    {
        yield return failure;
    }

    if (expectedFiles != null)
    {
        var actualFiles = Section(lines, "  \"files\": [", "  ],");
        foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
        {
            yield return failure;
        }
    }
}

string[] ExpectedCandidates(string caseDirectory) =>
    File.ReadAllLines(Path.Combine(caseDirectory, "README.md"))
        .SkipWhile(line => line != "```json")
        .Skip(1)
        .TakeWhile(line => line != "```")
        .ToArray();

string[] ExpectedWarnings(string caseDirectory) =>
    File.ReadAllLines(Path.Combine(caseDirectory, "README.md"))
        .SkipWhile(line => line != "```warnings")
        .Skip(1)
        .TakeWhile(line => line != "```")
        .ToArray();

string[] ExpectedNotInBaseline(string caseDirectory) =>
    File.ReadAllLines(Path.Combine(caseDirectory, "README.md"))
        .SkipWhile(line => line != "```identities")
        .Skip(1)
        .TakeWhile(line => line != "```")
        .ToArray();

IEnumerable<string> GeneratedFilesFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "untracked");
    using var repository = FixtureRepository(caseDirectory, commitHead: false);
    CommitGeneratedFilesWithMembers(repository);
    WriteGeneratedFiles(repository.Root);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, CommitOptions);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var lines = File.Exists(output) ? File.ReadAllLines(output) : [];
    var actualFiles = Section(lines, "  \"files\": [", "  ],");
    string[] expectedFiles = ["    {\"path\":\"src/Acme/Widget.Extra.cs\",\"status\":\"added\"}"];
    foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
    {
        yield return failure;
    }

    var actualCandidates = Section(lines, "  \"candidates\": [", "  ]", trimmed: true);
    var expectedCandidates = ExpectedCandidates(caseDirectory);
    foreach (var failure in SequenceFailures("candidates", expectedCandidates, actualCandidates))
    {
        yield return failure;
    }
}

void CommitGeneratedFilesWithMembers(ScratchRepository repository)
{
    const string members = "namespace Acme { public abstract partial class Widget { public abstract void Gone(); } }\n";
    WriteSource(repository.Root, "src/Acme/bin/Debug/Built.cs", members);
    WriteSource(repository.Root, "src/Acme/obj/Debug/Intermediate.cs", members);
    WriteSource(repository.Root, "src/Acme/Widget.g.cs", members);
    WriteSource(repository.Root, "src/Acme/Tool.cs", "// <auto-generated>\n// by a tool\n// </auto-generated>\n" + members);
    repository.Git("add", "-f", "src/Acme/bin", "src/Acme/obj", "src/Acme/Widget.g.cs", "src/Acme/Tool.cs");
    repository.Git("commit", "-q", "-m", "generated");
}

void WriteGeneratedFiles(string root)
{
    WriteSource(root, "src/Acme/bin/Debug/Built.cs", "namespace Acme { public class Built { } }\n");
    WriteSource(root, "src/Acme/obj/Debug/Intermediate.cs", "namespace Acme { public class Intermediate { } }\n");
    WriteSource(root, "src/Acme/Widget.g.cs", "namespace Acme { public partial class Widget { } }\n");
    WriteSource(root, "src/Acme/Tool.cs", "// <auto-generated>\n// by a tool\n// </auto-generated>\nnamespace Acme { public class Tool { } }\n");
}

void WriteSource(string root, string relativePath, string content)
{
    var path = Path.Combine(root, relativePath);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path, content);
}

IEnumerable<string> FilesUntrackedFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "untracked");
    using var repository = FixtureRepository(caseDirectory, commitHead: false);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, CommitOptions);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var lines = File.Exists(output) ? File.ReadAllLines(output) : [];
    var actualFiles = Section(lines, "  \"files\": [", "  ],");
    string[] expectedFiles = ["    {\"path\":\"src/Acme/Widget.Extra.cs\",\"status\":\"added\"}"];
    foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
    {
        yield return failure;
    }
}

IEnumerable<string> FilesWorkingTreeFailures()
{
    var caseDirectory = Path.Combine(repositoryRoot, ".claude", "test-fixtures", "modules-api-diff", "moves");
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: false);
    repository.Git("add", "-A");
    PrepareFixture(repository, caseDirectory);
    var scopeBase = repository.Git("rev-parse", "HEAD").Trim();

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, CommitOptions);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var lines = File.Exists(output) ? File.ReadAllLines(output) : [];
    var expectedFiles = new[]
    {
        "    {\"path\":\"src/Acme/Inner/Moved.cs\",\"status\":\"added\"},",
        "    {\"path\":\"src/Acme/Moved.cs\",\"status\":\"deleted\"},",
        "    {\"path\":\"src/Acme/Parted.Extra.cs\",\"status\":\"modified\"},",
        "    {\"path\":\"src/Acme/Parted.cs\",\"status\":\"modified\"},",
        "    {\"path\":\"src/Acme/Shifted.cs\",\"status\":\"deleted\"},",
        "    {\"path\":\"src/Other/Shifted.cs\",\"status\":\"added\"}",
    };
    var actualFiles = Section(lines, "  \"files\": [", "  ],");
    foreach (var failure in SequenceFailures("files", expectedFiles, actualFiles))
    {
        yield return failure;
    }

    if (!lines.Contains($"  \"scope\": {{\"base\":\"{scopeBase}\",\"head\":null,\"paths\":[]}},"))
    {
        yield return "expected the scope to hold the base sha, a null head and no paths";
    }
}

IEnumerable<string> InternalFaultFailures()
{
    using var repository = SyntheticRepository.Create(repositoryRoot, """{"schema":"refactor-modules-record","schema_version":1,"types":[{"identity":1}]}""");
    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    var previous = "previous candidates\n"u8.ToArray();
    File.WriteAllBytes(output, previous);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, CommitOptions);

    if (run.ExitCode != 70)
    {
        yield return $"expected exit 70, got {run.ExitCode}";
    }

    var stderrLines = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    if (stderrLines.Length != 1 || !stderrLines[0].StartsWith("modules-api-diff: fault: InvalidOperationException: ", StringComparison.Ordinal))
    {
        yield return $"expected one stderr line 'modules-api-diff: fault: InvalidOperationException: ...', got '{run.Stderr.Trim()}'";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    if (!File.ReadAllBytes(output).SequenceEqual(previous))
    {
        yield return "expected the previous output to be byte-identical";
    }

    if (File.Exists(output + ".tmp"))
    {
        yield return "expected no temporary output file";
    }
}

IEnumerable<string> EmptyScopeFailures()
{
    using var repository = SyntheticRepository.Create(repositoryRoot, ValidBaseline);
    var output = Path.Combine(repository.Root, ".work", "modules", "out.json");
    File.WriteAllText(output, "an earlier file");
    var scopeBase = repository.Git("rev-parse", "HEAD").Trim();

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, CommitOptions);

    if (run.ExitCode != 0)
    {
        yield return $"expected exit 0, got {run.ExitCode}: {run.Stderr}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var bytes = File.Exists(output) ? File.ReadAllBytes(output) : [];
    if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
    {
        yield return "expected no byte order mark";
    }

    var expected = string.Join("\n",
        "{",
        "  \"schema\": \"refactor-modules-api-candidates\",",
        "  \"schema_version\": 2,",
        $"  \"scope\": {{\"base\":\"{scopeBase}\",\"head\":null,\"paths\":[]}},",
        "  \"files\": [],",
        "  \"not_in_baseline\": [],",
        "  \"candidates\": []",
        "}") + "\n";
    var actual = new System.Text.UTF8Encoding(false).GetString(bytes);
    if (actual != expected)
    {
        yield return $"expected the candidate file {expected.Replace("\n", "\\n")}, got {actual.Replace("\n", "\\n").Replace("\r", "\\r")}";
    }

    if (Directory.GetFiles(Path.GetDirectoryName(output)!).Any(file => file != output))
    {
        yield return "expected no temporary file left beside the output";
    }
}

IEnumerable<string> PathRefusedFailures(string path)
{
    using var repository = SyntheticRepository.Create(repositoryRoot, ValidBaseline);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, [.. CommitOptions, "--path", path]);

    foreach (var failure in RefusedFailures(run, "--path"))
    {
        yield return failure;
    }

    foreach (var failure in NothingWrittenFailures(repository.Root))
    {
        yield return failure;
    }
}

IEnumerable<string> PathAcceptedFailures(string path)
{
    using var repository = SyntheticRepository.Create(repositoryRoot, ValidBaseline);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, [.. CommitOptions, "--path", path]);

    if (run.Stderr.Contains("modules-api-diff: usage:", StringComparison.Ordinal))
    {
        yield return $"expected the path check to accept {path}, got: {run.Stderr}";
    }
}

IEnumerable<string> RevisionRefusedFailures(string[] revisionOptions, string named)
{
    using var repository = SyntheticRepository.Create(repositoryRoot, ValidBaseline);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, ["--out", OutputArgument, "--baseline", "b.json", .. revisionOptions]);

    foreach (var failure in RefusedFailures(run, named))
    {
        yield return failure;
    }

    foreach (var failure in NothingWrittenFailures(repository.Root))
    {
        yield return failure;
    }
}

IEnumerable<string> BaselineRefusedFailures(string? baselineContent)
{
    using var repository = SyntheticRepository.Create(repositoryRoot, baselineContent);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, ValidOptions);

    foreach (var failure in RefusedFailures(run, "--baseline"))
    {
        yield return failure;
    }

    foreach (var failure in NothingWrittenFailures(repository.Root))
    {
        yield return failure;
    }
}

void MakeModulesDirectory(string root) => Directory.CreateDirectory(Path.Combine(root, ".work", "modules"));

void PrepareFixture(ScratchRepository repository, string caseDirectory)
{
    MakeModulesDirectory(repository.Root);
    File.Copy(Path.Combine(caseDirectory, "baseline.json"), Path.Combine(repository.Root, "b.json"));
}

ScratchRepository FixtureRepository(string caseDirectory, bool commitHead)
{
    var repository = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: commitHead);
    PrepareFixture(repository, caseDirectory);
    return repository;
}

string[] Section(string[] lines, string header, string terminator, bool trimmed = false)
{
    var start = Array.IndexOf(lines, header);
    var section = start < 0 ? [] : lines.Skip(start + 1).TakeWhile(line => line != terminator);
    return (trimmed ? section.Select(line => line.Trim().TrimEnd(',')) : section).ToArray();
}

IEnumerable<string> SequenceFailures(string label, string[] expected, string[] actual)
{
    if (!actual.SequenceEqual(expected))
    {
        yield return $"expected {label} {string.Join("|", expected)}, got {string.Join("|", actual)}";
    }
}

string[] StderrLines(ProcessRun run) => run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

IEnumerable<string> RefusedFailures(ProcessRun run, string named, string? described = null)
{
    if (run.ExitCode != 2)
    {
        yield return $"expected exit 2, got {run.ExitCode}";
    }

    var lines = StderrLines(run);
    if (lines.Length < 2 || !lines[0].StartsWith("modules-api-diff: usage: ", StringComparison.Ordinal) || !lines[0].Contains(named))
    {
        yield return $"expected the first stderr line to be 'modules-api-diff: usage: {{reason}}' naming {described ?? named}, got: {run.Stderr}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }
}

IEnumerable<string> OutRefusedFailures(Func<string, string> outPath, Action<string> prepare)
{
    using var caseDirectory = CaseDirectory.Create(repositoryRoot);
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true);
    prepare(repository.Root);
    var output = outPath(repository.Root);
    var before = FilesUnder(repository.Root);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, ["--out", output, "--baseline", "b.json", "--base", "abc"]);

    var failures = new List<string>(RefusedFailures(run, "--out"));

    if (!before.SequenceEqual(FilesUnder(repository.Root)) || File.Exists(output))
    {
        failures.Add("expected no output file");
    }

    if (File.Exists(output))
    {
        File.Delete(output);
    }

    return failures;
}

IEnumerable<string> RootRefusedFailures()
{
    using var caseDirectory = CaseDirectory.Create(repositoryRoot);
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true);
    var subdirectory = Path.Combine(repository.Root, "src");
    var modules = Path.Combine(subdirectory, ".work", "modules");
    Directory.CreateDirectory(modules);
    var output = Path.Combine(modules, "x.json");
    var before = FilesUnder(repository.Root);

    var run = ProcessRun.Invoke(subdirectory, apiDiffPath, ["--out", output, "--baseline", "b.json", "--base", "abc"]);

    foreach (var failure in RefusedFailures(run, "root check", "the root check"))
    {
        yield return failure;
    }

    if (!before.SequenceEqual(FilesUnder(repository.Root)) || File.Exists(output))
    {
        yield return "expected no output file";
    }
}

IEnumerable<string> OutAcceptedFailures(Func<string, string> outPath, Action<string> prepare)
{
    using var caseDirectory = CaseDirectory.Create(repositoryRoot);
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true);
    prepare(repository.Root);
    File.WriteAllText(Path.Combine(repository.Root, "b.json"), ValidBaseline);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, ["--out", outPath(repository.Root), "--baseline", "b.json", "--base", "HEAD"]);

    if (run.Stderr.Contains("modules-api-diff: usage:", StringComparison.Ordinal))
    {
        yield return $"expected the output check to accept the path, got: {run.Stderr}";
    }
}

static string[] FilesUnder(string root) =>
    Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Where(entry => !entry.Contains($"{Path.DirectorySeparatorChar}.git{Path.DirectorySeparatorChar}") && !entry.EndsWith($"{Path.DirectorySeparatorChar}.git", StringComparison.Ordinal))
        .Order()
        .ToArray();

IEnumerable<string> UsageFailures(string[] options, string named)
{
    using var caseDirectory = CaseDirectory.Create(repositoryRoot);
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, options);

    foreach (var failure in RefusedFailures(run, named))
    {
        yield return failure;
    }

    var lines = StderrLines(run);
    if (lines.Length < 2 || lines[1] != UsageLine)
    {
        yield return $"expected the usage line second, got: {run.Stderr}";
    }

    foreach (var failure in NothingWrittenFailures(repository.Root))
    {
        yield return failure;
    }
}

IEnumerable<string> NoUsageErrorFailures(string[] options)
{
    using var repository = SyntheticRepository.Create(repositoryRoot, ValidBaseline);

    var run = ProcessRun.Invoke(repository.Root, apiDiffPath, options);

    if (run.Stderr.Contains("modules-api-diff: usage:", StringComparison.Ordinal))
    {
        yield return $"expected repeated --path and a single --head to parse, got: {run.Stderr}";
    }
}

IEnumerable<string> NothingWrittenFailures(string root)
{
    if (File.Exists(Path.Combine(root, ".work", "modules", "out.json")))
    {
        yield return "expected no output file";
    }
}

void Row(string name, Func<IEnumerable<string>> assertions)
{
    var failures = new List<string>();
    try
    {
        failures.AddRange(assertions());
    }
    catch (Exception exception)
    {
        failures.Add($"unexpected {exception.GetType().Name}: {exception.Message}");
    }

    foreach (var failure in failures)
    {
        Console.WriteLine($"FAIL {name}: {failure}");
    }

    if (failures.Count > 0)
    {
        failedRows++;
    }
    else
    {
        passedRows++;
    }
}

IEnumerable<string> PreCheckFailures(ProcessRun run)
{
    if (!ApiDiffExitStatuses.Contains(run.ExitCode))
    {
        yield return $"exit status {run.ExitCode} is not one of 0, 2 or 70";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "standard output is not empty";
    }
}

IEnumerable<string> ScratchRepositoryFailures()
{
    //Arrange
    var gitignorePath = Path.Combine(repositoryRoot, ".work", ".gitignore");
    var gitignoreBefore = File.Exists(gitignorePath) ? File.ReadAllText(gitignorePath) : null;
    var workTests = Path.Combine(repositoryRoot, ".work", "tests");
    var failures = new List<string>();
    string root;
    using var caseDirectory = CaseDirectory.Create(repositoryRoot);

    //Act
    using (var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true))
    {
        root = repository.Root;

        //Assert
        failures.AddRange(LayoutFailures(repository, workTests));
    }

    if (Directory.Exists(root))
    {
        failures.Add("expected the root to be deleted after the row");
    }

    if (!File.Exists(gitignorePath))
    {
        failures.Add("expected .work/.gitignore to exist");
    }
    else if (File.ReadAllText(gitignorePath) != (gitignoreBefore ?? "*"))
    {
        failures.Add("expected .work/.gitignore to hold * when created and to be unchanged when it existed");
    }

    failures.AddRange(UncommittedHeadFailures(caseDirectory.Path));
    failures.AddRange(GitFailureFailures(caseDirectory.Path));
    return failures;
}

IEnumerable<string> LayoutFailures(ScratchRepository repository, string workTests)
{
    if (!Path.GetFullPath(repository.Root).StartsWith(workTests + Path.DirectorySeparatorChar, StringComparison.Ordinal))
    {
        yield return $"expected the root under {workTests}, got {repository.Root}";
    }

    if (Path.GetFullPath(repository.Root).StartsWith(Path.GetTempPath(), StringComparison.Ordinal))
    {
        yield return "expected the root not to lie under the operating system's temporary directory";
    }

    var commits = repository.Git("rev-list", "--count", "HEAD").Trim();
    if (commits != "2")
    {
        yield return $"expected a base commit and a head commit, got {commits} commit(s)";
    }

    var baseKept = repository.Git("show", "HEAD~1:src/Acme/Kept.cs");
    if (!baseKept.Contains("Before"))
    {
        yield return "expected the base commit to hold the base content of src/Acme/Kept.cs";
    }

    var baseRemoved = repository.Git("show", "HEAD~1:src/Acme/Removed.cs");
    if (!baseRemoved.Contains("Gone"))
    {
        yield return "expected the base commit to hold src/Acme/Removed.cs";
    }

    var headKept = File.ReadAllText(Path.Combine(repository.Root, "src", "Acme", "Kept.cs"));
    if (!headKept.Contains("After"))
    {
        yield return "expected head's content of src/Acme/Kept.cs laid over the base";
    }

    if (File.Exists(Path.Combine(repository.Root, "src", "Acme", "Removed.cs")))
    {
        yield return "expected src/Acme/Removed.cs, absent from head, to be deleted";
    }

    if (!File.Exists(Path.Combine(repository.Root, "src", "Acme", "Added.cs")))
    {
        yield return "expected src/Acme/Added.cs, present only in head, to exist";
    }

    var status = repository.Git("status", "--porcelain").Trim();
    if (status.Length > 0)
    {
        yield return $"expected a clean working tree after the head commit, got: {status}";
    }
}

IEnumerable<string> UncommittedHeadFailures(string caseDirectory)
{
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: false);
    var commits = repository.Git("rev-list", "--count", "HEAD").Trim();
    if (commits != "1")
    {
        yield return $"expected only the base commit without a head commit, got {commits}";
    }

    if (repository.Git("status", "--porcelain").Trim().Length == 0)
    {
        yield return "expected head's changes to be left in the working tree";
    }
}

IEnumerable<string> GitFailureFailures(string caseDirectory)
{
    using var repository = ScratchRepository.Build(repositoryRoot, caseDirectory, commitHead: false);
    var threw = false;
    try
    {
        repository.Git("no-such-subcommand");
    }
    catch (InvalidOperationException)
    {
        threw = true;
    }

    if (!threw)
    {
        yield return "expected a git failure to throw";
    }
}

static class RepositoryLocator
{
    public static string Root([CallerFilePath] string scriptPath = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(scriptPath)!, "..", "..", ".."));
}

sealed class CaseDirectory : IDisposable
{
    CaseDirectory(string path) => Path = path;

    public string Path { get; }

    public static CaseDirectory Create(string repositoryRoot)
    {
        var path = System.IO.Path.Combine(ScratchRepository.PrepareWorkDirectory(repositoryRoot), $"case-{Guid.NewGuid():N}");
        Write(path, "base/src/Acme/Kept.cs", "public class Before { }\n");
        Write(path, "base/src/Acme/Removed.cs", "public class Gone { }\n");
        Write(path, "head/src/Acme/Kept.cs", "public class After { }\n");
        Write(path, "head/src/Acme/Added.cs", "public class New { }\n");
        return new CaseDirectory(path);
    }

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, true);
        }
    }

    static void Write(string root, string relativePath, string content)
    {
        var file = System.IO.Path.Combine(root, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        File.WriteAllText(file, content);
    }
}

sealed class SyntheticRepository : IDisposable
{
    readonly CaseDirectory caseDirectory;
    readonly ScratchRepository repository;

    SyntheticRepository(CaseDirectory caseDirectory, ScratchRepository repository)
    {
        this.caseDirectory = caseDirectory;
        this.repository = repository;
    }

    public string Root => repository.Root;

    public string Git(params string[] arguments) => repository.Git(arguments);

    public static SyntheticRepository Create(string repositoryRoot, string? baseline)
    {
        var caseDirectory = CaseDirectory.Create(repositoryRoot);
        var repository = ScratchRepository.Build(repositoryRoot, caseDirectory.Path, commitHead: true);
        Directory.CreateDirectory(System.IO.Path.Combine(repository.Root, ".work", "modules"));
        if (baseline is not null)
        {
            File.WriteAllText(System.IO.Path.Combine(repository.Root, "b.json"), baseline);
        }

        return new SyntheticRepository(caseDirectory, repository);
    }

    public void Dispose()
    {
        repository.Dispose();
        caseDirectory.Dispose();
    }
}

sealed class ScratchRepository : IDisposable
{
    const string FixedDate = "2020-01-01T00:00:00+0000";

    bool fixedCommitIdentity;

    ScratchRepository(string root) => Root = root;

    public string Root { get; }

    public static string PrepareWorkDirectory(string repositoryRoot)
    {
        var workDirectory = Path.Combine(repositoryRoot, ".work");
        var workTests = Path.Combine(workDirectory, "tests");
        Directory.CreateDirectory(workTests);
        var gitignore = Path.Combine(workDirectory, ".gitignore");
        if (!File.Exists(gitignore))
        {
            File.WriteAllText(gitignore, "*");
        }

        return workTests;
    }

    public static ScratchRepository Build(string repositoryRoot, string caseDirectory, bool commitHead, bool reverseCreationOrder = false, bool fixedCommitIdentity = false)
    {
        var root = Path.Combine(PrepareWorkDirectory(repositoryRoot), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var repository = new ScratchRepository(root);
        try
        {
            repository.Git("init", "-q");
            repository.Git("config", "user.email", "tests@example.com");
            repository.Git("config", "user.name", "tests");
            repository.Git("config", "commit.gpgsign", "false");
            repository.fixedCommitIdentity = fixedCommitIdentity;
            CopyTree(Path.Combine(caseDirectory, "base"), root, reverseCreationOrder);
            repository.Commit("base");
            LayHeadOver(Path.Combine(caseDirectory, "head"), root, reverseCreationOrder);
            if (commitHead)
            {
                repository.Commit("head");
                LayWorkingTreeOver(Path.Combine(caseDirectory, "working"), root);
            }
        }
        catch
        {
            repository.Dispose();
            throw;
        }

        return repository;
    }

    public string Git(params string[] arguments)
    {
        var result = ProcessRun.Run("git", Root, arguments, fixedCommitIdentity ? FixedIdentityEnvironment() : null);
        if (result.ExitCode != 0)
        {
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {result.Stderr}");
        }

        return result.Stdout;
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }
    }

    static Dictionary<string, string> FixedIdentityEnvironment() => new()
    {
        ["GIT_AUTHOR_DATE"] = FixedDate,
        ["GIT_COMMITTER_DATE"] = FixedDate,
        ["GIT_AUTHOR_NAME"] = "tests",
        ["GIT_AUTHOR_EMAIL"] = "tests@example.com",
        ["GIT_COMMITTER_NAME"] = "tests",
        ["GIT_COMMITTER_EMAIL"] = "tests@example.com",
    };

    void Commit(string message)
    {
        Git("add", "-A");
        Git("commit", "-q", "--allow-empty", "-m", message);
    }

    static void LayWorkingTreeOver(string working, string root)
    {
        if (Directory.Exists(working))
        {
            CopyTree(working, root, false);
        }
    }

    static void LayHeadOver(string head, string root, bool reverseCreationOrder)
    {
        foreach (var entry in Directory.GetFileSystemEntries(root).Where(e => Path.GetFileName(e) != ".git"))
        {
            if (Directory.Exists(entry))
            {
                Directory.Delete(entry, true);
            }
            else
            {
                File.Delete(entry);
            }
        }

        CopyTree(head, root, reverseCreationOrder);
    }

    static void CopyTree(string source, string destination, bool reverseCreationOrder)
    {
        var files = Directory.GetFiles(source, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal);
        foreach (var file in reverseCreationOrder ? files.Reverse() : files)
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }
}

sealed record DeterminismResult(byte[]? Bytes, string Stderr, string? Failure);

sealed record ProcessRun(int ExitCode, string Stdout, string Stderr)
{
    public static ProcessRun Invoke(string workingDirectory, string script, string[] scriptArgs) =>
        Run("dotnet", workingDirectory, ["run", script, "--", .. scriptArgs]);

    public static ProcessRun Run(string fileName, string workingDirectory, IEnumerable<string> arguments, IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[name] = value;
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException($"could not start {fileName}");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new ProcessRun(process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }
}
