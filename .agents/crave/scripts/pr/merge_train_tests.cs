#nullable enable
using System.Diagnostics;

// Tests for merge_train.cs. Self-contained: each row writes its inputs, or builds a small git
// repository, in a temp directory and runs the script there.
//
// Run from the repository root: dotnet run .agents/crave/scripts/pr/merge_train_tests.cs

const string Script = ".agents/crave/scripts/pr/merge_train.cs";
var scriptPath = Path.GetFullPath(Script);
if (!File.Exists(scriptPath))
{
    Console.WriteLine($"FAIL setup: {Script} not found; run from the repository root");
    return 1;
}

const string Flakes = """
    # Known Flaky Tests

    ## Known flaky tests

    <!-- crave:begin flaky-format -->
    | Test | Signature | Covers | Issue |
    |---|---|---|---|
    <!-- crave:end flaky-format -->
    | `Orders.Tests.When_the_sweeper_runs*` | `Expected 1 but was 0` | `tests/Orders.Tests/Sweeper/`, `src/Orders/Sweeper.cs` | #4939 |
    | `Bus.Tests.When_publishing_concurrently` | `TimeoutException` | `tests/Bus.Tests/` | #4856 |
    | `No.Signature` | | `tests/` | #1 |

    ## Removed

    | Test | Signature |
    |---|---|
    | `Old.Flake` | `boom` |
    """;

static string Pr(int number, string title = "A change", bool draft = false, string mergeable = "MERGEABLE",
    string review = "APPROVED", string[]? labels = null, string[]? files = null, int[]? closes = null,
    bool fork = false, bool canModify = true) =>
    $$"""
    {"number":{{number}},"title":"{{title}}","isDraft":{{(draft ? "true" : "false")}},"mergeable":"{{mergeable}}",
     "reviewDecision":"{{review}}","labels":[{{string.Join(",", (labels ?? ["3 - Done"]).Select(l => $"{{\"name\":\"{l}\"}}"))}}],
     "files":[{{string.Join(",", (files ?? [$"src/file{number}.cs"]).Select(f => $"{{\"path\":\"{f}\"}}"))}}],
     "closingIssuesReferences":[{{string.Join(",", (closes ?? []).Select(n => $"{{\"number\":{n}}}"))}}],
     "isCrossRepository":{{(fork ? "true" : "false")}},"maintainerCanModify":{{(canModify ? "true" : "false")}}}
    """;

static string Prs(params string[] prs) => "[" + string.Join(",", prs) + "]";

var failures = 0;
var rows = 0;

// plan

Row("plan: eligible PRs are listed in number order when nothing links them", t =>
{
    t.Write("prs.json", Prs(Pr(12), Pr(10), Pr(11)));
    t.Expect(t.Run("plan", "--prs", "prs.json", "--label", "3 - Done"), 0, "order: 10 11 12");
});

Row("plan: drafts, conflicts, unapproved, uncomputed and unlabelled PRs are excluded with their reasons", t =>
{
    t.Write("prs.json", Prs(
        Pr(1, draft: true),
        Pr(2, mergeable: "CONFLICTING"),
        Pr(3, review: "REVIEW_REQUIRED"),
        Pr(4, review: ""),
        Pr(5, mergeable: "UNKNOWN"),
        Pr(6, labels: ["2 - In Progress"]),
        Pr(7)));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done");
    t.Expect(run, 0, "order: 7");
    t.Expect(run, 0, "| #1 | A change | draft |");
    t.Expect(run, 0, "| #2 | A change | conflicts with the base branch |");
    t.Expect(run, 0, "not approved (review decision REVIEW_REQUIRED)");
    t.Expect(run, 0, "| #4 | A change | not approved (review decision none) |");
    t.Expect(run, 0, "mergeability is UNKNOWN");
    t.Expect(run, 0, "| #6 | A change | no '3 - Done' label |");
});

Row("plan: no eligible PR exits 1", t =>
{
    t.Write("prs.json", Prs(Pr(1, draft: true)));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done");
    t.Expect(run, 1, "## Eligible (0)");
    if (!run.Output.ReplaceLineEndings("\n").Contains("order: \n", StringComparison.Ordinal))
        t.Failures.Add($"expected an empty order line; output:\n{run.Output.TrimEnd()}");
});

Row("plan: flake fixes go first, by linked known-flake issue or by title", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("prs.json", Prs(Pr(10), Pr(11, closes: [4939]), Pr(12, title: "fix: flaky inbox expiry test"), Pr(13, closes: [99])));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done");
    t.Expect(run, 0, "order: 11 12 10 13");
    t.Expect(run, 0, "| 1 | #11 | A change | yes |");
});

Row("plan: PRs that share files are kept next to each other", t =>
{
    t.Write("prs.json", Prs(
        Pr(10, files: ["src/a.cs"]),
        Pr(11, files: ["src/b.cs"]),
        Pr(12, files: ["src/a.cs", "src/c.cs"]),
        Pr(13, files: ["src/c.cs"])));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done");
    t.Expect(run, 0, "order: 10 12 13 11");
    t.Expect(run, 0, "| 2 | #12 | A change |  | #10, #13 |");
});

Row("plan: --only keeps the named PRs and reports any it cannot find", t =>
{
    t.Write("prs.json", Prs(Pr(10), Pr(11), Pr(12)));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done", "--only", "#12,10,99");
    t.Expect(run, 0, "order: 10 12");
    t.Expect(run, 0, "#99 is not in prs.json");
});

Row("plan: forks are noted, and one that forbids maintainer edits says its branch cannot be updated", t =>
{
    t.Write("prs.json", Prs(Pr(10, fork: true), Pr(11, fork: true, canModify: false)));
    var run = t.Run("plan", "--prs", "prs.json", "--label", "3 - Done");
    t.Expect(run, 0, "fork: its workflow runs may wait for approval");
    t.Expect(run, 0, "its branch cannot be updated from here");
});

Row("plan: a title with a pipe does not break the table", t =>
{
    t.Write("prs.json", Prs(Pr(10, title: "a | b")));
    t.Expect(t.Run("plan", "--prs", "prs.json", "--label", "3 - Done"), 0, "a \\| b");
});

Row("plan: bad input is a usage error", t =>
{
    t.Expect(t.Run("plan", "--prs", "missing.json", "--label", "x"), 2, "missing.json not found");
    t.Write("prs.json", "{not json");
    t.Expect(t.Run("plan", "--prs", "prs.json", "--label", "x"), 2, "is not gh pr list JSON");
    t.Expect(t.Run("plan", "--prs", "prs.json"), 2, "plan needs --label");
    t.Expect(t.Run("plan", "--prs", "prs.json", "--label", "x", "--bogus", "y"), 2, "unknown option '--bogus'");
    t.Expect(t.Run("launch"), 2, "unknown subcommand 'launch'");
});

// flakes

Row("flakes: a failure matching a known flake by name and signature, with no overlap, means rerun", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "Orders.Tests.When_the_sweeper_runs_it_should_dispatch\tAssert failed: Expected 1 but was 0 at line 4\n");
    t.Write("changed.txt", "src/Orders/Outbox.cs\n.github/workflows/ci.yml\n");
    var run = t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt");
    t.Expect(run, 0, "known-flake  Orders.Tests.When_the_sweeper_runs_it_should_dispatch (#4939)");
    t.Expect(run, 0, "flakes: rerun");
});

Row("flakes: the right name with the wrong signature is not a flake", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "Bus.Tests.When_publishing_concurrently\tNullReferenceException\n");
    t.Write("changed.txt", "src/Other.cs\n");
    var run = t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt");
    t.Expect(run, 1, "listed under #4856, but the failure does not show its signature");
    t.Expect(run, 1, "flakes: stop");
});

Row("flakes: a known flake the PR touches stops the train, by file or by directory", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "Orders.Tests.When_the_sweeper_runs\tExpected 1 but was 0\nBus.Tests.When_publishing_concurrently\tTimeoutException\n");
    t.Write("changed.txt", "./src/Orders/Sweeper.cs\ntests\\Bus.Tests\\Helpers.cs\n");
    var run = t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt");
    t.Expect(run, 1, "touched      Orders.Tests.When_the_sweeper_runs: a known flake (#4939), but the PR changes src/Orders/Sweeper.cs");
    t.Expect(run, 1, "the PR changes tests/Bus.Tests/Helpers.cs");
});

Row("flakes: a directory cover does not match a sibling with the same prefix", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "Bus.Tests.When_publishing_concurrently\tTimeoutException\n");
    t.Write("changed.txt", "tests/Bus.Tests.Extra/A.cs\n");
    t.Expect(t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt"), 0, "flakes: rerun");
});

Row("flakes: one unknown failure among known flakes stops the train", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "Bus.Tests.When_publishing_concurrently\tTimeoutException\nOrders.Tests.A_new_test\tboom\n");
    t.Write("changed.txt", "");
    var run = t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt");
    t.Expect(run, 1, "unknown      Orders.Tests.A_new_test: matches no known flaky test");
    t.Expect(run, 1, "known-flake  Bus.Tests.When_publishing_concurrently");
});

Row("flakes: no failing test named means stop", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "# the build failed before any test ran\n\n");
    t.Write("changed.txt", "");
    t.Expect(t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt"), 1, "names no failing test");
});

Row("flakes: an entry without a signature is reported and matches nothing; other sections are not read", t =>
{
    t.Write(".agent_instructions/known_flaky_tests.md", Flakes);
    t.Write("failures.txt", "No.Signature\tanything\nOld.Flake\tboom\n");
    t.Write("changed.txt", "");
    var run = t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt");
    t.Expect(run, 1, "an entry needs a test and a signature");
    t.Expect(run, 1, "unknown      No.Signature: matches no known flaky test");
    t.Expect(run, 1, "unknown      Old.Flake: matches no known flaky test");
});

Row("flakes: a CRLF list is read", t =>
{
    t.Write("flakes.md", Flakes.ReplaceLineEndings("\r\n"));
    t.Write("failures.txt", "Bus.Tests.When_publishing_concurrently\tTimeoutException\r\n");
    t.Write("changed.txt", "src/a.cs\r\n");
    t.Expect(t.Run("flakes", "--flakes", "flakes.md", "--failures", "failures.txt", "--changed", "changed.txt"), 0, "flakes: rerun");
});

Row("flakes: a missing list, or one without the heading, is a usage error", t =>
{
    t.Write("failures.txt", "A\tb\n");
    t.Write("changed.txt", "");
    t.Expect(t.Run("flakes", "--failures", "failures.txt", "--changed", "changed.txt"), 2, "known_flaky_tests.md not found");
    t.Write("flakes.md", "# Nothing here\n");
    t.Expect(t.Run("flakes", "--flakes", "flakes.md", "--failures", "failures.txt", "--changed", "changed.txt"), 2, "no '## Known flaky tests' heading");
});

// conflicts

Row("conflicts: branches that merge cleanly, alone, in pairs and together", t =>
{
    t.Repository();
    t.Branch("a", "a.txt", "a\n");
    t.Branch("b", "b.txt", "b\n");
    var run = t.Run("conflicts", "--base", "main", "a", "b");
    t.Expect(run, 0, "ok       a merges into main");
    t.Expect(run, 0, "ok       a + b");
    t.Expect(run, 0, "conflicts: none among 2 ref(s)");
    t.Expect(run, 0, "combined ");
    t.Expect(t.Git("status", "--porcelain"), 0, "");
    t.Expect(t.Git("rev-parse", "--abbrev-ref", "HEAD"), 0, "main");
});

Row("conflicts: two branches that each merge alone but not together are named, with the file", t =>
{
    t.Repository();
    t.Branch("a", "shared.txt", "from a\n");
    t.Branch("b", "shared.txt", "from b\n");
    var run = t.Run("conflicts", "--base", "main", "a", "b");
    t.Expect(run, 1, "ok       b merges into main");
    t.Expect(run, 1, "conflict a + b: shared.txt");
    t.Expect(run, 1, "conflict combined, at b: shared.txt");
});

Row("conflicts: a branch that conflicts with the base is named and left out of the pairs", t =>
{
    t.Repository();
    t.Branch("a", "base.txt", "from a\n");
    t.Commit("main", "base.txt", "moved on\n");
    t.Branch("b", "b.txt", "b\n");
    var run = t.Run("conflicts", "--base", "main", "a", "b");
    t.Expect(run, 1, "conflict a with main: base.txt");
    if (run.Output.Contains("a + b", StringComparison.Ordinal))
        t.Failures.Add("a conflicting with the base should not be paired");
});

Row("conflicts: --keep checks the combined result out in a new worktree", t =>
{
    t.Repository();
    t.Branch("a", "a.txt", "a\n");
    t.Branch("b", "b.txt", "b\n");
    t.Expect(t.Run("conflicts", "--base", "main", "--keep", "combined", "a", "b"), 0, "worktree combined");
    if (!t.Exists("combined/a.txt") || !t.Exists("combined/b.txt") || !t.Exists("combined/base.txt"))
        t.Failures.Add("the combined worktree lacks a file from a, b or main");
});

Row("conflicts: an unknown ref is a usage error", t =>
{
    t.Repository();
    t.Expect(t.Run("conflicts", "--base", "main", "nope"), 2, "'nope' is not a commit");
    t.Expect(t.Run("conflicts", "--base", "main"), 2, "name at least one ref");
});

Console.WriteLine(failures == 0 ? $"PASS merge_train_tests ({rows} rows)" : $"{failures} failed assertion(s) across {rows} row(s).");
return failures == 0 ? 0 : 1;

void Row(string name, Action<Harness> body)
{
    rows++;
    using var harness = new Harness(scriptPath);
    try
    {
        body(harness);
    }
    catch (Exception exception)
    {
        harness.Failures.Add($"threw {exception.GetType().Name}: {exception.Message}");
    }

    foreach (var failure in harness.Failures)
        Console.WriteLine($"FAIL {name}: {failure}");
    if (harness.Failures.Count == 0)
        Console.WriteLine($"ok   {name}");
    failures += harness.Failures.Count;
}

internal sealed class Harness(string script) : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("merge-train-tests-").FullName;

    public List<string> Failures { get; } = [];

    public void Write(string path, string content)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public bool Exists(string path) => File.Exists(Path.Combine(_root, path));

    // A repository on main with one commit holding base.txt.
    public void Repository()
    {
        Must(Git("init", "-q", "-b", "main"));
        Must(Git("config", "user.name", "test"));
        Must(Git("config", "user.email", "test@invalid"));
        Must(Git("config", "core.autocrlf", "false"));
        Write("base.txt", "base\n");
        Must(Git("add", "base.txt"));
        Must(Git("commit", "-q", "-m", "main: base.txt"));
    }

    // A branch from main's current commit with one more commit; main stays checked out.
    public void Branch(string name, string path, string content)
    {
        Must(Git("branch", name, "main"));
        Commit(name, path, content);
    }

    public void Commit(string branch, string path, string content)
    {
        Must(Git("checkout", "-q", branch));
        Write(path, content);
        Must(Git("add", path));
        Must(Git("commit", "-q", "-m", $"{branch}: {path}"));
        Must(Git("checkout", "-q", "main"));
    }

    public (int Code, string Output) Git(params string[] arguments) => Start("git", arguments);

    public (int Code, string Output) Run(params string[] arguments) =>
        Start("dotnet", new[] { "run", script, "--" }.Concat(arguments).ToArray());

    private (int Code, string Output) Start(string file, string[] arguments)
    {
        var start = new ProcessStartInfo(file)
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in arguments)
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout + stderr.Result);
    }

    private void Must((int Code, string Output) run)
    {
        if (run.Code != 0)
            throw new InvalidOperationException($"setup step failed: {run.Output}");
    }

    public void Expect((int Code, string Output) run, int code, string text)
    {
        if (run.Code != code)
            Failures.Add($"expected exit {code}, got {run.Code}; output:\n{run.Output.TrimEnd()}");
        if (!run.Output.Contains(text, StringComparison.Ordinal))
            Failures.Add($"expected output to mention {text}; output:\n{run.Output.TrimEnd()}");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
