#nullable enable
using System.Diagnostics;

// Tests for adr_tags.cs. Self-contained: each row writes a vocabulary file and ADRs into a temp
// directory and runs the script there.
//
// Run from the repository root: dotnet run .agents/crave/scripts/adr/adr_tags_tests.cs

const string Script = ".agents/crave/scripts/adr/adr_tags.cs";
var scriptPath = Path.GetFullPath(Script);
if (!File.Exists(scriptPath))
{
    Console.WriteLine($"FAIL setup: {Script} not found; run from the repository root");
    return 1;
}

const string Taxonomy = """
    # ADR Frontmatter Conventions

    ## Tag taxonomy (controlled vocabulary)

    <!-- crave:begin tag-core -->
    Tags are lowercase kebab-case, for example `not-a-list-line` in prose.

    **Architecture & API**
    `architecture`, `api-design`,
    `di`
    <!-- crave:end tag-core -->

    **Messaging**
    `messaging`, `outbox`

    ## Skills

    `not-a-tag`
    """;

static string Adr(params string[] tags) =>
    "---\nid: 0001-x\ntitle: \"X\"\nstatus: Accepted\ntags:\n" + string.Concat(tags.Select(tag => $"  - \"{tag}\"\n")) + "---\n\n# 1. X\n";

var failures = 0;
var rows = 0;

Row("ADRs whose tags are all in the vocabulary pass", t =>
{
    t.Write("docs/adr/0001-a.md", Adr("architecture", "outbox"));
    t.Write("docs/adr/0002-b.md", Adr("di"));
    t.Expect(t.Run(), 0, "2 ADR(s)");
});

Row("a tag outside the vocabulary fails and is named", t =>
{
    t.Write("docs/adr/0001-a.md", Adr("architecture", "gcp"));
    t.Expect(t.Run(), 1, "'gcp'");
});

Row("tags in prose and in other sections are not vocabulary", t =>
{
    t.Write("docs/adr/0001-a.md", Adr("not-a-tag"));
    t.Write("docs/adr/0002-b.md", Adr("not-a-list-line"));
    t.Expect(t.Run(), 1, "'not-a-tag'");
    t.Expect(t.Run(), 1, "'not-a-list-line'");
});

Row("an ADR needs 1-4 tags, none repeated", t =>
{
    t.Write("docs/adr/0001-a.md", Adr());
    t.Write("docs/adr/0002-b.md", Adr("architecture", "api-design", "di", "messaging", "outbox"));
    t.Write("docs/adr/0003-c.md", Adr("di", "di"));
    var run = t.Run();
    t.Expect(run, 1, "0001-a.md: has 0 tags");
    t.Expect(run, 1, "0002-b.md: has 5 tags");
    t.Expect(run, 1, "'di' appears more than once");
});

Row("an ADR with no frontmatter tags fails", t =>
{
    t.Write("docs/adr/0001-a.md", "# 1. No frontmatter\n");
    t.Expect(t.Run(), 1, "no frontmatter tags");
});

Row("unquoted and CRLF frontmatter is read", t =>
{
    t.Write("docs/adr/0001-a.md", "---\r\nid: 0001-a\r\ntags:\r\n  - architecture\r\n  - \"di\"\r\nsummary: \"x\"\r\n---\r\n");
    t.Expect(t.Run(), 0, "1 ADR(s)");
});

Row("named ADRs are checked instead of docs/adr; index.md is never an ADR", t =>
{
    t.Write("docs/adr/index.md", "# Index\n");
    t.Write("docs/adr/0001-a.md", Adr("gcp"));
    t.Write("other/0009-z.md", Adr("di"));
    t.Expect(t.Run("other/0009-z.md"), 0, "1 ADR(s)");
    t.Expect(t.Run(), 1, "0001-a.md");
});

Row("a missing or empty vocabulary is a usage error", t =>
{
    t.Write("docs/adr/0001-a.md", Adr("di"));
    t.Expect(t.Run("--taxonomy", "missing.md"), 2, "not found");
    t.Write("empty.md", "# Nothing\n\n## Tag taxonomy\n\nNo tags yet.\n");
    t.Expect(t.Run("--taxonomy", "empty.md"), 2, "lists no tags");
});

Console.WriteLine(failures == 0 ? $"PASS adr_tags_tests ({rows} rows)" : $"{failures} failed assertion(s) across {rows} row(s).");
return failures == 0 ? 0 : 1;

void Row(string name, Action<Harness> body)
{
    rows++;
    using var harness = new Harness(scriptPath, Taxonomy);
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

internal sealed class Harness : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("adr-tags-tests-").FullName;
    private readonly string _script;

    public Harness(string script, string taxonomy)
    {
        _script = script;
        Write(".agent_instructions/adr_frontmatter.md", taxonomy);
    }

    public List<string> Failures { get; } = [];

    public void Write(string path, string content)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public (int Code, string Output) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var argument in new[] { "run", _script, "--" }.Concat(arguments))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stderr = process.StandardError.ReadToEndAsync();
        var stdout = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, stdout + stderr.Result);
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
        catch (IOException) { }
    }
}
