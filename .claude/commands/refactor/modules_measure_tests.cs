#nullable enable
using System.Diagnostics;

// The sibling test script for modules_measure.cs. No test framework: it is a plain file-based app
// that runs the measurement script as a child process, checks each row's assertions against the
// exit status, standard output, standard error and the record, and reports.

const string MeasureScript = ".claude/commands/refactor/modules_measure.cs";
int[] MeasureExitStatuses = [0, 2, 3, 70];

var repositoryRoot = Directory.GetCurrentDirectory();
var failedRows = 0;
var passedRows = 0;

var preCheck = MeasureRun.Invoke(repositoryRoot, MeasureScript, []);
var preCheckFailures = PreCheckFailures(preCheck).ToList();
if (preCheckFailures.Count > 0)
{
    Console.WriteLine($"FAIL measure-runs: the measurement script did not run: {string.Join("; ", preCheckFailures)}");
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
    Row("materialise-graph", MaterialiseGraphFailures);
    Row("materialise-missing", MaterialiseMissingFailures);
    Row("usage-missing-root", () => UsageRefusalFailures(fixture => ["--out", fixture.OutPath]));
    Row("usage-missing-out", () => UsageRefusalFailures(fixture => ["--root", fixture.Root]));
    Row("usage-no-value", () => UsageRefusalFailures(fixture => ["--root", fixture.Root, "--out"]));
    Row("usage-unknown-option", () => UsageRefusalFailures(fixture => ["--root", fixture.Root, "--out", fixture.OutPath, "--bogus", "x"]));
    Row("usage-repeated-root", () => UsageRefusalFailures(fixture =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);
        return ["--root", fixture.Root, "--out", fixture.OutPath, "--root", "/elsewhere"];
    }));
    Row("usage-root-missing", () => UsageRefusalFailures(
        fixture => ["--root", fixture.MissingRoot, "--out", fixture.OutPath],
        fixture => fixture.MissingRoot));
    Row("usage-root-file", () => UsageRefusalFailures(
        fixture => ["--root", fixture.RootFile, "--out", fixture.OutPath],
        fixture => fixture.RootFile));
    Row("usage-out-outside", OutsideFailures);
    Row("usage-out-not-json", () => OutputRefusalFailures("r.txt", createAsDirectory: false));
    Row("usage-out-no-parent", () => OutputRefusalFailures(Path.Combine("missing", "r.json"), createAsDirectory: false));
    Row("usage-out-directory", () => OutputRefusalFailures("d.json", createAsDirectory: true));
    Row("out-accepted-specs", () => AcceptedFailures(fixture => Path.Combine(fixture.Root, "specs", "s", "r.json")));
    Row("out-accepted-work-modules", () => AcceptedFailures(fixture => fixture.OutPath));
    Row("no-src", NoSrcFailures);
    Row("record-layout", RecordLayoutFailures);
    Row("graph-projects", GraphProjectsFailures);
    Row("graph-references", GraphReferencesFailures);
    Row("graph-condition-external", GraphConditionExternalFailures);
    Row("graph-coupling", GraphCouplingFailures);
    Row("faults-unresolved", FaultsUnresolvedFailures);
    Row("faults-unevaluated", FaultsUnevaluatedFailures);
    Row("faults-unparseable", FaultsUnparseableFailures);
    Row("faults-cycle", FaultsCycleFailures);
    Row("types-counted-files", TypesCountedFilesFailures);
    Row("types-lines", TypesLinesFailures);
    Row("types-kinds", TypesKindsFailures);
    Row("types-comments", TypesCommentsFailures);
    Row("types-literals", TypesLiteralsFailures);
    Row("types-visibility", TypesVisibilityFailures);
    Row("types-namespaces", TypesNamespacesFailures);
    Row("types-identity", TypesIdentityFailures);
    Row("types-headers", TypesHeadersFailures);
    Row("types-if-groups", TypesIfGroupsFailures);
    Row("types-defensive-text", TypesDefensiveTextFailures);
    Row("types-unterminated-literal", TypesUnterminatedLiteralFailures);
    Row("types-partial-base-list", TypesPartialBaseListFailures);
    Row("marker-forms", MarkerFormsFailures);
    Row("marker-non-forms", MarkerNonFormsFailures);
    Row("seams-hooks", SeamsHooksFailures);
    Row("seams-deriving", SeamsDerivingFailures);
    Row("seams-order", SeamsOrderFailures);
    Row("tests-counted", TestsCountedFailures);
    Row("tests-not-counted", TestsNotCountedFailures);
    Row("tests-entries", TestsEntriesFailures);
    Row("ivt", IvtFailures);
    Row("ivt-props", IvtPropsFailures);
    Row("ivt-props-unparseable", IvtPropsUnparseableFailures);
    Row("internal-fault", InternalFaultFailures);
    Row("candidates-hub", CandidatesHubFailures);
    Row("candidates-by-necessity", CandidatesByNecessityFailures);
    Row("candidates-seam", CandidatesSeamFailures);
    Row("candidates-pinning", CandidatesPinningFailures);
    Row("candidates-spurious", CandidatesSpuriousFailures);
    Row("candidates-duplicated", CandidatesDuplicatedFailures);
    Row("candidates-u1-u2", CandidatesUsingAndQualifiedFailures);
    Row("candidates-u3-u4", CandidatesU3U4Failures);
    Row("candidates-order-rules", CandidatesOrderRulesFailures);
    Row("determinism", DeterminismFailures);
    Row("repository", RepositoryFailures);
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

IEnumerable<string> RepositoryFailures()
{
    //Arrange
    const int SLOW_RUN_SECONDS = 60;
    var workDirectory = Path.Combine(repositoryRoot, ".work");
    var outDirectory = Path.Combine(workDirectory, "modules");
    var outPath = Path.Combine(outDirectory, "repository-row.json");
    Directory.CreateDirectory(outDirectory);
    var gitignore = Path.Combine(workDirectory, ".gitignore");
    if (!File.Exists(gitignore))
    {
        File.WriteAllText(gitignore, "*");
    }

    //Act
    var stopwatch = Stopwatch.StartNew();
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", repositoryRoot, "--out", outPath]);
    stopwatch.Stop();
    var firstText = File.Exists(outPath) ? File.ReadAllText(outPath) : "";
    var secondRun = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", repositoryRoot, "--out", outPath]);
    var secondText = File.Exists(outPath) ? File.ReadAllText(outPath) : "";

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}: {run.Stderr}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(firstText);
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var totals = record["totals"];
    var edges = record["edges"]?.AsArray() ?? [];
    if (totals?["ct"]?.GetValue<int>() != 2 * edges.Count || totals?["edges"]?.GetValue<int>() != edges.Count)
    {
        yield return $"expected ct {totals?["ct"]} to be twice the {edges.Count} edges";
    }

    var moduleNames = (record["modules"]?.AsArray() ?? []).Select(module => module?["name"]?.GetValue<string>()).ToHashSet();
    foreach (var edge in edges)
    {
        foreach (var endpoint in new[] { "from", "to" })
        {
            var name = edge?[endpoint]?.GetValue<string>();
            if (!moduleNames.Contains(name))
            {
                yield return $"expected edge {endpoint} {name} to be a module";
            }
        }
    }

    if (secondRun.ExitCode != 0 || secondText != firstText)
    {
        yield return "expected a second run to exit 0 and write a byte-identical record";
    }

    foreach (var line in RepositoryFigureLines(record))
    {
        Console.WriteLine($"INFO repository: {line}");
    }

    foreach (var warning in run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries))
    {
        Console.WriteLine($"INFO repository: script warning: {warning}");
    }

    if (stopwatch.Elapsed.TotalSeconds > SLOW_RUN_SECONDS)
    {
        Console.WriteLine($"WARN repository: the run took {stopwatch.Elapsed.TotalSeconds:F1} s, over {SLOW_RUN_SECONDS} s");
    }
}

IEnumerable<string> RepositoryFigureLines(System.Text.Json.Nodes.JsonObject record)
{
    var modules = record["modules"]?.AsArray() ?? [];
    var brighter = modules.FirstOrDefault(module => module?["name"]?.GetValue<string>() == "Paramore.Brighter");
    yield return $"Paramore.Brighter ce={brighter?["ce"]} ca={brighter?["ca"]} i={brighter?["i"]}";

    var injection = modules.FirstOrDefault(module => module?["name"]?.GetValue<string>() == "Paramore.Brighter.Extensions.DependencyInjection");
    yield return $"Paramore.Brighter.Extensions.DependencyInjection ca={injection?["ca"]}";

    var coreTests = (record["test_projects"]?.AsArray() ?? []).FirstOrDefault(project => project?["name"]?.GetValue<string>() == "Paramore.Brighter.Core.Tests");
    yield return $"Paramore.Brighter.Core.Tests src_modules={coreTests?["src_modules"]}";

    var types = record["types"]?.AsArray() ?? [];
    foreach (var identity in new[] { "Paramore.Brighter.CommandProcessor", "Paramore.Brighter.OutboxProducerMediator`2" })
    {
        var matches = types.Where(type => type?["identity"]?.GetValue<string>() == identity).ToArray();
        var visibility = string.Join(",", matches.Select(type => type?["visibility"]?.GetValue<string>()));
        var declarations = matches.Sum(type => type?["declarations"]?.AsArray().Count ?? 0);
        yield return $"{identity} entries={matches.Length} visibility={visibility} declarations={declarations}";
    }

    var seam = (record["seams"]?.AsArray() ?? []).FirstOrDefault(candidate => candidate?["identity"]?.GetValue<string>() == "Paramore.Brighter.RelationDatabaseOutbox");
    var deriving = seam?["deriving_modules"]?.AsArray().Count;
    yield return $"RelationDatabaseOutbox hooks={seam?["hooks"]} deriving_modules={deriving}";

    yield return $"totals.internals_visible_to={record["totals"]?["internals_visible_to"]}";
}

IEnumerable<string> MaterialiseGraphFailures()
{
    //Arrange
    var workTests = Path.Combine(repositoryRoot, ".work", "tests");
    var gitignorePath = Path.Combine(repositoryRoot, ".work", ".gitignore");
    var gitignoreBefore = File.Exists(gitignorePath) ? File.ReadAllText(gitignorePath) : null;
    var failures = new List<string>();
    string root;

    //Act
    using (var fixture = FixtureMaterialiser.Materialise(repositoryRoot, "graph"))
    {
        root = fixture.Root;

        //Assert
        foreach (var expected in new[] { "src/A/A.csproj", "tests/A.Tests/A.Tests.csproj" })
        {
            if (!File.Exists(Path.Combine(root, expected)))
            {
                failures.Add($"expected {expected} in the materialised root");
            }
        }

        var leftovers = Directory.GetFiles(root, "*.fixture", SearchOption.AllDirectories);
        if (leftovers.Length > 0)
        {
            failures.Add($"expected no file ending .fixture, found {leftovers.Length}");
        }

        if (!Path.GetFullPath(root).StartsWith(workTests + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            failures.Add($"expected the root under {workTests}, got {root}");
        }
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

    return failures;
}

IEnumerable<string> MaterialiseMissingFailures()
{
    //Arrange
    var workTests = Path.Combine(repositoryRoot, ".work", "tests");
    var entriesBefore = Directory.Exists(workTests) ? Directory.GetDirectories(workTests).Length : 0;

    //Act
    var threw = false;
    try
    {
        using var fixture = FixtureMaterialiser.Materialise(repositoryRoot, "no-such-fixture");
    }
    catch (DirectoryNotFoundException)
    {
        threw = true;
    }

    //Assert
    if (!threw)
    {
        yield return "expected a DirectoryNotFoundException for a missing fixture";
    }

    var entriesAfter = Directory.Exists(workTests) ? Directory.GetDirectories(workTests).Length : 0;
    if (entriesAfter != entriesBefore)
    {
        yield return "expected no root to be left behind for a missing fixture";
    }
}

IEnumerable<string> OutsideFailures()
{
    var unique = $"{Guid.NewGuid():N}.json";
    var cases = new (string Name, Func<MeasuredFixture, string> OutPath)[]
    {
        ("root", fixture => Path.Combine(fixture.Root, "out.json")),
        ("src", fixture => Path.Combine(fixture.Root, "src", "x.json")),
        ("temp", _ => Path.Combine(Path.GetTempPath(), unique)),
    };

    foreach (var (name, outPath) in cases)
    {
        var failures = UsageRefusalFailures(
            fixture =>
            {
                Directory.CreateDirectory(Path.Combine(fixture.Root, "src"));
                return ["--root", fixture.Root, "--out", outPath(fixture)];
            },
            fixture => outPath(fixture),
            "no-src",
            outPath);
        foreach (var failure in failures)
        {
            yield return $"{name}: {failure}";
        }
    }
}

IEnumerable<string> OutputRefusalFailures(string relativeToModules, bool createAsDirectory)
{
    string OutputOf(MeasuredFixture fixture) => Path.Combine(fixture.Root, ".work", "modules", relativeToModules);

    IEnumerable<string> DirectoryUnchanged(MeasuredFixture fixture)
    {
        if (createAsDirectory && (!Directory.Exists(OutputOf(fixture)) || Directory.EnumerateFileSystemEntries(OutputOf(fixture)).Any()))
        {
            yield return "expected the existing directory to be unchanged";
        }
    }

    return UsageRefusalFailures(
        fixture =>
        {
            Directory.CreateDirectory(createAsDirectory ? OutputOf(fixture) : Path.Combine(fixture.Root, ".work", "modules"));
            return ["--root", fixture.Root, "--out", OutputOf(fixture)];
        },
        OutputOf,
        "no-src",
        OutputOf,
        DirectoryUnchanged);
}

IEnumerable<string> AcceptedFailures(Func<MeasuredFixture, string> outPath)
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "no-src");
    var fixture = new MeasuredFixture(materialised.Root);
    var output = outPath(fixture);
    Directory.CreateDirectory(Path.GetDirectoryName(output)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", output]);

    //Assert
    if (run.ExitCode != 3)
    {
        yield return $"expected exit status 3, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    if (File.Exists(output))
    {
        yield return "expected no file at the output path";
    }
}

IEnumerable<string> RecordLayoutFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);
    File.WriteAllText(fixture.OutPath, "previous record");
    string[] expectedKeys =
    [
        "schema", "schema_version", "totals", "candidate_rules", "modules", "test_projects", "edges",
        "graph_faults", "types", "seams", "test_constructions", "internals_visible_to", "candidates",
    ];

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    if (!File.Exists(fixture.OutPath))
    {
        yield return "expected a file at the output path";
        yield break;
    }

    var bytes = File.ReadAllBytes(fixture.OutPath);
    if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
    {
        yield return "expected no byte order mark";
    }

    var text = new System.Text.UTF8Encoding(false, true).GetString(bytes);
    if (text.Contains('\r'))
    {
        yield return "expected no carriage return";
    }

    if (!text.EndsWith("}\n", StringComparison.Ordinal) || text.EndsWith("\n\n", StringComparison.Ordinal))
    {
        yield return "expected the text to end in one line feed after the closing brace";
    }

    var record = TryParseRecord(text);
    if (record == null)
    {
        yield return "expected one JSON object";
        yield break;
    }

    var keys = record.Select(property => property.Key).ToArray();
    if (!keys.SequenceEqual(expectedKeys))
    {
        yield return $"expected keys {string.Join(",", expectedKeys)}, got {string.Join(",", keys)}";
    }

    if (record["schema"]?.GetValue<string>() != "refactor-modules-record" || record["schema_version"]?.GetValue<int>() != 1)
    {
        yield return "expected schema refactor-modules-record and schema_version 1";
    }

    var lines = text.Split('\n');
    if (lines[0] != "{" || lines[^2] != "}")
    {
        yield return "expected an opening brace line and a closing brace line";
        yield break;
    }

    var keyLines = lines.Skip(1).Take(lines.Length - 3).Where(line => line.StartsWith("  \"", StringComparison.Ordinal)).ToArray();
    if (keyLines.Length != expectedKeys.Length)
    {
        yield return $"expected one line per top-level key, got {keyLines.Length}";
        yield break;
    }

    for (var index = 0; index < expectedKeys.Length; index++)
    {
        var prefix = $"  \"{expectedKeys[index]}\": ";
        if (!keyLines[index].StartsWith(prefix, StringComparison.Ordinal))
        {
            yield return $"expected key line {index + 1} to start with {prefix}, got {keyLines[index]}";
        }
    }

    foreach (var failure in ArrayLayoutFailures(lines.Skip(1).Take(lines.Length - 3).ToArray()))
    {
        yield return failure;
    }

    if (Directory.GetFiles(Path.GetDirectoryName(fixture.OutPath)!, "*.tmp").Length > 0)
    {
        yield return "expected no .tmp file to remain";
    }
}

IEnumerable<string> GraphProjectsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var modules = NamePathPairs(record["modules"]);
    string[] expectedModules = ["A=src/A/A.csproj", "B=src/B/B.csproj", "C=src/C/C.csproj", "D=src/D/D.csproj"];
    if (!modules.SequenceEqual(expectedModules))
    {
        yield return $"expected modules {string.Join(", ", expectedModules)}, got {string.Join(", ", modules)}";
    }

    var testProjects = NamePathPairs(record["test_projects"]);
    string[] expectedTestProjects = ["A.Tests=tests/A.Tests/A.Tests.csproj"];
    if (!testProjects.SequenceEqual(expectedTestProjects))
    {
        yield return $"expected test_projects {string.Join(", ", expectedTestProjects)}, got {string.Join(", ", testProjects)}";
    }

    if (modules.Concat(testProjects).Any(pair => pair.Contains("tools/X")))
    {
        yield return "expected tools/X in neither list";
    }

    if (record["totals"]?["modules"]?.GetValue<int>() != 4 || record["totals"]?["test_projects"]?.GetValue<int>() != 1)
    {
        yield return $"expected totals.modules 4 and totals.test_projects 1, got {record["totals"]?.ToJsonString()}";
    }
}

IEnumerable<string> GraphReferencesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var moduleA = record["modules"]?.AsArray().FirstOrDefault(element => element?["name"]?.GetValue<string>() == "A");
    string[] expectedToB = ["6|..\\B\\B.csproj|module|B", "7|../B/B.csproj|module|B"];
    var toB = (moduleA?["references"]?.AsArray() ?? [])
        .Where(reference => reference?["target"]?.GetValue<string>() == "B")
        .Select(reference => $"{reference?["line"]}|{reference?["include"]?.GetValue<string>()}|{reference?["kind"]?.GetValue<string>()}|{reference?["target"]?.GetValue<string>()}")
        .ToArray();
    if (!toB.SequenceEqual(expectedToB))
    {
        yield return $"expected A's references to B {string.Join(", ", expectedToB)}, got {string.Join(", ", toB)}";
    }

    var referenceKeys = (moduleA?["references"]?.AsArray() ?? [])
        .Select(reference => (Line: reference?["line"]?.GetValue<int>() ?? 0, Include: reference?["include"]?.GetValue<string>() ?? ""))
        .ToArray();
    var sortedKeys = referenceKeys.OrderBy(key => key.Line).ThenBy(key => key.Include, StringComparer.Ordinal).ToArray();
    if (!referenceKeys.SequenceEqual(sortedKeys))
    {
        yield return "expected A's references sorted by line, then include";
    }

    var edges = (record["edges"]?.AsArray() ?? [])
        .Select(edge => $"{edge?["from"]?.GetValue<string>()}->{edge?["to"]?.GetValue<string>()}")
        .ToArray();
    if (edges.Count(edge => edge == "A->B") != 1)
    {
        yield return $"expected exactly one edge A->B, got {string.Join(", ", edges)}";
    }

    var sortedEdges = edges.OrderBy(edge => edge.Split("->")[0], StringComparer.Ordinal).ThenBy(edge => edge.Split("->")[1], StringComparer.Ordinal).ToArray();
    if (!edges.SequenceEqual(sortedEdges))
    {
        yield return $"expected edges sorted by from, then to, got {string.Join(", ", edges)}";
    }
}

IEnumerable<string> GraphConditionExternalFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var edges = (record["edges"]?.AsArray() ?? [])
        .Select(edge => $"{edge?["from"]?.GetValue<string>()}->{edge?["to"]?.GetValue<string>()}")
        .ToArray();
    if (!edges.Contains("A->C"))
    {
        yield return $"expected the Conditioned reference to make edge A->C, got {string.Join(", ", edges)}";
    }

    string[] expectedEdges = ["A->B", "A->C", "B->C"];
    if (!edges.SequenceEqual(expectedEdges))
    {
        yield return $"expected only module edges {string.Join(", ", expectedEdges)}, got {string.Join(", ", edges)}";
    }

    var toTestProject = ReferenceSummaries(record, "B").Where(summary => summary.Contains("A.Tests")).ToArray();
    string[] expectedToTestProject = ["7|..\\..\\tests\\A.Tests\\A.Tests.csproj|external|tests/A.Tests/A.Tests.csproj"];
    if (!toTestProject.SequenceEqual(expectedToTestProject))
    {
        yield return $"expected B's test-project reference {string.Join(", ", expectedToTestProject)}, got {string.Join(", ", toTestProject)}";
    }

    var toTools = ReferenceSummaries(record, "C").Where(summary => summary.Contains("tools")).ToArray();
    string[] expectedToTools = ["6|..\\..\\tools\\X\\X.csproj|external|tools/X/X.csproj"];
    if (!toTools.SequenceEqual(expectedToTools))
    {
        yield return $"expected C's tools reference {string.Join(", ", expectedToTools)}, got {string.Join(", ", toTools)}";
    }
}

IEnumerable<string> GraphCouplingFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var lines = File.Exists(fixture.OutPath) ? File.ReadAllLines(fixture.OutPath) : [];
    var expectations = new (string Name, string Coupling)[]
    {
        ("A", "\"ce\":2,\"ca\":0,\"ca_tests\":1,\"i\":1.00"),
        ("B", "\"i\":0.50"),
        ("C", "\"i\":0.00"),
        ("D", "\"i\":null"),
    };
    foreach (var (name, coupling) in expectations)
    {
        var line = lines.FirstOrDefault(candidate => candidate.Contains($"\"name\":\"{name}\",\"path\":\"src/"));
        if (line == null || !line.Contains(coupling, StringComparison.Ordinal))
        {
            yield return $"expected module {name}'s record line to hold {coupling}, got {line ?? "no line"}";
        }
    }

    var totals = lines.FirstOrDefault(candidate => candidate.StartsWith("  \"totals\":", StringComparison.Ordinal));
    if (totals == null || !totals.Contains("\"edges\":3,\"ct\":6", StringComparison.Ordinal))
    {
        yield return $"expected totals to hold \"edges\":3,\"ct\":6, got {totals ?? "no totals line"}";
    }

    var testProject = lines.FirstOrDefault(candidate => candidate.Contains("\"name\":\"A.Tests\""));
    if (testProject == null || !testProject.Contains("\"src_modules\":1", StringComparison.Ordinal))
    {
        yield return $"expected A.Tests to hold \"src_modules\":1, got {testProject ?? "no line"}";
    }
}

IEnumerable<string> FaultsUnresolvedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "faults");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var faults = FaultsOfKind(record, "unresolved");
    string[] expectedFaults =
    [
        "{\"kind\":\"unresolved\",\"project\":\"src/B/B.csproj\",\"line\":7,\"include\":\"..\\\\Gone\\\\Gone.csproj\"}",
        "{\"kind\":\"unresolved\",\"project\":\"src/B/B.csproj\",\"line\":8,\"include\":\"..\\\\a\\\\A.csproj\"}",
        "{\"kind\":\"unresolved\",\"project\":\"src/B/B.csproj\",\"line\":9,\"include\":\"..\\\\..\\\\..\\\\Out\\\\Out.csproj\"}",
    ];
    if (!faults.SequenceEqual(expectedFaults))
    {
        yield return $"expected graph_faults {string.Join(", ", expectedFaults)}, got {string.Join(", ", faults)}";
    }

    var edges = (record["edges"]?.AsArray() ?? [])
        .Select(edge => $"{edge?["from"]?.GetValue<string>()}->{edge?["to"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedEdges = ["A->B", "B->A"];
    if (!edges.SequenceEqual(expectedEdges))
    {
        yield return $"expected only edges {string.Join(", ", expectedEdges)}, got {string.Join(", ", edges)}";
    }

    if (ReferenceSummaries(record, "B").Length != 1)
    {
        yield return $"expected B to keep only its reference to A, got {string.Join(", ", ReferenceSummaries(record, "B"))}";
    }
}

IEnumerable<string> FaultsUnevaluatedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "faults");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var faults = FaultsOfKind(record, "unevaluated-property");
    string[] expectedFaults = ["{\"kind\":\"unevaluated-property\",\"project\":\"src/C/C.csproj\",\"line\":6,\"include\":\"$(Foo)\\\\X.csproj\"}"];
    if (!faults.SequenceEqual(expectedFaults))
    {
        yield return $"expected graph_faults {string.Join(", ", expectedFaults)}, got {string.Join(", ", faults)}";
    }

    var edges = (record["edges"]?.AsArray() ?? []).Select(edge => edge?["from"]?.GetValue<string>()).ToArray();
    if (edges.Contains("C"))
    {
        yield return $"expected C to have no edge, got edges from {string.Join(", ", edges)}";
    }

    if (ReferenceSummaries(record, "C").Length != 0)
    {
        yield return $"expected C to hold no resolved reference, got {string.Join(", ", ReferenceSummaries(record, "C"))}";
    }
}

IEnumerable<string> FaultsUnparseableFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "faults");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var faults = FaultsOfKind(record, "unparseable");
    string[] expectedFaults = ["{\"kind\":\"unparseable\",\"project\":\"src/D/D.csproj\",\"line\":3}"];
    if (!faults.SequenceEqual(expectedFaults))
    {
        yield return $"expected graph_faults {string.Join(", ", expectedFaults)}, got {string.Join(", ", faults)}";
    }

    var module = (record["modules"]?.AsArray() ?? []).FirstOrDefault(element => element?["name"]?.GetValue<string>() == "D");
    if (module == null)
    {
        yield return "expected D to be listed in modules";
    }
    else if ((module["references"]?.AsArray().Count ?? -1) != 0)
    {
        yield return $"expected D to hold no references, got {module["references"]?.ToJsonString()}";
    }
}

IEnumerable<string> FaultsCycleFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "faults");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var faults = FaultsOfKind(record, "cycle");
    string[] expectedFaults = ["{\"kind\":\"cycle\",\"modules\":[\"A\",\"B\"]}"];
    if (!faults.SequenceEqual(expectedFaults))
    {
        yield return $"expected graph_faults {string.Join(", ", expectedFaults)}, got {string.Join(", ", faults)}";
    }

    var all = record["graph_faults"]?.AsArray() ?? [];
    if (all.FirstOrDefault()?["kind"]?.GetValue<string>() != "cycle")
    {
        yield return $"expected the cycle fault listed first, got {all.FirstOrDefault()?.ToJsonString()}";
    }

    var totals = record["totals"];
    if (totals?["cycles"]?.GetValue<int>() != 1)
    {
        yield return $"expected totals.cycles 1, got {totals?["cycles"]?.ToJsonString()}";
    }

    if (totals?["graph_faults"]?.GetValue<int>() != all.Count)
    {
        yield return $"expected totals.graph_faults {all.Count}, got {totals?["graph_faults"]?.ToJsonString()}";
    }
}

string[] FaultsOfKind(System.Text.Json.Nodes.JsonObject record, string kind) =>
    (record["graph_faults"]?.AsArray() ?? [])
        .Where(fault => fault?["kind"]?.GetValue<string>() == kind)
        .Select(fault => fault?.ToJsonString() ?? "")
        .ToArray();

string[] ReferenceSummaries(System.Text.Json.Nodes.JsonObject record, string moduleName) =>
    (record["modules"]?.AsArray().FirstOrDefault(element => element?["name"]?.GetValue<string>() == moduleName)?["references"]?.AsArray() ?? [])
        .Select(reference => $"{reference?["line"]}|{reference?["include"]?.GetValue<string>()}|{reference?["kind"]?.GetValue<string>()}|{reference?["target"]?.GetValue<string>()}")
        .ToArray();

string[] NamePathPairs(System.Text.Json.Nodes.JsonNode? array) =>
    array?.AsArray().Select(element => $"{element?["name"]}={element?["path"]}").ToArray() ?? [];

IEnumerable<string> TypesCountedFilesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var counts = (record["modules"]?.AsArray() ?? [])
        .Select(module => $"{module?["name"]?.GetValue<string>()}={module?["source_files"]?.GetValue<int>()}")
        .ToArray();
    string[] expectedCounts = ["A=4", "B=1", "B2=0", "G=5", "H=1", "I=1", "K=1", "L=1", "M=1", "P=1", "S=3", "X=7"];
    if (!counts.SequenceEqual(expectedCounts))
    {
        yield return $"expected source_files {string.Join(", ", expectedCounts)}, got {string.Join(", ", counts)}";
    }

    var types = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() is not ("G" or "H" or "I" or "K" or "L" or "M" or "P" or "S" or "X"))
        .Select(type => $"{type?["module"]?.GetValue<string>()}:{type?["name"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedTypes = ["A:Baz", "A:Explicit", "A:FileScoped", "A:Foo", "A:Line6", "A:NoModifier", "B:Only"];
    if (!types.SequenceEqual(expectedTypes))
    {
        yield return $"expected types {string.Join(", ", expectedTypes)}, got {string.Join(", ", types)}";
    }
}

IEnumerable<string> TypesLinesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var moduleLines = LineCounts(record["modules"]);
    string[] expectedModuleLines = ["A=18", "B=3", "B2=0", "G=13", "H=17", "I=21", "K=17", "L=19", "M=10", "P=483", "S=10", "X=56"];
    if (!moduleLines.SequenceEqual(expectedModuleLines))
    {
        yield return $"expected module lines {string.Join(", ", expectedModuleLines)}, got {string.Join(", ", moduleLines)}";
    }

    var testProjectLines = LineCounts(record["test_projects"]);
    string[] expectedTestProjectLines = ["A.Tests=4"];
    if (!testProjectLines.SequenceEqual(expectedTestProjectLines))
    {
        yield return $"expected test project lines {string.Join(", ", expectedTestProjectLines)}, got {string.Join(", ", testProjectLines)}";
    }
}

IEnumerable<string> TypesKindsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var kinds = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "K")
        .Select(type => $"{type?["name"]?.GetValue<string>()}={type?["kind"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedKinds =
    [
        "IKInterface=interface", "KClass=class", "KDelegate=delegate", "KEnum=enum", "KHolder=class", "KReadonly=struct",
        "KRecord=record", "KRecordClass=record", "KRecordStruct=record struct", "KRef=struct", "KSealedPartial=class",
        "KStatic=class", "KStruct=struct",
    ];
    if (!kinds.SequenceEqual(expectedKinds))
    {
        yield return $"expected kinds {string.Join(", ", expectedKinds)}, got {string.Join(", ", kinds)}";
    }
}

IEnumerable<string> TypesCommentsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var names = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "M")
        .Select(type => type?["name"]?.GetValue<string>())
        .ToArray();
    string[] expectedNames = ["AfterBlock"];
    if (!names.SequenceEqual(expectedNames))
    {
        yield return $"expected types {string.Join(", ", expectedNames)}, got {string.Join(", ", names)}";
    }
}

IEnumerable<string> TypesLiteralsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var declared = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "L")
        .Select(type => $"{type?["namespace"]?.GetValue<string>()}.{type?["name"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedDeclared = ["Lit.After", "Lit.Host"];
    if (!declared.SequenceEqual(expectedDeclared))
    {
        yield return $"expected types {string.Join(", ", expectedDeclared)}, got {string.Join(", ", declared)}";
    }
}

IEnumerable<string> MarkerFormsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "marker");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var marks = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "M")
        .Select(type => $"{type?["name"]?.GetValue<string>()}={type?["marked"]?.GetValue<bool>().ToString().ToLowerInvariant()}")
        .ToArray();
    string[] expectedMarks =
    [
        "Combined=true", "GlobalQualified=true", "Plain=true", "Qualified=true", "Split=true", "Suffixed=true",
    ];
    if (!marks.SequenceEqual(expectedMarks))
    {
        yield return $"expected marks {string.Join(", ", expectedMarks)}, got {string.Join(", ", marks)}";
    }
}

IEnumerable<string> SeamsHooksFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "seams");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var seams = (record["seams"]?.AsArray() ?? [])
        .Select(seam => $"{seam?["identity"]?.GetValue<string>()}|{seam?["module"]?.GetValue<string>()}|{seam?["hooks"]?.ToJsonString()}")
        .ToArray();
    string[] expectedSeams = ["Acme.Seams.Base|S|5"];
    if (!seams.SequenceEqual(expectedSeams))
    {
        yield return $"expected seams {string.Join(", ", expectedSeams)}, got {string.Join(", ", seams)}";
    }
}

IEnumerable<string> SeamsDerivingFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "seams");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var seams = (record["seams"]?.AsArray() ?? [])
        .Select(seam => $"{seam?["identity"]?.GetValue<string>()}|{seam?["module"]?.GetValue<string>()}|{seam?["deriving_modules"]?.ToJsonString()}")
        .ToArray();
    string[] expectedSeams = ["Acme.Seams.Base|S|[\"D1\",\"D3\"]"];
    if (!seams.SequenceEqual(expectedSeams))
    {
        yield return $"expected seams {string.Join(", ", expectedSeams)}, got {string.Join(", ", seams)}";
    }
}

IEnumerable<string> SeamsOrderFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "seams");
    File.WriteAllText(
        Path.Combine(materialised.Root, "src/S/Adapter.cs"),
        "namespace Acme.Seams;\n\npublic class Adapter\n{\n    protected virtual void Hook() { }\n}\n");
    File.WriteAllText(
        Path.Combine(materialised.Root, "src/D2/Base.cs"),
        "namespace Acme.Seams;\n\npublic class Base\n{\n    protected virtual void Hook() { }\n}\n");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var seams = (record["seams"]?.AsArray() ?? [])
        .Select(seam => $"{seam?["identity"]?.GetValue<string>()}|{seam?["module"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedSeams = ["Acme.Seams.Adapter|S", "Acme.Seams.Base|D2", "Acme.Seams.Base|S"];
    if (!seams.SequenceEqual(expectedSeams))
    {
        yield return $"expected seams {string.Join(", ", expectedSeams)}, got {string.Join(", ", seams)}";
    }
}

IEnumerable<string> CandidatesHubFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var hubs = (record["candidates"]?.AsArray() ?? [])
        .Where(entry => entry?["kind"]?.GetValue<string>() == "hub-module")
        .ToArray();
    var ids = hubs.Select(entry => entry?["id"]?.GetValue<string>()).ToArray();
    if (!ids.SequenceEqual(["hub-module:H1"]))
    {
        yield return $"expected hub-module candidates hub-module:H1 only, got {string.Join(", ", ids)}";
    }

    var h1 = hubs.FirstOrDefault(entry => entry?["subject"]?.GetValue<string>() == "H1");
    var expectedEvidence = new[] { "ca", "ce", "percent_public", "lines" };
    var evidence = h1?["evidence"]?.AsObject();
    if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(expectedEvidence))
    {
        yield return $"expected H1 evidence {string.Join(", ", expectedEvidence)}, got {evidence?.ToJsonString()}";
    }
    else if (evidence["ca"]?.ToJsonString() != "10" || evidence["ce"]?.ToJsonString() != "0" || evidence["percent_public"]?.ToJsonString() != "80.0" || evidence["lines"]?.ToJsonString() != "408")
    {
        yield return $"expected H1 evidence ca 10, ce 0, percent_public 80.0, lines 408, got {evidence.ToJsonString()}";
    }
}

IEnumerable<string> CandidatesByNecessityFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var necessities = (record["candidates"]?.AsArray() ?? [])
        .Where(entry => entry?["kind"]?.GetValue<string>() == "public-by-necessity")
        .ToArray();
    var ids = necessities.Select(entry => entry?["id"]?.GetValue<string>()).ToArray();
    string[] expectedIds = ["public-by-necessity:Acme.Candidates.Necessity.MemberDocumented", "public-by-necessity:Acme.Candidates.Necessity.TypeDocumented"];
    if (!ids.SequenceEqual(expectedIds))
    {
        yield return $"expected public-by-necessity candidates {string.Join(", ", expectedIds)}, got {string.Join(", ", ids)}";
    }

    var expectedComments = new Dictionary<string, string>
    {
        ["MemberDocumented"] = "{\"path\":\"src/Necessity/Types.cs\",\"line\":10,\"phrase\":\"not intended for direct application use\"}",
        ["TypeDocumented"] = "{\"path\":\"src/Necessity/Types.cs\",\"line\":3,\"phrase\":\"internal use only\"}",
    };
    foreach (var (name, expectedComment) in expectedComments)
    {
        var candidate = necessities.FirstOrDefault(entry => entry?["subject"]?.GetValue<string>() == $"Acme.Candidates.Necessity.{name}");
        var evidence = candidate?["evidence"]?.AsObject();
        if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(["module", "comments"]))
        {
            yield return $"expected {name} evidence module, comments, got {evidence?.ToJsonString()}";
        }
        else if (evidence["module"]?.GetValue<string>() != "Necessity" || evidence["comments"]?.AsArray().Select(comment => comment?.ToJsonString()).SequenceEqual([expectedComment]) != true)
        {
            yield return $"expected {name} evidence module Necessity and comments [{expectedComment}], got {evidence.ToJsonString()}";
        }
    }
}

IEnumerable<string> CandidatesSeamFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var seams = (record["candidates"]?.AsArray() ?? [])
        .Where(entry => entry?["kind"]?.GetValue<string>() == "inheritance-seam")
        .ToArray();
    var ids = seams.Select(entry => entry?["id"]?.GetValue<string>()).ToArray();
    if (!ids.SequenceEqual(["inheritance-seam:Acme.Candidates.Seam.Wide"]))
    {
        yield return $"expected inheritance-seam candidates inheritance-seam:Acme.Candidates.Seam.Wide only, got {string.Join(", ", ids)}";
    }

    var evidence = seams.FirstOrDefault()?["evidence"]?.AsObject();
    if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(["module", "hooks", "deriving_modules"]))
    {
        yield return $"expected Wide evidence module, hooks, deriving_modules, got {evidence?.ToJsonString()}";
    }
    else if (evidence["module"]?.GetValue<string>() != "Seam" || evidence["hooks"]?.ToJsonString() != "10" || evidence["deriving_modules"]?.ToJsonString() != "[\"Deriver\"]")
    {
        yield return $"expected Wide evidence module Seam, hooks 10, deriving_modules [\"Deriver\"], got {evidence.ToJsonString()}";
    }
}

IEnumerable<string> CandidatesPinningFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var pinned = (record["candidates"]?.AsArray() ?? [])
        .Where(entry => entry?["kind"]?.GetValue<string>() == "test-pinning")
        .ToArray();
    var ids = pinned.Select(entry => entry?["id"]?.GetValue<string>()).ToArray();
    if (!ids.SequenceEqual(["test-pinning:Acme.Candidates.Pinning.Pinned20"]))
    {
        yield return $"expected test-pinning candidates test-pinning:Acme.Candidates.Pinning.Pinned20 only, got {string.Join(", ", ids)}";
    }

    var evidence = pinned.FirstOrDefault()?["evidence"]?.AsObject();
    if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(["module", "count", "test_projects"]))
    {
        yield return $"expected Pinned20 evidence module, count, test_projects, got {evidence?.ToJsonString()}";
    }
    else if (evidence["module"]?.GetValue<string>() != "Pinning" || evidence["count"]?.ToJsonString() != "20" || evidence["test_projects"]?.ToJsonString() != "[\"Pin.Tests.A\",\"Pin.Tests.B\"]")
    {
        yield return $"expected Pinned20 evidence module Pinning, count 20, test_projects [\"Pin.Tests.A\",\"Pin.Tests.B\"], got {evidence.ToJsonString()}";
    }
}

IEnumerable<string> CandidatesSpuriousFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var mention = (record["candidates"]?.AsArray() ?? [])
        .FirstOrDefault(entry => entry?["id"]?.GetValue<string>() == "spurious-reference:S->Target");
    if (mention == null)
    {
        yield return "expected a spurious-reference:S->Target candidate, got none";
        yield break;
    }

    if (mention["kind"]?.GetValue<string>() != "spurious-reference" || mention["subject"]?.GetValue<string>() != "S->Target")
    {
        yield return $"expected kind spurious-reference and subject S->Target, got {mention.ToJsonString()}";
    }

    var evidence = mention["evidence"]?.AsObject();
    if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(["from", "to", "references"]))
    {
        yield return $"expected S->Target evidence from, to, references, got {evidence?.ToJsonString()}";
    }
    else if (evidence["from"]?.GetValue<string>() != "S" || evidence["to"]?.GetValue<string>() != "Target" || evidence["references"]?.ToJsonString() != "[{\"path\":\"src/S/S.csproj\",\"line\":6}]")
    {
        yield return $"expected S->Target evidence from S, to Target, references [{{\"path\":\"src/S/S.csproj\",\"line\":6}}], got {evidence.ToJsonString()}";
    }
}

IEnumerable<string> DeterminismFailures()
{
    //Arrange
    using var first = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    using var second = FixtureMaterialiser.Materialise(repositoryRoot, "candidates", reverseCreation: true);
    var firstFixture = new MeasuredFixture(first.Root);
    var secondFixture = new MeasuredFixture(second.Root);
    var otherDirectory = Path.Combine(repositoryRoot, ".work", "tests", Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(otherDirectory);
    Directory.CreateDirectory(Path.GetDirectoryName(firstFixture.OutPath)!);
    Directory.CreateDirectory(Path.GetDirectoryName(secondFixture.OutPath)!);
    var workTests = Path.Combine(repositoryRoot, ".work", "tests") + Path.DirectorySeparatorChar;
    var turkish = new Dictionary<string, string>
    {
        ["LANG"] = "tr_TR.UTF-8",
        ["LC_ALL"] = "tr_TR.UTF-8",
        ["DOTNET_SYSTEM_GLOBALIZATION_INVARIANT"] = "0",
    };

    //Act
    var firstRun = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", firstFixture.Root, "--out", firstFixture.OutPath]);
    var secondRun = MeasureRun.Invoke(otherDirectory, Path.Combine(repositoryRoot, MeasureScript), ["--root", secondFixture.Root, "--out", secondFixture.OutPath], turkish);

    //Assert
    foreach (var location in new[] { first.Root, second.Root, otherDirectory })
    {
        if (!location.StartsWith(workTests, StringComparison.Ordinal))
        {
            yield return $"expected {location} under {workTests}";
        }
    }

    if (firstRun.ExitCode != 0 || secondRun.ExitCode != 0)
    {
        yield return $"expected both runs to exit 0, got {firstRun.ExitCode} and {secondRun.ExitCode}: {secondRun.Stderr}";
        Directory.Delete(otherDirectory, true);
        yield break;
    }

    var firstBytes = File.ReadAllBytes(firstFixture.OutPath);
    var secondBytes = File.ReadAllBytes(secondFixture.OutPath);
    if (!firstBytes.AsSpan().SequenceEqual(secondBytes))
    {
        yield return $"expected byte-identical records, got {firstBytes.Length} and {secondBytes.Length} bytes first differing at {FirstDifference(firstBytes, secondBytes)}";
    }

    var firstText = System.Text.Encoding.UTF8.GetString(firstBytes);
    var secondText = System.Text.Encoding.UTF8.GetString(secondBytes);
    if (firstText.Contains(first.Root, StringComparison.Ordinal) || secondText.Contains(second.Root, StringComparison.Ordinal))
    {
        yield return "expected neither record to contain its materialised root path";
    }

    if (!firstText.Contains("`", StringComparison.Ordinal) || !firstText.Contains("->", StringComparison.Ordinal))
    {
        yield return "expected the raw record text to hold a literal backtick and a literal ->";
    }

    if (System.Text.RegularExpressions.Regex.IsMatch(firstText, @"\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}|\b[0-9a-f]{40}\b"))
    {
        yield return "expected no timestamp-like or sha-like value in the record";
    }

    Directory.Delete(otherDirectory, true);
}

static int FirstDifference(byte[] left, byte[] right)
{
    var length = Math.Min(left.Length, right.Length);
    for (var index = 0; index < length; index++)
    {
        if (left[index] != right[index])
        {
            return index;
        }
    }

    return length;
}

IEnumerable<string> CandidatesDuplicatedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var duplicates = (record["candidates"]?.AsArray() ?? [])
        .Where(entry => entry?["kind"]?.GetValue<string>() == "duplicated-module")
        .ToList();
    if (duplicates.Select(entry => entry?["id"]?.GetValue<string>()).SequenceEqual(["duplicated-module:N+N.V2"]) == false)
    {
        yield return $"expected exactly duplicated-module:N+N.V2, got {string.Join(", ", duplicates.Select(entry => entry?["id"]?.GetValue<string>()))}";
        yield break;
    }

    var evidence = duplicates[0]?["evidence"]?.AsObject();
    if (evidence == null || !evidence.Select(member => member.Key).SequenceEqual(["modules", "lines", "differing_lines"]))
    {
        yield return $"expected N+N.V2 evidence modules, lines, differing_lines, got {evidence?.ToJsonString()}";
        yield break;
    }

    if (evidence["modules"]?.ToJsonString() != "[\"N\",\"N.V2\"]")
    {
        yield return $"expected modules [\"N\",\"N.V2\"], got {evidence["modules"]?.ToJsonString()}";
    }

    var expectedLines = (record["modules"]?.AsArray() ?? [])
        .Where(entry => entry?["name"]?.GetValue<string>() is "N" or "N.V2")
        .OrderBy(entry => entry?["name"]?.GetValue<string>(), StringComparer.Ordinal)
        .Select(entry => entry?["lines"]?.ToJsonString())
        .ToArray();
    if (evidence["lines"]?.ToJsonString() != $"[{string.Join(",", expectedLines)}]")
    {
        yield return $"expected lines [{string.Join(",", expectedLines)}], got {evidence["lines"]?.ToJsonString()}";
    }

    if (evidence["differing_lines"]?.ToJsonString() != "23")
    {
        yield return $"expected differing_lines 23, got {evidence["differing_lines"]?.ToJsonString()}";
    }
}

IEnumerable<string> CandidatesUsingAndQualifiedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var ids = (record["candidates"]?.AsArray() ?? [])
        .Select(entry => entry?["id"]?.GetValue<string>())
        .ToArray();
    foreach (var module in new[] { "UsesUsing", "UsesGlobal", "UsesStatic", "UsesAlias", "UsesQualified" })
    {
        if (ids.Contains($"spurious-reference:{module}->Target"))
        {
            yield return $"expected no spurious-reference:{module}->Target candidate, got one";
        }
    }

    if (!ids.Contains("spurious-reference:UsingStatement->Target"))
    {
        yield return "expected a spurious-reference:UsingStatement->Target candidate, got none";
    }
}

IEnumerable<string> CandidatesU3U4Failures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var ids = (record["candidates"]?.AsArray() ?? [])
        .Select(entry => entry?["id"]?.GetValue<string>())
        .ToList();
    foreach (var used in new[] { "UsesSimple", "UsesAttribute", "UsesShared" })
    {
        if (ids.Contains($"spurious-reference:{used}->Target"))
        {
            yield return $"expected no spurious-reference:{used}->Target candidate, got one";
        }
    }

    if (!ids.Contains("spurious-reference:OwnNamespace->Target"))
    {
        yield return "expected a spurious-reference:OwnNamespace->Target candidate, got none";
    }
}

IEnumerable<string> CandidatesOrderRulesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "candidates");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);
    string[] expectedIds =
    [
        "hub-module:H1",
        "public-by-necessity:Acme.Candidates.Necessity.MemberDocumented",
        "public-by-necessity:Acme.Candidates.Necessity.TypeDocumented",
        "inheritance-seam:Acme.Candidates.Seam.Wide",
        "test-pinning:Acme.Candidates.Pinning.Pinned20",
        "spurious-reference:OwnNamespace->Target",
        "spurious-reference:PrefixOnly->Target",
        "spurious-reference:S->Target",
        "spurious-reference:UsingStatement->Target",
        "duplicated-module:N+N.V2",
    ];
    const string expectedRules = "  \"candidate_rules\": {\"hub_module\":{\"min_ca\":10,\"min_percent_public\":80.0},\"public_by_necessity\":{\"phrases\":[\"internal use only\",\"not intended for direct application use\"]},\"inheritance_seam\":{\"min_hooks\":10},\"test_pinning\":{\"min_files\":20,\"base_prefixes\":[\"IAmA\",\"IAmAn\"]}},";

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var text = File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "";
    var record = TryParseRecord(text);
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var candidates = (record["candidates"]?.AsArray() ?? []).ToArray();
    var ids = candidates.Select(entry => entry?["id"]?.GetValue<string>()).ToArray();
    if (!ids.SequenceEqual(expectedIds))
    {
        yield return $"expected candidate ids {string.Join(", ", expectedIds)}, got {string.Join(", ", ids)}";
    }

    var mismatched = candidates
        .Where(entry => entry?["id"]?.GetValue<string>() != $"{entry?["kind"]?.GetValue<string>()}:{entry?["subject"]?.GetValue<string>()}")
        .Select(entry => entry?.ToJsonString())
        .ToArray();
    if (mismatched.Length > 0)
    {
        yield return $"expected each id to equal kind:subject, got {string.Join(", ", mismatched)}";
    }

    var rules = text.Split('\n').FirstOrDefault(line => line.StartsWith("  \"candidate_rules\":", StringComparison.Ordinal));
    if (rules != expectedRules)
    {
        yield return $"expected candidate_rules line {expectedRules}, got {rules}";
    }
}

IEnumerable<string> TestsCountedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "tests");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var constructions = (record["test_constructions"]?.AsArray() ?? [])
        .Where(entry => entry?["identity"]?.GetValue<string>() is "Acme.CommandProcessor" or "Acme.OutboxProducerMediator`2")
        .Select(entry => $"{entry?["identity"]?.GetValue<string>()}|{entry?["count"]?.ToJsonString()}|{entry?["files"]?.ToJsonString()}")
        .ToArray();
    string[] expected =
    [
        "Acme.CommandProcessor|3|[\"tests/Core.Tests/PlainTests.cs\",\"tests/Core.Tests/RepeatedTests.cs\",\"tests/Core.Tests/SpacedTests.cs\"]",
        "Acme.OutboxProducerMediator`2|2|[\"tests/Core.Tests/RepeatedTests.cs\",\"tests/Core.Tests/SpacedTests.cs\"]",
    ];
    if (!constructions.SequenceEqual(expected))
    {
        yield return $"expected constructions {string.Join(", ", expected)}, got {string.Join(", ", constructions)}";
    }
}

IEnumerable<string> TestsNotCountedFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "tests");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var constructions = (record["test_constructions"]?.AsArray() ?? [])
        .Where(entry => entry?["identity"]?.GetValue<string>() is "Acme.CommandProcessor" or "Acme.CommandProcessorBuilder" or "Acme.Foo")
        .Select(entry => $"{entry?["identity"]?.GetValue<string>()}|{entry?["count"]?.ToJsonString()}|{entry?["files"]?.ToJsonString()}")
        .ToArray();
    string[] expected =
    [
        "Acme.CommandProcessor|3|[\"tests/Core.Tests/PlainTests.cs\",\"tests/Core.Tests/RepeatedTests.cs\",\"tests/Core.Tests/SpacedTests.cs\"]",
        "Acme.CommandProcessorBuilder|1|[\"tests/Core.Tests/NearMissTests.cs\"]",
        "Acme.Foo|0|[]",
    ];
    if (!constructions.SequenceEqual(expected))
    {
        yield return $"expected constructions {string.Join(", ", expected)}, got {string.Join(", ", constructions)}";
    }
}

IEnumerable<string> TestsEntriesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "tests");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var constructions = (record["test_constructions"]?.AsArray() ?? [])
        .Where(entry => entry?["identity"]?.GetValue<string>() is "Acme.InternalWidget" or "Acme.Foo" or "Acme.Dup" or "Acme.AbstractShape" or "Acme.StaticHelper" or "Acme.Point")
        .Select(entry => $"{entry?["identity"]?.GetValue<string>()}|{entry?["count"]?.ToJsonString()}|{entry?["files"]?.ToJsonString()}|{entry?["modules"]?.ToJsonString()}")
        .ToArray();
    string[] expected =
    [
        "Acme.Dup|0|[]|[\"M1\",\"M2\"]",
        "Acme.Foo|0|[]|[\"Core\"]",
        "Acme.InternalWidget|1|[\"tests/Core.Tests/EntriesTests.cs\"]|[\"Core\"]",
    ];
    if (!constructions.SequenceEqual(expected))
    {
        yield return $"expected constructions {string.Join(", ", expected)}, got {string.Join(", ", constructions)}";
    }
}

IEnumerable<string> IvtFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "ivt");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var occurrences = (record["internals_visible_to"]?.AsArray() ?? [])
        .Select(entry => entry?.ToJsonString())
        .ToArray();
    string[] expected =
    [
        "{\"path\":\"src/M/AssemblyInfo.cs\",\"line\":3,\"form\":\"attribute\"}",
        "{\"path\":\"src/M/M.csproj\",\"line\":3,\"form\":\"msbuild-item\"}",
    ];
    if (!occurrences.SequenceEqual(expected))
    {
        yield return $"expected internals_visible_to {string.Join(", ", expected)}, got {string.Join(", ", occurrences)}";
    }

    var total = record["totals"]?["internals_visible_to"]?.ToJsonString();
    if (total != "2")
    {
        yield return $"expected totals.internals_visible_to 2, got {total}";
    }
}

IEnumerable<string> IvtPropsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "ivt-props");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var occurrences = (record["internals_visible_to"]?.AsArray() ?? [])
        .Select(entry => entry?.ToJsonString())
        .ToArray();
    string[] expected =
    [
        "{\"path\":\"Directory.Build.props\",\"line\":3,\"form\":\"msbuild-item\"}",
    ];
    if (!occurrences.SequenceEqual(expected))
    {
        yield return $"expected internals_visible_to {string.Join(", ", expected)}, got {string.Join(", ", occurrences)}";
    }

    var total = record["totals"]?["internals_visible_to"]?.ToJsonString();
    if (total != "1")
    {
        yield return $"expected totals.internals_visible_to 1, got {total}";
    }
}

IEnumerable<string> IvtPropsUnparseableFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "ivt-props");
    File.WriteAllText(
        Path.Combine(materialised.Root, "src/Directory.Build.props"),
        "<Project>\n  <ItemGroup>\n    <InternalsVisibleTo Include=\"M.Tests\" />\n  </Oops>\n</Project>\n");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var faults = FaultsOfKind(record, "unparseable");
    string[] expectedFaults = ["{\"kind\":\"unparseable\",\"project\":\"src/Directory.Build.props\",\"line\":4}"];
    if (!faults.SequenceEqual(expectedFaults))
    {
        yield return $"expected graph_faults {string.Join(", ", expectedFaults)}, got {string.Join(", ", faults)}";
    }

    var occurrences = (record["internals_visible_to"]?.AsArray() ?? [])
        .Select(entry => entry?.ToJsonString())
        .ToArray();
    string[] expected = ["{\"path\":\"Directory.Build.props\",\"line\":3,\"form\":\"msbuild-item\"}"];
    if (!occurrences.SequenceEqual(expected))
    {
        yield return $"expected internals_visible_to {string.Join(", ", expected)}, got {string.Join(", ", occurrences)}";
    }

    var total = record["totals"]?["internals_visible_to"]?.ToJsonString();
    if (total != "1")
    {
        yield return $"expected totals.internals_visible_to 1, got {total}";
    }
}

IEnumerable<string> MarkerNonFormsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "marker");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = TryParseRecord(File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "");
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var marks = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "N")
        .Select(type => $"{type?["name"]?.GetValue<string>()}={type?["marked"]?.GetValue<bool>().ToString().ToLowerInvariant()}")
        .ToArray();
    string[] expectedMarks =
    [
        "Advanced=false", "Always=false", "BlockCommented=false", "LineCommented=false", "MemberOnly=false",
    ];
    if (!marks.SequenceEqual(expectedMarks))
    {
        yield return $"expected marks {string.Join(", ", expectedMarks)}, got {string.Join(", ", marks)}";
    }
}

IEnumerable<string> TypesVisibilityFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var text = File.Exists(fixture.OutPath) ? File.ReadAllText(fixture.OutPath) : "";
    var record = TryParseRecord(text);
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var visibilities = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "A")
        .Select(type => $"{type?["name"]?.GetValue<string>()}={type?["visibility"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedVisibilities =
    [
        "Baz=public", "Explicit=internal", "FileScoped=internal", "Foo=public", "Line6=public", "NoModifier=internal",
    ];
    if (!visibilities.SequenceEqual(expectedVisibilities))
    {
        yield return $"expected visibilities {string.Join(", ", expectedVisibilities)}, got {string.Join(", ", visibilities)}";
    }

    foreach (var (module, expected) in new[]
    {
        ("A", "\"public\":3,\"internal\":3,\"percent_public\":50.0,"),
        ("B2", "\"public\":0,\"internal\":0,\"percent_public\":null,"),
        ("P", "\"public\":450,\"internal\":33,\"percent_public\":93.2,"),
    })
    {
        var element = text.Split('\n').FirstOrDefault(line => line.TrimStart().StartsWith($"{{\"name\":\"{module}\",", StringComparison.Ordinal)) ?? "";
        if (!element.Contains(expected, StringComparison.Ordinal))
        {
            yield return $"expected module {module} to hold {expected} as raw text, got {element.Trim()}";
        }
    }
}

IEnumerable<string> TypesNamespacesFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var namespaced = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "S")
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{type?["namespace"]?.GetValue<string>()}|{type?["name"]?.GetValue<string>()}")
        .ToArray();
    string[] expectedNamespaced = ["Acme.File.T2|Acme.File|T2", "Acme.Outer.Inner.T1|Acme.Outer.Inner|T1", "T3||T3"];
    if (!namespaced.SequenceEqual(expectedNamespaced))
    {
        yield return $"expected identities {string.Join(", ", expectedNamespaced)}, got {string.Join(", ", namespaced)}";
    }
}

IEnumerable<string> TypesIdentityFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var generics = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "G")
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{type?["name"]?.GetValue<string>()}|{type?["arity"]?.GetValue<int>()}|{type?["kind"]?.GetValue<string>()}|{type?["namespace"]?.GetValue<string>()}|abstract={type?["abstract"]?.GetValue<bool>()}|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .ToArray();
    string[] expectedGenerics =
    [
        "Acme.Foo|Foo|0|class|Acme|abstract=False|src/G/Generics.cs:2",
        "Acme.Foo`1|Foo|1|class|Acme|abstract=False|src/G/Generics.cs:3",
        "Acme.Pair|Pair|0|class|Acme|abstract=False|src/G/Pair.A.cs:2;src/G/Pair.B.cs:2",
        "Acme.Pair`2|Pair|2|class|Acme|abstract=False|src/G/Generics.cs:4",
        "Acme.Split|Split|0|class|Acme|abstract=True|src/G/Split.A.cs:2;src/G/Split.B.cs:3",
    ];
    if (!generics.SequenceEqual(expectedGenerics))
    {
        yield return $"expected {string.Join(", ", expectedGenerics)}, got {string.Join(", ", generics)}";
    }
}

IEnumerable<string> TypesHeadersFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var headers = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "H")
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{type?["kind"]?.GetValue<string>()}|[{string.Join(",", (type?["base_list"]?.AsArray() ?? []).Select(entry => $"\"{entry?.GetValue<string>()}\""))}]|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .ToArray();
    string[] expectedHeaders =
    [
        "Acme.AfterWhere|class|[]|src/H/Headers.cs:14",
        "Acme.Callback`1|delegate|[]|src/H/Headers.cs:8",
        "Acme.Constrained`1|class|[\"Base<T>\",\"IFoo\"]|src/H/Headers.cs:9",
        "Acme.R|class|[\"B\",\"IAmAnX<T1,T2>\"]|src/H/Headers.cs:3",
    ];
    if (!headers.SequenceEqual(expectedHeaders))
    {
        yield return $"expected {string.Join(", ", expectedHeaders)}, got {string.Join(", ", headers)}";
    }
}

IEnumerable<string> TypesIfGroupsFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stderr.Contains("src/I/", StringComparison.Ordinal))
    {
        yield return $"expected no standard error for module I, got '{run.Stderr.Trim()}'";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var groups = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "I")
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{type?["namespace"]?.GetValue<string>()}|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .ToArray();
    string[] expectedGroups =
    [
        "Acme.Gates.AfterGroup|Acme.Gates|src/I/Groups.cs:15",
        "Acme.Gates.Legacy|Acme.Gates|src/I/Groups.cs:19",
        "Acme.Gates.Modern|Acme.Gates|src/I/Groups.cs:17",
        "Acme.Gates.Table|Acme.Gates|src/I/Groups.cs:3",
    ];
    if (!groups.SequenceEqual(expectedGroups))
    {
        yield return $"expected {string.Join(", ", expectedGroups)}, got {string.Join(", ", groups)}";
    }
}

IEnumerable<string> TypesDefensiveTextFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var warnings = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
    string[] expectedWarnings =
    [
        "modules-measure: warning src/X/Open.cs:7: unterminated block comment",
        "modules-measure: warning src/X/StrayBrace.cs:7: closing brace with no open scope",
    ];
    if (!warnings.SequenceEqual(expectedWarnings))
    {
        yield return $"expected standard error {string.Join(" | ", expectedWarnings)}, got {string.Join(" | ", warnings)}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var declared = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "X")
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .ToArray();
    string[] expectedDeclared =
    [
        "Acme.Text.Bad.Alpha|src/X/BadByte.cs:4",
        "Acme.Text.Bad.Beta|src/X/BadByte.cs:7",
        "Acme.Text.Bom.Alpha|src/X/Bom.cs:4",
        "Acme.Text.Bom.Beta|src/X/Bom.cs:7",
        "Acme.Text.Brace.Closed|src/X/StrayBrace.cs:3",
        "Acme.Text.Cr.Alpha|src/X/LoneCr.cs:1",
        "Acme.Text.Cr.Beta|src/X/LoneCr.cs:1",
        "Acme.Text.Crlf.Alpha|src/X/Crlf.cs:4",
        "Acme.Text.Crlf.Beta|src/X/Crlf.cs:7",
        "Acme.Text.Lf.Alpha|src/X/Lf.cs:4",
        "Acme.Text.Lf.Beta|src/X/Lf.cs:7",
        "Acme.Text.Open.Fine|src/X/Open.cs:3",
    ];
    if (!declared.SequenceEqual(expectedDeclared))
    {
        yield return $"expected {string.Join(", ", expectedDeclared)}, got {string.Join(", ", declared)}";
    }
}

IEnumerable<string> TypesPartialBaseListFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var pairs = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["module"]?.GetValue<string>() == "G" && type?["identity"]?.GetValue<string>() == "Acme.Pair")
        .Select(type => $"{type?["name"]?.GetValue<string>()}|{type?["arity"]?.GetValue<int>()}|{type?["kind"]?.GetValue<string>()}|{type?["namespace"]?.GetValue<string>()}|{type?["visibility"]?.GetValue<string>()}|abstract={type?["abstract"]?.GetValue<bool>()}|{type?["base_list"]?.ToJsonString()}|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .ToArray();
    string[] expectedPairs =
    [
        "Pair|0|class|Acme|public|abstract=False|[\"IAmAPair\",\"IDisposable\"]|src/G/Pair.A.cs:2;src/G/Pair.B.cs:2",
    ];
    if (!pairs.SequenceEqual(expectedPairs))
    {
        yield return $"expected {string.Join(", ", expectedPairs)}, got {string.Join(", ", pairs)}";
    }

    var split = (record["types"]?.AsArray() ?? [])
        .Where(type => type?["identity"]?.GetValue<string>() == "Acme.Split")
        .Select(type => type?["base_list"]?.ToJsonString())
        .ToArray();
    if (!split.SequenceEqual(["[]"]))
    {
        yield return $"expected Acme.Split base_list [], got {string.Join(", ", split)}";
    }
}

IEnumerable<string> TypesUnterminatedLiteralFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "types");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);
    OpenLiteralFiles.Write(materialised.Root);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 0)
    {
        yield return $"expected exit status 0, got {run.ExitCode}";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    var warnings = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
    string[] expectedWarnings =
    [
        "modules-measure: warning src/X/Open.cs:7: unterminated block comment",
        "modules-measure: warning src/X/OpenInterpolated.cs:7: unterminated literal",
        "modules-measure: warning src/X/OpenRaw.cs:7: unterminated literal",
        "modules-measure: warning src/X/OpenRegular.cs:7: unterminated literal",
        "modules-measure: warning src/X/OpenVerbatim.cs:7: unterminated literal",
        "modules-measure: warning src/X/StrayBrace.cs:7: closing brace with no open scope",
    ];
    if (!warnings.SequenceEqual(expectedWarnings))
    {
        yield return $"expected standard error {string.Join(" | ", expectedWarnings)}, got {string.Join(" | ", warnings)}";
    }

    var record = File.Exists(fixture.OutPath) ? TryParseRecord(File.ReadAllText(fixture.OutPath)) : null;
    if (record == null)
    {
        yield return "expected a record that parses as one JSON object";
        yield break;
    }

    var declared = (record["types"]?.AsArray() ?? [])
        .Select(type => $"{type?["identity"]?.GetValue<string>()}|{string.Join(";", (type?["declarations"]?.AsArray() ?? []).Select(declaration => $"{declaration?["path"]?.GetValue<string>()}:{declaration?["line"]?.GetValue<int>()}"))}")
        .Where(entry => entry.StartsWith("Acme.Open.", StringComparison.Ordinal))
        .ToArray();
    string[] expectedDeclared =
    [
        "Acme.Open.Interpolated|src/X/OpenInterpolated.cs:3",
        "Acme.Open.Raw|src/X/OpenRaw.cs:3",
        "Acme.Open.Regular|src/X/OpenRegular.cs:3",
        "Acme.Open.Verbatim|src/X/OpenVerbatim.cs:3",
    ];
    if (!declared.SequenceEqual(expectedDeclared))
    {
        yield return $"expected {string.Join(", ", expectedDeclared)}, got {string.Join(", ", declared)}";
    }
}

string[] LineCounts(System.Text.Json.Nodes.JsonNode? array) =>
    array?.AsArray().Select(element => $"{element?["name"]?.GetValue<string>()}={element?["lines"]?.GetValue<int>()}").ToArray() ?? [];

System.Text.Json.Nodes.JsonObject? TryParseRecord(string text)
{
    try
    {
        return System.Text.Json.Nodes.JsonNode.Parse(text) as System.Text.Json.Nodes.JsonObject;
    }
    catch (System.Text.Json.JsonException)
    {
        return null;
    }
}

IEnumerable<string> ArrayLayoutFailures(string[] bodyLines)
{
    var inArray = false;
    foreach (var line in bodyLines)
    {
        if (!inArray && line.TrimEnd(',').EndsWith("[", StringComparison.Ordinal))
        {
            inArray = true;
        }
        else if (inArray && line.TrimEnd(',') == "  ]")
        {
            inArray = false;
        }
        else if (inArray && !line.StartsWith("    ", StringComparison.Ordinal))
        {
            yield return $"expected each array element on its own indented line, got {line}";
        }
        else if (!inArray && !line.StartsWith("  \"", StringComparison.Ordinal))
        {
            yield return $"expected a top-level key line, got {line}";
        }
    }
}

IEnumerable<string> InternalFaultFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "graph");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);
    var previous = "previous record\n"u8.ToArray();
    File.WriteAllBytes(fixture.OutPath, previous);
    var unreadable = Path.Combine(fixture.Root, "src", "B", "B.csproj");
    File.SetUnixFileMode(unreadable, UnixFileMode.None);
    try
    {
        if (CanRead(unreadable))
        {
            Console.WriteLine("INFO internal-fault: skipped, the process can still read a file with mode 000");
            yield break;
        }

        //Act
        var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

        //Assert
        if (run.ExitCode != 70)
        {
            yield return $"expected exit status 70, got {run.ExitCode}";
        }

        var stderrLines = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (stderrLines.Length != 1 || !stderrLines[0].StartsWith("modules-measure: fault: ", StringComparison.Ordinal)
            || !stderrLines[0].Contains("UnauthorizedAccessException"))
        {
            yield return $"expected one stderr line 'modules-measure: fault: UnauthorizedAccessException: ...', got '{run.Stderr.Trim()}'";
        }

        if (run.Stdout.Length > 0)
        {
            yield return "expected empty standard output";
        }

        if (!File.ReadAllBytes(fixture.OutPath).SequenceEqual(previous))
        {
            yield return "expected the previous record at the output path to be byte-identical";
        }
    }
    finally
    {
        File.SetUnixFileMode(unreadable, UnixFileMode.UserRead | UnixFileMode.UserWrite);
    }
}

bool CanRead(string path)
{
    try
    {
        File.ReadAllBytes(path);
        return true;
    }
    catch (UnauthorizedAccessException)
    {
        return false;
    }
}

IEnumerable<string> NoSrcFailures()
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, "no-src");
    var fixture = new MeasuredFixture(materialised.Root);
    Directory.CreateDirectory(Path.GetDirectoryName(fixture.OutPath)!);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, ["--root", fixture.Root, "--out", fixture.OutPath]);

    //Assert
    if (run.ExitCode != 3)
    {
        yield return $"expected exit status 3, got {run.ExitCode}";
    }

    var stderrLines = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    var expected = $"modules-measure: no modules: {fixture.Root}/src/*/*.csproj matched nothing.";
    if (stderrLines.Length != 1 || stderrLines[0].TrimEnd('\r') != expected)
    {
        yield return $"expected exactly one stderr line '{expected}', got '{run.Stderr.Trim()}'";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    if (File.Exists(fixture.OutPath))
    {
        yield return "expected no file at the output path";
    }
}

IEnumerable<string> UsageRefusalFailures(
    Func<MeasuredFixture, string[]> arguments,
    Func<MeasuredFixture, string>? reasonNames = null,
    string fixtureName = "graph",
    Func<MeasuredFixture, string>? written = null,
    Func<MeasuredFixture, IEnumerable<string>>? further = null)
{
    //Arrange
    using var materialised = FixtureMaterialiser.Materialise(repositoryRoot, fixtureName);
    var fixture = new MeasuredFixture(materialised.Root);

    //Act
    var run = MeasureRun.Invoke(repositoryRoot, MeasureScript, arguments(fixture));

    //Assert
    if (run.ExitCode != 2)
    {
        yield return $"expected exit status 2, got {run.ExitCode}";
    }

    var stderrLines = run.Stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries);
    if (stderrLines.Length == 0 || !stderrLines[0].StartsWith("modules-measure: usage: ", StringComparison.Ordinal))
    {
        yield return $"expected stderr to start with 'modules-measure: usage: ', got '{run.Stderr.Trim()}'";
    }

    if (reasonNames != null && (stderrLines.Length == 0 || !stderrLines[0].Contains(reasonNames(fixture))))
    {
        yield return $"expected the usage reason to name {reasonNames(fixture)}";
    }

    if (stderrLines.Length < 2 || !stderrLines[1].Contains("--root") || !stderrLines[1].Contains("--out"))
    {
        yield return "expected the usage line, naming --root and --out, after the reason";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "expected empty standard output";
    }

    if (File.Exists(written?.Invoke(fixture) ?? fixture.OutPath))
    {
        yield return "expected no file at the output path";
    }

    foreach (var failure in further?.Invoke(fixture) ?? [])
    {
        yield return failure;
    }
}

IEnumerable<string> PreCheckFailures(MeasureRun run)
{
    if (!MeasureExitStatuses.Contains(run.ExitCode))
    {
        yield return $"exit status {run.ExitCode} is not one of 0, 2, 3 or 70";
    }

    if (run.Stdout.Length > 0)
    {
        yield return "standard output is not empty";
    }
}

sealed record MeasuredFixture(string Root)
{
    public string OutPath => Path.Combine(Root, ".work", "modules", "r.json");

    public string MissingRoot => Path.Combine(Root, "no-such-directory");

    public string RootFile => Path.Combine(Root, "src", "A", "A.csproj");
}

sealed record MeasureRun(int ExitCode, string Stdout, string Stderr)
{
    public static MeasureRun Invoke(string workingDirectory, string script, string[] scriptArgs, IReadOnlyDictionary<string, string>? environment = null)
    {
        var startInfo = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var variable in environment ?? new Dictionary<string, string>())
        {
            startInfo.Environment[variable.Key] = variable.Value;
        }

        startInfo.ArgumentList.Add("run");
        startInfo.ArgumentList.Add(script);
        startInfo.ArgumentList.Add("--");
        foreach (var arg in scriptArgs)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("could not start dotnet");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return new MeasureRun(process.ExitCode, stdoutTask.Result, stderrTask.Result);
    }
}

static class OpenLiteralFiles
{
    public static void Write(string root)
    {
        Write(root, "Verbatim", "var text = @\"never closed\n");
        Write(root, "Raw", "var text = \"\"\"\nnever closed\n");
        Write(root, "Interpolated", "var text = $@\"never closed {value}\n");
        Write(root, "Regular", "var text = \"never closed");
    }

    static void Write(string root, string name, string openLiteral)
    {
        var text = $"namespace Acme.Open;\n\npublic class {name}\n{{\n}}\n\n{openLiteral}";
        File.WriteAllText(Path.Combine(root, "src/X", $"Open{name}.cs"), text);
    }
}

static class Declarations
{
    public static string Classes(string visibility, string prefix, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(number => $"{visibility} class {prefix}{number} {{ }}\n"));
}

static class CandidatesGenerator
{
    public static void Generate(string root)
    {
        GenerateHub(root, "H1", 323, 81);
        GenerateHub(root, "H2", 318, 80);
        GeneratePinningTests(root);
    }

    static void GeneratePinningTests(string root)
    {
        foreach (var number in Enumerable.Range(1, 20))
        {
            var project = number <= 10 ? "Pin.Tests.A" : "Pin.Tests.B";
            var pinned19 = number <= 19 ? "        _ = new Pinned19();\n" : "";
            var text = $"using Acme.Candidates.Pinning;\n\nnamespace Pin.Tests;\n\npublic class PinTests{number:00}\n{{\n    public void Construct()\n    {{\n        _ = new Pinned20();\n{pinned19}        _ = new Unpinned20();\n    }}\n}}\n";
            var directory = Path.Combine(root, "tests", project);
            Directory.CreateDirectory(directory);
            File.WriteAllText(Path.Combine(directory, $"PinTests{number:00}.cs"), text);
        }
    }

    static void GenerateHub(string root, string module, int publicCount, int internalCount)
    {
        WriteTypes(root, module, "PublicTypes", "public", "Pub", publicCount);
        WriteTypes(root, module, "InternalTypes", "internal", "Int", internalCount);
    }

    static void WriteTypes(string root, string module, string fileName, string visibility, string prefix, int count)
    {
        var declarations = Declarations.Classes(visibility, prefix, count);
        var directory = Path.Combine(root, "src", module);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, fileName + ".cs"), $"namespace Acme.Candidates.{module};\n\n{declarations}");
    }
}

static class TypesGenerator
{
    public static void Generate(string root)
    {
        WriteFile(root, "src/A/bin/Debug/Hidden.cs", "public class Hidden\n{\n}\n");
        WriteFile(root, "src/A/obj/Debug/A.AssemblyInfo.cs", "public class AssemblyInfo\n{\n}\n");
        WriteFile(root, "src/P/P.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n  <PropertyGroup>\n    <TargetFramework>net10.0</TargetFramework>\n  </PropertyGroup>\n</Project>\n");
        WriteFile(root, "src/P/Declarations.cs", PublicAndInternalDeclarations(450, 33));
        GenerateTextVariants(root);
    }

    static void GenerateTextVariants(string root)
    {
        var original = File.ReadAllText(Path.Combine(root, "src/X/Lf.cs"));
        WriteVariant(root, "Crlf", original.Replace("\n", "\r\n"), []);
        WriteVariant(root, "Bom", original, [0xEF, 0xBB, 0xBF]);
        WriteVariant(root, "LoneCr", original.Replace("\n", "\r"), [], "Cr");
        WriteVariant(root, "BadByte", original.Replace("a note", "a note\u0001"), [], "Bad");
    }

    static void WriteVariant(string root, string fileName, string text, byte[] prefix, string? suffix = null)
    {
        var renamed = text.Replace("Acme.Text.Lf", $"Acme.Text.{suffix ?? fileName}");
        var bytes = prefix.Concat(new System.Text.UTF8Encoding(false).GetBytes(renamed)).ToArray();
        if (fileName == "BadByte")
        {
            bytes = bytes.Select(value => value == 0x01 ? (byte)0xFF : value).ToArray();
        }

        var path = Path.Combine(root, "src/X", fileName + ".cs");
        File.WriteAllBytes(path, bytes);
    }

    static string PublicAndInternalDeclarations(int publicCount, int internalCount) =>
        Declarations.Classes("public", "Pub", publicCount) + Declarations.Classes("internal", "Int", internalCount);

    static void WriteFile(string root, string relativePath, string content)
    {
        var path = Path.Combine(root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}

sealed class FixtureMaterialiser : IDisposable
{
    const string FIXTURE_SUFFIX = ".fixture";
    const string FIXTURES_DIRECTORY = ".claude/test-fixtures/modules";

    FixtureMaterialiser(string root) => Root = root;

    public string Root { get; }

    public static FixtureMaterialiser Materialise(string repositoryRoot, string fixtureName, bool reverseCreation = false)
    {
        var source = Path.Combine(repositoryRoot, FIXTURES_DIRECTORY, fixtureName);
        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"fixture {fixtureName} not found at {source}");
        }

        var workDirectory = Path.Combine(repositoryRoot, ".work");
        EnsureIgnored(workDirectory);
        var root = Path.Combine(workDirectory, "tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            CopyWithoutFixtureSuffix(source, root);
            GenerateUntrackedFiles(fixtureName, root);
            if (reverseCreation)
            {
                root = Recreate(root);
            }
        }
        catch
        {
            Directory.Delete(root, true);
            throw;
        }

        return new FixtureMaterialiser(root);
    }

    public void Dispose()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, true);
        }
    }

    static string Recreate(string staging)
    {
        var root = Path.Combine(Path.GetDirectoryName(staging)!, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var files = Directory.GetFiles(staging, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(staging, file))
            .OrderByDescending(relative => relative, StringComparer.Ordinal);
        foreach (var relative in files)
        {
            var target = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(staging, relative), target);
        }

        Directory.Delete(staging, true);
        return root;
    }

    static void GenerateUntrackedFiles(string fixtureName, string root)
    {
        if (fixtureName == "candidates")
        {
            CandidatesGenerator.Generate(root);
            return;
        }

        if (fixtureName != "types")
        {
            return;
        }

        TypesGenerator.Generate(root);
    }

    static void EnsureIgnored(string workDirectory)
    {
        Directory.CreateDirectory(Path.Combine(workDirectory, "tests"));
        var gitignore = Path.Combine(workDirectory, ".gitignore");
        if (!File.Exists(gitignore))
        {
            File.WriteAllText(gitignore, "*");
        }
    }

    static void CopyWithoutFixtureSuffix(string source, string destination)
    {
        foreach (var directory in Directory.GetDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            if (relative.EndsWith(FIXTURE_SUFFIX, StringComparison.Ordinal))
            {
                relative = relative[..^FIXTURE_SUFFIX.Length];
            }

            File.Copy(file, Path.Combine(destination, relative));
        }
    }
}
