#nullable enable
using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;

// The mechanical parts of /pr:merge-train. The command gathers facts with gh and git, and makes the
// calls that leave the machine; this script decides, from files, what those facts mean.
//
//   dotnet run .agents/crave/scripts/pr/merge_train.cs -- plan --prs <prs.json> --label <name> [--only <n,n,...>] [--flakes <file>]
//   dotnet run .agents/crave/scripts/pr/merge_train.cs -- conflicts --base <ref> [--keep <dir>] <ref>...
//   dotnet run .agents/crave/scripts/pr/merge_train.cs -- flakes --failures <file> --changed <file> [--flakes <file>]
//
// plan       reads `gh pr list --json number,title,isDraft,mergeable,reviewDecision,labels,files,
//            closingIssuesReferences,isCrossRepository,maintainerCanModify` output, says which PRs
//            may ride the train and why the others may not, and orders the rest: fixes for known
//            flaky tests first, then PRs that change the same files next to each other, else by
//            number. Exit 0 when at least one PR is eligible, 1 when none is.
// conflicts  merges each ref into the base, each pair of refs, and all of them in the order given,
//            with `git merge-tree`, so it touches no working tree, branch or index. With --keep it
//            checks the combined result out into a new detached worktree at <dir>, for a combined
//            build. Exit 0 when nothing conflicts, 1 when something does. Needs git 2.38 or later.
// flakes     sorts a failed job's failing tests (<failures>: one per line, the test name, a tab,
//            then the failure message) against the known flaky tests, given the files the PR
//            changes (<changed>: one path per line). A failure is a known flake only when its name
//            and its signature both match an entry and the PR changes nothing that entry covers.
//            Exit 0 when every failure is a known flake (rerun the failed jobs once), 1 when any
//            is not, or when no failing test is named (stop the train).
//
// The known flaky tests are the table under "## Known flaky tests" in
// .agent_instructions/known_flaky_tests.md, whose columns are Test, Signature, Covers and Issue.
// Run from the repository root. Exit 2 is a usage error, including an unreadable input.

const int Ok = 0;
const int Stop = 1;
const int Usage = 2;
const string DefaultFlakes = ".agent_instructions/known_flaky_tests.md";

if (args.Length == 0)
    return Fail("name a subcommand: plan, conflicts or flakes");

var options = new Dictionary<string, string>(StringComparer.Ordinal);
var positional = new List<string>();
for (var i = 1; i < args.Length; i++)
{
    if (args[i].StartsWith("--", StringComparison.Ordinal))
    {
        if (i + 1 >= args.Length)
            return Fail($"option '{args[i]}' needs a value");
        options[args[i][2..]] = args[++i];
    }
    else
    {
        positional.Add(args[i]);
    }
}

try
{
    return args[0] switch
    {
        "plan" => Plan(),
        "conflicts" => Conflicts(),
        "flakes" => Flakes(),
        _ => Fail($"unknown subcommand '{args[0]}'; use plan, conflicts or flakes"),
    };
}
catch (UsageException exception)
{
    return Fail(exception.Message);
}

int Plan()
{
    Allow("prs", "label", "only", "flakes");
    var prsPath = Required("prs");
    var label = Required("label");
    var only = options.TryGetValue("only", out var list)
        ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseNumber).ToHashSet()
        : null;
    var flakes = options.TryGetValue("flakes", out var flakesPath) ? ReadFlakes(flakesPath) : TryReadFlakes(DefaultFlakes);
    var flakeIssues = flakes.Select(flake => flake.IssueNumber).OfType<int>().ToHashSet();

    var prs = ReadPullRequests(prsPath);
    if (only is not null)
    {
        foreach (var missing in only.Where(number => prs.All(pr => pr.Number != number)).Order())
            Console.WriteLine($"! #{missing} is not in {prsPath}: is it open, and does it carry '{label}'?");
        prs = prs.Where(pr => only.Contains(pr.Number)).ToList();
    }

    var eligible = new List<PullRequest>();
    var excluded = new List<(PullRequest Pr, string Why)>();
    foreach (var pr in prs.OrderBy(pr => pr.Number))
    {
        var why = new List<string>();
        if (!pr.Labels.Contains(label))
            why.Add($"no '{label}' label");
        if (pr.IsDraft)
            why.Add("draft");
        if (pr.Mergeable == "CONFLICTING")
            why.Add("conflicts with the base branch");
        else if (pr.Mergeable != "MERGEABLE")
            why.Add($"mergeability is {Shown(pr.Mergeable)}; GitHub has not computed it yet, so plan again");
        if (pr.ReviewDecision != "APPROVED")
            why.Add($"not approved (review decision {Shown(pr.ReviewDecision)})");
        if (why.Count == 0)
            eligible.Add(pr);
        else
            excluded.Add((pr, string.Join("; ", why)));
    }

    bool FixesFlake(PullRequest pr) =>
        pr.ClosingIssues.Any(flakeIssues.Contains) || pr.Title.Contains("flak", StringComparison.OrdinalIgnoreCase);

    var ordered = Order(eligible, FixesFlake);
    Console.WriteLine($"## Eligible ({ordered.Count})");
    Console.WriteLine();
    if (ordered.Count > 0)
    {
        Console.WriteLine("| Order | PR | Title | Fixes a flake | Shares files with | Notes |");
        Console.WriteLine("|---|---|---|---|---|---|");
        for (var index = 0; index < ordered.Count; index++)
        {
            var pr = ordered[index];
            var sharing = ordered.Where(other => other != pr && other.Files.Overlaps(pr.Files)).Select(other => $"#{other.Number}");
            var notes = pr.IsCrossRepository && !pr.MaintainerCanModify
                ? "fork that does not allow maintainer edits: its branch cannot be updated from here"
                : pr.IsCrossRepository ? "fork: its workflow runs may wait for approval" : "";
            Console.WriteLine($"| {index + 1} | #{pr.Number} | {Cell(pr.Title)} | {(FixesFlake(pr) ? "yes" : "")} | {string.Join(", ", sharing)} | {notes} |");
        }

        Console.WriteLine();
    }

    Console.WriteLine($"## Not eligible ({excluded.Count})");
    Console.WriteLine();
    if (excluded.Count > 0)
    {
        Console.WriteLine("| PR | Title | Why not |");
        Console.WriteLine("|---|---|---|");
        foreach (var (pr, why) in excluded)
            Console.WriteLine($"| #{pr.Number} | {Cell(pr.Title)} | {why} |");
        Console.WriteLine();
    }

    Console.WriteLine($"order: {string.Join(' ', ordered.Select(pr => pr.Number))}");
    return ordered.Count > 0 ? Ok : Stop;
}

// Flake fixes first; PRs that share files are kept together (a group sharing any file, transitively),
// with groups ordered by whether they fix a flake, then by their lowest number.
static List<PullRequest> Order(List<PullRequest> prs, Func<PullRequest, bool> fixesFlake)
{
    var group = prs.ToDictionary(pr => pr.Number, pr => pr.Number);
    int Root(int number) => group[number] == number ? number : group[number] = Root(group[number]);
    foreach (var a in prs)
        foreach (var b in prs.Where(b => b.Number > a.Number && b.Files.Overlaps(a.Files)))
            group[Root(b.Number)] = Root(a.Number);

    return prs.GroupBy(pr => Root(pr.Number))
        .OrderBy(members => members.Any(fixesFlake) ? 0 : 1)
        .ThenBy(members => members.Min(pr => pr.Number))
        .SelectMany(members => members.OrderBy(pr => fixesFlake(pr) ? 0 : 1).ThenBy(pr => pr.Number))
        .ToList();
}

int Conflicts()
{
    Allow("base", "keep");
    var baseRef = Required("base");
    if (positional.Count == 0)
        throw new UsageException("name at least one ref to merge");

    var version = Git("version");
    var parsed = Regex.Match(version.Output, @"(\d+)\.(\d+)");
    if (!parsed.Success || (int.Parse(parsed.Groups[1].Value), int.Parse(parsed.Groups[2].Value)).CompareTo((2, 38)) < 0)
        throw new UsageException($"git 2.38 or later is needed for merge-tree --write-tree; found '{version.Output.Trim()}'");

    var baseCommit = Resolve(baseRef);
    var refs = positional.Select(name => (Name: name, Commit: Resolve(name))).ToList();
    Console.WriteLine($"base {baseRef} {baseCommit}");

    var conflicts = 0;
    var merged = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var (name, commit) in refs)
    {
        var result = MergeTree(baseCommit, commit);
        if (result.Conflicted is null)
        {
            merged[name] = CommitTree(result.Tree, $"merge-train: {name} into {baseRef}", baseCommit, commit);
            Console.WriteLine($"ok       {name} merges into {baseRef}");
        }
        else
        {
            conflicts++;
            Console.WriteLine($"conflict {name} with {baseRef}: {string.Join(", ", result.Conflicted)}");
        }
    }

    for (var i = 0; i < refs.Count; i++)
    {
        for (var j = i + 1; j < refs.Count; j++)
        {
            if (!merged.TryGetValue(refs[i].Name, out var left) || !merged.TryGetValue(refs[j].Name, out var right))
                continue;
            var result = MergeTree(left, right);
            if (result.Conflicted is null)
            {
                Console.WriteLine($"ok       {refs[i].Name} + {refs[j].Name}");
            }
            else
            {
                conflicts++;
                Console.WriteLine($"conflict {refs[i].Name} + {refs[j].Name}: {string.Join(", ", result.Conflicted)}");
            }
        }
    }

    var combined = baseCommit;
    var complete = true;
    foreach (var (name, commit) in refs)
    {
        var result = MergeTree(combined, commit);
        if (result.Conflicted is not null)
        {
            conflicts++;
            complete = false;
            Console.WriteLine($"conflict combined, at {name}: {string.Join(", ", result.Conflicted)}");
            break;
        }

        combined = CommitTree(result.Tree, $"merge-train: {name}", combined, commit);
    }

    if (!complete)
    {
        Console.WriteLine("combined: none, because the refs do not merge together in this order");
    }
    else
    {
        Console.WriteLine($"combined {combined}");
        if (options.TryGetValue("keep", out var keep))
        {
            var worktree = Git("worktree", "add", "--detach", keep, combined);
            if (worktree.Code != 0)
                throw new UsageException($"could not add a worktree at {keep}: {worktree.Error.Trim()}");
            Console.WriteLine($"worktree {keep}");
        }
    }

    Console.WriteLine(conflicts == 0
        ? $"conflicts: none among {refs.Count} ref(s)"
        : $"conflicts: {conflicts}");
    return conflicts == 0 ? Ok : Stop;
}

int Flakes()
{
    Allow("failures", "changed", "flakes");
    var failuresPath = Required("failures");
    var changedPath = Required("changed");
    var flakes = ReadFlakes(options.GetValueOrDefault("flakes", DefaultFlakes));
    var failures = ReadLines(failuresPath)
        .Select(line => line.Split('\t', 2))
        .Select(parts => (Name: parts[0].Trim(), Message: parts.Length == 2 ? parts[1] : ""))
        .ToList();
    var changed = ReadLines(changedPath).Select(Normalise).ToList();

    if (failures.Count == 0)
    {
        Console.WriteLine($"flakes: stop: {failuresPath} names no failing test, and a failed job with no failing test is not a flake");
        return Stop;
    }

    var stop = false;
    foreach (var (name, message) in failures)
    {
        var byName = flakes.Where(flake => flake.Matches(name)).ToList();
        var known = byName.FirstOrDefault(flake => message.Contains(flake.Signature, StringComparison.Ordinal));
        if (known is null)
        {
            stop = true;
            Console.WriteLine(byName.Count == 0
                ? $"unknown      {name}: matches no known flaky test"
                : $"unknown      {name}: listed under {Shown(byName[0].Issue)}, but the failure does not show its signature");
            continue;
        }

        var touched = changed.FirstOrDefault(path => known.Covers.Any(cover => path == cover || path.StartsWith(cover.TrimEnd('/') + "/", StringComparison.Ordinal)));
        if (touched is not null)
        {
            stop = true;
            Console.WriteLine($"touched      {name}: a known flake ({Shown(known.Issue)}), but the PR changes {touched}, which it covers");
            continue;
        }

        Console.WriteLine($"known-flake  {name} ({Shown(known.Issue)})");
    }

    Console.WriteLine(stop
        ? "flakes: stop: a failure is not a known flake, or the PR changes what it covers"
        : $"flakes: rerun: all {failures.Count} failure(s) are known flakes the PR does not touch");
    return stop ? Stop : Ok;
}

void Allow(params string[] names)
{
    foreach (var name in options.Keys.Where(name => !names.Contains(name)))
        throw new UsageException($"unknown option '--{name}' for {args[0]}");
    if (args[0] != "conflicts" && positional.Count > 0)
        throw new UsageException($"unexpected argument '{positional[0]}' for {args[0]}");
}

string Required(string name) =>
    options.TryGetValue(name, out var value) ? value : throw new UsageException($"{args[0]} needs --{name}");

static int ParseNumber(string text) =>
    int.TryParse(text.TrimStart('#'), out var number) ? number : throw new UsageException($"'{text}' is not a PR number");

static List<string> ReadLines(string path)
{
    if (!File.Exists(path))
        throw new UsageException($"{path} not found");
    return File.ReadAllLines(path).Where(line => line.Trim().Length > 0 && !line.StartsWith('#')).ToList();
}

static string Normalise(string path)
{
    var normal = path.Trim().Replace('\\', '/');
    while (normal.StartsWith("./", StringComparison.Ordinal))
        normal = normal[2..];
    return normal.TrimStart('/');
}

static List<PullRequest> ReadPullRequests(string path)
{
    if (!File.Exists(path))
        throw new UsageException($"{path} not found");
    try
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.EnumerateArray().Select(PullRequest.From).ToList();
    }
    catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
    {
        throw new UsageException($"{path} is not gh pr list JSON: {exception.Message}");
    }
}

static List<Flake> TryReadFlakes(string path) => File.Exists(path) ? ReadFlakes(path) : [];

// The rows of the first table under "## Known flaky tests". Columns are found by header name.
static List<Flake> ReadFlakes(string path)
{
    if (!File.Exists(path))
        throw new UsageException($"no known flaky tests: {path} not found");

    var lines = File.ReadAllLines(path);
    var start = Array.FindIndex(lines, line => line.TrimEnd() == "## Known flaky tests");
    if (start < 0)
        throw new UsageException($"{path} has no '## Known flaky tests' heading");

    string[]? header = null;
    var flakes = new List<Flake>();
    for (var i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
    {
        var line = lines[i].Trim();
        if (line.StartsWith("<!--", StringComparison.Ordinal))
            continue;
        if (!line.StartsWith('|'))
        {
            if (header is not null)
                break;
            continue;
        }

        var cells = line.Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
        if (header is null)
        {
            header = cells.Select(cell => cell.ToLowerInvariant()).ToArray();
            if (!header.Contains("test") || !header.Contains("signature"))
                throw new UsageException($"{path}: the known flaky tests table needs Test and Signature columns");
            continue;
        }

        if (cells.All(cell => Regex.IsMatch(cell, "^:?-+:?$")))
            continue;

        string Column(string name)
        {
            var index = Array.IndexOf(header, name);
            return index >= 0 && index < cells.Length ? cells[index] : "";
        }

        var test = Unquote(Column("test"));
        var signature = Unquote(Column("signature"));
        if (test.Length == 0 || signature.Length == 0)
        {
            Console.WriteLine($"! {path}:{i + 1}: an entry needs a test and a signature; it matches nothing");
            continue;
        }

        var covers = Regex.Matches(Column("covers"), "`([^`]+)`").Select(match => Normalise(match.Groups[1].Value)).ToList();
        flakes.Add(new Flake(test, signature, covers, Column("issue")));
    }

    return flakes;
}

static string Unquote(string cell)
{
    var quoted = Regex.Match(cell, "^`(.*)`$");
    return quoted.Success ? quoted.Groups[1].Value : cell;
}

static string Cell(string text) => text.Replace("|", "\\|");

static string Shown(string? text) => string.IsNullOrEmpty(text) ? "none" : text;

static (int Code, string Output, string Error) Git(params string[] arguments) => GitWith(null, arguments);

static (int Code, string Output, string Error) GitWith(Dictionary<string, string>? environment, params string[] arguments)
{
    var start = new ProcessStartInfo("git")
    {
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
    };
    foreach (var argument in arguments)
        start.ArgumentList.Add(argument);
    foreach (var (key, value) in environment ?? [])
        start.Environment[key] = value;
    using var git = Process.Start(start) ?? throw new UsageException("could not start git");
    var error = git.StandardError.ReadToEndAsync();
    var output = git.StandardOutput.ReadToEnd();
    git.WaitForExit();
    return (git.ExitCode, output, error.Result);
}

static string Resolve(string name)
{
    var result = Git("rev-parse", "--verify", "--quiet", name + "^{commit}");
    return result.Code == 0 ? result.Output.Trim() : throw new UsageException($"'{name}' is not a commit in this repository");
}

// Merges two commits without a working tree. Conflicted is null when the merge is clean.
static (string Tree, List<string>? Conflicted) MergeTree(string left, string right)
{
    var result = Git("merge-tree", "--write-tree", "--name-only", "--no-messages", left, right);
    var lines = result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    return result.Code switch
    {
        0 => (lines[0], null),
        1 => (lines[0], lines.Skip(1).Distinct().ToList()),
        _ => throw new UsageException($"git merge-tree failed: {result.Error.Trim()}"),
    };
}

// A commit object for a merged tree, so the next merge has history to find its base. No ref names
// it, so git's garbage collection removes it in time.
static string CommitTree(string tree, string message, params string[] parents)
{
    var identity = new Dictionary<string, string>
    {
        ["GIT_AUTHOR_NAME"] = "merge-train",
        ["GIT_AUTHOR_EMAIL"] = "merge-train@invalid",
        ["GIT_COMMITTER_NAME"] = "merge-train",
        ["GIT_COMMITTER_EMAIL"] = "merge-train@invalid",
    };
    var arguments = new List<string> { "commit-tree", tree, "-m", message };
    foreach (var parent in parents)
        arguments.AddRange(["-p", parent]);
    var result = GitWith(identity, [.. arguments]);
    return result.Code == 0 ? result.Output.Trim() : throw new UsageException($"git commit-tree failed: {result.Error.Trim()}");
}

static int Fail(string message)
{
    Console.Error.WriteLine($"merge_train: {message}");
    return Usage;
}

internal sealed record PullRequest(
    int Number,
    string Title,
    bool IsDraft,
    string Mergeable,
    string ReviewDecision,
    HashSet<string> Labels,
    HashSet<string> Files,
    List<int> ClosingIssues,
    bool IsCrossRepository,
    bool MaintainerCanModify)
{
    public static PullRequest From(JsonElement pr)
    {
        static string Text(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        static bool Flag(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
        static IEnumerable<JsonElement> Items(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array ? value.EnumerateArray() : [];

        return new PullRequest(
            pr.GetProperty("number").GetInt32(),
            Text(pr, "title"),
            Flag(pr, "isDraft"),
            Text(pr, "mergeable"),
            Text(pr, "reviewDecision"),
            Items(pr, "labels").Select(label => Text(label, "name")).ToHashSet(StringComparer.Ordinal),
            Items(pr, "files").Select(file => Text(file, "path")).ToHashSet(StringComparer.Ordinal),
            Items(pr, "closingIssuesReferences").Select(issue => issue.GetProperty("number").GetInt32()).ToList(),
            Flag(pr, "isCrossRepository"),
            Flag(pr, "maintainerCanModify"));
    }
}

internal sealed record Flake(string Test, string Signature, List<string> Covers, string Issue)
{
    public int? IssueNumber => Regex.Match(Issue, @"#(\d+)") is { Success: true } match ? int.Parse(match.Groups[1].Value) : null;

    // A test name matches exactly, or as a pattern where * stands for any run of characters.
    public bool Matches(string name) =>
        Regex.IsMatch(name, "^" + string.Join(".*", Test.Split('*').Select(Regex.Escape)) + "$");
}

internal sealed class UsageException(string message) : Exception(message);
